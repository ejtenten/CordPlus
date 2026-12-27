"""Reproduce the portable Phoenix UI reference from a verified clean client.

Store digests and short search keys, not a copy of the original functions.
Only PC-relative 32-bit operands vary. Registers, stack slots, object offsets,
short branches and ordinary immediates are part of the digest.
"""

import argparse
import hashlib
import mmap
from pathlib import Path
import re
from struct import unpack_from

from capstone import Cs, CS_ARCH_X86, CS_MODE_64, CS_GRP_BRANCH_RELATIVE, CS_OP_MEM
from capstone.x86_const import X86_REG_RIP

from phoenix_profile import CATEGORY_COUNT, ORIGINAL, SETTINGS, selected_widgets
import phoenix_101652 as current

MAP = Path(__file__).resolve().parents[1] / "src" / "phoenix" / "phoenix.map"
BIAS = 0xC00
TEXT_END = 0x115F6400
DECODER = Cs(CS_ARCH_X86, CS_MODE_64)
DECODER.detail = True


def points(modern=False):
    if modern:
        for rva, raw, name in current.WIDGETS:
            yield "site", name, rva, bytes.fromhex(raw)
        yield "count", "CategoryCount", current.CATEGORY_COUNT, b"\x05"
        if current.VERSION == "2.0.101989":
            # Renderer fields changed independently in 101989. Bind the
            # actual consumers, including the 160-byte quad stride.
            for name, address in (
                ("AccountStatus", 0x12B550FC),
                ("ProfileModel", 0x115D37E), ("ProfileNameHost", 0x1160017),
                ("ProfileUser", 0x115E26A), ("CompactRow", 0x7E6DECB),
                ("CompactMessage", 0x7E6E6A4), ("RowAuthor", 0x7F87DD1),
                ("PopupMessage", 0x61BB54D),
                ("DirectRecipient", 0x15ADD2F), ("HeaderRow", 0x7F7CB2D),
                ("HeaderMessage", 0x7F7C9E2), ("HeaderColor", 0x7F7ED1E),
                ("ChatFrame", 0x5F0BB40), ("AlternateFrame", 0x5F0DBE0),
                ("PanelArray", 0x119E6FB3), ("PanelStride", 0x119E7028),
                ("WindowSize", 0x119EC320), ("Damage", 0x119ECA22),
                ("Unmerged", 0x119EDD35), ("Context", 0x119E073F),
            ):
                yield "host", name, address, None
        for name, rva in current.SETTINGS.items():
            if rva < current.TEXT_END + BIAS:
                yield "host", name, rva, None
        return
    catalog = dict.fromkeys(("CheckPlugin", "PaintBackground", "MessageClock", "ImageZoomLimit"), 1)
    for rva, raw, name in selected_widgets(catalog):
        yield "site", name, rva, bytes.fromhex(raw)
    yield "count", "CategoryCount", CATEGORY_COUNT, b"\x05"
    yield "host", "AlternateTimeTarget", 0x6B736B8, None
    for name, rva in SETTINGS.items():
        if rva < TEXT_END + BIAS:
            yield "host", name, rva, None


def instructions(image, rva, left, right):
    # Decode forwards from a boundary that reaches the known instruction.
    # Never begin the second half inside a masked operand.
    pos = rva - BIAS
    offsets = [pos - left - 16 - extra for extra in range(16)]
    if current.VERSION == "2.0.101989":
        # A coincidental E8 in an object offset can also decode as a call.
        # Prefer an instruction boundary reached from a known function entry.
        begin, _ = function_bounds(image, rva - left)
        if begin:
            off = begin - BIAS
            for address, size, _, _ in DECODER.disasm_lite(image[off:pos], off):
                if address + size > pos - left:
                    offsets.insert(0, address)
                    break
    for off in offsets:
        prefix = list(DECODER.disasm(image[off:pos], off))
        if prefix and prefix[-1].address + prefix[-1].size == pos:
            yield from prefix
            break
    yield from DECODER.disasm(image[pos : pos + right + 15], pos)


def function_bounds(image, rva):
    """Look up the x64 RUNTIME_FUNCTION entry containing this RVA."""
    directory, size = unpack_from("<II", image, 0x118)
    name, span, start, raw_size, raw = unpack_from("<8sIIII", image, 0x1F8)
    if name.rstrip(b"\0") != b".pdata" or directory != start or size != span or size > raw_size or size % 12:
        raise ValueError("Unexpected Phoenix exception directory")
    low, high = 0, size // 12
    while low < high:
        mid = (low + high) // 2
        begin, end = unpack_from("<II", image, raw + mid * 12)
        if begin <= rva < end:
            return begin, end
        if begin < rva:
            low = mid + 1
        else:
            high = mid
    return 0, 0


