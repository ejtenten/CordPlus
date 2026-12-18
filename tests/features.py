"""Exercise the release code with synthetic messages, presence and composer input."""

import struct
from unicorn.x86_const import (
    UC_X86_REG_RCX as C,
    UC_X86_REG_RDX as D,
    UC_X86_REG_R8 as R8,
    UC_X86_REG_R9 as R9,
    UC_X86_REG_RSI as SI,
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
    # Use the real Phoenix read guard and channel / relationship lookups.
    vm.testing_composer = True
    vm.cpu.mem_map(0x140000, 0x20000)
    client, lock, channel, user = 0x140120, 0x141000, vm.user + 10, vm.user
    vm.write(client, struct.pack("<Q", 0x140200))
    vm.write(0x140200 + 0x7B0, struct.pack("<Q", lock - 16))
    channels, relationships = lock + 0x3C60, lock + 0x10 + 0xABD8
    entry, channel_table, friend_table = 0x151000, 0x152000, 0x153000
    vm.write(channels + 8, struct.pack("<6Q", entry, 1, channel_table, 15, 0, 1))
    vm.write(relationships, struct.pack("<4Q", friend_table, 15, 0, 1))
    for table in (channel_table, friend_table):
        vm.write(table, bytes([0] + [255] * 15))
    vm.write(channel_table - 16, struct.pack("<Q", channel))
    vm.write(friend_table - 128, struct.pack("<Q", user))
    for on in (0, 1, 0):
        vm.toggle("no_reply_mention", on)
        for mask in range(4):
            vm.option("friends", mask & 1)
            vm.option("strangers", mask >> 1)
            for kind in (0, 1, 2, 3):
                vm.write(friend_table - 5, bytes([kind]))
                for mention in (0, 1):
                    vm.put(SI, 0x140000)
                    vm.put(R14, 0x113000)
                    vm.write(vm.reg(R14) + 0x20, struct.pack("<QQBB", user + 1, user, mention, 73))
                    vm.invoke(0x6E07C0C, vm.base + vm.symbols["ReplyContinue"], 0x10FE00)
                    hide = on and mask & (1 if kind == 1 else 2)
                    assert vm.reg(R13) & 255 == (mention and not hide) and vm.reg(A) & 255 == 73
                    assert vm.word(lock) == 0
        vm.toggle("silent_typing", on)
        for mask in range(8):
            for bit, key in enumerate(("direct", "groups", "servers")):
                vm.option(key, (mask >> bit) & 1)
            for kind, bit in ((1, 1), (18, 1), (3, 2), (0, 4), (11, 4), (None, 0)):
                vm.write(entry + 0xBC, struct.pack("<H", kind or 0))
                args = (client, 99, channel + (kind is None), 0x111000)
                for site in (0x6DF7F5E, 0xB84431D):
                    vm.events.clear()
                    for reg, value in zip((C, D, R8, R9), args):
                        vm.put(reg, value)
                    vm.write(0x10FE20, struct.pack("<QQ", 16, 1))
                    vm.invoke(site, vm.base + site + 5, 0x10FE00)
                    hide = on and (mask == 7 or mask & bit)
                    assert vm.events == ([] if hide else [args]), (on, mask, kind, site)
                    assert vm.word(lock) == 0 and vm.word(0x10FE20) == 16 and vm.word(0x10FE28) == 1
    vm.testing_composer = False
    print("OK  all eight typing filters on both composer paths, four reply filters and native defaults")


def verify_background(vm):
    badges = vm.base + vm.symbols["Badges"]
    gpu = vm.base + vm.symbols["Wallpaper"]
    view, frame = 0x11C000, 0x11D000
    vm.cpu.mem_map(0x134000, 0x1000)  # Preview metrics after all 4096 badge entries.
    metrics = view + 80 + 24 * 4096
    vm.badge_test = True  # Provide the shared GetTickCount64 callback.
    renderer, scene = 0x11E000, 0x11D100
    vm.write(renderer, bytes(0x15B8))
    vm.write(renderer + 0x15B0, struct.pack("<II", 1920, 1080))
    quads = 0x134100
    vm.write(scene + 0x6C8, struct.pack("<QQ", quads, 3))
    for i, (x, width) in enumerate(((0, 72), (72, 300), (1620, 300))):
        vm.write(quads + i * 160 + 8, struct.pack("<4f", x, 36, width, 1044))
        vm.write(quads + i * 160 + 60, struct.pack("<f", 1))
    assert "OpenUserSettings" not in vm.symbols
    vm.write(view, bytes(80))
    vm.write(badges, struct.pack("<3Q", view, 0, vm.clock))
    vm.write(gpu, struct.pack("<Q", frame))
    for on, width in ((0, 0), (1, 0), (1, 1280), (0, 1280)):
        vm.write(frame, struct.pack("<QIIQ", 2, width, 720, 42))
        vm.toggle("image_background", on)
        assert vm.word(view + 72) == on << 32
        vm.write(metrics, struct.pack("<Q", 0 if on else 42))
        # A missing GPU context and a secondary window both use native drawing.
        for window in (42, 43):
            vm.write(renderer + 0x1540, struct.pack("<QQ", window, 1))
            vm.put(C, renderer)
            vm.put(D, scene)
            vm.put(R8, 1)
            vm.events = []
            vm.invoke(0xEDF4D1E, vm.base + 0xEDF4D23, 0x10FE00)
            assert vm.events == [(renderer, scene, 1, 0)] and vm.reg(A) == 17
            assert struct.unpack("<QQII3f", vm.read(metrics + 8, 36)) == (2, 42, 1920, 1080, 72, 372, 1620)
        vm.put(C, renderer)
        vm.put(D, 12)
        vm.put(R8, 24)
        vm.invoke(0xEDCDEAB, vm.base + vm.symbols["GeneralQuads"], 0x10FE00)
        assert (vm.reg(C), vm.reg(D), vm.reg(R8)) == (renderer, 12, 24)
        for site in (0xEE1D7CD, 0xEE1E925):
            vm.put(C, 0x110000)
            vm.put(D, 4)
            vm.put(R8, 3)
            vm.put(R9, 0)
            vm.invoke(site, vm.base + vm.symbols["DrawQuads"], 0x10FE00)
            assert (vm.reg(C), vm.reg(D), vm.reg(R8), vm.reg(R9)) == (0x110000, 4, 3, 0)
    vm.write(badges, bytes(24))
    vm.write(gpu, bytes(8))
    vm.badge_test = False
    print("OK  ImageBackground switch, native settings action, secondary window and quad routing")


def verify_features(image):
    vm = FeatureFixture(image)
    verify_control(vm)
    verify_indicators(vm)
    verify_badges(vm)
    verify_composer(vm)
    verify_message_logger(vm)
    for on in (1, 0):
        vm.toggle("edit_history", on)
        assert vm.read(vm.base + vm.symbols["HistoryOn"], 1) == bytes([on])
        assert not vm.read(vm.base + vm.symbols["Logging"], 1)[0]
    verify_timestamps(vm)
    verify_zoom(vm)
    verify_background(vm)
