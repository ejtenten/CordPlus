"""Verify the release settings pages and a separately compiled probe."""

import struct
from unicorn.x86_const import (
    UC_X86_REG_RBP as BP,
)

from emulation.settings_fixture import SettingsFixture


def verify_sidebar(vm):
    frame, items, records, views = 0x607000, 0x607450, 0x608000, 0x609000
    vm.put(BP, frame)
    rows = frame + (0x418 if vm.modern else 0x228)
    for title, pages, complete in [
        (b"CordPlus", [0, 0], True),
        (b"CordPlus", [6, 0], True),
        (b"CordPlus", [0, 6], True),
        (b"CordPlus", [0, 1, 0], True),
        (b"General", [0, 6], True),
        (b"CordPlus", [0, 0], False),
    ]:
        vm.sidebar.update(children=[], drops=[])
        kinds = [0, 8, 2, *pages, 8, 2, 0]
        size = len(kinds)
        for i, kind in enumerate(kinds):
            vm.write(records + i * 0xB0, struct.pack("<I", kind))
            vm.write(views + i * 32, struct.pack("<Q", i))
        vm.write(records + 2 * 0xB0 + 8, bytes([len(title)]) + title)
        end = records + size * 0xB0
        vm.write(items, struct.pack("<4Q", records, end if complete else records, size, end))
        vm.write(rows, struct.pack("<3Q", size, views, size))
        vm.invoke(vm.symbols["SidebarRows"], items, 0)
        assert vm.sidebar["drops"] == [items]
        result = [vm.word(views + i * 32) for i in range(vm.word(rows + 16))]
        if complete and title == b"CordPlus":
            assert vm.sidebar["children"] == list(range(2, size - 3))
            assert result == [0, 1, 99, size - 3, size - 2, size - 1]
        else:
            assert not vm.sidebar["children"] and result == list(range(size))
        vm.sidebar.clear()
    print("OK  sidebar accent includes the heading, both active states and the last page only")


def verify_startup(vm):
    vm.invoke(vm.symbols["BootPlugins"], 0, 0)
    vm.invoke(vm.symbols["BootPlugins"], 0, 0)
    assert vm.observed["launches"] == 1 and vm.observed["closed"] == [701, 700]
    assert "UpdateFrame" not in vm.symbols
    vm.observed.update(checkedUpdate=True, launches=0, closed=[], wait=258)
    print("OK  one startup check, no wait, both handles released immediately")
    vm.invoke(vm.symbols["RenderPlugins"], vm.root, vm.ctx)


def verify_grid(vm):
    assert "switch" not in vm.observed
    vm.check_layout([2, 2, 2, 2])
    names = [
        b"MessageLogger",
        b"EditHistory",
        b"PlatformIndicators",
        b"ImageBackground",
        b"SilentTyping",
        b"NoReplyMention",
        b"ImageZoom",
        b"BetterTimestamps",
    ]
    default, fav, custom = b"CordPlus Plugins", b"Favorites", b"Custom Plugins"
    soon, empty = b"Coming soon! ;p", b"No plugins found"
    assert vm.layout == [default, *names, custom, soon]
    assert [icon for icon in vm.observed["icons"] if icon != b"icons/Settings.svg"][::2] == [
        b"icons/" + x + b".svg"
        for x in [b"Chat", b"Chat", b"LaptopPhone", b"Image", b"Keyboard", b"At", b"MagnifyingGlassPlus", b"Clock"]
    ]
    assert vm.observed["chatColors"] == [0xFF6875FF, 0xFFA447FF]

    def search(query=b""):
        vm.write(0x605098, bytes([len(query)]) + query)
        vm.invoke(vm.symbols["RenderPlugins"], vm.root, vm.ctx)

    def star(key):
        callback = vm.stars[key]
        vm.invoke(*callback, 0x602800)
        vm.invoke(*callback, 0x602800)
        search()

    keys = list(vm.stars)
    assert list(vm.gears) == keys[2:6]
    star(keys[6])
    vm.check_layout([1, 2, 2, 2, 1])
    star(keys[0])
    vm.check_layout([2, 2, 2, 2])
    assert vm.layout == [fav, names[0], names[6], default, *names[1:6], names[7], custom, soon]
    search(b"ZOOM")
    vm.check_layout([1])
    assert not vm.gears
    assert vm.layout == [fav, names[6], default, empty, custom, empty]
    search(b"wHEn RePLying")  # description only
    vm.check_layout([1])
    assert list(vm.gears) == [keys[5]]
    assert vm.layout == [fav, empty, default, names[5], custom, empty]
    search(b"unmatched")
    vm.check_layout([])
    assert vm.layout == [fav, empty, default, empty, custom, empty]
    search()
    for key in keys:
        if key not in vm.favorites:
            star(key)
    assert vm.layout == [fav, *names, default, empty, custom, soon]
    assert list(vm.gears) == keys[2:6]
    for key in keys:
        star(key)
    assert vm.layout == [default, *names, custom, soon]
    assert not vm.values and vm.observed["redraws"] == [42] * 16


