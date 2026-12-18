"""Run 101652 plugin entry points against synthetic rows in an isolated CPU."""
from pathlib import Path
from struct import pack, unpack
import hashlib
import mmap
import shutil
import sys
import tempfile

from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (
    UC_X86_REG_RBX as BX,
    UC_X86_REG_RSP as SP, UC_X86_REG_RBP as BP, UC_X86_REG_RSI as SI,
    UC_X86_REG_RDI as DI, UC_X86_REG_RAX as A, UC_X86_REG_RCX as C,
    UC_X86_REG_RDX as D, UC_X86_REG_R8 as R8, UC_X86_REG_R9 as R9,
    UC_X86_REG_R12 as R12, UC_X86_REG_R13 as R13, UC_X86_REG_R14 as R14,
    UC_X86_REG_R15 as R15, UC_X86_REG_RIP as IP, UC_X86_REG_XMM0 as X0,
)
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from build_settings import BUILD, current as profile, link_settings, prepare_image
from native_test import verify_switch
from emulation.edit_history import verify_history

base = 0x140000000
code, syms = link_settings(BUILD / "101652", profile=profile)
vm = Uc(UC_ARCH_X86, UC_MODE_64)
write, read, put, reg = vm.mem_write, vm.mem_read, vm.reg_write, vm.reg_read
vm.mem_map(0x100000, 0x60000)
vm.mem_map(base + profile.UI, profile.STATE + profile.STATE_SIZE - profile.UI)
write(base + profile.UI, code)
end, frame = 0x100000, 0x110000
mapped = set()
calls = []


def sym(name):
    return base + syms[name]


def word(addr):
    return int.from_bytes(read(addr, 8), "little")


def external(machine, address, size, data):
    if address not in services:
        return
    name = services[address]
    calls.append((name, reg(C), reg(D), reg(R8), reg(R9)))
    if name == "Color":
        write(reg(C), pack("<4f", 0.996, 0.873, 0.598, 1))
    if name == "DivStyle":
        put(A, 0x139000)
    if name == "AddBadge":
        calls[-1] += (bytes(read(reg(D), 28)),)
    if name == "SvgAny":
        calls[-1] += (bytes(read(word(reg(D) + 24), word(reg(D) + 32))),)
    if name == "NativeActions":
        calls[-1] += (bytes(read(reg(C), 0x70)),)
    if name == "MenuCommandItem":
        assert string_at(reg(R8)) == b"Remove from cache"
    if name == "PushMenuGroup":
        count = word(reg(C) + 16)
        assert count < word(reg(C))
        write(reg(C) + 16, pack("<Q", count + 1))
    if name == "WritableRow":
        write(reg(C), pack("<Q", 0x152000))
        put(A, 0x152010)
    if name == "NewRowStyle":
        put(A, 0x152700)
    if name == "WritableStyle":
        assert word(reg(C)) == 0x152700
        put(A, 0x152800)
    if name == "ReadClient":
        assert reg(R8) == sym("ComposerLocation")
        write(reg(C), pack("<Q", 0x120000))
    if name == "FindChannel":
        assert reg(C) == 0x1236A0 and word(reg(D)) == 177
        put(A, 0x127000 if word(0x127000) else 0)
    if name == "Relationship":
        assert reg(C) == 0x120010 and reg(D) == 128888888888888888
        put(A, word(0x127100))
    if name == "Clock":
        put(A, 5000)
    if name == "Hash":
        assert word(reg(SP) + 40) & 0xFFFFFFFF == 24
        digest = hashlib.sha256(read(reg(R9), 24)).digest()
        write(word(reg(SP) + 48), digest)
        put(A, 0)
    if name == "Resolver":
        assert reg(D) == 0x107010 and reg(R8) == 0x105000
        write(reg(C), pack("<4Q", 1, 0, 0, 0))
    if name == "DeferSettings":
        assert reg(D) == 0x106000 and reg(R8) == 0x105000
        assert (word(reg(R9) + 96), word(reg(R9) + 104)) == (16, 777)
    if name == "AllocBytes":
        put(A, 0x104000)
    if name == "Interactivity":
        put(A, 0x137000)
    if name not in ("Clock", "Hash", "AllocBytes", "Interactivity", "DivStyle", "FindChannel",
                    "Relationship", "WritableRow", "NewRowStyle", "WritableStyle"):
        put(A, reg(C))
    put(IP, word(reg(SP)))
    put(SP, reg(SP) + 8)


