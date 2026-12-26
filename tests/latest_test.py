"""Exercise the installed 101989 / 102170 code and native row dispatch without launching Discord."""
from pathlib import Path
from struct import pack, unpack_from
import mmap
import shutil
import sys
import tempfile

from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (
    UC_X86_REG_EFLAGS,
    UC_X86_REG_RBX as BX, UC_X86_REG_RSP as SP, UC_X86_REG_RBP as BP,
    UC_X86_REG_RSI as SI, UC_X86_REG_RDI as DI, UC_X86_REG_RAX as A,
    UC_X86_REG_RCX as C, UC_X86_REG_RDX as D, UC_X86_REG_R8 as R8,
    UC_X86_REG_XMM0 as X0, UC_X86_REG_XMM7 as X7, UC_X86_REG_XMM12 as X12,
    UC_X86_REG_R9 as R9, UC_X86_REG_R12 as R12, UC_X86_REG_R13 as R13,
    UC_X86_REG_R14 as R14, UC_X86_REG_R15 as R15, UC_X86_REG_RIP as IP,
)

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from native_test import verify_switch
from emulation.edit_history import verify_history
from build_settings import BUILD, latest, stable, link_settings, prepare_image

updated = "--102170" in sys.argv
profile = stable if updated else latest
build = profile.VERSION.split(".")[-1]
bias = 0xC00 if updated else 0x1400
sites = {name: rva for rva, _, name in profile.WIDGETS}


base, frame, sp, end = 0x140000000, 0x110000, 0x10F000, 0x100000
vm = Uc(UC_ARCH_X86, UC_MODE_64)
write, read, put, reg = vm.mem_write, vm.mem_read, vm.reg_write, vm.reg_read
code, syms = link_settings(BUILD / build, profile=profile)
mapped, services, calls, labels = set(), {}, [], []


def sym(name):
    return base + syms[name]


def word(addr):
    return int.from_bytes(read(addr, 8), "little")


def string(addr):
    assert word(addr) == 24
    return bytes(read(word(addr + 8), word(addr + 16)))


def page(image, addr):
    p = addr & ~4095
    if p not in mapped:
        mapped.add(p)
        vm.mem_map(base + p, 4096)
        offset = p - (bias if p >= profile.TEXT_END + 0xC00 else 0xC00)
        write(base + p, image[offset:offset + 4096])


def external(machine, address, size, data):
    if address not in services:
        return
    name = services[address]
    calls.append((name, reg(C), reg(D), reg(R8), reg(R9)))
    put(A, reg(C))
    if name == "ReadClient":
        assert reg(R8) == sym("ComposerLocation")
        write(reg(C), pack("<Q", 0x120000))
    if name == "FindChannel":
        assert reg(C) == 0x123B00 and word(reg(D)) == 177
        put(A, 0x127000 if word(0x127000) else 0)
    if name == "Relationship":
        assert reg(C) == 0x120010 and reg(D) == 128888888888888888
        put(A, word(0x127100))
    if name == "NativeActions":
        calls[-1] += (bytes(read(reg(C), 0x90)),)
    if name == "RemoveLocal":
        assert reg(R8) == 1 and word(reg(R9)) == 777
        assert read(reg(D), 32) == pack("<4Q", 1, 777, 0, 11)
        assert word(word(reg(SP) + 40)) == session_message
        assert word(reg(SP) + 48) == sym("LocalLocation")
    if name == "DivStyle":
        put(A, 0x129000)
    if name == "AllocBytes":
        put(A, 0x128000 + len(calls) * 32)
    if name == "TextBlock":
        labels.extend([string(reg(D)), string(reg(R8))])
    if name == "SvgAny":
        calls[-1] += (bytes(read(word(reg(D) + 24), word(reg(D) + 32))),)
    if name == "MakeModal":
        labels.append(string(reg(D)))
    if name == "MakeButton":
        labels.append(string(reg(R9)))
    if name == "AddButton":
        button = reg(R8)
        labels.append((word(word(button + 0x2e8) + 16) & 0xffffffff, read(button + 0x357, 1)[0]))
    put(IP, word(reg(SP)))
    put(SP, reg(SP) + 8)