def verify_options(vm):
    vm.put(BP, 0x60B000)
    vm.write(vm.reg(BP) + (0xCA0 if vm.modern else 0x8D0), struct.pack("<Q", vm.owner))
    vm.write(vm.symbols["ShowPlugins"], b"\x01")
    vm.observed.update(frameClick=True, redraws=[])
    gears = vm.gears.copy()

    def frame():
        vm.observed.pop("dialogTitle", None)
        vm.invoke(vm.symbols["FrameWithPrompt"], vm.root, vm.root + 128, vm.root + 256)

    def click(capture):
        vm.write(vm.rc + 1024, capture)
        vm.invoke(vm.symbols["CheckPlugin"], vm.rc + 1024, 0)

    frame()
    panels = [
        (
            b"platform_indicators",
            b"PlatformIndicators",
            "Devices",
            ["dmList", "profiles", "members", "chat", "self"],
        ),
        (b"silent_typing", b"SilentTyping", "Typing", ["direct", "groups", "servers"]),
        (b"no_reply_mention", b"NoReplyMention", "Replies", ["friends", "strangers"]),
    ]
    for plugin, title, section, keys in panels:
        click(gears[plugin])
        frame()
        assert vm.observed["dialogTitle"] == title and list(vm.switches) == keys
        assert all(value for value, _ in vm.switches.values())
        old_close = vm.observed[200]
        for key in keys:
            on, action = vm.switches[key]
            assert on
            before = len(vm.writes)
            click(action)
            click(action)
            click(old_close)
            frame()
            assert vm.writes[before:] == [section + "." + key]
            assert vm.observed["dialogTitle"] == title and not vm.switches[key][0]
        click(vm.observed[200])
        frame()
        assert "dialogTitle" not in vm.observed
    assert len(vm.settings) == 10 and not any(vm.settings.values())
    assert vm.observed["redraws"] == [91] * 16
    assert not vm.values and not vm.favorites

    view = 0x604000
    vm.write(vm.symbols["Badges"], struct.pack("<6Q", view, 0, 0, 0, 0, 700))
    click(gears[b"image_background"])
    assert vm.word(view + 72) == 1 and not vm.values
    closed = view + 80 + 24 * 4096 + 52
    frame()
    assert not vm.word(closed)
    vm.write(vm.symbols["ShowPlugins"], b"\x00")
    frame()
    assert vm.word(closed) == 1
    vm.write(vm.symbols["ShowPlugins"], b"\x01")
    click(gears[b"image_background"])
    assert vm.word(view + 72) == 2
    vm.write(vm.owner + 12, struct.pack("<I", 5))
    frame()
    assert vm.word(closed) == 2
    vm.write(vm.owner + 12, struct.pack("<I", 4))
    frame()
    vm.write(vm.symbols["Badges"], bytes(48))
    print("OK  ImageBackground gear works while disabled, cancels on navigation and new settings instance")

    # Simulate another startup using the same INI, including a failed write and retry.
    vm.write(vm.symbols["Plugins"], bytes(160))
    vm.observed.update(checkedUpdate=False, launches=0, closed=[], frameClick=False)
    verify_startup(vm)
    vm.observed.update(frameClick=True, readOnly=True)
    click(vm.gears[b"silent_typing"])
    frame()
    assert not any(value for value, _ in vm.switches.values())
    click(vm.switches["groups"][1])
    frame()
    assert not vm.switches["groups"][0] and not vm.settings["Typing.groups"]
    vm.observed["readOnly"] = False
    click(vm.switches["groups"][1])
    frame()
    assert vm.switches["groups"][0] and vm.settings["Typing.groups"]
    stale = vm.switches["groups"][1]
    vm.write(vm.symbols["ShowPlugins"], b"\x02")
    frame()
    click(stale)
    assert "dialogTitle" not in vm.observed and vm.settings["Typing.groups"]
    vm.observed.update(frameClick=False, redraws=[])
    print("OK  three native plugin dialogs, ten persistent switches, stale clicks and save retry")