def page(image, addr):
    p = addr & ~4095
    if p not in mapped:
        mapped.add(p)
        vm.mem_map(base + p, 4096)
        offset = p - (0x1A00 if p >= profile.TEXT_END else 0xC00)
        write(base + p, image[offset:offset + 4096])


def run(address, stop=end, sp=0x10F008):
    calls.clear()
    put(BP, frame)
    put(SP, sp)
    write(sp, pack("<Q", end))
    try:
        vm.emu_start(address, stop, count=100000)
    except Exception:
        print(hex(address), hex(reg(IP)), hex(reg(SP)), calls[-2:])
        raise
    assert reg(IP) == stop, hex(reg(IP))


def site(addr, stop=None):
    if stop is None:
        run(base + addr, base + addr + 5, 0x10F000)
    else:
        run(base + addr, sym(stop), 0x10F000)


def click_sidebar_row(host, capture, page_number, tag):
    # Follow the row's own two callback tables. Starting at the configured
    # RowClick site would also pass for an unrelated page-setting callback.
    row, sp = 0x13D000, 0x10F000
    put(A, capture)
    put(R12, frame)
    put(R15, frame + 0xFB0)
    put(BX, row)
    run(base + 0x2A064D, base + 0x2A06C6)
    assert word(row + 0x50) == capture
    assert read(capture + 0x58, 2) == bytes([page_number, tag])
    assert word(word(row + 0x58) + 0x20) == base + 0x311530

    # Skip GPUI entity resolution and run the final selection dispatch.
    put(BX, capture)
    run(base + 0x3117B3, base + 0x3117B7)
    put(DI, frame + 0x30)
    put(R12, frame)
    run(base + 0x3118D2, base + 0x311916, sp)
    callback = word(word(sp + 0x28) + 0x20)
    assert callback == base + 0x2F9FC0
    put(C, word(sp + 0x20))
    put(D, host)
    run(callback, base + 0x2FA004)
    assert reg(R12) == capture + 0x58 and reg(DI) == host

    # Resume after the host's context lookup. Execute the real setter,
    # including the native empty-search path for Discord's own rows.
    put(R15, frame - 0x48)
    write(sym("PromptOpen"), b"\1")
    run(base + 0x2FA041, sym("NotifyPage"), sp)
    assert (reg(C), reg(D)) == (host, frame - 0x50)
    assert read(host + 0x614, 1)[0] == page_number
    assert read(sym("ShowPlugins"), 1)[0] == tag, ("sidebar selection", page_number, tag)
    assert read(sym("PromptOpen"), 1) == b"\0"


def verify_page_body(host, tag, ctx, win):
    # Language & Time now bypasses the normal page body. Check the actual
    # native layout decision AND the unmodified host dispatch table, so
    # a synthetic jump straight into PageBody cannot mask a migrated page.
    route = read(host + 0x614, 1)[0]
    put(BX, host)
    put(A, route)
    write(host + 0xC0, pack("<q", -1))
    services[base + 0x132FEE] = "NativeScroller"
    services[base + 0x6D9A0] = "DropScroller"
    try:
        run(base + 0xEC5DF, base + 0xEC739, 0x10F000)
        assert [c[0] for c in calls] == (["NativeScroller", "DropScroller"] if route == 15 else [])
    finally:
        del services[base + 0x132FEE], services[base + 0x6D9A0]
    assert reg(SI) & 255 == 0
    put(A, route)
    native = 0x129049 if route == 15 else 0x1299A9
    run(sym("DispatchPage"), base + native)
    assert not tag or native != 0x129049, "CordPlus requires a native page with its own body"
    if route == 15:
        return

    # Start just after the host obtains its settings entity. Exercise the
    # ordinary Phoenix row with the same registers as both CordPlus rows.
    put(R14, host)
    put(DI, 0x138000)
    put(R12, ctx)
    write(host + 0x4D8, bytes(4))
    write(host + 0x548, bytes(4))
    write(frame + 0x290, pack("<Q", win))
    stop = sym("RenderPlugins" if tag == 1 else "RenderSettings") if tag else base + native
    run(base + 0x128C5E, stop, 0x10F000)
    if tag:
        assert (reg(C), reg(D)) == (0x138000, ctx)
        if tag == 1:
            assert reg(R8) == win


