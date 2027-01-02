#pragma once

#include "rows.hpp"
#include "../gpui/click.hpp"
#include "../gpui/search.hpp"
#include "../settings/controls.hpp"

extern "C" {
    Any* BannerAny(Any*, void*, const void*);
    void RowHost(void*, const char*, Word, Any*);
    void* AddHost(void*, void*);
#ifdef CP_101652
    extern const Byte PluginPages[2];
    void AllocStart();
#else
    Word* CloneListener(Word*, Word*);
#endif
    void DropListener(Word*);
    void DeferSettings(Entity*, void*, void*, Word*);
}

// Retain Phoenix's own workspace resolver while the settings action is
// registered. Never retain a pointer to a rendered view or a stack closure.
#ifdef CP_101652
// In this profile the UI thread owns both Rc values. Phoenix inlines
// the two retains before its first allocation, then drops them together.
extern "C" void RememberSettings(Word* source, Word handler) {
    if (Badges.listener[0] != source[0] || Badges.listener[2] != source[2]) {
        ++*reinterpret_cast<Word*>(source[0]);
        ++*reinterpret_cast<Word*>(source[2]);
        if (Badges.listener[0]) DropListener(Badges.listener);
        for (unsigned i = 0; i != 4; ++i) Badges.listener[i] = source[i];
    }
    Badges.handler = handler;
    AllocStart();
}
#else
extern "C" Word* RememberSettings(Word* out, Word* source, Word handler) {
    if (Badges.listener[0] != source[0] || Badges.listener[2] != source[2]) {
        if (Badges.listener[0]) DropListener(Badges.listener);
        CloneListener(Badges.listener, source);
    }
    Badges.handler = handler;
    return CloneListener(out, source);
}
#endif

static void openBadgeSettings(void* window, void* app) {
    if (!window || !app || !Badges.handler || !Badges.listener[2]) return;
    auto methods = reinterpret_cast<Word*>(Badges.listener[3]);
    using Resolve = void (*)(Entity*, void*, void*);
    auto resolve = reinterpret_cast<Resolve>(methods[5]);
    Entity workspace;
    auto data = Badges.listener[2] + ((methods[2] + 15) & ~Word(15));
    resolve(&workspace, reinterpret_cast<void*>(data), app);
    if (!unsigned(workspace.handle[0])) return;

    // OpenUserSettings with an empty target list, no subsection or search,
    // the same route as CordPlus Ă˘â€ â€™ Settings and the registered open action.
#ifdef CP_101652
    const Word route = PluginPages[1];
#else
    constexpr Word route = 15;
#endif
    Word action[14] = {0, 8, 0, ~Word(1), 0, 0, 255, 0, 0, 0, 0, 0, route, Badges.handler};
    PromptOpen = 0;
    ShowPlugins = 2;
#ifdef CP_101989
    static_cast<Byte*>(app)[0x5f8] = 0;
#else
    static_cast<Byte*>(app)[0x5f0] = 0; // stop propagation to the enclosing row
#endif
    DeferSettings(&workspace, window, app, action);
    ReleaseField(&workspace);
}

static void badgeClick(Div* button, Action actionId) {
    auto methods = Badges.methods;
    methods[0] = 0;
    methods[1] = sizeof(Capture);
    methods[2] = alignof(Word);
    methods[3] = methods[4] = methods[5] = reinterpret_cast<Word>(&CheckPlugin);
    auto click = capture(nullptr, actionId);
    click->value.change = {false, false};
    PushClick(Interactivity(button) + 0x2e8, click, methods);
}

static void roundCorners(Byte* style, float radius) {
    for (unsigned i = 0; i < 4; ++i)
        length(style, Style::CornerRadii + 8 * i, radius);
}

static void place(Div* block, float x, float y, float w, float h) {
    stack(block, false, 0);
    auto style = DivStyle(block);
    style[Style::Position] = Style::Absolute;
    length(style, Style::Left, x);
    length(style, Style::Top, y);
    length(style, Style::Width, w);
    length(style, Style::Height, h);
}

static void shape(Div* parent, unsigned color, float x, float y, float w, float h, float radius) {
    Div block, painted;
    place(&block, x, y, w, h);
    roundCorners(DivStyle(&block), radius);
    Hsla fill;
    Color(&fill, color);
    Background(&painted, &block, &fill);
    append(parent, &painted);
}

constexpr float profileBadgeSize = 2 * rowBadgeSize + 2;

