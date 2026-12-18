"""Message cache, styling and local actions on synthetic rows."""

import struct
from unicorn.x86_const import (
    UC_X86_REG_RBP as BP,
    UC_X86_REG_RCX as C,
    UC_X86_REG_RDX as D,
    UC_X86_REG_R8 as R8,
    UC_X86_REG_R9 as R9,
    UC_X86_REG_RAX as A,
    UC_X86_REG_R12 as R12,
    UC_X86_REG_R13 as R13,
    UC_X86_REG_R15 as R15,
    UC_X86_REG_RBX as B,
    UC_X86_REG_RSI as SI,
    UC_X86_REG_RDI as DI,
)


def check_text(vm, sp, view, number):
    vm.put(BP, sp + 0x80)
    vm.write(view + 0x1F8, struct.pack("<Q", number))
    vm.put(R15, view)
    vm.put(SI, view + 0x300)
    original = struct.pack("<4f", 0.5, 0.25, 0.75, 1)
    vm.write(vm.reg(SI), original)
    vm.invoke(0x6BAA90A, vm.base + vm.symbols["TextReady"], sp)
    expected = vm.read(vm.stripe + 0x568, 16) if vm.retained else original
    assert vm.read(vm.reg(BP) + 0x20, 16) == expected
    assert vm.read(view + 0x300, 16) == original


def check_media(vm, sp, number):
    for site, resume, result in [(0x6D71445, "MediaReady", D), (0x6D6EFAB, "AlternateReady", R12)]:
        for hover, held in ((0, 0), (1, 0), (0, 1), (1, 1)):
            media = vm.row(vm.time_row)
            vm.write(media + 0xB8, struct.pack("<Q", media + 0x400))
            vm.write(media + 0x400, struct.pack("<QQ", 1, 1))
            vm.write(media + 0x6C3, bytes(1))
            vm.write(vm.reg(BP) + 0x868, struct.pack("<Q", number))
            vm.write(vm.reg(BP) + 0x88F, bytes([held]))
            outer = 0x108000
            vm.write(
                vm.reg(BP) + 0x990, struct.pack("<QQ", outer, vm.base + vm.symbols["TimelineRowCaller"])
            )
            vm.write(outer + 0x4748, bytes([hover]))
            vm.put(A, media)
            vm.invoke(site, vm.base + vm.symbols[resume], sp)
            assert vm.reg(result) == media
            assert vm.read(media + 0x6C3, 1) == bytes([vm.retained and not (hover or held)])
        vm.put(A, 0)
        vm.invoke(site, vm.base + vm.symbols[resume], sp)
        assert vm.reg(result) == 0


def check_reactions(vm, sp, view):
    vm.events.clear()
    vm.write(vm.reg(BP) + 0x2C60, struct.pack("<Q", view))
    vm.put(C, view + 0x400)
    vm.put(D, view + 0x500)
    vm.invoke(0x6952172, vm.base + 0x6952177, sp)
    assert vm.reg(A) == view + 0x400
    if vm.retained:
        assert vm.events == [] and vm.word(vm.reg(A)) == 2
    else:
        assert vm.events == ["reactions"]


