"""Local timestamps and media viewer gestures."""

import math
import struct
from unicorn.x86_const import (
    UC_X86_REG_RBP as BP,
    UC_X86_REG_RCX as C,
    UC_X86_REG_RDX as D,
    UC_X86_REG_R8 as R8,
    UC_X86_REG_R9 as R9,
    UC_X86_REG_R12 as R12,
    UC_X86_REG_R13 as R13,
    UC_X86_REG_R14 as R14,
    UC_X86_REG_R15 as R15,
    UC_X86_REG_RBX as B,
    UC_X86_REG_RSI as SI,
    UC_X86_REG_RDI as DI,
    UC_X86_REG_XMM0 as X0,
    UC_X86_REG_XMM1 as X1,
    UC_X86_REG_XMM2 as X2,
    UC_X86_REG_XMM3 as X3,
)


def verify_timestamps(vm):
    sp = 0x10E000
    # Execute Phoenix's formatter up to the point where it substitutes the
    # fields of its selected locale template. Include dates crossing midnight.
    locale, zone, language = 0x113000, 0x113100, 0x113200
    midnight = 20000 * 86400

    def clock(site, hour24, sent, offset=0, lang=b"en-US"):
        vm.write(language, lang)
        vm.write(zone, struct.pack("<q", (offset << 4) | 3))  # fixed-offset zone
        vm.write(locale, struct.pack("<QQQB", zone, language, len(lang), hour24))
        vm.put(C, 0x113300)
        vm.put(D, sent)
        vm.put(R8, midnight + 60)
        vm.put(R9, locale)
        vm.write(sp + 0x20, b"\x01")
        vm.invoke(site, vm.base + 0xD47E633, sp)
        assert vm.reg(SI) == sent and vm.reg(B) < 128
        # A template in .rdata may not yet be paged into the emulator.
        start = vm.reg(R14) - vm.base - 0xC00
        text = vm.image[start : start + vm.reg(B)]
        assert (b"{period}" in text) == (not hour24)
        return text

    for on in (0, 1, 0):
        vm.toggle("better_timestamps", on)
        assert (b"{second}" in clock(0x6D6CFD1, 1, midnight + 37, 3600, b"pl")) == bool(on)
        for hour24 in (0, 1):
            for site in (0x6D6CEBC, 0x6D6CF69, 0x6D6CFD1):
                text = clock(site, hour24, midnight + 37)
                assert (b"{second}" in text) == bool(on)
                assert b"{minute}" in text and b"{day}" not in text
            if on:
                # With UTC+1 both messages are on the same local day.
                for offset in (0, 3600):
                    text = clock(0x6D6CEBC, hour24, midnight - 1, offset)
                    assert b"{second}" in text and (b"{day}" in text) == (offset == 0)
    print("OK  BetterTimestamps native 12/24-hour templates, local day boundary and disable")


def verify_zoom(vm):
    sp = 0x10E000
    viewer, item, inputs = 0x114000, 0x115000, 0x116000
    vm.write(viewer, bytes(0x510))
    vm.write(item, bytes(0x2F8))
    vm.write(viewer + 0x218, struct.pack("<QQ", item, 1))
    vm.write(viewer + 0x4B0, struct.pack("<II", 800, 600))
    vm.write(viewer + 0x4E4, struct.pack("<f", 1))
    vm.write(item + 0x10, struct.pack("<I", 2))
    vm.write(item + 0x2E0, struct.pack("<II", 800, 600))
    vm.write(item + 0x2EB, b"\x01")
    vm.write(item + 0x2F2, b"\x03")

    def wheel(dx, dy, zoom, modified=False, current=2):
        vm.write(inputs, struct.pack("<ffB7xff", dx, dy, modified, 610, 190))
        vm.put(BP, sp + 0x60)
        vm.write(vm.reg(BP) - 8, struct.pack("<Q", inputs + 16))
        vm.put(DI, viewer)
        vm.put(R15, inputs)
        vm.put(R12, inputs + 4)
        vm.put(R13, inputs + 8)
        vm.write(viewer + 0x4E8, struct.pack("<f", current))
        # Stop just before dispatching to the viewer. Check both the scale
        # computed by the original expf and the unmodified cursor coordinates.
        if not zoom and current == 1:
            vm.invoke(0x5F00E0A, vm.base + 0x5F00E6E, sp)
            return
        vm.invoke(0x5F00E0A, vm.base + (0x5F13AA2 if zoom else 0x5F13A16), sp)
        assert vm.reg(C) == viewer and vm.reg(R9) == vm.reg(BP) - 0x30
        (value,) = struct.unpack("<f", struct.pack("<I", vm.reg(X1) & 0xFFFFFFFF))
        if zoom:
            assert math.isclose(value, current * math.exp(dy / 100), rel_tol=1e-6)
            assert struct.unpack("<Iff", vm.read(vm.reg(R8), 12)) == (1, 610, 190)
        else:
            assert value == dx

    def scale(request):
        vm.put(C, viewer)
        vm.put(X1, struct.unpack("<I", struct.pack("<f", request))[0])
        vm.put(R8, inputs + 32)
        vm.write(inputs + 32, struct.pack("<Iff", 1, 610, 190))
        vm.put(R9, 0)
        # Run the real clamp, translation and writes, before GPUI notification.
        vm.invoke(0x5F40520, vm.base + 0x5F40640)
        return struct.unpack("<f", vm.read(viewer + 0x4E8, 4))[0]

    for on in (0, 1, 0):
        vm.toggle("image_zoom", on)
        wheel(0, 20, on, current=1)
        vm.write(item + 0x2F2, b"\x00")  # hidden preview
        wheel(0, 20, False, current=1)
        vm.write(item + 0x2F2, b"\x03")
        wheel(0, 20, on)
        wheel(0, -20, on)
        wheel(0, 20, True, modified=True)
        wheel(20, 1, False)
        wheel(0, 0, False)
        vm.write(item + 0x2EB, b"\x02")
        wheel(0, 20, False)
        vm.write(item + 0x2EB, b"\x01")
        vm.write(viewer + 0x220, bytes(8))
        wheel(0, 20, False)
        vm.write(viewer + 0x220, struct.pack("<Q", 1))
        assert scale(12) == (8 if on else 2.5)
        assert scale(0.1) == 1
        assert vm.read(viewer + 0x4B8, 8) == bytes(8)
        # A large source in a small viewport already supports more than 8x.
        vm.write(item + 0x10, bytes(8))
        vm.write(inputs, b"https://example.invalid/")
        for field in (0x48, 0x60):
            vm.write(item + field, struct.pack("<QQ", inputs, 24))
        vm.write(item + 0x2D0, struct.pack("<IIII", 1, 4096, 1, 2048))
        vm.put(C, item)
        for target, value in ((X1, 256), (X2, 128), (X3, 1)):
            vm.put(target, struct.unpack("<I", struct.pack("<f", value))[0])
        vm.invoke(0x5F13B4C)
        assert struct.unpack("<f", struct.pack("<I", vm.reg(X0) & 0xFFFFFFFF))[0] == 16
        vm.write(item + 0x10, struct.pack("<I", 2))
    print("OK  ImageZoom pointer, wheel direction, pan, non-images, empty viewer, bounds and disable")