def run(addr, stop, stack=sp):
    calls.clear()
    put(BP, frame)
    put(SP, stack)
    write(stack, pack("<Q", end))
    try:
        vm.emu_start(addr, stop, count=100000)
    except Exception:
        print(hex(addr), hex(reg(IP)), hex(reg(SP)), calls[-2:])
        raise
    assert reg(IP) == stop, hex(reg(IP))


def navigation(image):
    host, ctx, capture, win, row = 0x139000, 0x13A000, 0x13B000, 0x13C000, 0x13D000
    page_key = 0xFD10FD0 if updated else 0xFD09D40
    for addr in [0x14123728, 0x1412C3A0, 0x174DE818, 0x14133D68, 0x14136078]:
        page(image, addr + (0x5010 if updated else 0))
    for addr in [0x13FE7F, 0xA0A1576, 0x140D43, 0x2093EC, 0x242E50, 0x2431E8,
                 0x232AA0, 0x13CF02, 0x13D014, 0x7646E7D, page_key]:
        page(image, addr)
    services[base + page_key] = "NativePageKey"
    # The native visibility filter runs before the heading or the rows.
    # An internal feature-gated page silently hides the whole group.
    route = read(sym("PluginPages"), 1)[0]
    for features in (0, 1, (1 << 56), (1 << 64) - 1):
        put(C, route)
        put(D, features)
        run(base + 0xA0A1576, end, sp + 8)
        assert reg(A) & 255 == 1, (route, features)
    for search in (0, 1):
        write(frame + 0x1418, bytes([search]))
        put(C, 0)
        put(SI, 0)
        for group in range(7):
            if search and group == 4:
                continue
            run(sym("CategoryLoop"), base + 0x1744A6)
            assert word(frame + 0x1C88) == group
            pos = word(frame + 0xC10)
            pages = bytes(read(pos, word(frame + 0xC18) - pos))
            if group == 4:
                assert pages == bytes([12, 12])
            else:
                entry = sym("NativeCategories") + (group - int(group > 4)) * 0x40
                assert pages == read(word(entry + 48), word(entry + 56))
            run(base + 0x1744AC, base + 0x1744C8)
            put(C, word(frame + 0x1BF8))
            put(SI, word(frame + 0x1BF0))
        assert reg(SI) == 0x180
    write(frame + 0x1418, b"\0")
    # Phoenix checks for a re-click before RowClick. A re-click scrolls
    # the current page, skipping the page setter and the CordPlus tag.
    for current, active in ((12, 0), (12, 1), (12, 2), (16, 0)):
        write(host + 0x3E8, bytes([current]))
        write(sym("ShowPlugins"), bytes([active]))
        for number, tag in ((12, 0), (12, 1), (12, 2), (16, 0)):
            write(capture + 0x58, bytes([number, tag]))
            put(DI, host)
            put(R15, capture + 0x58)
            same = (current, active) == (number, tag)
            run(base + 0x23291F, base + (0x23292A if same else 0x232954))
            assert reg(A) & 255 == current
            assert bool(reg(UC_X86_REG_EFLAGS) & 0x40) == same, (current, active, number, tag)
            put(BX, host)
            put(R12, capture + 0x58)
            run(base + 0x232D55, base + (0x13FE93 if same else 0x13FEAF))
            assert read(capture + 0x58, 2) == bytes([number, tag])
    write(sym("ShowPlugins"), b"\0")
    for group, number, tag in [(4, 12, 1), (4, 12, 2), (2, 16, 0), (4, 12, 2), (2, 12, 0)]:
        write(frame + 0x1C88, pack("<Q", group))
        write(frame + 0x1C20, pack("<Q", 0x150000))
        write(frame + 0x1898, pack("<Q", 0x150000 + int(tag == 2)))
        write(frame + 0x1DA3, bytes([number]))
        # A selected CordPlus leaf must not expand Accessibility's child
        # links. Its own native row must continue through the usual renderer.
        write(frame + 0x1D38, bytes([number]))
        write(frame + 0x1D40, bytes([number]))
        put(X7, int.from_bytes(pack("<f", 1.0), "little"))
        put(X12, int.from_bytes(pack("<f", 0.001), "little"))
        run(base + 0x174AF2, sym("DoneSubnav" if tag else "BeginSubnav"))
        if tag:
            assert read(frame + 0x1D40, 1) != bytes([number]), "CordPlus expanded native subnav"
            run(base + 0x174FC7, base + 0x175235)
        else:
            assert reg(A) == frame + 0x1DA3
            run(base + 0x174FC7, base + 0x174FDF)
        for addr in (0x174752, 0x1747E9):
            run(base + addr, sym("MakeString" if tag else "NativeTitle"))
            if tag:
                assert read(reg(D), reg(R8)) == (b"Settings" if tag == 2 else b"Plugins")
        run(base + 0x174882, base + 0x17488E)
        put(A, capture)
        put(R12, frame + 0x14D0)
        put(R15, frame + 0x9E0)
        put(BX, row)
        run(base + 0x2093EC, base + 0x20946C)
        assert word(row + 0x50) == capture and read(capture + 0x58, 2) == bytes([number, tag])
        assert word(word(row + 0x58) + 0x20) == base + 0x242E50
        put(BX, capture)
        run(base + 0x2430D3, base + 0x2430D7)
        put(DI, frame + 0x30)
        put(R12, frame)
        run(base + 0x2431E8, base + 0x243236)
        callback = word(word(sp + 0x28) + 0x20)
        assert callback == base + 0x232AA0
        put(C, word(sp + 0x20))
        put(D, host)
        run(callback, base + 0x232AE1, sp + 8)
        assert reg(R12) == capture + 0x58 and reg(DI) == host
        write(sym("PromptOpen"), b"\1")
        run(base + 0x232B25, sym("SelectView" if tag else "SelectRow"))
        assert read(sym("ShowPlugins"), 1)[0] == tag and read(sym("PromptOpen"), 1) == b"\0"
        put(SI, host)
        put(BX, number)
        run(base + 0x13D014, base + 0x13D033)
        assert read(host + 0x3E8, 1)[0] == number
        put(C, host)
        put(D, ctx)
        run(base + 0x13D72C, sym("NotifyPage"))
        assert (reg(C), reg(D), reg(R14), reg(R15)) == (host, ctx, host, ctx)
        put(BX, host)
        put(R12, row)
        write(frame + 0x280, pack("<Q", win))
        native = base + (0x141490 if number == 12 else 0x141259)
        run(base + 0x141138, sym("RenderPlugins" if tag == 1 else "RenderSettings") if tag else native)
        if tag:
            assert (reg(C), reg(D)) == (row, ctx)
            if tag == 1:
                assert reg(R8) == win
    print(f"OK  {build} categories, search, row callbacks, Plugins, Settings, native routes")


