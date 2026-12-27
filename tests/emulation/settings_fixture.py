"""Emulated GPUI and Windows services for the settings page."""

import struct
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (
    UC_X86_REG_RSP as SP,
    UC_X86_REG_RBX as BX,
    UC_X86_REG_RIP as IP,
    UC_X86_REG_RCX as C,
    UC_X86_REG_RDX as D,
    UC_X86_REG_R8 as R8,
    UC_X86_REG_R9 as R9,
    UC_X86_REG_RAX as A,
)

from build_settings import BUILD, legacy, current, latest, link_settings


class SettingsFixture:
    """Run a render or click with a fresh layout and a persistent set of preferences."""

    def __init__(self, image, is_release, modern=False, newest=False):
        self.release = is_release
        self.modern = modern
        self.newest = newest
        self.switch_capture = 0x248 if newest else 0x240
        self.div_id = 0x3C8 if newest else 0x390
        self.hover = 0x498 if newest else 0x460
        profile = newest if newest else current if modern else legacy
        SETTINGS, STATE, UI = profile.SETTINGS, profile.STATE, profile.UI
        self.version, self.display = (BUILD / "version.h").read_text("ascii").split('"')[1::2]
        folder = BUILD / profile.VERSION.split(".")[-1] if newest else BUILD / "101652" if modern else BUILD if self.release else BUILD / "fixture"
        code, self.symbols = link_settings(folder, profile=profile)
        self.engine = Uc(UC_ARCH_X86, UC_MODE_64)
        self.reg, self.put = self.engine.reg_read, self.engine.reg_write
        self.read, self.write = self.engine.mem_read, self.engine.mem_write
        self.finish, read_ini, write_ini = 0x600000, 0x600010, 0x600020
        self.ctx, self.root, self.rc = 0x601000, 0x602000, 0x603000
        self.engine.mem_map(0x600000, 0x50000)
        self.engine.mem_map(UI, STATE - UI + 4096)
        self.write(UI, code)
        self.write(self.ctx, struct.pack("<QII", 123, 42, 17))
        self.owner = self.ctx + 64
        self.write(self.owner, struct.pack("<QII", 123, 91, 4))
        prefs = self.symbols["Prefs"]
        self.write(prefs + 640, struct.pack("<QQ", read_ini, write_ini))
        self.calls = {
            SETTINGS[key]: key
            for key in [
                "DivNew",
                "Flex",
                "Column",
                "TextBlock",
                "AddDiv",
                "IntoAny",
                "MakeSwitch",
                "SetTitle",
                "SwitchDiv",
                "Allocate",
                "Notify",
                "__security_check_cookie",
                "DivStyle",
                "Color",
                "SvgAny",
                "PushChild",
                "Background",
                "MakeButton",
                "AddButton",
                "NewField",
                "ReadField",
                "ReleaseField",
                "MakeSearch",
                "SearchId",
                "AddSearch",
                "SettingsFrame",
                "Occlude",
                "ConfirmModal",
                "ModalAny",
                "ConfirmRow",
                "FooterLink",
                "memcpy",
                "MakeLabel",
                "AddLabel",
                "DropSidebarItems",
            ] if key in SETTINGS
        }
        if modern:
            self.calls.update({SETTINGS["AllocStart"]: "AllocGuard", SETTINGS["AllocBytes"]: "AllocBytes",
                               SETTINGS["TitleBody"]: "SetTitle", (0x8B5120 if newest else 0xD42350): "GrowModal"})
        else:
            self.calls.update({0x1320: "AllocGuard", 0x63E4100: "AllocateHover", 0xA059B51: "GrowModal"})
        imports = ("Env", "Launch", "WaitProcess", "CloseObject", "Dialog", "Attributes")
        for region in {
            v & ~4095 for v in [*self.calls, SETTINGS["__security_cookie"], *(SETTINGS[k] for k in imports)]
        }:
            self.engine.mem_map(region, 4096)
        # Execute Phoenix's ID, click-list and hover style builders, including
        # the end of MakeStyle on the following page and the empty-style drop.
        native = (
            "DivId",
            "Interactivity",
            "PushClick",
            "MakeStyle",
            "StyleBackground",
            "DivHover",
            "MakeModal",
            "ModalBody",
            "ModalFooter",
        )
        pages = {SETTINGS[key] & ~4095 for key in native if key in SETTINGS}
        if newest:
            pages.update({0xA507000, 0xBAA6000, 0xBAA5000})
        elif modern:
            pages.update({0xA972000, 0x918A000, 0x916F000})
        else:
            pages.update({(SETTINGS["MakeStyle"] & ~4095) + 4096, 0x85CC000})
        for page in pages:
            self.engine.mem_map(page, 4096)
            self.write(page, image[page - 0xC00 : page + 0x400])
        for i, key in enumerate(imports):
            stub = 0x600100 + i * 16
            self.write(SETTINGS[key], struct.pack("<Q", stub))
            self.calls[stub] = key
        self.calls.update({read_ini: "read", write_ini: "write"})
        for address in self.calls:
            self.write(address, b"\xc3")
        self.observed = dict(icons=[], launches=0, rows=[], closed=[], redraws=[], modals=0)
        self.values = []
        self.styles = {}
        self.tiles = []
        self.pairs = {}
        self.sidebar = {}
        self.stars = {}
        self.gears = {}
        self.settings = {}
        self.switches = {}
        self.writes = []
        self.layout = []
        self.favorites = set()
        self.unavailable = None
        self.options = {}
        self.allocated = []
        self.captures = []
        self.engine.hook_add(UC_HOOK_CODE, self.service)

    def word(self, address):
        return int.from_bytes(self.read(address, 8), "little")

    def length(self, style, offset):
        return struct.unpack("<If", self.read(style + offset, 8))

    def label(self, s):
        # DivId writes only the one-byte Static tag. Alignment padding is unspecified.
        assert self.read(s, 1)[0] == 24
        return bytes(self.read(self.word(s + 8), self.word(s + 16)))

    def button(self, ptr, index):
        assert self.read(ptr + (0x357 if self.newest else 0x32C), 1)[0] == {65: 1, 200: 0}.get(index, 2)
        capture = self.word(ptr + (0x2E8 if self.newest else 0x2C0)) + 16
        assert int.from_bytes(self.read(capture, 4), "little") == index
        assert self.word(self.word(ptr + (0x2F0 if self.newest else 0x2C8)) + 40) == self.symbols["CheckPlugin"]
        self.observed[index] = bytes(self.read(capture, 16))

    def check_layout(self, expected):
        panel = self.observed["panel"]
        assert self.read(panel + 0x278, 1) == b"\x01" and self.length(panel, 0x1C0) == (0, 14)
        assert self.length(panel, 0x1E8) == (2, 1)
        assert [sum(slot in self.tiles for slot in row) for row in self.pairs.values()] == expected
        assert len(self.tiles) == sum(expected)
        for pair, row in self.pairs.items():
            assert self.length(pair, 0x1E8) == (2, 1) and self.length(pair, 0x1F8) == (0, 0)
            assert self.read(pair + 0x276, 1) == b"\0"
            assert len(row) == 2 and row[0] in self.tiles
            for slot in row:
                assert self.read(slot + 0x275, 1) == b"\0"
                assert self.length(slot, 0x1E8) == self.length(slot, 0x1F8) == (0, 0)
                assert self.length(slot, 0xF0) == self.length(slot, 0xF8) == (1, 1)
            gap = self.length(pair, 0x1B8)[1]
            grow = [self.length(slot, 0xF0)[1] for slot in row]
            for width in (300, 548, 651, 652, 696, 984):
                assert (width - gap) * grow[0] / sum(grow) == (width - 12) / 2

    def observe_sidebar(self, name):
        if self.sidebar:
            if name == "PushChild":
                assert self.reg(C) - 0x40 in self.styles
                self.sidebar["children"].append(self.word(self.reg(D)))
            if name == "Background":
                style = self.styles[self.reg(D)]
                assert self.observed["rgba"] == 0xFF765EFF
                assert self.read(style + 0x275, 1) == b"\x01"
                assert [self.length(style, off) for off in (0x1C8, 0x1D8, 0x1E0, 0x1E8)] == [
                    (0, 3),
                    (0, 0),
                    (0, 0),
                    (0, 3),
                ]
                self.sidebar["stripe"] = self.reg(C)
            if name == "AddDiv":
                assert self.reg(R8) == self.sidebar["stripe"]
                self.sidebar["group"] = self.reg(D)
            if name == "IntoAny":
                assert self.reg(D) == self.sidebar["group"]
                s = self.styles[self.reg(D)]
                assert self.read(s + 0x278, 1) == b"\x01"
                assert self.length(s, 0x1E8) == (2, 1) and self.length(s, 0x1B0) == (0, 8)
                self.write(self.reg(C), struct.pack("<Q", 99))
            if name == "DropSidebarItems":
                self.sidebar["drops"].append(self.reg(C))

    def observe_labels(self, name):
        if name == "TextBlock" and self.label(self.reg(D)) == b"Update CordPlus":
            self.observed["updateDetail"] = self.label(self.reg(R8))
        if name == "MakeLabel":
            text = self.label(self.reg(R8))
            self.layout.append(text)
            if text in (b"Update", b"Up to date", b"Unavailable", b"Checking..."):
                assert self.reg(D) & 65535 == 18
                self.observed["versionLabel"] = text
                self.observed["versionStyle"] = True
                self.observed["versionClick"] = None
            centered = text in (b"No plugins found", b"Coming soon! ;p")
            assert self.reg(D) & 65535 == (18 if centered or "versionStyle" in self.observed else 5)
            self.observed["centered"] = centered
        if name == "AddLabel" and "versionStyle" in self.observed:
            assert self.read(self.reg(R8) + 0x2D8, 1)[0] == (
                1 if self.observed["versionLabel"] == b"Update" else 2
            )
        elif name == "AddLabel":
            style = self.styles[self.reg(D)]
            centered = self.observed.pop("centered")
            assert (self.read(style + 0x27C, 1) == b"\x04") == centered
            assert self.length(style, 0x1E8) == (2, 1)
            assert self.read(self.reg(R8) + 0x2D8, 1)[0] == (2 if centered else 1)
            if not centered:
                assert self.read(style + 0x279, 1) == b"\x04" and self.length(style, 0x1B8) == (0, 12)
                self.observed["heading"] = self.reg(C)
        if name == "Background" and "heading" in self.observed:
            line = self.styles[self.reg(D)]
            assert self.observed["rgba"] == 0x858EA359
            assert self.length(line, 0xF0) == (1, 1) and self.length(line, 0x1F0) == (0, 1)
            self.observed["divider"] = self.reg(C)
        if name == "AddDiv" and "divider" in self.observed:
            assert self.reg(D) == self.observed.pop("heading") and self.reg(R8) == self.observed.pop(
                "divider"
            )

    def observe_layout(self, name):
        if name == "DivStyle":
            assert self.reg(C) in self.styles
        if name == "AddDiv" and self.reg(D) in self.styles and self.reg(R8) in self.styles:
            row, slot = self.styles[self.reg(D)], self.styles[self.reg(R8)]
            if (
                self.read(row + 0x278, 1) == b"\0"
                and self.length(row, 0x1B8) == (0, 12)
                and self.read(slot + 0x278, 1) == b"\x01"
                and self.length(slot, 0xF0) == (1, 1)
            ):
                self.pairs.setdefault(row, []).append(slot)
        if name == "AddDiv" and self.reg(R8) == self.observed.get("switch"):
            control = self.styles[self.reg(R8)]
            assert self.length(control, 0x1E8) == self.length(control, 0x1F8) == (0, 0)
            assert self.length(control, 0xF0) == (1, 1)
            self.observed.pop("switch")
        if name == "Background" and self.observed.pop("versionStyle", False):
            active = self.observed["versionLabel"] == b"Update"
            assert self.observed["rgba"] == (0xE94E38FF if active else 0x858EA335)
            if active:
                ptr = 0x60C000
                self.write(self.reg(C), struct.pack("<QQ", 0, ptr))
                self.write(ptr + self.div_id, b"\xff")
                self.write(ptr + self.hover, bytes(8))
                self.write(ptr + 0x2E8, struct.pack("<QQQ", 1, ptr + 0x500, 0))
                self.observed["download"] = ptr
        if name == "AddDiv" and "download" in self.observed:
            ptr = self.observed.pop("download")
            assert self.label(ptr + self.div_id + 8) == b"cordplus-download"
            assert self.word(ptr + self.hover) == self.observed.pop("hover")
            assert self.word(ptr + 0x2F8) == 1
            self.observed["versionClick"] = bytes(self.read(self.word(self.word(ptr + 0x2F0)) + 16, 16))

    def observe_tiles(self, name):
        if name == "AddDiv" and "painted" in self.observed:
            # The exact Div carrying the background must own the click, not
            # the grid, SVG or the smaller control inside it.
            interact = self.observed.pop("painted")
            assert self.word(self.reg(R8) + 8) == interact
            assert self.read(interact + self.div_id, 1) == b"\x02"
            star = "starId" in self.observed
            ident = self.observed.pop("starId" if star else "tileId")
            assert self.label(interact + self.div_id + 8) == ident
            if not star and ident.removeprefix(b"cordplus-tile-") == self.unavailable:
                assert self.word(interact + 0x2F8) == 0
                assert self.observed["iconColor"] == 0x969DAACC
                self.observed["nextStar"] = ident.replace(b"-tile-", b"-star-")
                self.tiles.append(self.styles[self.reg(D)])
                self.observed["inactive"] = ident
                return
            assert self.word(interact + 0x2F8) == 1
            listener = self.word(interact + 0x2F0)
            box = self.word(listener)
            assert (
                box == self.captures[-1]
                and self.word(box) == (1 if star else 2)
                and self.word(box + 8) == 1
            )
            assert self.word(self.word(listener + 8) + 40) == self.symbols["CheckPlugin"]
            if ident.startswith(b"cordplus-gear-"):
                assert self.observed["icon"] == b"icons/Settings.svg"
                assert self.observed["iconColor"] == 0x969DAAFF
                hover = self.word(interact + self.hover)
                assert hover == self.observed.pop("hover") and self.word(hover + 0x158) == 0x858EA338
                self.gears[ident.removeprefix(b"cordplus-gear-")] = bytes(self.read(box + 16, 16))
            elif star:
                key = ident.removeprefix(b"cordplus-star-")
                assert self.observed["icon"] == (
                    b"icons/Star.svg" if key in self.favorites else b"icons/StarOutline.svg"
                )
                assert self.observed["iconColor"] == (0xFF906CFF if key in self.favorites else 0x969DAAFF)
                hover = self.word(interact + self.hover)
                assert hover == self.observed.pop("hover") and self.word(hover + 0x150) == 0
                assert self.word(hover + 0x158) == 0xFF906C38
                assert self.read(box + 28, 2) == bytes([key not in self.favorites, 0])
                self.stars[key] = (self.symbols["CheckPlugin"], box + 16)
            else:
                assert self.read(box + 28, 2) == bytes([1 - self.observed["checked"], 0])
                self.observed["tileClick"] = (self.word(self.word(listener + 8) + 40), box + 16)
                self.observed["nextStar"] = ident.replace(b"-tile-", b"-star-")
                self.tiles.append(self.styles[self.reg(D)])
        if name == "AddSearch":
            self.observed["panel"] = self.styles[self.reg(D)]
            s = self.reg(R8) + (0x68 if self.newest else 0x50)
            assert bytes(self.read(self.word(s + 8), self.word(s + 16))) == b"Search for a plugin..."
            self.observed["search"] = True
        if name == "SvgAny":
            self.observed["icon"] = bytes(
                self.read(self.word(self.reg(D) + 24), self.word(self.reg(D) + 32))
            )
            self.observed["icons"].append(self.observed["icon"])
            self.observed["iconColor"] = self.observed["rgba"]
            if self.observed["icon"] == b"icons/Chat.svg":
                self.observed.setdefault("chatColors", []).append(self.observed["iconColor"])
            if "nextStar" in self.observed:
                assert struct.unpack("<ff", self.read(self.reg(D) + 0xA8, 8)) == (22, 22)
        if name == "Color":
            self.observed["rgba"] = self.reg(D) & 0xFFFFFFFF
            self.write(self.reg(C), struct.pack("<QQ", self.observed["rgba"], 0))
        if name == "AllocateHover":
            assert (self.reg(C), self.reg(D)) == (0x280, 8)
            self.observed["hover"] = 0x606000 + (len(self.stars) + len(self.gears)) * 0x280
        if name == "Background" and "tileId" in self.observed:
            s = self.styles[self.reg(D)]
            blocked = self.observed["tileId"].removeprefix(b"cordplus-tile-") == self.unavailable
            assert (self.read(s + 0x27D, 1) == b"\x05") == (not blocked)
            assert [self.length(s, 0x198 + 8 * i) for i in range(4)] == [(0, 12), (0, 16), (0, 41), (0, 16)]
            assert all(self.length(s, 0x130 + 8 * i) == (0, 10) for i in range(4))
            self.observed["cards"] = self.observed.get("cards", 0) + 1
        if name == "Occlude" and "nextStar" in self.observed:
            s = self.styles[self.reg(D)]
            assert self.read(s + 0x275, 1) == b"\x01" and self.read(s + 0x27D, 1) == b"\x05"
            gear = self.observed["icon"] == b"icons/Settings.svg"
            bounds = [self.length(s, off)[1] for off in (0x1D0, 0x1D8, 0x1E8, 0x1F0)]
            assert bounds == [43 if gear else 7, 7, 34, 34]
            assert all(self.length(s, 0x130 + 8 * i) == (0, 8) for i in range(4))
            if gear:
                self.observed["starId"] = self.observed["nextStar"].replace(b"-star-", b"-gear-")
            else:
                self.observed["starId"] = self.observed.pop("nextStar")
        if (name == "Background" and "tileId" in self.observed) or (
            name == "Occlude" and "starId" in self.observed
        ):
            # A fresh Div with one preallocated slot for its first listener.
            interact = 0x60C000 + 0x600 * (len(self.tiles) + len(self.stars) + len(self.gears))
            self.write(self.reg(C), struct.pack("<QQ", 0, interact))
            self.write(interact + self.div_id, b"\xff")
            self.write(interact + self.hover, bytes(8))
            self.write(interact + 0x2E8, struct.pack("<QQQ", 1, interact + 0x500, 0))
            self.observed["painted"] = interact

    def observe_dialog(self, name):
        if name == "Background" and self.read(self.reg(R8), 16) == struct.pack(
            "<4f", 0.6328125, 0.2890625, 0.453125, 1 / 1024
        ):
            style = self.styles[self.reg(D)]
            assert self.read(style + 0x275, 1) == b"\x01"  # outside the layout flow
            assert self.length(style, 0x1E8) == self.length(style, 0x1F0) == (0, 2)
            self.observed["settingsMarker"] = True
        if name == "SettingsFrame" and self.release:
            assert self.observed.pop("settingsMarker")
        if name == "GrowModal":
            if self.modern:
                assert self.word(self.reg(C)) == self.word(self.reg(C) + 16) == 0
            else:
                assert self.reg(D) == 0 and self.reg(R8) == 1 and self.reg(R9) == 8
                assert self.word(self.reg(SP) + 40) == 32
            self.write(self.reg(C), struct.pack("<QQ", 1, 0x60A000 + len(self.captures) * 32))
        if name == "ModalAny" and self.newest and self.observed.pop("cancelButton", 0):
            assert self.label(self.reg(D) + 0x150) == b"Uninstall CordPlus?"
            assert self.read(self.reg(D) + 0x3D4, 1) == b"\0"  # visible header
            assert self.word(self.reg(D) + 0x28) == self.word(self.reg(D) + 0x40) == 1
            self.observed["modals"] += 1
        if name == "ModalAny" and self.switches:
            modal = self.reg(D)
            assert self.length(modal, 0x90) == (1, 444)
            assert self.word(modal + 0x28) == self.word(modal + 0x40) == 1
            self.observed["dialogTitle"] = self.label(modal + 0x150)
        if name == "AddButton":
            if self.newest and self.read(self.symbols["PromptOpen"], 1) == b"\1":
                if not self.observed.get("cancelButton"):
                    footer = self.styles[self.reg(D)]
                    assert self.length(footer, 0x1E8) == (2, 1)
                    assert self.read(footer + 0x27C, 1) == b"\3"  # flex-end
                self.button(self.reg(R8), 65 + self.observed.get("cancelButton", 0))
                self.observed["cancelButton"] = 1
            else:
                self.button(self.reg(R8), 200 if self.switches else 64)
            self.observed["button"] = True
        if name == "Occlude" and "starId" not in self.observed:
            s = self.styles[self.reg(D)]
            assert self.read(s + 0x275, 1) == b"\x01"
            assert self.read(s + 0x279, 1) == self.read(s + 0x27C, 1) == b"\x04"
            assert all(self.length(s, 0x1C8 + i * 8) == (0, 0) for i in range(4))
            self.styles[self.reg(C)] = s
        if name == "ConfirmRow":
            assert (
                self.word(self.reg(SP) + 48) == 123
                and self.label(self.reg(R8))
                and self.label(self.reg(R9))
            )
            self.observed["rows"].append((self.reg(D) & 65535, self.read(self.reg(SP) + 40, 1)[0]))
        if name == "ConfirmModal":
            expected = (0x28D, 0x286, 0x215) if self.modern else (0x286, 0x27F, 0x20E)
            assert self.observed["rows"] == list(zip(expected, (0, 0, 1)))
            self.observed["rows"].clear()
            assert self.label(self.reg(D)) == b"Uninstall CordPlus?"
            self.button(self.reg(R9), 65)
            self.button(self.word(self.reg(SP) + 40), 66)
            self.observed["modals"] += 1
        if name == "FooterLink":
            assert self.label(self.reg(R9)) == ("CordPlus " + self.display).encode()
            assert (
                self.read(self.word(self.reg(SP) + 40), self.word(self.reg(SP) + 48))
                == b"https://www.cord.plus"
            )
            self.observed["footer"] = ["link"]
        if name == "AddDiv" and "footer" in self.observed:
            self.observed["footer"].append(self.reg(R8))

    def observe_process(self, name):
        if name == "Env":
            path = "C:\\Test User"
            self.write(self.reg(D), (path + "\0").encode("utf-16le"))
        if name == "Launch":
            helper, arg = (
                ("Uninstall.exe", "--confirmed")
                if self.observed.get("checkedUpdate")
                else ("Update-" + self.version + ".exe", "--check-updates")
            )
            if self.observed.get("opening"):
                helper, arg = "Update-" + self.version + ".exe", "--download"
            for ptr, expected in (
                (self.reg(C), "C:\\Test User\\CordPlus\\" + helper),
                (self.reg(D), helper + " " + arg),
            ):
                assert self.read(ptr, 2 * len(expected) + 2).decode("utf-16le") == expected + "\0"
            self.observed["launches"] += 1
            self.write(self.word(self.reg(SP) + 80), struct.pack("<QQII", 700, 701, 12, 13))
        if name == "WaitProcess":
            assert self.observed.get("checkedUpdate") and self.reg(C) == 700 and self.reg(D) == 0
        if name == "CloseObject":
            self.observed["closed"].append(self.reg(C))
        if name == "Dialog":
            raise AssertionError("Unexpected system prompt")

    def observe_switch(self, name):
        ident = bytes(self.read(self.reg(D), self.reg(R8))) if name == "MakeSwitch" else b""
        if ident.startswith(b"cordplus-option-"):
            key = ident.removeprefix(b"cordplus-option-")
            self.observed["option"] = (key.decode(), bool(self.reg(R9) & 255))
        elif ident in (b"cordplus-share", b"cordplus-show"):
            self.observed["pref"] = 67 if self.reg(R8) == len("cordplus-share") else 68
            self.observed["prefOn"] = bool(self.reg(R9) & 255)
        elif name == "MakeSwitch":
            self.observed["tileId"] = bytes(self.read(self.reg(D), self.reg(R8))).replace(
                b"cordplus-", b"cordplus-tile-", 1
            )
            if not self.release:
                assert self.read(self.reg(D), self.reg(R8)) == b"cordplus-probe"
            else:
                assert not (self.reg(R9) & 255)
            self.observed["checked"] = self.reg(R9) & 255
        if name == "SetTitle":
            s = self.reg(R8)
            assert self.word(s) == 24
            self.observed[name] = bytes(self.read(self.word(s + 8), self.word(s + 16)))
            self.layout.append(self.observed[name])
        if name == "Allocate":
            assert (self.reg(C), self.reg(D)) == ((32, 8) if self.modern else (8, 32))
        if name == "SwitchDiv" and "option" in self.observed:
            key, enabled = self.observed.pop("option")
            box = self.word(self.reg(D) + self.switch_capture)
            assert box == self.captures[-1]
            assert self.word(self.word(self.reg(D) + self.switch_capture + 8) + 32) == self.symbols["CheckPlugin"]
            self.switches[key] = (enabled, bytes(self.read(box + 16, 16)))
        elif name == "SwitchDiv" and "pref" in self.observed:
            index = self.observed.pop("pref")
            box = self.word(self.reg(D) + self.switch_capture)
            disabled = self.read(self.reg(D) + self.switch_capture + 17, 1)[0]
            assert self.label(self.reg(D) + 0xB0)
            assert disabled == (index == 68 and not self.options.get("Share", True))
            assert self.observed["prefOn"] == (
                not disabled and self.options.get("Share" if index == 67 else "Show", True)
            )
            if disabled:
                assert box == 0
                self.observed[index] = None
            else:
                assert box == self.captures[-1]
                self.observed[index] = bytes(self.read(box + 16, 16))
        elif name == "SwitchDiv":
            self.observed["switch"] = self.reg(C)
            s = self.reg(D) + 0xB0
            assert self.word(s) == 24
            self.observed["SetDetail"] = bytes(self.read(self.word(s + 8), self.word(s + 16)))
            if self.observed["tileId"].removeprefix(b"cordplus-tile-") == self.unavailable:
                assert self.observed["SetDetail"] == (
                    b"Disabled after a Discord update. Back in a future CordPlus release."
                )
                assert self.read(self.reg(D) + self.switch_capture + 17, 1) == b"\1"
                assert self.read(self.reg(D) + self.switch_capture, 16) == bytes(16)
                return
            assert self.word(self.reg(D) + self.switch_capture) == self.captures[-1]
            vtable = self.word(self.reg(D) + self.switch_capture + 8)
            self.observed["click"] = self.word(vtable + 32)

    def handle_preferences(self, name):
        if name in ("write", "read") and self.read(self.reg(C), 28).decode("utf-16le") == "PluginOptions\0":
            key = self.read(self.reg(D), 48).decode("utf-16le").split("\0")[0]
            if name == "read":
                assert self.reg(R8) == 1
                self.put(A, self.settings.get(key, 1))
            else:
                self.writes.append(key)
                if not self.observed.get("readOnly"):
                    self.settings[key] = self.read(self.reg(R8), 2) == b"1\0"
                self.put(A, not self.observed.get("readOnly"))
            self.put(IP, self.word(self.reg(SP)))
            self.put(SP, self.reg(SP) + 8)
            return True
        if name in ("write", "read") and self.read(self.reg(C), 14).decode("utf-16le") == "Badges\0":
            key = self.read(self.reg(D), 12).decode("utf-16le").split("\0")[0]
            assert key in ("Share", "Show")
            if name == "read":
                assert self.reg(R8) == 1
                self.put(A, self.options.get(key, 1))
            else:
                self.options[key] = self.read(self.reg(R8), 2) == b"1\0"
                self.put(A, 1)
            self.put(IP, self.word(self.reg(SP)))
            self.put(SP, self.reg(SP) + 8)
            return True
        if name in ("write", "read") and self.read(self.reg(C), 20).decode("utf-16le") == "Favorites\0":
            key = self.read(self.reg(D), 82).decode("utf-16le", errors="ignore").split("\0")[0].encode()
            if name == "read":
                self.put(A, int(key in self.favorites))
            else:
                (self.favorites.add if self.read(self.reg(R8), 2) == b"1\0" else self.favorites.remove)(key)
                self.put(A, 1)
            self.put(IP, self.word(self.reg(SP)))
            self.put(SP, self.reg(SP) + 8)
            return True
        return False

    def service(self, _, address, size, data):
        if address not in self.calls:
            return
        name = self.calls[address]
        if name == "AllocBytes":
            assert self.reg(D) == 8 and self.reg(C) in (0x280, 32)
            name = "AllocateHover" if self.reg(C) == 0x280 else "Allocate"
        assert self.reg(SP) % 16 == 8
        if name == "memcpy":
            self.write(self.reg(C), bytes(self.read(self.reg(D), self.reg(R8))))
        # A later tile can reuse a previous Div's stack slot.
        if name in ("Flex", "SwitchDiv", "TextBlock"):
            self.styles[self.reg(C)] = 0x630000 + len(self.allocated) * 0x400
            self.allocated.append(self.styles[self.reg(C)])
        self.observe_sidebar(name)
        self.observe_labels(name)
        self.observe_layout(name)
        self.observe_tiles(name)
        self.observe_dialog(name)
        self.observe_process(name)
        self.observe_switch(name)
        if self.handle_preferences(name):
            return
        if name == "write":
            assert self.read(self.reg(D), 12).decode("utf-16le") == "probe\0"
            self.values.append(self.read(self.reg(R8), 4).decode("utf-16le")[0])
        if name == "Notify":
            assert (self.reg(C), self.reg(D), self.reg(R8)) == (
                (123, 91, 4) if self.observed.get("frameClick") else (123, 42, 17)
            )
            self.observed["redraws"].append(self.reg(D))
            self.observed["changes"] = self.observed.get("changes", 0) + 1
        if name == "Allocate":
            self.captures.append(self.rc + 32 * len(self.captures))
        self.put(
            A,
            {
                "__security_check_cookie": self.reg(A),
                "Allocate": self.captures[-1] if self.captures else self.rc,
                "Env": 12,
                "Attributes": 32,
                "Launch": 1,
                "WaitProcess": self.observed.get("wait", 258),
                "write": 1,
                "read": 0,
                "DivStyle": self.styles.get(self.reg(C)),
                "AllocateHover": self.observed.get("hover"),
                "GrowModal": 2**64 - 1,
                "ReadField": 0x605000,
            }.get(name, self.reg(C)),
        )
        self.put(IP, self.word(self.reg(SP)))
        self.put(SP, self.reg(SP) + 8)

    def invoke(self, address, first, second, third=0):
        self.allocated.clear()
        self.captures.clear()
        self.styles.clear()
        self.tiles.clear()
        self.pairs.clear()
        self.stars.clear()
        self.gears.clear()
        self.switches.clear()
        self.layout.clear()
        self.write(0x630000, bytes(0x20000))
        self.put(SP, 0x62FF08)
        self.write(self.reg(SP), struct.pack("<Q", self.finish))
        self.put(C, first)
        self.put(D, second)
        self.put(R8, third)
        self.put(R9, 123)
        if self.newest and address == self.symbols["FrameWithPrompt"]:
            self.put(BX, self.owner)
        try:
            self.engine.emu_start(address, self.finish, count=60000)
        except Exception as error:
            raise AssertionError(f"Native UI at {self.reg(IP):x}") from error
        assert self.reg(IP) == self.finish
        assert not {"painted", "tileId", "starId", "nextStar", "hover", "heading", "divider"}.intersection(
            self.observed
        )