def verify_navigation(image):
    # Execute both the host's iterator and the assembled navigation callbacks.
    for rva in (0xEC5DF, 0x12844E, 0x130B0934, 0x132FEE, 0x133000, 0x6D9A0,
                0x128D13, 0x12069F, 0x154FAE, 0x15501B, 0x2A064D, 0x130BD410, 0x311530, 0x130BFF50,
                0x2F9FC0, 0x2FA041, 0x127B34, 0xAC754A0, 0x12521A, 0x6480, 0x130AFF9C, 0x1309AE48):
        page(image, rva)
    assert image[profile.CATEGORY_COUNT - 0xC00] == 6
    table, count = unpack("<QQ", image[profile.CF_DIRECTORY:profile.CF_DIRECTORY+16])
    assert count == profile.CF_COUNT + 1 and table == base + profile.STATE + profile.STATE_SIZE
    meta = unpack("<I", image[0x374:0x378])[0]
    assert image[meta:meta + profile.CF_SIZE] == image[profile.CF_TABLE:profile.CF_TABLE + profile.CF_SIZE]
    assert unpack("<I", image[meta + profile.CF_SIZE:meta + profile.CF_SIZE + 4])[0] == syms["CheckPlugin"]
    for search in (0, 1):
        write(frame + 0x14B0, bytes([search]))
        put(C, 0)
        put(SI, 0)
        for group in range(7):
            if search and group == 4:
                continue
            run(base + 0x154FAE, base + 0x155015, 0x10F000)
            assert word(frame + 0x1958) == group
            pos = word(frame + 0x8B0)
            pages = bytes(read(pos, word(frame + 0x8B8) - pos))
            if group == 4:
                assert pages == bytes([16, 16])
            else:
                entry = sym("NativeCategories") + (group - int(group > 4)) * 0x40
                assert pages == read(word(entry + 48), word(entry + 56))
            run(base + 0x15501B, base + 0x155037, 0x10F000)
            put(C, frame + 0x8B0)
            site(0x1550EB, "MakeString" if group == 4 else "NativeHeading")
            if group == 4:
                assert read(reg(D), reg(R8)) == b"CordPlus"
            put(C, word(frame + 0x1768))
            put(SI, word(frame + 0x1760))
        assert reg(SI) == 0x180
    write(frame + 0x14B0, b"\0")
    host, ctx, capture, win = 0x139000, 0x13A000, 0x13B000, 0x13C000
    for group, page_number, tag in [
        (4, 16, 1), (4, 16, 2), (2, 15, 0), (4, 16, 2), (2, 16, 0),
        (4, 16, 1), (4, 16, 1), (1, 26, 0),
    ]:
        write(frame + 0x1958, pack("<Q", group))
        write(frame + 0x1778, pack("<Q", 0x150000))
        write(frame + 0x14E8, pack("<Q", 0x150000 + int(tag == 2)))
        write(frame + 0x19FF, bytes([page_number]))
        title = b"Settings" if tag == 2 else b"Plugins"
        for addr in [0x15547C, 0x155509, 0x1556A7]:
            put(D, page_number)
            site(addr, "MakeString" if tag else "NativeTitle")
            if tag:
                assert read(reg(D), reg(R8)) == title
        put(A, page_number)
        put(C, base + 0x130AFF9C)
        site(0x15551D, "SetRowIcon")
        original = int.from_bytes(read(base + 0x130AFF9C + 2 * page_number, 2), "little")
        assert reg(SI) & 65535 == {1: 0x17E, 2: 0x22A}.get(tag, original)
        run(base + 0x15559F, base + 0x1555A8, 0x10F000)
        site(0x15594A, "DoneSubnav" if tag else "BeginSubnav")
        click_sidebar_row(host, capture, page_number, tag)
        if page_number in (15, 16):
            verify_page_body(host, tag, ctx, win)
        put(D, page_number)
        site(0x7EC4F6A, "MakeString" if tag else "NativeTitle")
        if tag:
            assert read(reg(D), reg(R8)) == title
        elif page_number == 26:
            put(R14, host)
            run(base + 0x129031, base + 0x1290DE, 0x10F000)
        for row in (0, 1, 2):
            write(frame + 0x1958, pack("<Q", 4 if row else 2))
            write(frame + 0x14E8, pack("<Q", 0x150000 + int(row == 2)))
            put(A, page_number)
            site(0x1551C5, "DrawRow")
            assert (read(frame + 0x19C0, 1)[0] == 16) == (page_number == 16 and row == tag)
    print("OK  101652 native groups, search, clicks, both pages, selection, original routes and callback table")