def records(image, kind, name, rva, original, modern=False):
    pos = rva - BIAS
    if original and image[pos : pos + len(original)] != original:
        raise ValueError(f"{name} disagrees with phoenix_profile.py")
    left, right = 32, 80
    # Rust monomorphizations can have identical short prologues. Include
    # more context for the points that collide on the reference client.
    if name in {
        "SettingsListener", "RowHost", "DropListener", "Grayscale", "MenuCommandItem",
        "PushMenuItem", "FindChannel", "AddBadge", "AddLabel", "Background", "AddButton",
        "ModalBody", "AddSearch", "SetTitle", "DropSidebarItems",
    }:
        left, right = 192, 384
    if name in {"SettingsListener", "MenuCommandItem", "AddSearch", "SetTitle"}:
        left, right = 1024, 1024
    if name == "AddSearch" or (name == "SettingsListener" and rva < 0x100000):
        left, right = 4096, 4096
    if modern and name in {"SelectRow", "RowClick", "TextBlock"}:
        left, right = 512, 512
    if modern and name == "MenuItemId":
        left, right = 1024, 1024
    if modern and current.VERSION == "2.0.101989":
        if name in {"RowHost", "ChatWorkspace"}:
            left, right = 2048, 2048
        if name in {"HeaderCaller", "CompactHeaderCaller"}:
            left = 144
        if name == "FrameWithPrompt":
            right = 512
        if name in {"ModalFooter", "AddName"}:
            left, right = 512, 512
        if name == "SettingsListener":
            left, right = 4096, 4096
    if kind == "count":
        # This one point denotes the immediate, not the instruction start.
        left, right = 16, 16
    portable = modern and current.VERSION == "2.0.101989"
    if portable and kind != "count":
        # Include whole operands at the edges. Partial displacements made a
        # simple move to another section look like an instruction change.
        for ins in instructions(image, rva, left, right):
            if ins.address < pos - left < ins.address + ins.size:
                left = pos - ins.address
            if ins.address < pos + right < ins.address + ins.size:
                right = ins.address + ins.size - pos
    yield fingerprint(image, kind, name, rva, original, left, right, portable)
    # A preceding function or linker padding can move independently. Keep
    # the original window and add a second, whole-function digest for entries
    # at least as large as that window. Never relax a patch site.
    if portable and kind == "host":
        begin, end = function_bounds(image, rva)
        size = end - begin
        if begin == rva and left + right <= size <= 8192:
            body = list(DECODER.disasm(image[pos:pos + size], pos))
            if body and body[-1].address + body[-1].size == pos + size:
                yield fingerprint(image, "body", name, rva, None, 0, size, portable, body)