def dialog(image):
    write(sym("ShowPlugins"), b"\2")
    write(sym("PromptOpen"), b"\1")
    put(C, 0x130000)
    put(D, 0x131000)
    put(R8, 0x132000)
    put(BX, 0x133000)
    run(base + 0x203395, base + 0x20339A)
    assert labels == [b"Restore Discord", b"CordPlus and its plugins will be removed.",
                      b"Delete plugin settings", b"Your Discord account and messages will stay intact.",
                      b"Restart Discord", b"Save your work before continuing.", b"Uninstall CordPlus?",
                      b"Cancel", b"Uninstall", (65, 1), (66, 2)], labels
    assert [name for name, *_ in calls if name.startswith("Modal")] == ["ModalBody", "ModalFooter", "ModalAny"]
    icons = [item[-1] for item in calls if item[0] == "SvgAny"]
    assert icons == [b"icons/Undo.svg", b"icons/Trash.svg", b"icons/Refresh.svg"]
    assert all(image.find(icon, profile.TEXT_END, profile.DATA_END) >= 0 for icon in icons)
    assert sum(item[0] == "Color" and item[2] == 0x858EA359 for item in calls) == 2
    print(f"OK  {build} uninstall confirmation rows, dividers, button variants and callback IDs")


def plugin_controls():
    for name in ("ComposerTyping NativeCalendar NativeClock FormatTimestamp LocalDay NativeZoomLimit").split():
        services[sym(name)] = name
    write(0x121028, pack("<QBB", 128888888888888888, 1, 73))
    put(R14, 0x121000)
    for enabled in (0, 1):
        write(sym("Flags"), bytes([enabled, enabled]))
        run(base + 0x614C12D, sym("ReplyContinue"))
        assert read(frame + 0x28, 1)[0] == 1 - enabled and reg(R14) == 0x121000
        for p in (0x613AAC8, sites["Typing"]):
            put(R8, 177)
            run(base + p, base + p + 5)
            assert len(calls) == 1 - enabled
            if calls:
                assert calls[0][0] == "ComposerTyping" and calls[0][3] == 177
        write(sym("ClockSeconds"), bytes([enabled]))
        write(sp + 32, bytes([1]))
        for p in (0x7F86EC9, 0x7F86FBD, 0x7F8703A):
            run(base + p, base + p + 5)
            assert calls[-1][0] == ("FormatTimestamp" if enabled else
                "NativeCalendar" if p == 0x7F86EC9 else "NativeClock")
        write(sym("WheelZoom"), bytes([enabled]))
        put(DI, 0x122000)
        put(R13, 0x124000)
        put(R12, 0x124008)
        put(R15, 0x124010)
        write(0x122218, pack("<QQ", 0x123000, 1))
        write(0x12255C, pack("<f", 1.0))
        write(0x1232EB, bytes([1]))
        write(0x1232F2, bytes([3]))
        write(0x124008, pack("<f", 120))
        run(base + 0x5470A5B, sym("ZoomAtCursor" if enabled else "PanViewer"))
        write(0x1224F8, pack("<Q", 1))
        run(base + 0x5470A5B, sym("PanViewer"))
        write(0x1224F8, bytes(8))
        put(C, 0x123000)
        put(X0, 0x40000000)
        run(base + 0x54DE778, end, sp + 8)
        assert reg(X0) & 0xFFFFFFFF == (0x41000000 if enabled else 0x40000000)
    print(f"OK  {build} reply and typing defaults, timestamps, zoom and empty gallery")


