#pragma once

#include "icons.hpp"
#include "../gpui/search.hpp"
#include "../gpui/click.hpp"
#include "controls.hpp"
#include "../runtime/manager.hpp"

// The star and clickable card are siblings. The opaque hitbox prevents a
// star click from also reaching the card's switch under it.
__declspec(noinline) static void starButton(Div* tile, Context* ctx, unsigned index, const char* id,
                                            Word size) {
    Div star, blocker, identified, button;
    stack(&star, false, 0);
    auto style = DivStyle(&star);
    style[Style::Position] = Style::Absolute;
    style[Style::AlignItems] = style[Style::JustifyContent] = Style::Center;
    style[Style::Cursor] = Style::Pointer;
    length(style, Style::Right, starInset);  // right
    length(style, Style::Bottom, starInset); // bottom
    length(style, Style::Width, starSize);
    length(style, Style::Height, starSize);
    for (unsigned i = 0; i < 4; ++i)
        length(style, Style::CornerRadii + 8 * i, 8);
    bool selected = Plugins.favorite[index];
    if (selected)
        icon(&star, "icons/Star.svg", 0xff906cff, 22);
    else
        icon(&star, "icons/StarOutline.svg", 0x969daaff, 22);
    Occlude(&blocker, &star);
    DivId(&identified, &blocker, id, size);
    hoverBackground(&button, &identified, 0xff906c38);
    auto click = capture(ctx, favoriteBase + index);
    click->value.change = {!selected, false};
    PushClick(Interactivity(&button) + 0x2e8, click, Prefs.methods);
    append(tile, &button);
}

// Two equal flex children share the width left after the 12 px gap. The
// second slot can stay empty, without a background, ID or click handler.
static void tileSlot(Div* slot) {
    stack(slot, true, 0);
    length(DivStyle(slot), Style::Width, 0);
    grow(slot);
}

struct PluginGrid {
    Div list, pair;
    unsigned count;

    void start() {
        count = 0;
        stack(&list, true, 12);
        fullWidth(&list);
    }

    void add(Div* tile) {
        if (count % 2 == 0) {
            stack(&pair, false, 12);
            fullWidth(&pair);
        }
        append(&pair, tile);
        if (++count % 2 == 0) append(&list, &pair);
    }

    void finish(Div* parent) {
        if (!count) sectionText(&list, "No plugins found", true);
        if (count % 2) {
            Div empty;
            tileSlot(&empty);
            add(&empty);
        }
        append(parent, &list);
    }
};

template <PluginIcon G, Word I, Word T, Word S, Word N, Word M>
__declspec(noinline) static void
pluginTile(PluginGrid* grid, Context* ctx, Query query, unsigned index, const char (&id)[I],
           const char (&tileId)[T], const char (&starId)[S], const char (&title)[N], const char (&about)[M]) {
    if (!query.matches(title, N - 1) && !query.matches(about, M - 1)) return;
    Switch control, seed;
    auto name = literal(title);
    auto description = literal(about);
    bool enabled = Plugins.enabled[index];
    MakeSwitch(&seed, id, I - 1, enabled);
    SetTitle(&control, &seed, &name);
    // The rich description builder accepts Vec<Span>. Use the vacant
    // plain-text slot of this newly constructed control instead.
    control.detail = description;
    auto click = capture(ctx, index);
    click->strong = 2; // One owner in the switch, one in the card's click list.
    click->value.change = {!enabled, false};
    control.capture = click;
    control.methods = Prefs.methods;
    Div row, card, result, tile;
    SwitchDiv(&row, &control);
    // Let the switch row grow into the space left by the glyph and padding.
    length(DivStyle(&row), Style::Width, 0);
    grow(&row);
    tileSlot(&tile);
    stack(&card, false, 10);
    fullWidth(&card);
    auto style = DivStyle(&card);
    style[Style::AlignItems] = Style::Center;
    style[Style::Cursor] = Style::Pointer; // pointing hand
    grow(&card);
    pluginIcon<G>(&card);
    append(&card, &row);
    surface(&result, &card);
    // Give the painted Div a stable ID distinct from the nested switch.
    DivId(&card, &result, tileId, T - 1);
    PushClick(Interactivity(&card) + 0x2e8, click, Prefs.methods);
    append(&tile, &card);
    starButton(&tile, ctx, index, starId, S - 1);
    grid->add(&tile);
}

#if CP_COUNT
__declspec(noinline) static void pluginSection(Div* parent, Context* ctx, Query query, bool favorites) {
    if (favorites)
        sectionText(parent, "Favorites");
    else
        sectionText(parent, "CordPlus Plugins");
    PluginGrid grid;
    grid.start();
#define CP_ROW(n, id, label, about, initial)                                                                 \
    if (Plugins.favorite[n] == favorites)                                                                    \
        pluginTile<glyph(#id)>(&grid, ctx, query, n, "cordplus-" #id, "cordplus-tile-" #id,                  \
                               "cordplus-star-" #id, label, about);
    CP_EACH(CP_ROW)
#undef CP_ROW
    grid.finish(parent);
}
#endif