def verify_composer():
    disabled = sym("Plugins") + 130
    write(sym("Flags"), bytes([1, 1]))
    for mask in range(8):
        write(disabled + 5, bytes(int(not mask & bit) for bit in (1, 2, 4)))
        for kind, bit in ((1, 1), (18, 1), (3, 2), (0, 4), (None, 0)):
            write(0x127000, pack("<Q", int(kind is not None)))
            write(0x1270BC, pack("<H", kind or 0))
            for addr in (0x722BB05, 0xC92ACAD):
                put(C, 0x126000)
                put(D, 0x126100)
                put(R8, 177)
                put(R9, 0x126200)
                site(addr)
                sent = [v for v in calls if v[0] == "ComposerTyping"]
                assert bool(sent) == (mask != 7 and not mask & bit)
                if sent:
                    assert sent[0][1:] == (0x126000, 0x126100, 177, 0x126200)
    for mask in range(4):
        write(disabled + 8, bytes(int(not mask & bit) for bit in (1, 2)))
        for relationship, bit in ((1, 1), (0, 2), (2, 2)):
            write(0x127100, pack("<Q", relationship))
            for original in (0, 1):
                write(0x121030, bytes([original]))
                put(R14, 0x121000)
                put(SI, 0x126000)
                site(0x723CB6E, "ReplyContinue")
                assert read(frame + 0x28, 1)[0] == (original and not mask & bit)
                assert read(0x121030, 1)[0] == original
    write(disabled + 5, bytes(5))
    print("OK  101652 all eight typing filters, four reply filters and native defaults")