def check_context_menu(vm, sp, view, context, number, selected):
    vm.write(vm.reg(BP) + 0x1040, struct.pack("<Q", view + 0x10))
    vm.write(vm.reg(BP) + 0x1058, struct.pack("<Q", context))
    vm.write(vm.reg(BP) + 0x280, struct.pack("<Q", context))
    vm.write(context + 0x70, struct.pack("<Q", view + 0x10))
    vm.write(context + 0x88, struct.pack("<Q", number))
    for enabled in (0, 1):
        vm.put(R12, enabled)
        path = "QuickMenu" if enabled and not vm.retained else "EmptyQuickMenu"
        vm.invoke(0x6D81324, vm.base + vm.symbols[path], sp)
    vm.invoke(0x6D81C9A, vm.base + vm.symbols["MessageOptions" if vm.retained else "SelectionSearch"], sp)
    if not vm.retained:
        assert vm.reg(C) == context
    groups = vm.reg(BP) + 0xF80
    # With selected text Phoenix has already appended its Copy group.
    vm.write(groups, struct.pack("<QQQ", 2, 0x11F500, 1) if selected else struct.pack("<QQQ", 0, 8, 0))
    if selected:
        vm.write(0x11F500, struct.pack("<QQQ", 1, 0x11F540, 1))
        vm.write(0x11F540, bytes(0x210))
        vm.write(0x11F540 + 0xB0, struct.pack("<QQQ", 24, 0x11F780, 4))
        vm.write(0x11F780, b"Copy")
    vm.write(vm.reg(BP) + 0xFD8, struct.pack("<Q", 0x11FF00))
    vm.write(vm.reg(BP) + 0x1068, struct.pack("<Q", 0x11F000))
    # Execute Phoenix's flattening pass, including the separator when
    # Copy is present. A raw MenuItem in the outer vector is invalid.
    vm.invoke(0x6D81E8E, vm.base + (0x6D83FFD if vm.retained else vm.symbols["BuildMenu"]), sp)
    assert vm.word(groups + 16) == int(vm.retained) + int(selected)
    if vm.retained:
        group = vm.word(groups + 8) + 24 * int(selected)
        assert vm.word(group + 8) == 0x11F200 and vm.word(group + 16) == 1
        assert vm.word(0x11FF10) == (3 if selected else 1)
        entry = vm.word(0x11FF08)
        if selected:
            assert vm.read(vm.word(entry + 0xB8), 4) == b"Copy" and vm.word(entry + 0x210) == 4
            entry += 2 * 0x210
        kind, ptr, size = struct.unpack("<QQQ", vm.read(entry + 0xB0, 24))
        assert kind == 24 and vm.read(ptr, size) == b"Remove from cache"
        assert vm.read(entry + 0x1E8, 2) == struct.pack("<H", 0x281)
        captured = vm.word(vm.word(entry + 0x10) + 0x50)
        assert captured == number | (1 << 63)
        return captured
    else:
        assert vm.reg(DI) == vm.reg(BP) + 0x368 and vm.reg(R13) == 4


def check_toolbar(vm, sp, view, number):
    vm.events.clear()
    bar = bytearray([1] * 0x70)
    struct.pack_into("<Q", bar, 0x38, number)
    bar[0x34] = 0
    vm.write(view + 0x600, bytes(bar))
    vm.put(C, view + 0x600)
    vm.put(D, view)
    vm.put(R8, 7)
    vm.invoke(0x6D71CFE, vm.base + (0xA11FFEF if vm.retained else 0x6D71D03), sp)
    assert vm.reg(A) == vm.name_row and vm.read(view + 0x600, 0x70) == bar
    if vm.retained:
        for offset, size in [(0x10, 8), (0x28, 8), (0x30, 6), (0x44, 6), (0x4C, 1), (0x61, 1)]:
            bar[offset : offset + size] = bytes(size)
        bar[0x34], bar[0x69] = 1, 2
        assert vm.contents(vm.name_row) == [vm.column]
        assert vm.events == [("bar", bar, view, 7), ("button", number, 0x281, 15, b"Remove from cache")]
        vm.put(BP, sp + 0x80)
    else:
        assert vm.events == [("bar", bar, view, 7)]
        vm.put(DI, view + 0x700)
        vm.write(vm.reg(DI), struct.pack("<Q", view + 0x600))
        vm.invoke(0x74F430A, vm.base + vm.symbols["TranslateTrash"], sp)
        assert vm.word(sp + 0x20) == vm.reg(B)


def check_actions(vm, sp, context, number):
    for action in range(16):
        vm.events.clear()
        vm.put(C, context)
        vm.put(D, action)
        vm.put(R8, number)
        vm.put(R9, 1)
        vm.invoke(0x6D32B39, vm.base + 0x6D32B3E, sp)
        assert vm.events == ([] if vm.retained else [("command", context, action, number, 1)])
        if action != 15 or not vm.retained:
            vm.events.clear()
            vm.put(C, action)
            vm.put(D, context)
            vm.put(R8, number)
            vm.invoke(0x685DEA1, vm.base + 0x685DEA6, sp)
            assert vm.events == ([] if vm.retained else [("click", action, context, number)])


