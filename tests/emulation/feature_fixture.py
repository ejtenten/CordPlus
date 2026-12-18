"""CPU, synthetic memory and external services shared by the feature cases."""

import hashlib
import json
import struct
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED
from unicorn.x86_const import (
    UC_X86_REG_RSP as SP,
    UC_X86_REG_RIP as IP,
    UC_X86_REG_RCX as C,
    UC_X86_REG_RDX as D,
    UC_X86_REG_R8 as R8,
    UC_X86_REG_R9 as R9,
    UC_X86_REG_RAX as A,
)

from build_settings import STATE, STATE_SIZE, UI, link_settings
from catalog import ROOT, catalog


class FeatureFixture:
    """One CPU shared by the cases, with independent service and row helpers."""

    end = 0x100000

    def __init__(self, source):
        self.image = source
        self.plugin_ids = [spec["id"] for spec in catalog(ROOT / "plugins")]
        self.base = 0x140000000
        code, self.symbols = link_settings()
        self.cpu = Uc(UC_ARCH_X86, UC_MODE_64)
        self.write, self.read, self.reg, self.put = (
            self.cpu.mem_write,
            self.cpu.mem_read,
            self.cpu.reg_read,
            self.cpu.reg_write,
        )
        self.cpu.mem_map(self.base + UI, STATE - UI + STATE_SIZE)
        self.write(self.base + UI, code)
        self.cpu.mem_map(0x100000, 0x20000)
        self.write(0x101000, b"\xff\xe0")
        self.data_rva, self.data_size, self.data_file = struct.unpack_from(
            "<III", self.image, 0x180 + 2 * 40 + 12
        )
        self.cpu.hook_add(UC_HOOK_MEM_UNMAPPED, self.page)
        self.events = []
        prefs = self.base + self.symbols["Prefs"]
        self.write(prefs + 640, struct.pack("<QQ", 0x102000, 0x102010))
        self.write(self.base + self.symbols["Plugins"], b"\x01")
        # Give Phoenix a unique Leyline row with space for eight children.
        # Its own child insertion code writes the final order and icon payloads.
        self.name_row, self.column, self.time_row = 0x118000, 0x119000, 0x11A000
        self.name, self.tag, self.status, self.timestamp = 0x11B000, 0x11B100, 0x11B200, 0x11B300
        self.dm = []
        self.badge_test = False
        self.clock = 0x102020
        self.sha = 0x102030
        self.resolver = 0x102040
        self.clicked = []
        self.badge_layout = {}
        self.sparkles = []
        self.testing_dm = False
        self.testing_composer = False
        self.cpu.hook_add(UC_HOOK_CODE, self.external)
        self.user = 123456789123456789

    def page(self, _, kind, address, *args):
        a = (address - self.base) & ~4095
        assert 0 < a < 0x1C7EE000, hex(address)
        self.cpu.mem_map(self.base + a, 4096)
        # The tail of .data is zero-filled at load time (locale overrides,
        # hardware math dispatch). Never read it from the following .pdata.
        if a < self.data_rva:
            self.write(self.base + a, self.image[a - 3072 : a + 1024])
        elif a < self.data_rva + self.data_size:
            start = self.data_file + a - self.data_rva
            self.write(
                self.base + a, self.image[start : min(start + 4096, self.data_file + self.data_size)]
            )
        if a == 0x179B6000:
            self.write(self.base + 0x179B6910, struct.pack("<Q", 0x101000))
        if a == 0xA585000:
            # Borrow the fixture's JSON string in lieu of the Rust allocator.
            self.write(self.base + 0xA585200, bytes.fromhex("48c701ffffffff488951084c8941104889c8c3"))
        return True

    def word(self, address):
        return int.from_bytes(self.read(address, 8), "little")

    def row(self, addr, *children):
        self.write(addr, struct.pack("<QQ", 1, 1))
        self.write(addr + 0xC0, struct.pack("<QQ16xQ", addr + 0x200, len(children), 8))
        for i, child in enumerate(children):
            self.write(addr + 0x200 + 32 * i, struct.pack("<QQ16x", 0, child))
        return addr

    def contents(self, addr):
        result = []
        count = self.word(addr + 0xC8)
        assert count <= 8
        for i in range(count):
            item = self.word(addr + 0xC0) + 32 * i
            (kind,) = struct.unpack("<I", self.read(item, 4))
            if kind == 0:
                result.append(self.word(item + 8))
            else:
                mode, size, rgba, glyph, flags = struct.unpack("<IfI12xHH", self.read(item + 4, 28))
                assert (kind, mode, size, flags) == (2, 6, 16, 256)
                result.append((glyph, rgba))
        return result

    def badge_px(self, offset):
        unit, value = struct.unpack("<If", self.read(0x116000 + offset, 8))
        assert unit == 0
        return value

    def badge_service(self, address):
        if address == self.clock:
            self.put(A, 5000)
        elif address == self.sha:
            assert self.reg(R9) and (self.word(self.reg(SP) + 40) & 0xFFFFFFFF) == 24
            data = bytes(self.read(self.reg(R9), 24))
            assert data[:8] == b"CordPlus"
            self.write(self.word(self.reg(SP) + 48), hashlib.sha256(data).digest())
            self.put(A, 0)
        elif address == self.resolver:
            assert self.reg(D) == 0x107010 and self.reg(R8) == 0x105000
            self.write(self.reg(C), struct.pack("<4Q", 1, 0, 0, 0))
        elif address == self.base + self.symbols["DeferSettings"]:
            assert self.reg(D) == 0x106000 and self.reg(R8) == 0x105000
            assert self.word(self.reg(R9) + 0x60) == 15 and self.word(self.reg(R9) + 0x68) == 777
            assert self.read(0x1055F0, 1) == b"\0"
            self.clicked.append(self.read(self.base + self.symbols["ShowPlugins"], 1)[0])
        elif address in (
            self.base + self.symbols["ReleaseField"],
            self.base + self.symbols["CloneListener"],
        ):
            if address == self.base + self.symbols["CloneListener"]:
                self.write(self.reg(C), bytes(self.read(self.reg(D), 32)))
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["RowHost"]:
            assert self.read(self.reg(D), self.reg(R8)) == b"cordplus-member"
            self.dm.append("member-host")
        elif address == self.base + self.symbols["AddHost"]:
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["BannerAny"]:
            self.dm.append("art")
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["IntoAny"]:
            self.dm.append("wrap")
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["Allocate"]:
            assert self.reg(D) == 32
            self.put(A, 0x104000)
        elif address == self.base + self.symbols["Background"]:
            # Only the tooltip paints a background, outside the profile mark.
            assert self.badge_px(0x1E0) > self.badge_layout["size"] == 34
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["DivId"]:
            assert self.read(self.reg(R8), self.reg(R9)) == b"cordplus-user-badge"
            if self.badge_layout["size"] == 16:
                self.badge_layout["button"] = self.reg(C)
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["MakeLabel"]:
            text = self.reg(R8)
            assert self.read(self.word(text + 8), self.word(text + 16)) == b"CordPlus user"
            assert self.badge_px(0x1E0) > self.badge_layout["size"]
            assert self.read(0x116275, 1) == b"\x01"  # absolute, outside the hitbox
            self.badge_layout["tooltip"] = "clipped"
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["DivHover"]:
            assert self.badge_layout["tooltip"] == "clipped"
            assert self.read(self.reg(R8) + 0x270, 1) == b"\0"  # visible on hover
            self.badge_layout["tooltip"] = "hover"
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["PushClick"]:
            assert self.word(self.reg(R8) + 40) == self.base + self.symbols["CheckPlugin"]
            assert self.word(self.reg(D) + 16) == 69
            self.dm.append("badge")
        elif address == self.base + self.symbols["AddDiv"]:
            if self.reg(R8) == self.badge_layout.get("button"):
                assert self.badge_px(0x1B0) == 6 and self.badge_px(0x1A0) == 4
                assert self.badge_px(0x1E8) == 6 + self.badge_layout["size"] + 4
                assert self.read(0x116279, 1) == b"\x04"
                del self.badge_layout["button"]
                self.badge_layout["padded"] = True
            if self.reg(R8) == 0x115100:  # the original profile name is the first child
                assert self.read(0x116279, 1) == b"\x04"  # align-items: center
                self.dm.append("profile-name")
            self.put(A, self.reg(C))
        elif address in [self.base + self.symbols[x] for x in ("AddLabel", "Occlude", "Interactivity")]:
            self.put(A, self.reg(C))
        else:
            return False
        return True

    def sidebar_service(self, address):
        if address == self.base + self.symbols["AddName"]:
            assert (self.reg(C), self.reg(D), self.reg(R8)) == (0x115000, 0x115100, 0x115200)
            self.dm.append("name+tag")
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["Flex"]:
            # Read the transparent button before reusing its style for the first SVG.
            if self.badge_test and self.read(0x11627D, 1) == b"\x05":
                size = self.badge_px(0x1E8)
                assert self.badge_px(0x1F0) == size
                self.badge_layout["size"] = size
                if size == 34:
                    assert self.badge_px(0x1E0) == self.badge_px(0x1C8) == 12
                    assert self.read(0x116270, 1) == b"\x01"
            # Start each flex container with its own clean style for the checks below.
            self.write(0x116000, bytes(0x280))
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["DivStyle"]:
            self.put(A, 0x116000)
        elif address == self.base + self.symbols["Color"]:
            self.write(self.reg(C), struct.pack("<I", self.reg(D) & 0xFFFFFFFF))
        elif address == self.base + self.symbols["SvgAny"]:
            svg = self.reg(D)
            path = bytes(self.read(self.word(svg + 24), self.word(svg + 32)))
            width, height = struct.unpack("<ff", self.read(svg + 0xA8, 8))
            (color,) = struct.unpack("<I", self.read(svg + 44, 4))
            if self.badge_test and path.startswith(b"features_ui/conjure/"):
                assert self.read(0x116275, 1) == b"\x01"
                assert width == height == self.badge_px(0x1E8) == self.badge_px(0x1F0)
                self.sparkles.append((path, color, width, self.badge_px(0x1E0), self.badge_px(0x1C8)))
            else:
                assert width == height and self.read(0x116279, 1) == b"\x04"
                self.dm.append((path, color, width))
        elif address == self.base + self.symbols["AddDiv"]:
            assert self.reg(D) == 0x115000
            self.dm.append("append")
            self.put(A, self.reg(C))
        elif address in (self.base + self.symbols["DivNew"], self.base + self.symbols["PushChild"]):
            self.put(A, self.reg(C))
        else:
            return False
        return True

    def external(self, _, address, *args):
        if self.badge_test and self.badge_service(address):
            pass
        elif self.testing_dm and self.sidebar_service(address):
            pass
        elif address == self.base + self.symbols["RenderScene"]:
            mode = self.read(self.reg(C) + 0x1428, 1)[0]
            self.events.append((self.reg(C), self.reg(D), self.reg(R8) & 255, mode))
            self.put(A, 17)
        elif address == self.base + self.symbols["NewTimeRow"]:
            self.put(A, self.row(self.time_row))
        elif self.testing_composer and address == self.base + 0x1BF7B0:
            assert self.reg(C) == 0x140000
            self.put(A, 0x140100)  # workspace for the synthetic chat context
        elif self.testing_composer and address == self.base + 0xADC22B0:
            pass  # release thread-local lock metadata
        elif self.testing_composer and address - self.base in (0x9FAF606, 0x9FAF670):
            self.put(A, 0)  # both synthetic hash tables use a single occupied bucket
        elif address == self.base + self.symbols["ComposerTyping"]:
            self.events.append(tuple(self.reg(reg) for reg in (C, D, R8, R9)))
        elif address == self.base + self.symbols["DropIds"]:
            self.events.append(("drop", self.word(self.reg(C) + 8)))
        elif address == self.base + self.symbols["GrowEvents"]:
            assert self.word(self.reg(C)) == self.word(self.reg(C) + 16)
            self.write(self.reg(C), struct.pack("<Q", 8))
            self.events.append("grow")
        elif address == self.base + self.symbols["NativeActions"]:
            self.events.append(
                ("bar", bytes(self.read(self.reg(C), 0x70)), self.reg(D), self.reg(R8) & 255)
            )
            if self.retained:
                return  # run the full native button list up to its styling pass
            self.put(A, self.name_row)
        elif address == self.base + 0xA120268:
            self.put(A, self.row(self.name_row))
        elif address == self.base + 0x74FB1FE:
            title = self.word(self.reg(SP) + 0x28)
            kind, pointer, length = struct.unpack("<QQQ", self.read(title, 24))
            assert kind == 24
            self.events.append(
                (
                    "button",
                    self.word(self.word(self.reg(C) + 0x10)),
                    self.reg(R9) & 0xFFFF,
                    self.word(self.reg(SP) + 0x30) & 255,
                    bytes(self.read(pointer, length)),
                )
            )
            self.put(A, self.row(self.column))
        elif address == self.base + self.symbols["NativeClick"]:
            self.events.append(("click", self.reg(C) & 255, self.reg(D), self.reg(R8)))
        elif address == self.base + 0x21D43D5 and self.reg(D) == 0x11F000:
            self.write(self.reg(C), bytes(64))  # synthetic menu owner
            self.put(A, self.reg(C))
        elif address == self.base + 0x64345C and self.reg(D) == 0x58:
            self.put(A, 0x11F100)  # command capture
        elif address == self.base + 0x70C15F0:  # reserve one 0x210-byte item
            assert self.word(self.reg(C)) == self.word(self.reg(C) + 16) == 0
            self.write(self.reg(C), struct.pack("<QQ", 1, 0x11F200))
        elif address == self.base + 0x892FC0:  # reserve a group in an empty menu
            assert self.word(self.reg(C)) == self.word(self.reg(C) + 16) == 0
            self.write(self.reg(C), struct.pack("<QQ", 2, 0x11F500))
        elif address == self.base + 0x72C0F5F:  # flattened menu allocation
            assert self.reg(D) == 1
            self.write(self.reg(C), struct.pack("<QQ", 3, 0x11F800))
        elif address == self.base + 0x111D5D50 and self.reg(D) in (0x11F200, 0x11F540):
            assert self.reg(R8) == 0x210
            self.write(self.reg(C), bytes(self.read(self.reg(D), self.reg(R8))))
            self.put(A, self.reg(C))
        elif address == self.base + 0x7121700 and self.word(self.reg(C) + 8) in (0x11F200, 0x11F540):
            pass  # release the synthetic inner group
        elif address == self.base + 0x6A5C4EB and self.word(self.reg(C)) == 0x11F500:
            pass  # release the synthetic outer vector
        elif address == self.base + 0xAEFC9A9:
            assert self.read(self.reg(D), self.reg(R8)) == b"remove-from-log"
            self.write(self.reg(C), struct.pack("<QQQ", 24, self.reg(D), self.reg(R8)))
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["NativeCommand"]:
            self.events.append(
                ("command", self.reg(C), self.reg(D) & 255, self.reg(R8), self.reg(R9) & 255)
            )
        elif address == self.base + self.symbols["NativeReactions"]:
            self.events.append("reactions")
            self.put(A, self.reg(C))
        elif address == self.base + self.symbols["AcquireClient"]:
            assert self.word(self.reg(C)) == self.pane
            self.events.append("acquire")
            self.put(A, self.client)
        elif address == self.base + self.symbols["ReleaseClient"]:
            assert self.word(self.reg(C)) == self.client
            self.events.append("release")
        elif address == self.base + 0xAD85280:  # lock metadata
            self.write(self.reg(C), bytes(24))
        elif address == self.base + 0xC5D9AB0:
            assert self.reg(D) == self.channel
            self.put(A, self.cache)
        elif address == self.base + 0xB7168C0:
            self.write(self.lock + 0x10, bytes(8))
        elif address == self.base + 0xB4C5D70:
            self.events.append(("local", self.reg(D), self.reg(R8)))
        elif address == self.base + 0xB518120:
            self.events.append(("refresh", self.word(self.reg(D) + 8)))
        elif address == self.base + 0x226AE10:
            self.put(A, self.row(self.stripe))
        elif address == self.base + 0x6D60D40:
            from unicorn.x86_const import UC_X86_REG_XMM0

            self.put(UC_X86_REG_XMM0, 0x3F800000)
        elif address == 0x102010:
            self.put(A, 1)
        elif address != self.base + self.symbols["Notify"]:
            return
        self.put(IP, self.word(self.reg(SP)))
        self.put(SP, self.reg(SP) + 8)

    def invoke(self, start, until=None, sp=0x10FE08):
        if until is None:
            until = self.end
        self.put(SP, sp)
        self.write(sp, struct.pack("<Q", self.end))
        self.cpu.emu_start(self.base + start, until, count=120000)
        assert self.reg(IP) == until, hex(self.reg(IP) - self.base)

    def toggle(self, plugin, on):
        i = self.plugin_ids.index(plugin)
        self.write(0x103000, struct.pack("<IIIBBxx", i, 1, 1, on, 0))
        self.put(C, 0x103000)
        self.put(D, on)
        self.put(R9, 0)
        self.invoke(self.symbols["CheckPlugin"])

    def option(self, name, on):
        names = "dmList profiles members chat self direct groups servers friends strangers".split()
        index = names.index(name)
        route = self.base + self.symbols["ShowPlugins"]
        previous = bytes(self.read(route, 2))
        self.write(route, bytes((1, 2 if index < 5 else 3 if index < 8 else 4)))
        prefs = self.base + self.symbols["Prefs"]
        frame = bytes(self.read(prefs + 704, 12))
        self.write(0x103000, struct.pack("<I", 201 + index * 2 + on) + frame)
        self.put(C, 0x103000)
        self.put(R9, 0)
        self.invoke(self.symbols["CheckPlugin"])
        self.write(route, previous)

    def presence(self, devices, status="online", nested=False):
        sample = dict(status=status, client_status=devices, activities=[])
        sample.update({"user": {"id": str(self.user)}} if nested else {"user_id": str(self.user)})
        raw = json.dumps(sample, separators=(",", ":")).encode()
        self.write(0x110000, raw)
        self.write(
            0x111000, struct.pack("<9QB", 0, 1, 0, 0x110000, len(raw), 0, 0, 0x110000, len(raw), 128)
        )
        self.put(C, 0x112000)
        self.put(D, 0x111000)
        self.invoke(0xBB439C0)
        assert self.word(0x112000) != 2