def verify_general(vm):
    vm.write(vm.symbols["ShowPlugins"], b"\x02")
    view = 0x604000
    vm.write(vm.symbols["Badges"], struct.pack("<QQ", view, 123456789123456789))
    for state, caption in enumerate((b"Checking...", b"Up to date", b"Update", b"Unavailable", b"Update")):
        vm.write(view + 56, struct.pack("<Q", state))
        vm.invoke(vm.symbols["RenderSettings"], vm.root, vm.ctx)
        assert vm.layout == [b"General", b"Show my badge", b"Show CordPlus badges", b"Client", caption]
        assert bool(vm.observed["versionClick"]) == (state in (2, 4))
        assert (b"installer will check Discord compatibility" in vm.observed["updateDetail"]) == (state == 4)
        if state in (2, 4):
            vm.observed["opening"] = True
            vm.write(vm.rc + 256, vm.observed["versionClick"])
            vm.invoke(vm.symbols["CheckPlugin"], vm.rc + 256, 0)
            assert vm.observed["launches"] == 1 and vm.observed["closed"] == [701, 700]
            vm.observed.update(opening=False, launches=0, closed=[])
    old_show = vm.observed[68]
    for index in (67, 67, 68, 67, 67, 68):
        vm.write(vm.rc + 256, vm.observed[index])
        vm.invoke(vm.symbols["CheckPlugin"], vm.rc + 256, 0)
        vm.invoke(vm.symbols["RenderSettings"], vm.root, vm.ctx)
        assert bool(vm.word(view)) == vm.options["Share"]
        assert bool(vm.word(view + 16)) == (vm.options["Share"] and vm.options.get("Show", True))
        if not vm.options["Share"]:
            before = vm.options.copy()
            vm.write(vm.rc + 256, old_show)
            vm.invoke(vm.symbols["CheckPlugin"], vm.rc + 256, 0)
            assert not vm.observed[68] and before == vm.options
    print(
        "OK  General, reciprocal visibility, previous preference, Client, five update states and website link"
    )
    vm.observed.update(frameClick=True, redraws=[])
    print("OK  native star hover, callbacks, switches, dividers, order, empty states, search, six widths")


def verify_uninstall(vm):
    vm.put(BP, 0x60B000)
    vm.write(vm.reg(BP) + (0xCA0 if vm.modern else 0x8D0), struct.pack("<Q", vm.owner))
    vm.write(vm.symbols["ShowPlugins"], b"\x02")

    def frame():
        vm.invoke(vm.symbols["FrameWithPrompt"], vm.root, vm.root + 128, vm.root + 256)

    def click(action, stale=None):
        vm.write(vm.rc + 256, stale or vm.observed[action])
        vm.invoke(vm.symbols["CheckPlugin"], vm.rc + 256, 0)

    frame()
    vm.invoke(vm.symbols["RenderSettings"], vm.root, vm.ctx)
    for _ in range(5):
        click(64)
    assert vm.observed["redraws"] == [91] and not vm.observed["launches"]
    frame()
    old = vm.observed[66]
    click(65)
    frame()
    assert vm.observed["modals"] == 1 and not vm.observed["launches"]
    click(64)
    frame()
    click(66, old)
    assert vm.observed["modals"] == 2 and not vm.observed["launches"]
    for action in (66, 66, 64, 64):
        click(action)
    frame()
    assert vm.observed["launches"] == 1 and vm.observed["closed"] == [701]
    assert vm.observed["redraws"] == [91] * 4 and vm.observed["modals"] == 2
    vm.observed["wait"] = 0
    click(64)
    frame()
    assert vm.observed["modals"] == 3 and vm.observed["closed"] == [701, 700]
    vm.write(vm.owner + 12, struct.pack("<I", 5))
    frame()
    click(66)
    assert vm.observed["launches"] == 1 and vm.observed["modals"] == 3
    vm.invoke(vm.symbols["VersionFooter"], vm.root, vm.root + 256, vm.root + 512)
    assert len(vm.observed["footer"]) == 3 and vm.observed["footer"][0] == "link"
    assert vm.observed["footer"][-1] == vm.root + 512
    print("OK  native prompt, repeated clicks, cancel, stale callbacks, single launch, retry, version link")