template <Word N>
static void sparkle(Div* face, const char (&path)[N], float x, float y, float size, bool profile) {
    auto paint = [&](float left, float top, unsigned color) {
        Div layer;
        place(&layer, left, top, size, size);
        icon(&layer, path, color, size);
        append(face, &layer);
    };
    if (profile) {
        // GPUI tints the whole SVG mask. Offset it by one pixel in each
        // direction to trace the points against a busy profile banner.
        constexpr unsigned edge = 0x20152299;
        paint(x - 1, y, edge);
        paint(x + 1, y, edge);
        paint(x, y - 1, edge);
        paint(x, y + 1, edge);
    }
    paint(x, y, badgeCoral);
}

static void badgeArt(Div* face, bool profile) {
    // Both assets are native, single four-point stars in this Phoenix build.
    constexpr float large = 12.5f, small = 7;
    float scale = profile ? 2.0f : 1.0f;
    float inset = profile ? 1.0f : 0.0f;
    sparkle(face, "features_ui/conjure/conjure-wand-sparkle-large.svg", inset,
            inset + (rowBadgeSize - large) * scale, large * scale, profile);
    sparkle(face, "features_ui/conjure/conjure-wand-sparkle-small.svg",
            inset + (rowBadgeSize - small) * scale, inset, small * scale, profile);
}

// Open towards the inside of the banner. Keep the hitbox on the mark.
__declspec(noinline) static void badgeTooltip(Div* button, Option location, bool toRight) {
    const bool profile = location == Option::profiles;
    const unsigned ink = location == Option::chat ? 0x29292eff : 0x18181cff;
    const float mid = (profile ? profileBadgeSize : rowBadgeSize) / 2;
    // Phoenix clips the name line to 20 logical pixels. A profile-sized
    // bubble loses most of its rounded corners inside that clip.
    const float height = profile ? 30.f : 20.f;
    shape(button, ink, toRight ? profileBadgeSize + 4 : -9, mid - 1, 5, 2, 1);
    shape(button, ink, toRight ? profileBadgeSize + 6 : -10, mid - 3, 4, 6, 1);
    shape(button, ink, toRight ? profileBadgeSize + 8 : -12, mid - 5, 4, 10, 1);
    Div bubble, labeled, painted;
    place(&bubble, toRight ? profileBadgeSize + 9 : -137, mid - height / 2, 128, height);
    auto style = DivStyle(&bubble);
    style[Style::AlignItems] = style[Style::JustifyContent] = Style::Center;
    roundCorners(style, 8);
    auto text = literal("CordPlus user");
    Label label;
    MakeLabel(&label, 0x12, &text, &SettingsLocation);
    label.tone = 1;
    AddLabel(&labeled, &bubble, &label);
    Hsla fill;
    Color(&fill, ink);
    Background(&painted, &labeled, &fill);
    append(button, &painted);
}

struct BannerBounds {
    float right, bottom;
};

constexpr float badgeInsetX = 10, badgeInsetY = 8;

// A full profile can supply the banner itself (relative right/bottom)
// or a dialog containing the banner (explicit bounds in logical pixels).
__declspec(noinline) static void badgeButton(Div* out, Option location, const BannerBounds* banner = nullptr) {
    const bool profile = location == Option::profiles;
    Div base, blocker, target;
    float size = profile ? profileBadgeSize : rowBadgeSize;
    stack(&base, false, 0);
    auto style = DivStyle(&base);
    style[Style::Cursor] = Style::Pointer;
    length(style, Style::Width, size);
    length(style, Style::Height, size);
    length(style, Style::FlexShrink, 0, 1);
    if (profile) {
        style[Style::Position] = Style::Absolute;
        if (!banner) {
            length(style, Style::Left, 12);
            length(style, Style::Top, 12);
        } else if (banner->right > 0) {
            length(style, Style::Left, banner->right - size - badgeInsetX);
            length(style, Style::Top, banner->bottom - size - badgeInsetY);
        } else {
            length(style, Style::Right, badgeInsetX);
            length(style, Style::Bottom, badgeInsetY);
        }
    }
    style[Style::OverflowX] = 1; // Clip
    badgeArt(&base, profile);
    badgeTooltip(&base, location, profile && !banner);
    Occlude(&blocker, &base);
    static constexpr char key[] = "cordplus-user-badge";
    DivId(&target, &blocker, key, sizeof(key) - 1);
    StyleRefinement hover;
    MakeStyle(&hover);
    hover.data[Style::OverflowX] = 0; // Visible
    DivHover(out, &target, &hover);
    badgeClick(out, badgeLink);
}

constexpr float badgeLeft = 6, badgeRight = 4;
constexpr float badgeWidth = badgeLeft + rowBadgeSize + badgeRight;