def verify_message_logger(vm):
    # Use the actual Phoenix delete call, wrapped deque, notification tail and
    # Leyline highlight. Only the test owns this data and the preallocated rows.
    vm.cache, slots, ids, queue, records = 0x110000, 0x111000, 0x112000, 0x113000, 0x114000
    vm.stripe, view, vm.channel = 0x11D000, 0x11E000, 123456789012345678
    first, second, missing = vm.channel + 1, vm.channel + 2, vm.channel + 3
    vm.write(vm.cache, bytes(0x300))
    vm.write(vm.cache + 0x178, struct.pack("<4Q", 4, slots, 3, 2))
    for pos, msg, number in [(3, 0x115000, first), (0, 0x116000, second)]:
        vm.write(slots + 16 * pos, struct.pack("<QQ", msg, 0))
        vm.write(msg, struct.pack("<QQ", 1, 1))
        vm.write(msg + 0x1F8, struct.pack("<Q", number))
    sp = 0x10E000

    def remove(number):
        vm.put(BP, sp + 0x80)
        vm.write(vm.reg(BP) + 0x968, struct.pack("<Q", vm.cache))
        vm.write(ids, struct.pack("<Q", number))
        vm.put(R12, ids)
        vm.invoke(0xC746A20, vm.base + 0xC746A3A, sp)

    def publish(*numbers):
        vm.events.clear()
        vm.put(BP, sp + 0x80)
        vm.put(DI, queue)
        vm.put(SI, 0)
        vm.write(queue, struct.pack("<QQQ", 1, records, 0))
        vm.write(ids, struct.pack("<" + "Q" * len(numbers), *numbers))
        vm.write(vm.reg(BP) + 0x8E0, struct.pack("<QQQ", 4, ids, len(numbers)))
        vm.write(vm.reg(BP) + 0x948, struct.pack("<Q", vm.channel))
        vm.invoke(0xC749546, vm.base + 0xC7495AF, sp)
        return [
            struct.unpack("<5Q", vm.read(vm.word(queue + 8) + i * 0xA8, 40))
            for i in range(vm.word(queue + 16))
        ]

    def highlight(number, normal=0):
        vm.put(BP, sp + 0x80)
        vm.put(B, view)
        # Use the row builder's actual message ID path, with an unrelated author.
        vm.put(C, view + 0x400)
        vm.write(vm.reg(C) + 0x7D0, struct.pack("<Q", number))
        vm.write(view + 0x200, struct.pack("<Q", first))
        vm.invoke(0x6D6CD27, vm.base + 0x6D6CD35, sp)
        vm.invoke(0x6D6DBFC, vm.base + 0x6D6DC0A, sp)
        vm.write(vm.reg(BP) + 0x2D0, struct.pack("<III", normal, 0x12345678, 0x23456789))
        for element in (vm.name_row, vm.stripe):
            vm.row(element)
            vm.write(element + 0x78, struct.pack("<Q", element + 0x400))
            vm.write(element + 0x400, struct.pack("<QQ", 1, 1))
        vm.put(A, vm.name_row)
        vm.invoke(0x6D6EA20, vm.base + 0x6D6EA32, sp)
        assert vm.reg(A) == vm.name_row
        return struct.unpack("<III", vm.read(vm.reg(BP) + 0x2D0, 12))

    assert highlight(first) == (0, 0x12345678, 0x23456789)
    assert publish(first)[0] == (0x1E, 4, ids, 1, vm.channel)
    vm.toggle("message_logger", 1)
    remove(first)
    assert vm.word(vm.cache + 0x190) == 2 and vm.word(vm.cache + 0x290) == 1
    assert [event[:3] for event in publish(first)] == [(0x1B, vm.channel, first)]
    assert vm.events == [("drop", ids)]
    assert highlight(first) == (1, 0xF23F4300, 0xF23F43FF)
    assert vm.contents(vm.name_row) == [vm.stripe]
    for element, alpha in [(vm.name_row, 0), (vm.stripe, 1)]:
        hue, saturation, lightness, opacity = struct.unpack("<4f", vm.read(element + 0x568, 16))
        assert (
            (hue < 0.02 or hue > 0.98)
            and saturation > 0.7
            and 0.4 < lightness < 0.7
            and abs(opacity - alpha) < 0.001
        )
    assert highlight(second) == (0, 0x12345678, 0x23456789)
    assert highlight(missing, 1) == (1, 0x12345678, 0x23456789)

    # Drive a local confirmation through the client's actual cache helper.
    # It must keep our row even if it runs before the gateway event.
    vm.client, vm.lock, context, vm.pane = 0x11B000, 0x102000, 0x11C000, 0x11C100
    vm.write(vm.client + 0x7B0, struct.pack("<Q", vm.lock))
    vm.write(vm.lock + 0x10, bytes(8))
    vm.write(vm.lock + 0x5840, bytes(8))
    vm.write(context, struct.pack("<Q", vm.pane))
    vm.write(vm.pane, struct.pack("<QQ", 1, vm.channel))
    vm.write(ids, struct.pack("<Q", vm.client))
    vm.put(C, ids)
    vm.put(D, vm.channel)
    vm.put(R8, second)
    vm.events.clear()
    vm.invoke(0xB6FD928, vm.base + vm.symbols["SelfCaller"], sp)
    assert vm.events == [("local", vm.channel, second), ("refresh", vm.channel)]
    assert vm.word(vm.cache + 0x190) == 2 and highlight(second)[0] == 1
    assert publish(second)[0] == (0x1E, 4, ids, 1, vm.channel)

    for number, retained in ((first, True), (second, True), (missing, False)):
        vm.retained = retained
        check_text(vm, sp, view, number)
        check_media(vm, sp, number)
        check_reactions(vm, sp, view)
        captured = check_context_menu(vm, sp, view, context, number, selected=number == second)
        if number == first:
            menu_action = captured
        check_toolbar(vm, sp, view, number)
        check_actions(vm, sp, context, number)

    remove(first)
    remove(second)
    batch = publish(first, missing, second)
    assert [e[:3] for e in batch[:2]] == [(0x1B, vm.channel, first), (0x1B, vm.channel, second)]
    assert batch[2] == (0x1E, 4, ids, 1, vm.channel) and vm.word(ids) == missing
    assert vm.events == ["grow"] and vm.word(vm.cache + 0x190) == 2
    # Run the native callback tail, including its command number and pane
    # context. Only the captured row may disappear from the wrapped deque.
    vm.write(0x115000, struct.pack("<Q", 2))
    vm.events.clear()
    vm.put(DI, vm.pane)
    vm.put(B, 0x103000)
    vm.put(R8, menu_action)
    vm.put(R15, 0x103100)
    vm.invoke(0x6C1534B, vm.base + 0x6C1535D, sp)
    assert vm.events == ["acquire", ("local", vm.channel, first), ("refresh", vm.channel), "release"]
    assert vm.word(vm.cache + 0x190) == 1 and vm.word(0x115000) == 1
    assert vm.word(slots + 16 * vm.word(vm.cache + 0x188)) == 0x116000
    assert highlight(first)[0] == 1  # stale UI is still read-only
    vm.events.clear()
    vm.put(C, 15)
    vm.put(D, context)
    vm.put(R8, first)
    vm.invoke(0x685DEA1, vm.base + 0x685DEA6, sp)
    assert vm.events[0] == "acquire" and vm.events[-1] == "release"
    assert vm.word(vm.cache + 0x190) == 1
    assert highlight(second)[0] == 1
    vm.toggle("message_logger", 0)
    # Give the new row a second owner so erasure doesn't need a real allocator.
    vm.write(0x116000, struct.pack("<Q", 2))
    vm.write(0x116000 + 0x1F8, struct.pack("<Q", missing))
    remove(missing)
    assert vm.word(vm.cache + 0x190) == 0 and vm.word(0x116000) == 1
    assert publish(missing)[0] == (0x1E, 4, ids, 1, vm.channel)
    assert highlight(second)[0] == 1
    vm.write(vm.base + vm.symbols["Deleted"], bytes(0x20000))
    assert highlight(first)[0] == highlight(second)[0] == 0
    print("OK  MessageLogger local and bulk deletion, style, media, context menu, trash and reset")