def verify_badges(image, user):
    shared, owner, slot = 0x103200, user + 88, 12345
    services.update({0x102020: "Clock", 0x102030: "Hash", 0x102040: "Resolver"})
    badges = sym("Badges")
    write(badges, pack("<6Q4B", shared, 0, 0x102020, 0x102030, 1, 0, 1, 1, 1, 0))
    write(frame - 0x58, pack("<QQ", 1, owner))
    write(frame - 0x58 + 0x180, b"\1")
    put(DI, 0x135000)
    site(0x11EDD43A, "AccountContinue")
    assert word(shared) == owner and word(shared + 16) == 1
    digest = hashlib.sha256(b"CordPlus" + pack("<QQ", user, slot)).digest()[:16]
    write(shared + 24, pack("<4Q", 2, word(shared + 8), slot, 1))
    write(shared + 80, digest + pack("<Q", 6000))
    large, small = [b"features_ui/conjure/conjure-wand-sparkle-" + name + b".svg"
                    for name in (b"large", b"small")]
    for path in (large, small):
        assert image.find(path, 0, profile.END_OF_SECTIONS) >= 0
    write(frame + 0x2B0, pack("<Q", 0x132040))
    write(0x132000, pack("<Q", user))
    write(frame + 0x628, pack("<Q", 0x132000))
    write(0x132200, pack("<Q", user))
    for rva, _, name in profile.WIDGETS:
        if name not in ("DirectRow", "Member", "AlternateMember", "ProfileBanner",
                        "ProfileRow", "ChatTime", "AlternateChatTime"):
            continue
        put(C, 0x134000)
        put(D, 0x135000)
        put(R8, 0x136000)
        put(R12, 0x130000)
        write(0x1372E8, pack("<3Q", 1, 0x138000, 0))
        site(rva)
        paths = [v[-1] for v in calls if v[0] == "SvgAny"]
        colors = [v[2] & 0xFFFFFFFF for v in calls if v[0] == "Color"]
        if name.endswith("ChatTime"):
            assert [v[0] for v in calls if v[0] != "NewTimeRow"] == ["AddBadge", "AddTime"]
            assert not paths and not word(0x1372F8)
            continue
        if name == "ProfileRow":
            assert paths == [b"icons/Screen.svg"] and not word(0x1372F8)
            continue
        if name == "ProfileBanner":
            assert paths == [large] * 5 + [small] * 5
            assert colors.count(0x20152299) == 8
            assert "DivHover" in [v[0] for v in calls]
        elif name == "DirectRow":
            assert paths == [b"icons/Screen.svg", large, small]
        else:
            assert paths == [large, small] and [v[0] for v in calls[-2:]] == ["AddHost", "WrapMemberName"]
        assert colors.count(0xFF7151FF) == 2
        assert word(0x1372F8) == 1 and word(0x138000) == 0x104000
        assert word(word(0x138008) + 40) == sym("CheckPlugin")
    write(0x108000, pack("<4Q", 0x107200, 2, 0x107000, 0x107100))
    write(0x107110, pack("<Q", 8))
    write(0x107128, pack("<Q", 0x102040))
    for _ in range(2):
        put(BX, 0x108000)
        put(DI, 777)
        site(0xA5D71)
    assert word(0x107000) == word(0x107200) == 1
    put(C, 0x104010)
    put(R8, 0x106000)
    put(R9, 0x105000)
    write(0x1055F0, b"\1")
    write(sym("ShowPlugins"), b"\0")
    run(sym("CheckPlugin"))
    assert [v[0] for v in calls] == ["Resolver", "DeferSettings", "ReleaseField"]
    assert read(sym("ShowPlugins"), 1) == b"\2" and read(0x1055F0, 1) == b"\0"
    for visible, expiry in [(False, 6000), (True, 4999)]:
        write(badges + 48, bytes([visible]))
        write(shared + 96, pack("<Q", expiry))
        put(C, 0x134000)
        site(0x18B0254)
        assert [v[-1] for v in calls if v[0] == "SvgAny"] == [b"icons/Screen.svg"]
    print("OK  101652 DM, all member rows, profile sparkles, Settings link, expiry and device-only chat")