// Keep the DM gutters outside the clickable mark.
static void rowBadge(Div* out, Option location) {
    bool hosted = location != Option::dmList;
    Div mark, padded;
    badgeButton(&mark, location);
    stack(&padded, false, 0);
    auto style = DivStyle(&padded);
    length(style, Style::PaddingLeft, badgeLeft);
    length(style, Style::PaddingRight, badgeRight);
    length(style, Style::Width, badgeWidth);
    if (hosted) {
        length(style, Style::MinWidth, badgeWidth);
        length(style, Style::Height, rowBadgeSize);
    }
    length(style, Style::FlexShrink, 0, 1);
    style[Style::AlignItems] = Style::Center;
    AddDiv(out, &padded, &mark);
}

static void addRowBadge(Div* row, Word id) {
    if (!showBadge(id)) return;
    Div mark;
    rowBadge(&mark, Option::dmList);
    append(row, &mark);
}

// At the Leyline -> GPUI boundary the four optional tints are expanded.
// These call sites build a temporary value with no owned SVG or handler.
struct LeylineIcon {
    Byte prefix[0x20];
    unsigned hasColor, rgba;
    Byte otherTints[0x18];
    unsigned sizeMode;
    float size;
    Byte style[0x28];
    unsigned short glyph;
};

extern "C" Any* NativeIcon(Any*, LeylineIcon*, void*, void*);

extern "C" Any* MemberIcon(Any* out, LeylineIcon* icon, void* theme, void* app) {
    if (icon->glyph != memberSparkles || icon->sizeMode != 6 || icon->size != memberSlotSize ||
        icon->hasColor != 1 || icon->rgba != badgeCoral)
        return NativeIcon(out, icon, theme, app);

    Div button;
    badgeButton(&button, Option::members);
    IntoAny(out, &button);
    return out;
}

static void* addChatBadge(void* row) {
    Div button;
    rowBadge(&button, Option::chat);
    Any child;
    IntoAny(&child, &button);
#ifdef CP_101989
    alignas(8) Byte host[0x168];
#elif defined(CP_101652)
    alignas(8) Byte host[0x160];
#else
    alignas(8) Byte host[0x148];
#endif
    static constexpr char chat[] = "cordplus-chat";
    RowHost(host, chat, sizeof(chat) - 1, &child);
    return AddHost(row, host);
}

#ifndef CP_101652
extern "C" Any* ProfileName(Any* out, Div* name, Word id) {
    if (unsigned states = devices(id, Option::profiles)) {
        Div row;
        stack(&row, false, 0);
        DivStyle(&row)[Style::AlignItems] = Style::Center; // center the icon group on the name's line box
        append(&row, name);
        addDeviceIcons(&row, states, 20);
        IntoAny(out, &row);
    } else
        IntoAny(out, name);
    return out;
}

#endif

#ifdef CP_101989
struct ProfileDialog {
    Byte tall, wide, verticalPadding, horizontalPadding;
    float width, height;
};

// The shared modal owns both columns. The banner ends inside the left
// card, not at the far edge of the dialog. Use the current layout on
// every render, including the compact view and changes to display scale.
static BannerBounds dialogBanner(const ProfileDialog& dialog) {
    const float inset = dialog.wide ? 48.f : 32.f;
    const float gap = dialog.wide ? 32.f : 16.f;
    const float available = (dialog.width - gap) * .5f - inset;
    const float width = available < 400 ? available : 400;
    return {inset + width, inset + 140};
}

extern "C" Div* SharedProfileWithBadge(Div* out, Div* parent, Any* content, Word id,
                                       const ProfileDialog* dialog) {
    AddName(out, parent, content);
    if (showBadge(id)) {
        Div mark;
        auto banner = dialogBanner(*dialog);
        badgeButton(&mark, Option::profiles, &banner);
        append(out, &mark);
    }
    return out;
}
#endif

static Any* profileBanner(Any* out, void* banner, const void* location, Word id, bool full) {
    if (!showBadge(id)) return BannerAny(out, banner, location);
    Any art;
    BannerAny(&art, banner, location);
    Div frame, mark;
    stack(&frame, true, 0);
    fullWidth(&frame);
    length(DivStyle(&frame), Style::Height, 1, 2);
    PushChild(frame.data + 0x40, &art);
    constexpr BannerBounds frameBounds = {};
    badgeButton(&mark, Option::profiles, full ? &frameBounds : nullptr);
    append(&frame, &mark);
    IntoAny(out, &frame);
    return out;
}

extern "C" Any* BannerWithBadge(Any* out, void* banner, const void* location, Word id) {
    return profileBanner(out, banner, location, id, false);
}

extern "C" Any* ModalBanner(Any* out, void* banner, const void* location, Word id) {
    return profileBanner(out, banner, location, id, true);
}
