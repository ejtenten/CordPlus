#pragma once

#include "presence.hpp"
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
    // the same route as CordPlus â†’ Settings and the registered open action.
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

constexpr float rowBadgeSize = 16, profileBadgeSize = 2 * rowBadgeSize + 2;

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
    constexpr unsigned coral = 0xff7151ff;
    paint(x, y, coral);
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

// Position the bubble inside the banner, outside the button's hitbox.
// Only the profile button allows its overflow to paint while hovered.
__declspec(noinline) static void badgeTooltip(Div* button) {
    constexpr unsigned ink = 0x18181cff;
    constexpr float mid = profileBadgeSize / 2;
    shape(button, ink, profileBadgeSize + 4, mid - 1, 5, 2, 1);
    shape(button, ink, profileBadgeSize + 6, mid - 3, 4, 6, 1);
    shape(button, ink, profileBadgeSize + 8, mid - 5, 4, 10, 1);
    Div bubble, labeled, painted;
    place(&bubble, profileBadgeSize + 9, mid - 15, 128, 30);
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

__declspec(noinline) static void badgeButton(Div* out, bool profile) {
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
        style[Style::OverflowX] = 1; // Clip
        length(style, Style::Left, 12);
        length(style, Style::Top, 12);
    }
    badgeArt(&base, profile);
    if (profile) badgeTooltip(&base);
    Occlude(&blocker, &base);
    constexpr char key[] = "cordplus-user-badge";
    DivId(profile ? &target : out, &blocker, key, sizeof(key) - 1);
    if (profile) {
        StyleRefinement hover;
        MakeStyle(&hover);
        hover.data[Style::OverflowX] = 0; // Visible
        DivHover(out, &target, &hover);
    }
    badgeClick(out, badgeLink);
}

// Keep the gutters inside the Leyline host and outside the clickable mark.
static void rowBadge(Div* out) {
    Div mark, padded;
    badgeButton(&mark, false);
    stack(&padded, false, 0);
    auto style = DivStyle(&padded);
    constexpr float left = 6, right = 4;
    length(style, Style::PaddingLeft, left);
    length(style, Style::PaddingRight, right);
    length(style, Style::Width, left + rowBadgeSize + right);
    length(style, Style::FlexShrink, 0, 1);
    style[Style::AlignItems] = Style::Center;
    AddDiv(out, &padded, &mark);
}

static void addRowBadge(Div* row, Word id) {
    if (!showBadge(id)) return;
    Div mark;
    rowBadge(&mark);
    append(row, &mark);
}

__declspec(noinline) static void* addMemberBadge(void* row, Word id) {
    if (!showBadge(id)) return row;
    Div mark;
    rowBadge(&mark);
    Any child;
    IntoAny(&child, &mark);
    constexpr char key[] = "cordplus-member";
#ifdef CP_101989
    alignas(8) Byte host[0x168];
#elif defined(CP_101652)
    alignas(8) Byte host[0x160];
#else
    alignas(8) Byte host[0x148];
#endif
    RowHost(host, key, sizeof(key) - 1, &child);
    return AddHost(row, host);
}

#ifndef CP_101652
extern "C" Any* ProfileName(Any* out, Div* name, Word id) {
    unsigned states = devices(id, Option::profiles);
    Div actions;
    bool extra = actionRow(&actions,id,4);
    if (states || extra) {
        Div row;
        stack(&row, false, 0);
        DivStyle(&row)[Style::AlignItems] = Style::Center; // center the icon group on the name's line box
        append(&row, name);
        if (states) addDeviceIcons(&row, states, 20);
        if (extra) append(&row,&actions);
        IntoAny(out, &row);
    } else
        IntoAny(out, name);
    return out;
}

#endif

extern "C" Any* BannerWithBadge(Any* out, void* banner, const void* location, Word id) {
    if (Badges.view && (Badges.view->feed.flags & 4) && Badges.tick) {
        Badges.view->feed.profile = id;
        Badges.view->feed.profileTick = Badges.tick();
    }
    if (!showBadge(id)) return BannerAny(out, banner, location);
    Any art;
    BannerAny(&art, banner, location);
    Div frame, mark;
    stack(&frame, true, 0);
    fullWidth(&frame);
    length(DivStyle(&frame), Style::Height, 1, 2);
    PushChild(frame.data + 0x40, &art);
    badgeButton(&mark, true);
    append(&frame, &mark);
    IntoAny(out, &frame);
    return out;
}