def fingerprint(image, kind, name, rva, original, left, right, portable, body=None):
    pos = rva - BIAS
    start = pos - left
    data = bytearray(image[start : pos + right])
    mask = bytearray(len(data))
    offsets = []
    if kind != "count":
        for ins in body or instructions(image, rva, left, right):
            if ins.group(CS_GRP_BRANCH_RELATIVE) and ins.imm_size == 4:
                offset = ins.imm_offset
            elif portable and name == "memcpy" and ins.address == pos + 32:
                # The resolver verifies all 16 entries relative to memcpy.
                assert ins.bytes[:4] == bytes.fromhex("478b8c82")
                offset = 4
            elif (ins.disp_size == 4 or (portable and ins.disp_offset and ins.disp_offset + 4 <= ins.size)) and any(
                op.type == CS_OP_MEM and op.mem.base == X86_REG_RIP for op in ins.operands
            ):
                offset = ins.disp_offset
            else:
                continue
            i = ins.address + offset - start
            if 0 <= i <= len(data) - 4:
                # Whole-body fallbacks have no preceding context. Preserve
                # local edges within 64 KiB (including internal branches) so
                # otherwise identical implementations stay distinguishable.
                if body and abs(unpack_from("<i", data, i)[0]) <= 0x10000:
                    # The alternate header calls a separate, independently
                    # verified target. Check its exact origin and destination
                    # instead of pinning the gap between the two functions.
                    if name != "AlternateFrame" or ins.address + BIAS != 0x5F0E477:
                        continue
                    if ins.mnemonic != "call" or ins.operands[0].imm + BIAS != current.SETTINGS["AlternateTimeTarget"]:
                        raise ValueError("Unexpected alternate time call")
                offsets.append(str(i))
                mask[i : i + 4] = b"\1" * 4
                data[i : i + 4] = bytes(4)
    # Eight literal bytes to prefilter the full SHA-256 comparison.
    candidates = [m.start() for m in re.finditer(rb"(?=\0{8})", mask)]
    center = len(data) // 2 if body else left
    key = max(candidates, key=lambda i: (len(set(data[i : i + 8])), -abs(i - center)))
    target = 0
    if kind == "site" and original[0] in (0xE8, 0xE9):
        target = rva + 5 + unpack_from("<i", original, 1)[0]
    if kind == "site" and name in ("Gear", "NextCategory"):
        target = rva + 7 + unpack_from("<i", original, 3)[0]
    fields = [
        kind, name, f"{rva:x}", left, len(data), key, data[key : key + 8].hex(),
        hashlib.sha256(data).hexdigest(), ",".join(offsets) or "-", f"{target:x}",
    ]
    # Many functions start with the same eight bytes. Reject other functions
    # cheaply before copying and hashing a candidate. Use only unmasked bytes.
    if portable:
        others = [i for i in candidates if abs(i - key) >= 8]
        if others:
            second = max(others, key=lambda i: (len(set(data[i:i + 8])), abs(i - key)))
            fields.extend((second, data[second:second + 8].hex()))
    return " ".join(map(str, fields))


def check_overlap(row, seen):
    """Two overlapping windows must agree which bytes can change on relocation."""
    kind, name, rva, left, size, _, _, _, offsets, *_ = row.split()
    if kind == "body":
        return  # stricter rules for local branches in the alternative digest
    start = int(rva, 16) - int(left)
    masked = set() if offsets == "-" else {int(i) + j for i in offsets.split(",") for j in range(4)}
    for i in range(int(size)):
        previous, variable = seen.setdefault(start + i, (name, i in masked))
        if variable != (i in masked):
            raise ValueError(f"{previous} and {name} disagree on relocation at {start + i:#x}")


def describe(image, modern=False):
    if hashlib.sha256(image).hexdigest() != (current.ORIGINAL if modern else ORIGINAL):
        raise ValueError("Reference must be the verified, unmodified Phoenix image")
    header = bytearray(image[:0x400])
    for off, size in ((0x80, 4), (0xD0, 4), (0x120, 8)):
        header[off : off + size] = bytes(size)
    yield "header " + hashlib.sha256(header).hexdigest()
    # The current writer needs the original import slots, category descriptors,
    # table and data layout. Never infer them from matches in the code section.
    start, end = (current.TEXT_END, current.DATA_END) if modern else (TEXT_END, 0x1C7E1E00)
    digest = hashlib.sha256()
    if modern and current.VERSION == "2.0.101989":
        # Same build metadata as PhoenixLayout.SameData, in file coordinates.
        for offset, size in ((0x1ADF465C, 4), (0x1ADF4678, 4), (0x1ADF4694, 8)):
            digest.update(memoryview(image)[start:offset])
            digest.update(bytes(size))
            start = offset + size
    digest.update(memoryview(image)[start:end])
    yield "data " + digest.hexdigest()
    seen = {}
    for point in points(modern):
        for row in records(image, *point, modern=modern):
            if modern and current.VERSION == "2.0.101989":
                check_overlap(row, seen)
            yield row


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("--write", action="store_true")
    profiles = parser.add_mutually_exclusive_group()
    profiles.add_argument("--current", action="store_true")
    profiles.add_argument("--latest", action="store_true")
    args = parser.parse_args()
    if args.latest:
        import phoenix_101989 as current
        MAP = MAP.with_name("phoenix_101989.map")
    elif args.current:
        MAP = MAP.with_name("phoenix_101652.map")
    with args.reference.open("rb") as source, mmap.mmap(source.fileno(), 0, access=mmap.ACCESS_READ) as image:
        result = "\n".join(describe(image, args.current or args.latest)) + "\n"
    if args.write:
        MAP.write_text(result, encoding="ascii", newline="\n")
    elif result != MAP.read_text(encoding="ascii"):
        raise SystemExit("Phoenix reference map is out of sync")
    print("Verified", MAP)
