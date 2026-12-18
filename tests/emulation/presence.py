"""Device icons, badge visibility, profile art and the settings link."""

import hashlib
import struct
from unicorn.x86_const import (
    UC_X86_REG_RSP as SP,
    UC_X86_REG_RBP as BP,
    UC_X86_REG_RCX as C,
    UC_X86_REG_RDX as D,
    UC_X86_REG_R8 as R8,
    UC_X86_REG_R9 as R9,
    UC_X86_REG_RAX as A,
    UC_X86_REG_R14 as R14,
    UC_X86_REG_RBX as B,
    UC_X86_REG_RSI as SI,
    UC_X86_REG_RDI as DI,
)

from build_settings import END_OF_SECTIONS


def verify_indicators(vm):
    def labels(expected, member=vm.user, hidden=None):
        sp = 0x10FE00
        vm.put(BP, sp + 0x80)
        vm.testing_dm = True
        icons = {537: b"Screen", 406: b"MobilePhone", 314: b"GlobeEarth", 311: b"GameController"}
        for kind, has_user in [(1, 1), (3, 0), (3, 1), (1, 0)]:
            vm.dm.clear()
            item = 0x114000
            vm.write(item, struct.pack("<QQ", has_user, member))
            vm.write(item + 0x58, struct.pack("<Q", vm.user + 7))  # channel
            vm.write(item + 0x88, struct.pack("<H", kind))
            vm.put(R8, item)
            vm.invoke(0x162DBBB, vm.base + 0x162DBC2, sp)
            vm.put(C, 0x115000)
            vm.put(D, 0x115100)
            vm.put(R8, 0x115200)
            vm.invoke(0x1631A69, vm.base + 0x1631A6E, sp)
            wanted = ["name+tag"]
            if expected and hidden != "dmList" and kind == 1 and has_user:
                wanted.extend((b"icons/" + icons[g] + b".svg", color, 16) for g, color in expected)
                wanted.append("append")
            assert vm.reg(A) == 0x115000 and vm.dm == wanted, vm.dm
        vm.testing_dm = False
        for slot, parent, with_status, without_status, add_status in (
            (0x750, 0x410, 0xBD90AE2, 0xBD90D2B, 0xBD90C2A),
            (0x750, 0x410, 0xBD950A7, 0xBD952F0, 0xBD951EF),
            (0x6F0, 0x500, 0xF4DED9B, 0xF4DEFF4, 0xF4DEEE3),
        ):
            for site in (with_status, without_status):
                for prefix in ([vm.name], [vm.name, vm.tag]):
                    vm.write(vm.reg(BP) + slot, struct.pack("<Q", member))
                    vm.write(vm.reg(BP) + parent, struct.pack("<Q", vm.row(vm.column)))
                    vm.put(C, vm.row(vm.name_row, *prefix))
                    vm.put(D, 0)
                    # Run through the native insertion into the vertical column.
                    vm.invoke(site, vm.base + site + 0x1C, sp)
                    assert vm.reg(A) == vm.column and vm.contents(vm.column) == [vm.name_row]
                    if site == with_status:
                        vm.put(C, vm.column)
                        vm.put(D, vm.status)
                        vm.invoke(add_status, vm.base + add_status + 5, sp)
                        assert vm.contents(vm.column) == [vm.name_row, vm.status]
                    assert vm.contents(vm.name_row) == (prefix if hidden == "members" else [*prefix, *expected])

        # Use the client row builder and both actual header prologues. The
        # message snowflake must never be used for the author's presence.
        message = 0x11C000
        if hidden == "chat":
            expected = []
        vm.write(message + 0x1F8, struct.pack("<Q", vm.user + 1 if member == vm.user else vm.user))
        vm.write(vm.reg(BP) + 0x358, struct.pack("<40xQ", member))
        vm.invoke(0x6D6CDE0, vm.base + 0x6D6CDF8, sp)
        vm.put(B, message)
        vm.invoke(0x6D6DC42, vm.base + 0x6D6DC50, sp)
        assert vm.word(message + 0x200) == member
        vm.write(vm.reg(BP) + 0x890, struct.pack("<Q", message))
        vm.invoke(0x6D7034B, vm.base + 0x6B67CE1, sp)
        vm.put(DI, vm.timestamp)
        vm.invoke(0x6B68200, vm.base + 0x6B68237, vm.reg(SP))
        assert vm.reg(A) == vm.time_row and vm.contents(vm.time_row) == [*expected, vm.timestamp]

        vm.put(SI, message)
        vm.invoke(0x6BAD0F5, vm.base + 0x6B6C784, sp)
        vm.put(R14, vm.timestamp)
        vm.invoke(0x6B6CE85, vm.base + 0x6B6CEAC, vm.reg(SP))
        assert vm.reg(A) == vm.time_row and vm.contents(vm.time_row) == [*expected, vm.timestamp]

    vm.presence({"desktop": "online", "web": "idle"})
    labels([])
    vm.toggle("platform_indicators", 1)
    labels([(537, 0x23A55AFF), (314, 0xF0B232FF)])
    for location in ("dmList", "members", "chat"):
        vm.option(location, False)
        labels([(537, 0x23A55AFF), (314, 0xF0B232FF)], hidden=location)
        vm.option(location, True)
    labels([], vm.user + 1)
    vm.presence({"mobile": "dnd"}, nested=True)
    labels([(406, 0xF23F43FF)])
    vm.presence({"mobile": "online"}, "offline")
    labels([])
    vm.presence({"desktop": "online"})
    vm.toggle("platform_indicators", 0)
    labels([])