def verify_probe(vm):
    assert (
        vm.observed["SetTitle"] == b"Lifecycle probe" and vm.observed["SetDetail"] == b"Internal test only"
    )
    assert vm.observed["checked"] == 0 and vm.observed["click"] == vm.symbols["CheckPlugin"]
    # Card only, switch only, and the same click delivered to both in
    # either order. The card receives an event pointer, not a boolean.
    for enabled, targets in [(1, "T"), (0, "S"), (1, "ST"), (0, "TS")]:
        for target in targets:
            if target == "T":
                vm.invoke(*vm.observed["tileClick"], 0x602800)
            else:
                vm.invoke(vm.observed["click"], vm.rc + 16, enabled)
        vm.invoke(vm.symbols["RenderPlugins"], vm.root, vm.ctx)
        assert vm.observed["checked"] == enabled
    assert vm.values == ["1", "0", "1", "0"] and vm.observed["changes"] == 4
    assert vm.observed["search"] and vm.observed["cards"] == 5 and vm.observed["icon"].endswith(b".svg")
    print("OK  full tile and switch clicks, one write and redraw per click")
    for query, found in [(b"pRoBe", 1), (b"internal", 1), (b"missing", 0), (b"", 1)]:
        vm.observed["cards"] = 0
        vm.write(0x605098, bytes([len(query)]) + query)
        vm.invoke(vm.symbols["RenderPlugins"], vm.root, vm.ctx)
        assert vm.observed["cards"] == found
    vm.invoke(vm.symbols["RenderSettings"], vm.root, vm.ctx)
    assert vm.observed["button"]
    print("OK  native switch, metadata, callback, preferences, redraw")


def verify_glyphs(image, modern, newest=False):
    # Compare the host icon resources, including the original confirmation
    # symbols. GPUI resolves these using its 80-byte descriptor table.
    table, bias = (0x168C5FE8, 0x1A00) if modern else (0x15CFD0B8, 0xC00)

    if newest:
        table, bias = (0x18034760, 0xC00) if newest.VERSION == "2.0.102170" else (0x1802FEE0, 0x1400)

    def pointer(offset):
        return struct.unpack_from("<Q", image, offset)[0] - 0x140000000 - bias

    for legacy, current, name in (
        (537, 544, "Screen"), (406, 413, "MobilePhone"),
        (314, 321, "GlobeEarth"), (311, 318, "GameController"),
        (0x177, 0x17E, "Link"), (0x223, 0x22A, "Settings"),
        (0x286, 0x28D, "TwitterNeutral"), (0x27F, 0x286, "Transcript"),
        (0x20E, 0x215, "RemoveReaction"), (0x281, 0x288, "Trash"),
    ):
        index = current if modern else legacy
        descriptor = pointer(table - bias + 80 * index + 16)
        start = pointer(descriptor + 24)
        length = struct.unpack_from("<Q", image, descriptor + 32)[0]
        assert image[start:start + length] == f"icons/{name}.svg".encode(), (index, name)
    print("OK  0.5.7 native icon identities for navigation, devices, trash and confirmation")


def verify_switch(image, release=False, modern=False, newest=False):
    vm = SettingsFixture(image, release, modern, newest)
    if release:
        verify_glyphs(image, modern, newest)
        verify_sidebar(vm)
    verify_startup(vm)
    if release:
        verify_grid(vm)
        verify_options(vm)
        verify_general(vm)
        verify_uninstall(vm)
    else:
        verify_probe(vm)
    if newest:
        for index, key in enumerate(newest.PLUGINS, 1):
            page = SettingsFixture(image, True, True, newest)
            page.unavailable = key.encode()
            page.write(page.symbols["UnavailablePlugin"], bytes([index]))
            page.invoke(page.symbols["BootPlugins"], 0, 0)
            page.invoke(page.symbols["RenderPlugins"], page.root, page.ctx)
            page.check_layout([2, 2, 2, 2])
            assert page.observed["inactive"] == b"cordplus-tile-" + page.unavailable
            assert len(page.stars) == 8 and page.unavailable not in page.gears
            assert not page.values and not page.writes
        print("OK  eight disabled tiles, gray icons, explanation, no toggle or gear, favorites retained")