session_message = 789001122334455


def cache():
    for name in ("WritableMessage EraseCached DropIds MessageHighlight NativeActions NativeReactions "
                 "AcquireClient ReleaseClient RemoveLocal NativeClick").split():
        services[sym(name)] = name
    msg = session_message
    write(sym("Logging"), bytes([1]))
    write(0x140198, pack("<4Q", 1, 0x141000, 0, 1))
    write(0x141000, pack("<Q", 0x142000))
    write(0x1421F8, pack("<Q", msg))
    write(frame + 0x2C8, pack("<Q", sym("DeleteCaller")))
    put(C, 0x140000)
    put(D, msg)
    run(base + sites["CachedDeletion"], base + sites["CachedDeletion"] + 5)
    assert calls[0][0] == "WritableMessage" and reg(A) & 255
    write(frame + 0x840, pack("<3Q", 1, 0x144000, 1))
    write(0x144000, pack("<Q", msg))
    write(frame + 0x8B0, pack("<Q", 777))
    write(0x145000, pack("<3Q", 2, 0x146000, 0))
    write(frame + 0x888, pack("<Q", 0x145000))
    run(base + sites["DeletedEvents"], sym("NotificationsDone"))
    assert calls[0][0] == "DropIds" and read(0x146000, 24) == pack("<3Q", 28, 777, msg)
    write(frame + 0x9F8, pack("<Q", msg))
    put(D, 0x147000)
    run(base + 0x7F7CC4E, base + 0x7F7CC53)
    assert word(0x147000) == 0 and word(0x147008) & 0xFFFFFFFF == 1
    put(DI, 0x142000)
    put(C, 0x14D000)
    run(base + 0x6570ADC, base + 0x6570AE1)
    assert word(0x14D000) == 2 and not calls
    for enabled, target in ((1, msg), (0, msg + 1), (1, msg + 1)):
        popup = 0x14A000
        write(popup + 0x164, bytes([enabled]))
        write(popup + 0x80, pack("<Q", 0x142010))
        write(0x1421F8, pack("<Q", target))
        write(frame + 0x2A8, pack("<Q", popup))
        show = enabled and target != msg
        put(D, popup)
        put(DI, popup)
        run(base + sites["PopupReactions"], sym("PopupQuick" if show else "PopupEmpty"))
        assert reg(DI) == popup
        put(BX, enabled)
        run(base + sites["MenuReactions"], sym("QuickMenu" if show else "EmptyQuickMenu"))
    write(0x1421F8, pack("<Q", msg))
    bar = 0x14A000
    before = bytes([1]) * 88 + pack("<Q", msg) + bytes([1]) * 48
    write(bar, before)
    put(C, bar)
    run(base + 0x7DDB80E, base + 0x7DDB813)
    view = calls[0][-1]
    assert view[0x30:0x36] == bytes([0, 0, 0, 0, 1, 0]) and read(bar, len(before)) == before
    write(0x14B000, pack("<Q", 0x14C000))
    write(0x14C000, pack("<QQ", 1, 777))
    put(C, 15)
    put(D, 0x14B000)
    put(R8, msg)
    run(base + 0x63F82C4, base + 0x63F82C9)
    assert [c[0] for c in calls] == ["AcquireClient", "RemoveLocal", "ReleaseClient"]
    print(f"OK  {build} retained messages, refresh, styling, actions and local removal only")


