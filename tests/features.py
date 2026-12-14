"""Exercise the release code with synthetic messages, presence and composer input."""

import struct
from unicorn.x86_const import (
    UC_X86_REG_RCX as C,
    UC_X86_REG_RDX as D,
    UC_X86_REG_R8 as R8,
    UC_X86_REG_RAX as A,
    UC_X86_REG_R13 as R13,
    UC_X86_REG_R14 as R14,
)

from emulation.feature_fixture import FeatureFixture
from emulation.message_logger import verify_message_logger
from emulation.presence import verify_badges, verify_indicators
from emulation.viewer import verify_timestamps, verify_zoom


def verify_control(vm):
    # Check the real control layout. A rich detail vector cannot be
    # passed a SharedString, even when both occupy three machine words.
    vm.write(0x115000, b"test")
    for offset in (0x18, 0x30, 0x98, 0xB0):
        vm.write(0x116000 + offset, b"\xff" * 8)  # vacant Vec / optional SharedString
    vm.write(0x115100, struct.pack("<QQQ", 24, 0x115000, 4))
    vm.put(C, 0x117000)
    vm.put(D, 0x116000)
    vm.put(R8, 0x115100)
    vm.invoke(vm.symbols["SetTitle"])
    assert vm.read(0x117098, 24) == vm.read(0x115100, 24)
    assert vm.read(0x1170B0, 1) == b"\xff" and vm.word(0x117030) == 2**64 - 1


def verify_composer(vm):
    for on in (0, 1, 0):
        vm.toggle(3, on)
        for mention in [0, 1]:
            vm.put(R14, 0x113000)
            vm.write(vm.reg(R14) + 0x30, bytes([mention, 73]))
            vm.invoke(0x6E07C0C, vm.base + vm.symbols["ReplyContinue"])
            assert vm.reg(R13) & 255 == (mention and not on) and vm.reg(A) & 255 == 73
        vm.toggle(2, on)
        for site in [0x6DF7F5E, 0xB84431D]:
            vm.events.clear()
            vm.invoke(site, vm.base + site + 5, 0x10FE00)
            assert vm.events == ([] if on else ["typing"])
    print("OK  composer, typing, presence parser, member, chat and DM icons, group exclusion")


def verify_features(image):
    vm = FeatureFixture(image)
    verify_control(vm)
    verify_indicators(vm)
    verify_badges(vm)
    verify_composer(vm)
    verify_message_logger(vm)
    verify_timestamps(vm)
    verify_zoom(vm)
