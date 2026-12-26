"""Exercise both composer paths for each combination of plugin options."""
from struct import pack


def composer_filters(build, sym, write, put, site, read, calls, registers, typing, reply):
    C, D, R8, R9, R14, SI, frame = registers
    disabled = sym("Plugins") + 130
    write(sym("Flags"), bytes([1, 1]))
    for mask in range(8):
        write(disabled + 5, bytes(int(not mask & bit) for bit in (1, 2, 4)))
        for kind, bit in ((1, 1), (18, 1), (3, 2), (0, 4), (None, 0)):
            write(0x127000, pack("<Q", int(kind is not None)))
            write(0x1270BC, pack("<H", kind or 0))
            for addr in typing:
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
                site(reply, "ReplyContinue")
                assert read(frame + 0x28, 1)[0] == (original and not mask & bit)
                assert read(0x121030, 1)[0] == original
    write(disabled + 5, bytes(5))
    print(f"OK  {build} all eight typing filters, four reply filters and native defaults")