def verify_logger(msg):
    bar, context, pane = 0x14A000, 0x14B000, 0x14C000
    write(context, pack("<Q", pane))
    write(pane, pack("<QQ", 1, 777))
    write(frame + 0x2CD0, pack("<Q", 0x142000))
    put(C, 0x14D000)
    put(D, 0x14D100)
    site(0x71832F4)
    assert word(0x14D000) == 2 and not calls
    write(frame + 0x2CD0, bytes(8))
    site(0x71832F4)
    assert calls[0][0] == "NativeReactions"
    for value in (msg, msg + 1):
        kept = value == msg
        # Both menus receive the inner message, without the 16-byte Rc header.
        owner, inner = 0x14E000, 0x14F000
        write(inner + 0x1E8, pack("<Q", value))
        write(owner + 0x70, pack("<Q", inner))
        for off, ptr in ((0x1010, inner), (0x1078, owner), (0x1080, context), (0x298, owner)):
            write(frame + off, pack("<Q", ptr))
        put(BX, 1)
        site(0x6DBE37A, "EmptyQuickMenu" if kept else "QuickMenu")
        if not kept:
            assert reg(A) & 255 == 1
        put(BX, 0)
        site(0x6DBE37A, "EmptyQuickMenu")
        for selected in (False, True):
            write(owner, bytes(8) if selected else b"\xff" * 8)
            put(A, owner)
            put(R12, 0x150000)
            write(frame + 0x1038, pack("<QQQ", 2, 0x151000, int(selected)))
            site(0x6DBEEA8, "FinishMenu" if kept else "SelectionSearch" if selected else "BuildMenu")
            if kept:
                assert reg(R13) == 0x150000
                assert [v[0] for v in calls] == [
                    "MenuCommandItem", "MenuItemId", "MenuItemIcon", "PushMenuItem", "PushMenuGroup"]
                assert calls[0][2] == context and calls[0][4] == (msg | 1 << 63)
                assert calls[2][3] & 65535 == 0x288
                assert word(frame + 0x1048) == int(selected) + 1
            else:
                assert reg(A) == owner and not calls
        before = b"\1" * 56 + pack("<Q", value) + b"\1" * 48
        write(bar, before)
        put(C, bar)
        put(D, 0x140000)
        put(R8, 1)
        site(0x718C69B)
        assert calls[0][0] == "NativeActions" and read(bar, len(before)) == before
        view = calls[0][-1]
        if kept:
            assert not any(view[i] for i in [16, 40, 48, 49, 50, 51, 53, *range(68, 74), 76, 97])
            assert view[52] == 1 and view[105] == 2
        else:
            assert view == before
        write(0x14D000, pack("<Q", bar))
        put(SI, 0x14D000)
        put(DI, 0x14D100)
        site(0x80146BD, "TrashTitleReady" if kept else "TranslateTrash")
        if kept:
            assert string_at(frame - 0x38) == b"Remove from cache"
        else:
            assert word(0x10F020) == 0x14D100

        for action in (0, 15):
            put(C, action)
            put(D, context)
            put(R8, value)
            site(0x6CB9364)
            if not kept:
                assert calls[0][0] == "NativeClick"
            elif action == 15:
                confirm_local_removal(msg)
            else:
                assert not calls
        for tagged in (False, True):
            put(C, context)
            put(D, 7)
            put(R8, value | (int(tagged) << 63))
            put(R9, 1)
            run(base + 0x6FBD784, end if kept or tagged else sym("CommandBody"))
            if tagged and kept:
                confirm_local_removal(msg)
            else:
                assert not calls
                if not kept and not tagged:
                    assert (reg(C), reg(D) & 255, reg(R8), reg(R9) & 255) == (context, 7, value, 1)

    for nested in (True, False):
        parent = 0x118000 if nested else frame
        write(frame + 0x840, pack("<QQ", parent, sym("NestedMediaCaller")))
        write(parent + 0x2F0, pack("<QQ", 0x119000, sym("RowCaller")))
        write(0x119010, pack("<QQ", 0x11A000, sym("RowWrapper")))
        write(0x119088, pack("<Q", sym("RowDispatch")))
        for value, held, hover, timeline, row in (
            (msg, 0, 0, 1, bar), (msg, 1, 0, 1, bar), (msg, 0, 1, 1, bar),
            (msg, 0, 1, 0, bar), (msg + 1, 0, 0, 1, bar), (msg, 0, 0, 1, 0),
        ):
            write(parent + 0x1F8, pack("<Q", value))
            write(parent + 0x236, bytes([held]))
            write(0x1190D8, pack("<Q", sym("TimelineRowCaller") if timeline else 0))
            write(0x11E230, bytes([hover]))
            write(0x152000, bytes(0x1000))
            put(A, row)
            if nested:
                site(0x718674C, "MediaReady")
                assert reg(D) == reg(A)
            else:
                site(0x718B8CD, "AlternateReady")
                assert read(frame + 0xF8, 1)[0] == bool(row)
            gray = row and value == msg and not held and not (hover and timeline)
            assert read(0x152AB3, 1)[0] == bool(gray)
            assert reg(A) == (0x152000 if gray else row)
    print("OK  101652 copy selection, reactions, local trash, stale clicks and both media layouts")


def confirm_local_removal(msg):
    assert [v[0] for v in calls] == ["AcquireClient", "RemoveLocal", "ReleaseClient"]
    assert calls[1][2:4] == (777, msg) and calls[1][1] == calls[2][1]


