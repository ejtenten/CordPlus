"""Build the fixed CordPlus UI for one known Phoenix release. No files in
the Discord installation are opened for writing or included in the installer.
"""

import ctypes
import hashlib
import mmap
import os
from pathlib import Path
import shutil
from struct import pack, unpack_from
import sys
import tempfile

from installer_source import render_settings
from native import link
from phoenix_profile import (
    CF_COUNT,
    CF_SIZE,
    CF_TABLE,
    END_OF_SECTIONS,
    ORIGINAL,
    SETTINGS,
    STATE,
    STATE_SIZE,
    UI,
    VERSION,
    selected_widgets,
)

ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / "build"


def link_settings(folder=BUILD):
    return link([folder / "settings.obj", folder / "plugins.obj"], UI, SETTINGS)


def ui_changes(image, folder=BUILD):
    code, addresses = link_settings(folder)
    size = (len(code) + 511) & ~511
    if not 0 < size <= STATE - UI:
        raise ValueError(f"CordPlus code exceeds the reserved {(STATE - UI) // 1024} KiB")
    callback = addresses.get("CheckPlugin")
    widgets = selected_widgets(addresses)
    changes = {}
    for address, original, label in widgets:
        before = bytes.fromhex(original)
        pos = address - 0xC00
        if image[pos : pos + len(before)] != before:
            raise ValueError(f"Different Phoenix settings layout at {label}")
        op = b"\xe8" if before[0] == 0xE8 else b"\xe9"
        changes[pos] = (op + pack("<i", addresses[label] - address - 5)).ljust(len(before), b"\x90")
    # Other stays last. The native Log Out footer reuses its heading.
    changes[0x2F7952 - 0xC00] = b"\x06"
    if image[0x2F7952 - 0xC00] != 5 or any(image[0x310:0x360]):
        raise ValueError("Unexpected Phoenix image")
    changes[0x7E] = pack("<H", 13 if callback else 12)
    changes[0x94] = pack("<I", 0x115F6000 + size)
    changes[0x9C] = pack("<I", 512)
    changes[0xC8] = pack("<I", STATE + STATE_SIZE)
    changes[0xD0] = bytes(4)
    # The modified copy is unsigned. Never represent it as signed by Discord.
    changes[0x120] = bytes(8)
    changes[0x310] = pack("<8sIIII12xI", b".cplus", STATE - UI, UI, size, END_OF_SECTIONS, 0x60000020)
    changes[0x338] = pack("<8sIIII12xI", b".cpview", STATE_SIZE, STATE, 0, 0, 0xC0000080)
    changes[END_OF_SECTIONS] = code.ljust(size, b"\0")
    end = END_OF_SECTIONS + size
    if callback:
        # Keep every original Guard CF entry. Register the new native
        # switch callback in a separate read-only copy of that table.
        if callback % 16 or any(image[0x360:0x388]):
            raise ValueError("CheckPlugin must have its own aligned CFG entry")
        if unpack_from("<QQ", image, 0x17860910) != (0x140000000 + CF_TABLE + 0xC00, CF_COUNT):
            raise ValueError("Unexpected callback table")
        rva = STATE + STATE_SIZE
        extent = (CF_SIZE + 4 + 511) & ~511
        changes[0x360] = pack("<8sIIII12xI", b".cpmeta", CF_SIZE + 4, rva, extent, end, 0x40000040)
        changes[0x17860910] = pack("<QQ", 0x140000000 + rva, CF_COUNT + 1)
        changes[0x98] = pack("<I", 0xC931800 + extent)
        changes[0xC8] = pack("<I", rva + ((extent + 4095) & ~4095))
        changes[end + CF_SIZE] = pack("<I", callback)
        end += extent
    return changes, end, callback is not None


def prepare_image(image):
    """Calculate the output hash on a temporary copy of the input."""
    changes, file_size, has_plugins = ui_changes(image)
    image.resize(END_OF_SECTIONS)
    image.resize(file_size)
    table_position = None
    if has_plugins:
        table_position = END_OF_SECTIONS + len(changes[END_OF_SECTIONS])
        image[table_position : table_position + CF_SIZE] = image[CF_TABLE : CF_TABLE + CF_SIZE]
    for offset, data in changes.items():
        image[offset : offset + len(data)] = data
    checksum = ctypes.c_uint32()
    header_sum = ctypes.c_uint32()
    status = ctypes.WinDLL("imagehlp").CheckSumMappedFile(
        ctypes.byref(ctypes.c_char.from_buffer(image)),
        file_size,
        ctypes.byref(header_sum),
        ctypes.byref(checksum),
    )
    if not status:
        raise OSError("PE checksum calculation failed")
    changes[0xD0] = image[0xD0:0xD4] = pack("<I", checksum.value)
    with memoryview(image)[:file_size] as result:
        target = hashlib.sha256(result).hexdigest()
    return render_settings(changes, target, file_size, table_position), target


def generate(path):
    with path.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != ORIGINAL:
            raise ValueError("Requires the original Windows x64 Phoenix " + VERSION)
    with path.open("rb") as file, tempfile.TemporaryFile(dir=BUILD) as tmp:
        shutil.copyfileobj(file, tmp, 1024 * 1024)
        with mmap.mmap(tmp.fileno(), 0) as image:
            source_code, target = prepare_image(image)
    (BUILD / "Settings.g.cs").write_text(source_code, encoding="ascii")
    print("CordPlus", VERSION, target)


if __name__ == "__main__":
    source = (
        Path(sys.argv[1])
        if len(sys.argv) > 1
        else (Path(os.environ["LOCALAPPDATA"]) / "Discord" / ("phoenix-" + VERSION) / "Discord.exe")
    )
    generate(source)
