"""Replay partial and full Phoenix updates and the shared chat-body append."""

from struct import pack
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED
from unicorn.x86_const import (
    UC_X86_REG_RSP as SP, UC_X86_REG_RIP as IP, UC_X86_REG_RBP as BP,
    UC_X86_REG_RCX as C, UC_X86_REG_RDX as D, UC_X86_REG_RAX as A,
    UC_X86_REG_R8 as R8, UC_X86_REG_R9 as R9,
    UC_X86_REG_RDI as DI, UC_X86_REG_RSI as SI,
    UC_X86_REG_R12 as R12, UC_X86_REG_R13 as R13, UC_X86_REG_R15 as R15,
)
from build_settings import current, legacy, latest


def verify_history(image, modern, newest=False):
    profile = newest if newest else current if modern else legacy
    vm = Uc(UC_ARCH_X86, UC_MODE_64)
    read, write, reg, put = vm.mem_read, vm.mem_write, vm.reg_read, vm.reg_write
    base = 0x140000000
    vm.mem_map(0x100000, 0x60000)
    vm.mem_map(base + profile.UI, profile.STATE + profile.STATE_SIZE - profile.UI)
    size = int.from_bytes(image[0x320:0x324], "little")
    write(base + profile.UI, image[profile.END_OF_SECTIONS:profile.END_OF_SECTIONS + size])
    sym = {name: base + rva for name, rva in profile.SETTINGS.items()}
    cached, inline, body = ((0xDBBD2A0, 0xDC10612, 0x6FDD532) if modern else
                            (0xC6EFE00, 0xC74D1E9, 0x6BAACA8))
    unique, shared = (0xDBBCD33, 0xDBBE561) if modern else (0xC6EF893, 0xC6F10C1)
    guard, alloc = (0x1300, 0x75653B0) if modern else (0x1320, 0x63E4100)
    if newest:
        # Updated messages from both reducers pass through the same clone.
        sites = {name: rva for rva, _, name in profile.WIDGETS}
        cached = inline = sites["CachedEdit"]
        body, unique, shared = sites["EditedBody"], sites["ReplaceEdit"], sites["SharedEdit"]
        guard, alloc = profile.SETTINGS["AllocStart"], profile.SETTINGS["AllocBytes"]
    services = {sym[key]: key for key in (
        "memcpy", "DivNew", "Flex", "DivStyle", "Color", "AddLabel",
        "IntoAny", "RowHost", "AddHost", "AddTime", "__security_check_cookie",
    )}
    services.update({base + guard: "guard", base + alloc: "alloc", 0x100100: "kernel",
                     0x100200: "resolve", 0x100300: "local"})
    services[base + (0xF798F83 if profile.VERSION == "2.0.102170" else 0xF786183 if newest else 0x4081C87 if modern else 0x83ED054)] = "allocate_arc"
    services[base + (0x1E5B60 if newest else 0x6DB80 if modern else 0x17F6D0)] = "drop_string"
    message, arc, update, frame = 0x120010, 0x121000, 0x122000, 0x110000
    parent, content = 0x123000, 0x124000
    seen = []

    def word(address):
        return int.from_bytes(read(address, 8), "little")

    def page(_, kind, address, *args):
        pos = (address - base) & ~4095
        assert 0 < pos < profile.UI, hex(address)
        vm.mem_map(base + pos, 4096)
        write(base + pos, image[pos - 3072:pos + 1024])
        for key, target in (("Module", 0x100100), ("Symbol", 0x100200)):
            if (sym[key] & ~4095) == base + pos:
                write(sym[key], pack("<Q", target))
        return True

    def external(_, address, *args):
        name = services.get(address)
        if not name:
            return
        c, d, length = reg(C), reg(D), reg(R8)
        result = c
        if name == "kernel":
            result = 42
        elif name == "resolve":
            assert c == 42 and bytes(read(d, 24)) == b"FileTimeToLocalFileTime\0"
            result = 0x100300
        elif name == "local":
            # UTC+1, including a midnight rollover.
            assert word(c) == (expected_micros + 11_644_473_600_000_000) * 10
            write(d, pack("<Q", word(c) + 3600 * 10_000_000))
            result = 1
        elif name == "alloc":
            result = 0x130000 if d == 1 else 0x150000
        elif name == "allocate_arc":
            result = 0x150000
            write(result, pack("<2Q", 1, 1))
            put(D, d)
        elif name == "memcpy":
            write(c, bytes(read(d, length)))
        elif name == "DivStyle":
            result = 0x138000
        elif name == "Color":
            assert d == 0x9699A4FF
            write(c, b"gray" * 4)
        elif name == "AddLabel":
            # The real Phoenix MakeLabel and MakeStyle ran on the test CPU.
            style = length + 0x10
            assert read(style + 0xCC, 1) == b"\1"
            assert read(style + 0x88, 20) == pack("<I", 1) + b"gray" * 4
            value = length + 0x2E0
            tag = read(value, 1)[0]
            assert tag < 24 or tag == 25
            seen.append(bytes(read(value + 1, tag) if tag < 24 else
                              read(word(value + 8) + 16, word(value + 16))))
        elif name == "RowHost":
            assert bytes(read(d, length)) == b"cordplus-edits" and reg(R9)
        elif name == "AddHost":
            assert c == parent and seen
            seen.append("history")
            result = parent + 8
        elif name == "AddTime":
            assert c == parent + (8 if seen else 0) and d == content
            seen.append("body")
            result = 0xABC
        elif name == "__security_check_cookie":
            result = reg(A)
        put(A, result)
        put(IP, word(reg(SP)))
        put(SP, reg(SP) + 8)

    vm.hook_add(UC_HOOK_MEM_UNMAPPED, page)
    vm.hook_add(UC_HOOK_CODE, external)

    def run(site):
        put(SP, 0x10F000)
        put(BP, frame)
        vm.emu_start(base + site, base + site + 5, count=100000)
        assert reg(IP) == base + site + 5 and reg(SP) == 0x10F000

    msg = 1450064588400154673
    # Match the optional timestamp the chat formatter decodes with btc ..., 63.
    decode = 0x7F87861 if newest else 0x718FA71 if modern else 0x6D6D768
    assert image[decode - 0xC00:decode - 0xC00 + 5] == bytes.fromhex(
        "480fbaf93f" if modern else "480fbaf83f")
    # Phoenix stores tagged Unix microseconds, including sub-millisecond
    # precision. The chat formatter's first division by 1000 yields millis.
    minute = 60_000_000
    stamp = (1 << 63) | ((20_000 * 1440 + 23 * 60 + 9) * minute + 16_720)
    original = "Cześć 👋\n**tekst**".encode()

    expected_micros = 0

    def edit(site, before, after, when, previous=0):
        nonlocal expected_micros
        expected_micros = when & ((1 << 63) - 1)
        write(arc, pack("<2Q", 2, 1))
        write(arc + 16, before)
        write(message + 0x1D8, pack("<7Q", arc, len(before), msg, 77, 0, stamp - 1000, previous))
        put(R12, message - 16)
        put(R13, 16)
        # Start before the clone. Let Phoenix choose the source registers,
        # release its old Arc and install the new one and its timestamp.
        if site == cached:
            start, end = (0xDBBD250, 0xDBBD332) if modern else (0xC6EFDB0, 0xC6EFE92)
            if newest:
                start, end = cached - 0x50, cached + 0x92
            source = update + 0xB0
            put(C, message)
            put(D, update)
            put(SP, 0x10F008)
        else:
            start, end = (0xDC105E8, 0xDC107E3) if modern else (0xC74D1BF, 0xC74D3BA)
            source = frame + (0x1170 if modern else 0x1178)
            write(source + 24, b"\xff" * 8)  # No embeds or attachment update.
            write(source + 48, b"\xff" * 8)
            put(BP, frame)
            put(SP, frame - 0x80)
        write(source, pack("<3Q", len(after), 0x140000, len(after)))
        write(source + 0xD0, pack("<Q", when))
        write(0x140000, after)
        vm.emu_start(base + start, base + end, count=100000)
        assert reg(IP) == base + end and word(arc) == 1
        assert word(message + 0x1E0) == len(after) and word(message + 0x208) == (when or previous)
        assert read(word(message + 0x1D8) + 16, len(after)) == after
        write(arc + 16, b"x" * len(before))  # Drop the old snapshot.

    def replace(site, before, after, when, previous=0, key=msg, channel=77):
        nonlocal expected_micros
        expected_micros = when & ((1 << 63) - 1)
        write(arc + 16, before)
        write(message + 0x1D8, pack("<7Q", arc, len(before), msg, 77, 0, stamp - 1000, previous))
        put(DI, 0)
        put(SI, 0)
        if site == shared:
            put(SI, message - 16)
            source, dest, start = update, frame - 0x50, site - 0x27
            write(frame + 0x278, pack("<Q", source))
        else:
            put(DI, message)
            source, dest, start = frame + 0x250, frame - 0x60, site - 0x2D
        write(0x140010, after)
        write(source + 0x1D8, pack("<7Q", 0x140000, len(after), key, channel, 0, stamp - 1000, when))
        put(BP, frame)
        put(SP, frame - 0x80)
        vm.emu_start(base + start, base + site + 5, count=100000)
        assert reg(IP) == base + site + 5 and reg(SP) == frame - 0x80
        assert reg(A) == dest and read(dest, 0x2B0) == read(source, 0x2B0)
        write(arc + 16, b"x" * len(before))

    def render(*lines, key=msg):
        seen.clear()
        write(message + 0x1E8, pack("<Q", key))
        put(R13 if newest else R15, message - 16)
        put(C, parent)
        put(D, content)
        run(body)
        assert seen == [*lines, *(["history"] if lines else []), "body"], seen
        assert reg(A) == 0xABC

    edit(cached, original, b"B", stamp)
    replace(shared, original, b"B", stamp)
    write(sym["HistoryOn"], b"\1")
    replace(unique, original, b"B", stamp, key=msg + 1)
    replace(shared, original, b"B", stamp, channel=78)
    replace(unique, original, original, stamp)
    edit(cached, original, original, stamp)
    edit(cached, original, b"B", 0)
    edit(cached, original, b"B", (1 << 63) | 253_402_300_800_000_000)
    edit(inline, original, b"B", stamp, stamp + 1)
    render()
    edit(cached, original, b"B", stamp)
    edit(inline, original, b"B", stamp)
    first = original + b" - edited 00:09"
    render(first)
    render(key=msg + 1)
    edit(inline, b"B", b"C", stamp + minute, stamp)
    second = b"B - edited 00:10"
    render(first, second)
    account = sym["Plugins"] + 144
    write(account, pack("<Q", 123456789123456789))
    render()
    write(account, bytes(8))
    write(sym["HistoryOn"], b"\0")
    edit(inline, b"C", b"D", stamp + 2 * minute)
    render()
    write(sym["HistoryOn"], b"\1")
    render(first, second)
    write(sym["History"] + 4, pack("<I", 8 * 1024 * 1024))
    edit(cached, b"D", b"E", stamp + 3 * minute)
    render(first, second)
    write(sym["History"], bytes(0x810000))  # New process, same preferences.
    render()
    # Deliver cache updates to a signed-in viewer without opening a composer
    # or sending anything locally. Copies may arrive via either cache path.
    write(account, pack("<Q", 123456789123456789))
    replace(shared, original, b"B", stamp)
    render(first)
    replace(unique, original, b"B", stamp)
    edit(cached, original, b"B", stamp)
    # Distinct edits in the same millisecond must survive deduplication.
    replace(unique, b"B", b"C", stamp + 1, stamp)
    render(first, b"B - edited 00:09")
    write(account, pack("<Q", 987654321987654321))
    render()
    print("OK ", profile.VERSION, "EditHistory, partial and full updates, duplicates, UTF-8, local time, order and restart")