def string_at(ptr):
    return bytes(read(word(ptr + 8), word(ptr + 16)))


def verify(image):
    verify_switch(image, release=True, modern=True)
    start = profile.END_OF_SECTIONS
    assert image[start:start + len(code)] == code
    for rva, raw, name in profile.WIDGETS:
        page(image, rva)
        page(image, rva + len(raw) // 2)
        assert rva + 5 + unpack("<i", read(base + rva + 1, 4))[0] == syms[name]
    for rva in profile.SETTINGS.values():
        if rva < profile.TEXT_END:
            page(image, rva)
            page(image, rva + 64)
    vm.mem_map(sym("__security_cookie") & ~4095, 4096)
    vm.hook_add(UC_HOOK_CODE, external)
    write(sym("Plugins"), b"\1")
    verify_navigation(image)
    write(0x121028, pack("<QBB", 128888888888888888, 1, 73))
    put(R14, 0x121000)
    for enabled in (0, 1):
        write(sym("Flags"), bytes([enabled, enabled]))
        site(0x723CB6E, "ReplyContinue")
        assert read(frame + 0x28, 1)[0] == 1 - enabled and reg(R14) == 0x121000, (enabled, calls, reg(R14))
        for p in (0x722BB05, 0xC92ACAD):
            put(R8, 177)
            site(p)
            assert len(calls) == 1 - enabled
            if calls:
                assert calls[0][0] == "ComposerTyping" and calls[0][3] == 177
        write(sym("ClockSeconds"), bytes([enabled]))
        write(0x10F020, b"\1")
        for p in (0x718F0D2, 0x718F1C6, 0x718F239):
            site(p)
            assert calls[-1][0] == ("FormatTimestamp" if enabled else
                "NativeCalendar" if p == 0x718F0D2 else "NativeClock")
        write(sym("WheelZoom"), bytes([enabled]))
        put(DI, 0x122000)
        put(R13, 0x124000)
        put(R12, 0x124008)
        put(R15, 0x124010)
        write(0x122218, pack("<QQ", 0x123000, 1))
        write(0x1224F8, pack("<f", 1.0))
        write(0x1232EB, b"\1")
        write(0x1232F2, b"\3")
        write(0x124008, pack("<f", 120))
        site(0x66F359B, "ZoomAtCursor" if enabled else "PanViewer")
        write(0x1224B8, pack("<Q", 1))
        site(0x66F359B, "PanViewer")
        write(0x1224B8, bytes(8))
        put(C, 0x123000)
        put(X0, 0x40000000)
        run(base + 0x670689B)
        assert reg(X0) & 0xFFFFFFFF == (0x41000000 if enabled else 0x40000000)
    print("OK  101652 both typing paths, reply, clock, calendar, zoom and empty gallery")
    verify_composer()
    user = 128888888888888888
    put(SI, 0x130000)
    write(0x130000, pack("<QQ", 1, user))
    write(0x13006D, bytes([0, 0, 3, 3, 3, 3]))
    site(0xB348916, "PresenceContinue")
    write(sym("Indicators"), b"\1")
    write(frame + 0x1608, pack("<Q", 0x130000))
    write(0x130088, b"\1")
    put(R12, 0x130000)
    write(0x1322E8, pack("<Q", user))
    for p in (0x18B0254, 0x13E13D6):
        put(C, 0x134000)
        site(p)
        assert [c[0] for c in calls] == ["AddName", "DivNew", "Flex", "DivStyle", "DivStyle", "Color",
                                         "SvgAny", "PushChild", "AddDiv"], [c[0] for c in calls]
        assert calls[6][-1] == b"icons/Screen.svg"
    for rva, _, name in profile.WIDGETS:
        if name in ("Member", "AlternateMember"):
            write(frame + (0x6B8 if name == "Member" else 0x6C8), pack("<Q", user))
            site(rva)
            assert [c[0] for c in calls] == ["AddBadge", "WrapMemberName"]
    for p, fn in [(0xD68F8B2, "RenderScene"), (0xD670D59, "GeneralQuads"),
                  (0xD6B7A8D, "DrawQuads"), (0xD6B887E, "DrawQuads")]:
        put(C, 0x136000)
        site(p)
        assert calls[-1][0] == fn
    print("OK  101652 presence, DM, profile, member rows and native background dispatch")
    for index, glyph in enumerate((544, 413, 321, 318)):
        states = [3] * 5
        states[index] = 0
        write(0x13006E, bytes(states))
        put(SI, 0x130000)
        site(0xB348916, "PresenceContinue")
        put(C, 0x134000)
        site(0xCF15F2A)
        icons = [unpack("<H", c[-1][24:26])[0] for c in calls if c[0] == "AddBadge"]
        assert icons == [glyph], (index, icons)
    write(0x13006E, bytes([0, 3, 3, 3, 3]))
    put(SI, 0x130000)
    site(0xB348916, "PresenceContinue")
    verify_badges(image, user)
    msg = 789001122334455
    write(sym("Logging"), b"\1")
    write(0x140188, pack("<4Q", 1, 0x141000, 0, 1))
    write(0x141000, pack("<Q", 0x142000))
    write(0x1421F8, pack("<Q", msg))
    write(frame + 0x588, pack("<Q", sym("DeleteCaller")))
    put(C, 0x140000)
    put(D, msg)
    site(0xDA31EA9)
    assert calls[0][0] == "WritableMessage" and reg(A) & 255
    write(frame + 0x8F0, pack("<3Q", 1, 0x144000, 1))
    write(0x144000, pack("<Q", msg))
    write(frame + 0x968, pack("<Q", 777))
    write(0x145000, pack("<3Q", 2, 0x146000, 0))
    put(DI, 0x145000)
    site(0xDC0CE01, "NotificationsDone")
    assert calls[0][0] == "DropIds" and read(0x146000, 24) == pack("<3Q", 27, 777, msg)
    write(frame + 0x1F8, pack("<Q", msg))
    put(D, 0x147000)
    site(0x718B2E4)
    assert word(0x147000) & 0xFFFFFFFF == 1
    put(SI, 0x148000)
    put(R15, 0x142000)
    site(0x6FDD0F9, "TextReady")
    assert read(frame - 0x30, 16) != bytes(16)
    verify_logger(msg)
    verify_history(image, True)
    print("OK  101652 cached deletion, refresh, styling and retained-row actions")


services = {sym(k): k for k in (
    "AllocStart", "AllocBytes", "Occlude", "DivId", "Interactivity", "IntoAny", "RowHost", "AddHost",
    "BannerAny", "MakeLabel", "AddLabel", "Background", "DivHover", "MakeStyle", "NewTimeRow", "AddTime",
    "DeferSettings", "ReleaseField",
    "AcquireClient", "RemoveLocal", "ReleaseClient", "NativeReactions", "NativeActions",
    "MenuCommandItem", "MenuItemId", "MenuItemIcon", "PushMenuItem", "PushMenuGroup",
    "WritableRow", "WritableStyle", "NewRowStyle",
    "DivNew", "Flex", "DivStyle", "Color", "AddDiv",
    "ReadClient", "EndRead", "ChatWorkspace", "WorkspaceClient", "FindChannel", "Relationship",
    "NativeCalendar", "NativeClock", "ComposerTyping", "LocalDay", "FormatTimestamp", "NativeZoomLimit",
    "AddName", "AddBadge", "SvgAny", "PushChild", "WrapMemberName", "RenderScene", "DrawQuads",
    "GeneralQuads", "EraseCached", "WritableMessage", "DropIds", "MessageHighlight", "NativeClick",
)}

if __name__ == "__main__":
    with open(sys.argv[1], "rb") as source, tempfile.TemporaryFile(dir=BUILD) as tmp:
        if "--stock" in sys.argv:
            shutil.copyfileobj(source, tmp)
            with mmap.mmap(tmp.fileno(), 0) as image:
                prepare_image(image, profile, BUILD / "101652")
                verify(image)
        else:
            with mmap.mmap(source.fileno(), 0, access=mmap.ACCESS_READ) as image:
                verify(image)


