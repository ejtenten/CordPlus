"""Emulate the actual installed x64 settings code, stopping at GPUI calls.

No Discord process, window, GPU, network or user profile is needed. This is
an ABI/navigation test, not a visual test of the running client.
"""

import ctypes
import mmap
from pathlib import Path
import struct
import sys

from unicorn import Uc, UC_ARCH_X86, UC_MODE_64
from unicorn.x86_const import (
    UC_X86_REG_RAX as A,
    UC_X86_REG_RCX as C,
    UC_X86_REG_RDX as D,
    UC_X86_REG_RSI as SI,
    UC_X86_REG_RDI as DI,
    UC_X86_REG_RSP as SP,
    UC_X86_REG_RBP as BP,
    UC_X86_REG_RIP as IP,
    UC_X86_REG_R8 as R8,
    UC_X86_REG_R12 as R12,
    UC_X86_REG_R14 as R14,
    UC_X86_REG_R15 as R15,
    UC_X86_REG_XMM6 as X6,
    UC_X86_REG_XMM7 as X7,
)

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from build_settings import UI, STATE, SETTINGS, END_OF_SECTIONS, link_settings, CF_TABLE, CF_SIZE
from features import verify_features
from emulation.edit_history import verify_history


def verify(image):
    compiled, addresses = link_settings()
    assert image[END_OF_SECTIONS : END_OF_SECTIONS + len(compiled)] == compiled
    bundled = "CheckPlugin" in addresses
    assert image[0x120:0x128] == bytes(8)
    assert image[0x310:0x316] == b".cplus" and image[0x338:0x33F] == b".cpview"
    assert struct.unpack_from("<I", image, 0x334)[0] == 0x60000020
    assert struct.unpack_from("<I", image, 0x35C)[0] == 0xC0000080
    if bundled:
        call = 0x9B86788
        assert image[call - 0xC00 : call + 5 - 0xC00] == bytes.fromhex(
            "e823000000"
        )  # original frame callback
        (table,) = struct.unpack_from("<I", image, 0x374)
        assert image[table : table + CF_SIZE] == image[CF_TABLE : CF_TABLE + CF_SIZE]
        assert struct.unpack_from("<I", image, table + CF_SIZE)[0] == addresses["CheckPlugin"]
    else:
        assert struct.unpack_from("<I", image, 0xC8)[0] == STATE + 4096
    assert image[0x2F7952 - 0xC00] == 6
    header = ctypes.c_uint32()
    calculated = ctypes.c_uint32()
    assert ctypes.WinDLL("imagehlp").CheckSumMappedFile(
        ctypes.byref(ctypes.c_char.from_buffer(image)),
        len(image),
        ctypes.byref(header),
        ctypes.byref(calculated),
    )
    assert header.value == calculated.value

    # Map only the handful of pages needed for the controls under test.
    # Use the preferred base so the native category table pointers are valid.
    base = 0x140000000
    cpu = Uc(UC_ARCH_X86, UC_MODE_64)
    read, write = cpu.mem_read, cpu.mem_write
    reg, put = cpu.reg_read, cpu.reg_write
    for rva in (
        0x2F5000,
        0x2F6000,
        0x2F7000,
        0x2BE000,
        0x2C1000,
        0xF7000,
        0x7491000,
        0x8326000,
        0x1163A000,
        0x11652000,
        0x2BD000,
        0x330000,
        0x98000,
        0x2C0000,
        0xAEFC000,
        0x33D000,
    ):
        cpu.mem_map(base + rva, 4096)
        write(base + rva, image[rva - 0xC00 : rva + 0x400])
    cpu.mem_map(base + UI, STATE - UI + 4096)
    write(base + UI, compiled)
    write(base + SETTINGS["Plugins"], b"\x01")  # skip persistent IO for emulator
    cpu.mem_map(0x100000, 0x20000)
    frame, host, capture = 0x105000, 0x110000, 0x113000
    put(BP, frame)

    def run(start, until):
        put(SP, frame - 0x80)
        cpu.emu_start(base + start, base + until, count=120)
        assert reg(IP) == base + until, (hex(start), hex(reg(IP) - base), hex(until))

    def number(addr):
        return int.from_bytes(read(addr, 8), "little")

    def string():
        return bytes(read(reg(D), reg(R8)))

    def loop(search=False):
        write(frame + 0x1478, bytes([int(search)]))
        put(C, 0)
        put(SI, 0)
        groups = []
        for _ in range(7 if not search else 6):
            run(0x2F5DBA, 0x2F5E13)
            index = number(frame + 0x1930)
            start = number(frame + 0xC60)
            pages = bytes(read(start, number(frame + 0xC68) - start))
            write(frame + 0x1738, struct.pack("<Q", len(pages)))
            run(0x2F5E23, 0x2F5E70)
            put(R14, frame + 0xC60)
            custom = index == 4
            run(0x2F5E9E, SETTINGS["MakeString" if custom else "NativeHeading"])
            if custom:
                assert reg(C) == frame + 0xC68 and read(frame + 0xC60, 4) == bytes([2, 0, 0, 0])
                title = string()
            else:
                record = reg(D)
                title = bytes(read(number(record + 24), number(record + 32)))
            groups.append((title, pages))
            put(SI, number(frame + 0x1808))
            put(C, number(frame + 0x1810))
        run(0x2F5DBA, 0x2F78F4)
        return groups

    unchanged = [
        (b"General", bytes([1, 2, 3, 8])),
        (b"Billing", bytes(range(26, 31))),
        (b"Experience", bytes(range(10, 17))),
        (b"Games & Apps", bytes([20, 18, 9, 21, 19])),
        (b"Staff Only", bytes([22, 23, 24])),
        (b"Other", bytes([17, 25])),
    ]
    assert loop() == unchanged[:4] + [(b"CordPlus", b"\x0f\x0f")] + unchanged[4:]
    assert loop(True) == unchanged
    print("OK  category placement, normal search, original pages and footer")

    def cursor(tag):
        write(frame + 0x1710, struct.pack("<Q", tag))
        write(frame + 0x1720, struct.pack("<Q", 2))

    def row(group, page, tag):
        cursor(tag)
        write(frame + 0x1930, struct.pack("<Q", group))
        write(frame + 0x19D1, bytes([page]))
        for call in (0x2F6228, 0x2F629B, 0x2F63E9):
            put(D, page)
            run(call, SETTINGS["MakeString" if group == 4 else "NativeTitle"])
            if group == 4:
                assert string() == (b"Settings" if tag == 2 else b"Plugins")
            else:
                assert reg(D) == page
        put(A, page)
        put(C, base + 0x11652638)
        run(0x2F62AF, 0x2F62BA)
        original = int.from_bytes(read(base + 0x11652638 + page * 2, 2), "little")
        assert reg(SI) & 65535 == {1: 0x177, 2: 0x223}.get(tag, original)
        run(0x2F6307, 0x2F6310)
        assert read(frame + 0x48, 2) == bytes([page, tag])
        put(X7, 0x3F800000)
        run(0x2F661E, SETTINGS["DoneSubnav" if group == 4 else "BeginSubnav"])
        if group == 4:
            assert reg(X6) == reg(X7)
        # Native Row constructor copies 0x60 bytes beginning at rbp-0x10.
        put(R15, frame - 0x10)
        put(A, capture)
        run(0x984AE, 0x984B9)
        return capture + 0x58

    def select(group, page, tag):
        put(R12, row(group, page, tag))
        put(DI, host)
        run(0xF7992, 0x2BDA41 if group == 4 else 0x2C0196)
        assert reg(C) == host and reg(D) & 255 == page
        if group == 4:
            run(0x2BDA5B, 0x2BDA61)
        else:
            write(host + 0x65C, bytes([page]))
        put(C, host)
        run(0x2BE269, 0x2BE26F)
        assert read(base + STATE, 1)[0] == tag
        put(D, page)
        run(0x7491C6B, SETTINGS["MakeString" if group == 4 else "NativeTitle"])
        if group == 4:
            assert string() == (b"Settings" if tag == 2 else b"Plugins")
        put(R15, host)
        run(
            0x2C169E,
            addresses["RenderSettings" if tag == 2 else "RenderPlugins"] if group == 4 else 0x2C16A6,
        )
        assert reg(A) == page
        for other_group, other_page, other_tag in (
            (0, 1, 0),
            (2, 15, 0),
            (3, 20, 0),
            (4, 15, 1),
            (4, 15, 2),
            (6, 17, 0),
        ):
            cursor(other_tag)
            write(frame + 0x1930, struct.pack("<Q", other_group))
            put(C, page)
            run(0x2F5F62, 0x2F5F6D)
            highlighted = read(frame + 0x1980, 1)[0] == other_page
            assert highlighted == (other_group == group and other_page == page and tag == other_tag)

    for args in [
        (0, 1, 0),
        (4, 15, 1),
        (4, 15, 2),
        (2, 15, 0),
        (4, 15, 2),
        (4, 15, 1),
        (3, 20, 0),
        (6, 17, 0),
    ]:
        select(*args)
    write(host + 0x65C, b"\x01")
    put(C, host)
    run(0x2BE269, 0x2BE26F)
    assert read(base + STATE, 1) == b"\0"
    print("OK  real x64 row capture, click, selection, heading, body dispatch, reopen")
    verify_features(image)
    verify_history(image, False)


if __name__ == "__main__":
    with open(sys.argv[1], "rb") as file, mmap.mmap(file.fileno(), 0, access=mmap.ACCESS_COPY) as img:
        verify(img)
