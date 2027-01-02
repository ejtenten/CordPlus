"""Build the reference CordPlus UI and host relocations for Phoenix x64.
The source executable is only read and is never bundled in the installer.
"""

import ctypes
import hashlib
import mmap
from pathlib import Path
import shutil
from struct import pack, unpack_from
import sys
import tempfile

from installer_source import render_settings
from profiles import PROFILES, build_number, selected_profiles
from native import link
from profiles import current, latest, legacy, stable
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


def link_settings(folder=BUILD, host_fixups=None, profile=legacy, portable_fixups=None):
    return link([folder / "settings.obj", folder / "plugins.obj"], profile.UI, profile.SETTINGS, host_fixups, portable_fixups)


def ui_changes(image, folder=BUILD, profile=legacy):
    if image is None:
        raise ValueError("A fixed Phoenix profile needs a verified original")
    return layout_changes(folder, profile, image)


def layout_changes(folder, profile, image):
    # A retired map anchor has no fixed writer or installable hash. Its layout
    # constants are only used by the separately verified compatibility scanner.
    mapped_only = image is None
    code, addresses = link_settings(folder, profile=profile)
    UI, STATE, STATE_SIZE = profile.UI, profile.STATE, profile.STATE_SIZE
    END_OF_SECTIONS = profile.END_OF_SECTIONS
    size = (len(code) + 511) & ~511
    if not 0 < size <= STATE - UI:
        raise ValueError(f"CordPlus code exceeds the reserved {(STATE - UI) // 1024} KiB")
    callback = addresses.get("CheckPlugin")
    widgets = selected_widgets(addresses) if profile is legacy else profile.WIDGETS
    changes = {}
    if not mapped_only and profile in (latest, stable):
        # Check the UserId load used by both channel-members-view name calls.
        first = next(rva for rva, _, name in widgets if name == "ChannelMember")
        pos = first - (0x124AF171 - 0x124AD489) - 0xC00
        if image[pos:pos + 14] != bytes.fromhex("488b826002000048898558070000"):
            raise ValueError("Different Phoenix channel member frame")
        # shared_modal.rs holds the profile model in R12 and reads the
        # dialog owner's ID from the same field used by SharedProfile.
        dialog = next(rva for rva, _, name in widgets if name == "SharedProfile")
        pos = dialog - (0x11A7EC5 - 0x11A795C) - 0xC00
        if image[pos:pos + 17] != bytes.fromhex("4989f4488b164c8b46084c8b8e60260000"):
            raise ValueError("Different Phoenix shared profile model")
        for source, expected in ((0x11A7900, "488d8d040c00000f28c80f28d6"),
                                 (0x11A7C4A, "f30f10bd080c0000"),
                                 (0x11A7C88, "f3440f10850c0c0000")):
            pos = dialog - (0x11A7EC5 - source) - 0xC00
            if image[pos:pos + len(expected) // 2] != bytes.fromhex(expected):
                raise ValueError("Different Phoenix shared profile dimensions")
    for address, original, label in widgets:
        before = bytes.fromhex(original)
        pos = address - 0xC00
        if not mapped_only and image[pos : pos + len(before)] != before:
            raise ValueError(f"Different Phoenix settings layout at {label}")
        op = b"\xe8" if before[0] == 0xE8 else b"\xe9"
        changes[pos] = (op + pack("<i", addresses[label] - address - 5)).ljust(len(before), b"\x90")
    # Other stays last. The native Log Out footer reuses its heading.
    pos = profile.CATEGORY_COUNT - 0xC00
    if not mapped_only and image[pos] != 5:
        raise ValueError("Unexpected category count")
    changes[pos] = b"\x06"
    if not mapped_only and (any(image[0x310:0x360]) or unpack_from("<I", image, 0xC8)[0] != UI
            or unpack_from("<I", image, 0x120)[0] != END_OF_SECTIONS):
        raise ValueError("Unexpected Phoenix image")
    changes[0x7E] = pack("<H", 13 if callback else 12)
    changes[0x94] = pack("<I", profile.TEXT_END - 0x400 + size)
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
        CF_COUNT, CF_SIZE = profile.CF_COUNT, profile.CF_SIZE
        # Keep every original Guard CF entry. Register the new native
        # switch callback in a separate read-only copy of that table.
        if callback % 16 or (not mapped_only and any(image[0x360:0x388])):
            raise ValueError("CheckPlugin must have its own aligned CFG entry")
        if not mapped_only and unpack_from("<QQ", image, profile.CF_DIRECTORY) != (0x140000000 + profile.CF_RVA, CF_COUNT):
            raise ValueError("Unexpected callback table")
        rva = STATE + STATE_SIZE
        extent = (CF_SIZE + 4 + 511) & ~511
        changes[0x360] = pack("<8sIIII12xI", b".cpmeta", CF_SIZE + 4, rva, extent, end, 0x40000040)
        changes[profile.CF_DIRECTORY] = pack("<QQ", 0x140000000 + rva, CF_COUNT + 1)
        initialized = profile.INITIALIZED if mapped_only else unpack_from("<I", image, 0x98)[0]
        if hasattr(profile, "INITIALIZED") and initialized != profile.INITIALIZED:
            raise ValueError("Phoenix map header does not match the reference")
        changes[0x98] = pack("<I", initialized + extent)
        changes[0xC8] = pack("<I", rva + ((extent + 4095) & ~4095))
        changes[end + CF_SIZE] = pack("<I", callback)
        end += extent
    return changes, end, callback is not None


def prepare_image(image, profile=legacy, folder=BUILD):
    """Calculate the output hash on a temporary copy of the input."""
    changes, file_size, has_plugins = ui_changes(image, folder, profile)
    END_OF_SECTIONS = profile.END_OF_SECTIONS
    image.resize(END_OF_SECTIONS)
    image.resize(file_size)
    table_position = None
    if has_plugins:
        CF_TABLE, CF_SIZE = profile.CF_TABLE, profile.CF_SIZE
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
    return render_profile(folder, profile, changes, file_size, table_position, target), target


def render_profile(folder, profile, changes, file_size, table_position, target):
    END_OF_SECTIONS = profile.END_OF_SECTIONS
    fixups = []
    portable = [] if profile is latest else None
    _, symbols = link_settings(folder, fixups, profile, portable)
    availability = None
    if portable is not None:
        from catalog import catalog
        ids = [item["id"] for item in catalog(ROOT / "plugins") if item["id"] in profile.PLUGINS]
        offset = symbols["UnavailablePlugin"] - profile.UI
        if not 0 <= offset < len(changes[END_OF_SECTIONS]) or changes[END_OF_SECTIONS][offset] != 0:
            raise ValueError("Invalid default plugin availability")
        availability = offset, ids
    name = "Settings" if profile is legacy else "Settings" + profile.VERSION.split(".")[-1]
    return render_settings(changes, target, file_size, table_position, fixups, profile, name,
                           portable, availability)


def generate(path, profile=legacy, folder=BUILD):
    with path.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != profile.ORIGINAL:
            raise ValueError("Requires the original Windows x64 Phoenix " + profile.VERSION)
    with path.open("rb") as file, tempfile.TemporaryFile(dir=BUILD) as tmp:
        shutil.copyfileobj(file, tmp, 1024 * 1024)
        with mmap.mmap(tmp.fileno(), 0) as image:
            source_code, target = prepare_image(image, profile, folder)
    (folder / "Settings.g.cs").write_text(source_code, encoding="ascii")
    print("CordPlus", profile.VERSION, target)


if __name__ == "__main__":
    if sys.argv[1:] == ["--catalog-101652"]:
        from catalog import generate as generate_catalog
        generate_catalog(ROOT / "plugins", BUILD / "101652" / "catalog.inc", current.PLUGINS)
        sys.exit(0)
    inputs = sys.argv[1:]
    option = inputs.pop(0) if inputs and inputs[0].startswith("--only=") else None
    active, _ = selected_profiles(option)
    if len(inputs) != len(active):
        raise SystemExit("Pass one original per active Phoenix profile in ascending build order")
    modules = {build_number(module): module for module, _ in PROFILES}
    for record, path in zip(active, inputs, strict=True):
        folder = ROOT / record.folder
        folder.mkdir(exist_ok=True)
        if record.adapter != record.number:
            adapter = BUILD / str(record.adapter) if record.adapter != 101321 else BUILD
            for obj in ("plugins.obj", "settings.obj"):
                shutil.copyfile(adapter / obj, folder / obj)
        generate(Path(path), modules[record.number], folder)

    # Reference adapters can outlive specific EXEs. Never reuse Settings.g.cs
    # from a previous build or ask for an original outside the active window.
    for anchor in (legacy, current, latest):
        number = build_number(anchor)
        if any(record.number == number for record in active):
            continue
        folder = BUILD if anchor is legacy else BUILD / str(number)
        changes, size, callback = layout_changes(folder, anchor, None)
        table = anchor.END_OF_SECTIONS + len(changes[anchor.END_OF_SECTIONS]) if callback else None
        source = render_profile(folder, anchor, changes, size, table, None)
        (folder / "Settings.g.cs").write_text(source, encoding="ascii")