def verify_device_rows():
    for name in ("AddName", "NewTimeRow", "AddTime", "AddBadge"):
        services[sym(name)] = name
    user, row, message = 128888888888888888, 0x134000, 0x138000
    # A cached device report is optional. Before one arrives, use the
    # native panel status and never infer it from the flag before it.
    write(sym("Badges") + 50, bytes([1]))
    write(frame - 0x50, pack("<QQ", 1, user))
    for status in (0, 1, 2, 3, 4, 5, 0):
        put(DI, 0x140000)
        write(frame - 0x50 + 0x180, bytes([0, status]))
        run(base + sites["AccountPanel"], sym("AccountContinue"))
        assert word(sym("Plugins") + 144) == user
        assert read(sym("Plugins") + 140, 1)[0] == (status + 1 if status < 3 else 0)
        assert word(sym("Badges") + 8) == (user if status < 3 else 0)
    write(sym("Indicators"), b"\1")
    write(message + 0x1F8, pack("<QQ", 777, user))
    for name, offset in (("ChatTime", 0x280), ("AlternateChatTime", 0x6A0)):
        caller = frame + offset
        for origin, message_id in (("HeaderCaller", 777), ("CompactHeaderCaller", 777),
                                   ("CompactHeaderCaller", 778), ("HeaderCaller", 778), (None, 777)):
            valid = origin is not None
            write(caller - 16, pack("<QQ", caller + 128, sym(origin) if valid else end))
            write(caller - 0x38, pack("<Q", message if origin == "CompactHeaderCaller" else 1))
            write(caller + 0x58, pack("<QQ", message_id, 0x13A000))
            write(caller + 128 + 0xA48, pack("<Q", message if valid else 1))
            put(C, row)
            put(D, 0x130000)
            run(base + sites[name], base + sites[name] + 5)
            assert calls[-1][0] == "AddTime"
            assert sum(c[0] == "AddBadge" for c in calls) == int(valid and message_id == 777)
    write(frame + 0x18F0, pack("<Q", 0x140000))
    write(0x142660, pack("<Q", user))
    put(C, row)
    put(D, 0x130000)
    put(R8, 0x131000)
    put(DI, 0)
    run(base + sites["ProfileRow"], base + sites["ProfileRow"] + 5)
    assert calls[-1][0] == "AddName" and sum(c[0] == "SvgAny" for c in calls) == 1
    assert sum(c[0] == "AddName" for c in calls) == 2
    write(sym("Plugins") + 131, bytes([1]))
    put(C, row)
    put(D, 0x130000)
    put(R8, 0x131000)
    run(base + sites["ProfileRow"], base + sites["ProfileRow"] + 5)
    assert [c[0] for c in calls] == ["AddName"]
    write(sym("Plugins") + 131, bytes([0]))
    dm = 0x132000
    write(frame + 0x16D8, pack("<Q", dm))
    write(dm, pack("<QQ", 1, user))
    for kind in (1, 3):
        write(dm + 0x98, pack("<H", kind))
        put(C, row)
        put(D, 0x130000)
        put(R8, 0x131000)
        run(base + sites["DirectRow"], base + sites["DirectRow"] + 5)
        assert calls[0][0] == "AddName"
        assert sum(c[0] == "SvgAny" for c in calls) == int(kind == 1)
    write(sym("Indicators"), b"\0")
    write(sym("Plugins") + 140, bytes(12))
    print(f"OK  {build} chat author, other callers, mismatched IDs, private and group DM rows")