def verify_badges(vm):
    vm.badge_test = vm.testing_dm = True
    shared = 0x103200
    badges = vm.base + vm.symbols["Badges"]
    sp = 0x10FE00
    vm.put(BP, sp + 0x80)
    owner = vm.user + 88
    vm.write(badges, struct.pack("<6Q4B", shared, 0, vm.clock, vm.sha, 1, 0, 1, 1, 1, 0))

    def account(who, state):
        vm.put(BP, sp + 0x80)
        vm.put(R14, 0x115000)
        vm.write(vm.reg(BP) - 0x58, struct.pack("<QQ", int(bool(who)), who))
        vm.write(vm.reg(BP) - 0x58 + 0x148, bytes([state]))
        vm.invoke(0x1048474D, vm.base + vm.symbols["AccountContinue"], sp)
        assert vm.word(shared) == (who if state < 3 else 0)

    def snapshot(expiry=6000, slot=12345):
        digest = hashlib.sha256(b"CordPlus" + struct.pack("<QQ", vm.user, slot)).digest()[:16]
        vm.write(shared + 24, struct.pack("<QQQQ", 2, vm.word(shared + 8), 12345, 1))
        vm.write(shared + 80, digest + struct.pack("<Q", expiry))

    large = b"features_ui/conjure/conjure-wand-sparkle-large.svg"
    small = b"features_ui/conjure/conjure-wand-sparkle-small.svg"
    for path in (large, small):
        assert vm.image.find(path, 0, END_OF_SECTIONS) >= 0  # Phoenix's own resources
    coral = 0xFF7151FF
    row_art = [(large, coral, 12.5, 0, 3.5), (small, coral, 7, 9, 0)]
    profile_art = []
    for path, color, size, x, y in row_art:
        x, y, size = 1 + x * 2, 1 + y * 2, size * 2
        for dx, dy in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            profile_art.append((path, 0x20152299, size, x + dx, y + dy))
        profile_art.append((path, color, size, x, y))

    def show(site, kind=1):
        vm.dm.clear()
        vm.badge_layout.clear()
        vm.sparkles.clear()
        vm.put(BP, sp + 0x80)
        vm.put(C, 0x115000)
        vm.put(D, 0x115100)
        vm.put(R8, 0x115200)
        profile = 0x118000
        vm.write(profile + 0x22E0, struct.pack("<Q", vm.user))
        vm.write(vm.reg(BP) + 0x16E0, struct.pack("<Q", profile))
        vm.write(vm.reg(BP) + 0xF20, struct.pack("<Q", profile))
        vm.write(vm.reg(BP) + 0xD30, struct.pack("<Q", vm.user))
        vm.write(vm.reg(BP) + 0x750, struct.pack("<Q", vm.user))
        vm.write(vm.reg(BP) + 0x1608, struct.pack("<Q", 0x114000))
        vm.write(0x114000, struct.pack("<QQ", 1, vm.user))
        vm.write(0x114088, struct.pack("<H", kind))
        if site == member_site:
            vm.put(C, vm.row(vm.name_row, vm.name))
            vm.put(D, 0)
        vm.invoke(site, vm.base + site + 5, sp)
        if "badge" not in vm.dm:
            assert not vm.badge_layout and not vm.sparkles
        elif site == banner:
            assert vm.badge_layout == {"size": 34, "tooltip": "hover"}
            assert vm.sparkles == profile_art
        else:
            assert vm.badge_layout == {"size": 16, "padded": True}
            assert vm.sparkles == row_art
        return vm.dm[:]

    member_site, direct, voice, profile_name, banner = 0xBD90AE2, 0x1631A69, 0x543CB06, 0x11FCAAB, 0x11F0DF5
    assert vm.image[voice - 0xC00 : voice - 0xC00 + 5] == bytes.fromhex("e8a5676004")  # native AddName
    screen = (b"icons/Screen.svg", 0x23A55AFF)
    for own_status in (0, 1, 2):
        account(owner, own_status)
        snapshot()
        assert show(direct) == ["name+tag", "badge"]
        assert show(direct, 3) == ["name+tag"]
        assert show(member_site) == ["badge", "wrap", "member-host"]
        assert show(banner) == ["art", "badge", "wrap"]
        assert show(voice) == ["name+tag"]
        assert show(profile_name) == ["wrap"]
    vm.toggle("platform_indicators", 1)
    assert show(profile_name) == ["profile-name", (*screen, 20), "wrap"]
    vm.option("profiles", False)
    assert show(profile_name) == ["wrap"]
    assert show(direct) == ["name+tag", (*screen, 16), "badge"]
    vm.option("profiles", True)
    vm.option("dmList", False)
    assert show(direct) == ["name+tag", "badge"]
    vm.option("dmList", True)
    assert show(direct) == ["name+tag", (*screen, 16), "badge"]
    assert show(member_site) == ["badge", "wrap", "member-host"]
    assert vm.contents(vm.name_row) == [vm.name, (537, 0x23A55AFF)]
    vm.presence({"desktop": "online", "mobile": "online"})
    assert show(voice) == ["name+tag"]
    assert show(profile_name) == [
        "profile-name",
        (*screen, 20),
        (b"icons/MobilePhone.svg", 0x23A55AFF, 20),
        "wrap",
    ]
    assert show(banner) == ["art", "badge", "wrap"]
    # Native workspace selection receives the same page used by sidebar navigation.
    vm.write(0x108000, struct.pack("<QQQQ", 1, 2, 0x107000, 0x107100))
    vm.write(0x107110, struct.pack("<Q", 8))
    vm.write(0x107128, struct.pack("<Q", vm.resolver))
    vm.put(C, 0x108100)
    vm.put(D, 0x108000)
    vm.put(DI, 777)
    vm.invoke(0x243A26, vm.base + 0x243A2B, sp)
    vm.put(C, 0x104010)
    vm.put(R8, 0x106000)
    vm.put(R9, 0x105000)
    vm.write(0x1055F0, b"\x01")
    vm.invoke(vm.symbols["CheckPlugin"])
    assert vm.clicked == [2]
    account(vm.user, 0)
    snapshot()
    vm.option("self", False)
    for state in (0, 4):
        account(vm.user, state)
        assert show(profile_name) == ["wrap"] and show(direct) == ["name+tag"]
        assert show(member_site) == [] and vm.contents(vm.name_row) == [vm.name]
        vm.put(C, vm.row(vm.time_row))
        vm.put(D, vm.timestamp)
        vm.put(R8, vm.user)
        vm.invoke(vm.symbols["BeforeTime"])
        assert vm.contents(vm.time_row) == [vm.timestamp]
    account(owner, 0)
    assert show(profile_name)[0] == "profile-name"
    account(vm.user, 0)
    vm.option("self", True)
    assert show(profile_name)[0] == "profile-name"
    for site in (direct, member_site, voice, banner, profile_name):
        assert "badge" not in show(site)
    for hidden in (3, 4, 5):
        account(owner, hidden)
        snapshot()
        assert "badge" not in show(direct)
    account(owner, 0)
    assert "badge" not in show(direct)  # previous revision
    snapshot(5000)
    assert "badge" not in show(direct)
    snapshot(slot=12344)
    assert "badge" in show(direct)
    vm.presence({}, "offline")
    assert "badge" not in show(direct)
    assert show(profile_name) == ["wrap"]
    vm.presence({}, "idle")
    assert "badge" in show(direct)
    vm.presence({}, "dnd")
    assert "badge" in show(banner)
    # Phoenix may omit our own client_status. Only the local, visible
    # desktop can be inferred from the account panel.
    account(vm.user, 1)
    assert show(profile_name) == ["profile-name", (screen[0], 0xF0B232FF, 20), "wrap"]
    vm.option("self", False)
    assert show(profile_name) == ["wrap"]
    vm.option("self", True)
    account(vm.user, 4)
    assert show(profile_name) == ["wrap"]
    vm.toggle("platform_indicators", 0)
    vm.badge_test = vm.testing_dm = False
    vm.write(badges, bytes(168))
    print(
        "OK  SVG sparkles, row padding, profile outline and tooltip, voice, order, account change, self exclusion, privacy, expiry, settings action"
    )
