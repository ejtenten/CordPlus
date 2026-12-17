#define CP_PLATFORM

struct PresenceRecord {
    Word hasId, id, hasGuild, guild, unused[2], hasUser, userId;
    Byte rest[45], status, devices[5];
};

struct PlatformCache {
    volatile Word entries[65536];
    volatile Word visible[65536];
};

// Both the member name and the message timestamp are Leyline rows.
struct Badge {
    unsigned sizeMode;
    float size;
    unsigned rgba, padding[3];
    unsigned short glyph;
    Byte mirror, visible;
};

static_assert(sizeof(Badge) == 28);
extern "C" {
    extern PlatformCache Devices;
    extern Byte Indicators;
    void* AddBadge(void*, Badge*);
}

namespace builtins {
    struct Plugin_platform_indicators : Defaults {
        static constexpr Panel panel = Panel::Devices;

        static bool start() {
            Indicators = 1;
            return true;
        }

        static void stop() { Indicators = 0; }
    };
} // namespace builtins

// A bucket preserves seven low snowflake bits, the value all other bits
// and four two-bit presence states. One aligned atomic publication on x64.
static unsigned bucket(Word id) {
    return unsigned(((id >> 22) ^ (id >> 13) ^ (id >> 7)) & 511) * 128 + unsigned(id & 127);
}

extern "C" void PresenceReady(const PresenceRecord* p) {
    Word id = p->hasId == 1 ? p->id : p->hasUser == 1 ? p->userId : 0;
    if (id < 128 || id >> 63) return;
    unsigned states = 0;
    if (p->status < 3) {
        for (unsigned i = 0; i < 4; ++i) {
            unsigned state = p->devices[i];
            if (i == 3 && state >= 3) state = p->devices[4];
            if (state < 3) states |= (state + 1) << (2 * i);
        }
    }
    unsigned slot = bucket(id);
    Devices.visible[slot] = p->status < 3 ? id : 0;
    Devices.entries[slot] = ((id >> 7) << 8) | states;
}

static bool visiblePresence(Word id) {
    return id >= 128 && !(id >> 63) && Devices.visible[bucket(id)] == id;
}

static unsigned devices(Word id, Option location) {
    if (!Indicators || !selected(location) || id < 128 || id >> 63) return 0;
    bool own = id == Plugins.account;
    if (own && !selected(Option::self)) return 0;
    Word value = Devices.entries[bucket(id)];
    unsigned states = (value >> 8) == (id >> 7) ? Byte(value) : 0;
    // The local desktop session need not appear in incoming presences.
    return own && !states ? Plugins.desktopStatus : states;
}

static unsigned tint(unsigned state) {
    return state == 1 ? 0x23a55aff : state == 2 ? 0xf0b232ff : 0xf23f43ff;
}

static void* addIndicators(void* row, Word id, Option location) {
    // Screen, MobilePhone, GlobeEarth, GameController in the host icon table.
#ifdef CP_101652
    constexpr unsigned short glyphs[] = {544, 413, 321, 318};
#else
    constexpr unsigned short glyphs[] = {537, 406, 314, 311};
#endif
    unsigned states = devices(id, location);
    for (unsigned i = 0; states && i < 4; ++i, states >>= 2) {
        if (!(states & 3)) continue;
        Badge badge = {6, 16, tint(states & 3), {}, glyphs[i], 0, 1};
        row = AddBadge(row, &badge);
    }
    return row;
}

static void addDeviceIcons(Div* row, unsigned states, float size) {
    if (!states) return;
    // The DM sidebar and profile header use GPUI instead of Leyline.
    Div icons;
    stack(&icons, false, 3);
    auto style = DivStyle(&icons);
    style[Style::AlignItems] = Style::Center; // vertically center each SVG within the group
    length(style, Style::PaddingLeft, 5);     // left padding
    length(style, Style::FlexShrink, 0, 1);   // keep the icon size when the name truncates
    for (unsigned i = 0; states && i < 4; ++i, states >>= 2) {
        if (!(states & 3)) continue;
        auto color = tint(states & 3);
        if (i == 0) icon(&icons, "icons/Screen.svg", color, size);
        if (i == 1) icon(&icons, "icons/MobilePhone.svg", color, size);
        if (i == 2) icon(&icons, "icons/GlobeEarth.svg", color, size);
        if (i == 3) icon(&icons, "icons/GameController.svg", color, size);
    }
    append(row, &icons);
}
