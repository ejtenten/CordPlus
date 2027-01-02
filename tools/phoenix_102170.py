"""Phoenix 2.0.102170 uses the same GPUI ABI and object files as 101989.
Only the addresses below changed. Verify every site against the signed reference.
"""
import phoenix_101989 as previous

VERSION = "2.0.102170"
ORIGINAL = "603a3b6a4b431b7249705f63b1ecaad4e4c4655caa3a886cdf420afd86270a10"
UI = 0x21F0D000
STATE = UI + (previous.STATE - previous.UI)
STATE_SIZE = previous.STATE_SIZE
END_OF_SECTIONS = 0x21EFB200
TEXT_END = 0x14111400
DATA_END = 0x2066BE00
CATEGORY_COUNT = previous.CATEGORY_COUNT
CF_DIRECTORY = 0x1AD76910
CF_RVA = 0x1ADFABFC
CF_TABLE = CF_RVA - 0xC00
CF_COUNT = 208308
CF_SIZE = CF_COUNT * 4
PLUGINS = previous.PLUGINS

SETTINGS = {key: value + (UI - previous.UI if value >= previous.STATE else 0)
            for key, value in previous.SETTINGS.items()}
SETTINGS.update({
    "NativeCategories": 0x14128738,
    "SettingsLocation": 0x14128930,
    "MakeString": 0xDD06383,
    "DivNew": 0xCFD6E10,
    "Flex": 0xCFFF490,
    "AddDiv": 0xCF40570,
    "IntoAny": 0xCFFF9F0,
    "Color": 0xD3BCADE,
    "DivStyle": 0xCFEB2F0,
    "MakeStyle": 0xCFF1540,
    "Interactivity": 0xCFEC4F0,
    "MakeButton": 0xE7AA31F,
    "SearchId": 0xF518AA8,
    "AddSearch": 0xF55D641,
    "MakeSwitch": 0xF53D388,
    "AllocFailure": 0x13ECDD10,
    "Dialog": 0x1AECB9E8,
    "BannerAny": 0xE336A48,
    "RowHost": 0xE0FD120,
    "LocalLocation": 0x17F45E00,
    "GearTitle": 0x1A60AB51,
    "GearContinue": 0x12B664B9,
    "AccountContinue": 0x12B587E6,
    "WrapMemberName": 0x125278C0,
    "WrapChannelMember": 0x125276FA,
    "AddName": 0xDCDDA70,
    "PushChild": 0xCF3B220,
    "EraseCached": 0xCC5F0B0,
    "WritableMessage": 0xCD51B90,
    "DeleteCaller": 0xCE232FA,
    "LocalCaller": 0xC1AB347,
    "SelfCaller": 0xC8318D7,
    "DropIds": 0xCE719F4,
    "NotifyDeletes": 0xCE255A9,
    "NotificationsDone": 0xCE25616,
    "RemoveLocal": 0xC1AB1B0,
    "ComposerTyping": 0xC9AE480,
    "ComposerLocation": 0x14911540,
    "ReadClient": 0xC847860,
    "FindChannel": 0xCC57050,
    "Relationship": 0xCD869B0,
    "NativeCalendar": 0xE855BE0,
    "NativeClock": 0xE855990,
    "FormatTimestamp": 0xE855E60,
    "NativeZoomLimit": 0xF3F4147,
    "RenderScene": 0x119F1660,
    "GeneralQuads": 0x119E5F70,
    "DrawQuads": 0x12184860,
    "CloseObject": 0x1AECACD0,
    "Directory": 0x1AECAD00,
    "Launch": 0x1AECAD60,
    "Env": 0x1AECAF40,
    "Attributes": 0x1AECAF68,
    "Module": 0x1AECAFF0,
    "Symbol": 0x1AECB038,
    "WaitProcess": 0x1AECB5E0,
    "__security_cookie": 0x2065C200,
    "__security_check_cookie": 0x13912F90,
    "memcpy": 0x13C32D70,
})

# 101989 RVA -> new RVA and original instruction bytes.
MOVED = {
    0x67AB96B: (0x67AB96B, "e8004c7906"),
    0x17444C: (0x17444C, "488d0de542fb13"),
    0x12B60C02: (0x12B664B2, "488d059846aa07"),
    0x11A7EC5: (0x11A7EC5, "e8a65bb30c"),
    0x115025C: (0x115025C, "e8e7671e0d"),
    0x12B52F30: (0x12B587E0, "8a8740050000"),
    0x15B23F9: (0x15B23F9, "e872b6720c"),
    0x115EEF1: (0x115EEF1, "e87aebb70c"),
    0xDDD2402: (0xDDF3122, "e899477304"),
    0xDDD263F: (0xDDF335F, "e85c457304"),
    0xDDD7F31: (0xDDF8C51, "e86aec7204"),
    0xDDD8172: (0xDDF8E92, "e829ea7204"),
    0x124A98C1: (0x124AF171, "e884850700"),
    0x124A9B03: (0x124AF3B3, "e842830700"),
    0x124AF62F: (0x124B4EDF, "e8dc290700"),
    0x124AF871: (0x124B5121, "e89a270700"),
    0xCC6A779: (0xCC6C4E9, "e8c22bffff"),
    0xCE23832: (0xCE255A2, "488b8550080000"),
    0xCDE60E0: (0xCDE7E50, "e89b8ccbfe"),
    0xCDE5983: (0xCDE76F3, "e878b6e406"),
    0xCDE7398: (0xCDE9108, "e8639ce406"),
    0x613AAC8: (0x613AAC8, "e8b3398706"),
    0xC9AC71D: (0xC9AE46D, "e80e000000"),
    0x7F86EC9: (0x7F86EC9, "e812ed8c06"),
    0x7F86FBD: (0x7F86FBD, "e8cee98c06"),
    0x7F8703A: (0x7F8703A, "e851e98c06"),
    0x54DE778: (0x54DE778, "e9ca59f109"),
    0x119F71D2: (0x119FCA82, "e8d94bffff"),
    0x119EE0CB: (0x119F397B, "e8f025ffff"),
    0x11A1BD6D: (0x11A2161D, "e83e327600"),
    0x11A1D9A5: (0x11A23255, "e806167600"),
}
WIDGETS = tuple((*MOVED.get(rva, (rva, raw)), name) for rva, raw, name in previous.WIDGETS)