def verify_search_field(image):
    # GPUI emits nearly identical Entity::read functions for different types.
    # Check the Rust type in the reader's diagnostic and the native value accessor.
    reader = syms["ReadField"]
    field_type = b"mana_gpui::field_state::FieldState"
    lea = reader + 0x69 - 0xC00
    assert image[lea:lea + 3] == bytes.fromhex("4c 8d 05")
    name = reader + 0x70 + unpack_from("<i", image, lea + 3)[0] - bias
    assert image[name:name + len(field_type)] == field_type, "wrong GPUI field reader"
    call = 0x427E0CC
    assert call + 5 + unpack_from("<i", image, call + 1 - 0xC00)[0] == reader
    accessor = call + 0xD
    value = accessor + 5 + unpack_from("<i", image, accessor + 1 - 0xC00)[0] - 0xC00
    assert image[value + 11:value + 18] == bytes.fromhex("48 81 c2 98 00 00 00")
    print("OK  plugin search reads FieldState and its text at +0x98")


def verify(image):
    verify_search_field(image)
    assert image[profile.END_OF_SECTIONS:profile.END_OF_SECTIONS + len(code)] == code
    assert image[profile.CATEGORY_COUNT - 0xC00] == 6
    table, count = unpack_from("<QQ", image, profile.CF_DIRECTORY)
    assert count == profile.CF_COUNT + 1 and table == base + profile.STATE + profile.STATE_SIZE
    meta = unpack_from("<I", image, 0x374)[0]
    assert image[meta:meta + profile.CF_SIZE] == image[profile.CF_TABLE:profile.CF_TABLE + profile.CF_SIZE]
    assert unpack_from("<I", image, meta + profile.CF_SIZE)[0] == syms["CheckPlugin"]
    vm.mem_map(0x100000, 0x60000)
    vm.mem_map(base + profile.UI, profile.STATE + profile.STATE_SIZE - profile.UI)
    write(base + profile.UI, code)
    for rva, raw, name in profile.WIDGETS:
        page(image, rva)
        page(image, rva + len(raw) // 2)
        assert rva + 5 + unpack_from("<i", read(base + rva + 1, 4))[0] == syms[name]
    for addr in profile.SETTINGS.values():
        if addr < profile.TEXT_END:
            page(image, addr)
            page(image, addr + 64)
    vm.mem_map(sym("__security_cookie") & ~4095, 4096)
    for name in ("DivNew Flex DivStyle Color Background AddDiv TextBlock SvgAny IntoAny AllocStart AllocBytes "
                 "MakeButton AddButton Occlude MakeModal ModalBody ModalFooter ModalAny PushChild SettingsFrame").split():
        services[sym(name)] = name
    vm.hook_add(UC_HOOK_CODE, external)
    write(sym("Plugins"), b"\1")
    navigation(image)
    dialog(image)
    plugin_controls()
    verify_device_rows()
    from emulation.composer import composer_filters
    for name in ("ReadClient", "EndRead", "FindChannel", "ChatWorkspace", "WorkspaceClient", "Relationship"):
        services[sym(name)] = name

    def site(addr, stop=None):
        run(base + addr, sym(stop) if stop else base + addr + 5)

    write(0x121028, pack("<Q", 128888888888888888))
    composer_filters(build, sym, write, put, site, read, calls, (C, D, R8, R9, R14, SI, frame),
                     [v for v, _, name in profile.WIDGETS if name == "Typing"], sites["ReplyDefault"])
    cache()
    verify_switch(image, release=True, modern=True, newest=profile)
    verify_history(image, True, newest=profile)


if __name__ == "__main__":
    with open(sys.argv[1], "rb") as source, tempfile.TemporaryFile(dir=BUILD) as tmp:
        shutil.copyfileobj(source, tmp)
        with mmap.mmap(tmp.fileno(), 0) as image:
            prepare_image(image, profile, BUILD / build)
            verify(image)

