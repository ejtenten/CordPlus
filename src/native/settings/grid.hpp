#pragma once

#include "icons.hpp"
#include "../gpui/search.hpp"
#include "../gpui/click.hpp"
#include "controls.hpp"
#include "../runtime/manager.hpp"

// The card, gear and star are siblings. Each icon occludes the card's switch.
__declspec(noinline) static void tileButton(Div* tile, Context* ctx, unsigned index, const char* id,
                                            Word size, bool selected, Panel panel = Panel::None) {
    bool info = panel == Panel::Failure;
    bool gear = !info && panel != Panel::None;
    Div base, blocker, identified, button;
    stack(&base, false, 0);
    auto style = DivStyle(&base);
    style[Style::Position] = Style::Absolute;
    style[Style::AlignItems] = style[Style::JustifyContent] = Style::Center;
    style[Style::Cursor] = Style::Pointer;
    length(style, Style::Right, gear ? starInset + starSize + 2 : starInset);
    length(style, info ? Style::Top : Style::Bottom, starInset);
    length(style, Style::Width, starSize);
    length(style, Style::Height, starSize);
    for (unsigned i = 0; i < 4; ++i)
        length(style, Style::CornerRadii + 8 * i, 8);
    bool custom = index >= communityToggle;
    unsigned slot = index - communityToggle;
    if (info)
        icon(&base, "icons/CircleInformation.svg", 0xb5bac1ff, 20);
    else if (gear)
        icon(&base, "icons/Settings.svg", 0x969daaff, 22);
    else if (selected)
        icon(&base, "icons/Star.svg", 0xff906cff, 22);
    else
        icon(&base, "icons/StarOutline.svg", 0x969daaff, 22);
    Occlude(&blocker, &base);
    DivId(&identified, &blocker, id, size);
    hoverBackground(&button, &identified, gear || info ? 0x858ea338 : 0xff906c38);
    unsigned target = custom ? (info ? communityInfo : gear ? communityGear : communityStar) + slot
                             : gear ? gearBase + unsigned(panel) : favoriteBase + index;
    auto click = capture(ctx, target);
    if (!gear || custom) click->value.change = {!info && !selected, false};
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
    bool favorites;

    void start(bool isFavorites = false) {
        favorites = isFavorites;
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

// Share the builder across all entries to keep the compiled settings view
// within its fixed section, regardless of the different label lengths.
struct TileInfo {
    PluginIcon icon;
    Panel panel;
    SharedString id, tile, star, gear, name, description;
};

__declspec(noinline) static void sourceLabel(Div* tile, bool custom, bool update) {
    Div base, result;
    stack(&base, false, 6);
    auto style = DivStyle(&base);
    style[Style::Position] = Style::Absolute;
    length(style, Style::Bottom, starInset);
    length(style, Style::Left, 16);
    length(style, Style::Height, starSize);
    style[Style::AlignItems] = Style::Center;
    auto text = custom ? literal("Community") : literal("Official");
    Label label;
    MakeLabel(&label, 0x12, &text, &SettingsLocation);
    if (custom) {
        label.tone = 2;
    } else {
        // A theme tone overwrites the Div text style when Mana renders the label.
        label.tone = 10;
        label.rgba = 0xff765eff;
    }
    AddLabel(&result, &base, &label);
    if (update) icon(&result, "icons/Download.svg", 0x42c995ff, 16);
    append(tile, &result);
}

__declspec(noinline) static void updatedRow(Div* card, Div* row) {
    Div column, labeled;
    stack(&column, true, 4);
    length(DivStyle(&column), Style::Width, 0);
    grow(&column);
    fullWidth(row);
    append(&column, row);
    auto text = literal("Update available");
    Label label;
    MakeLabel(&label, 0x12, &text, &SettingsLocation);
    label.tone = 10;
    label.rgba = 0x42c995ff;
    AddLabel(&labeled, &column, &label);
    append(card, &labeled);
}

__declspec(noinline) static void pluginTile(PluginGrid* grid, Context* ctx, Query query, unsigned index,
                                           TileInfo info) {
    if (!query.matches(info.name.text, info.name.size) &&
        !query.matches(info.description.text, info.description.size))
        return;
    Switch control, seed;
    bool custom = index >= communityToggle;
    unsigned flags = custom ? Badges.view->community.cards[index - communityToggle].flags : 0;
    bool blocked = custom ? (flags & (8 | 16)) != 0 : unavailable(index);
    bool enabled = !blocked && (custom ? (flags & 2) != 0 : Plugins.enabled[index]);
    MakeSwitch(&seed, info.id.text, info.id.size, enabled);
    SetTitle(&control, &seed, &info.name);
    // The rich description builder accepts Vec<Span>. Use the vacant
    // plain-text slot of this newly constructed control instead.
    control.detail = (flags & 8) ? literal("Disabled after an error. Select the info icon for details.")
                     : blocked ? literal("Disabled after a Discord update. Back in a future CordPlus release.")
                               : info.description;
    Rc* click = nullptr;
    if (blocked) {
        control.flags[1] = 1;
        control.capture = nullptr;
        control.methods = nullptr;
    } else {
        click = capture(ctx, index);
        click->strong = 2; // One owner in the switch, one in the card's click list.
        click->value.change = {!enabled, false};
        control.capture = click;
        control.methods = Prefs.methods;
    }
    Div row, card, result, tile;
    SwitchDiv(&row, &control);
    tileSlot(&tile);
    stack(&card, false, 10);
    fullWidth(&card);
    auto style = DivStyle(&card);
    style[Style::AlignItems] = Style::Center;
    if (!blocked) style[Style::Cursor] = Style::Pointer;
    grow(&card);
    pluginIcon(&card, info.icon, blocked);
    if (flags & 32) {
        updatedRow(&card, &row);
    } else {
        length(DivStyle(&row), Style::Width, 0);
        grow(&row);
        append(&card, &row);
    }
    surface(&result, &card);
    if (flags & 8) length(DivStyle(&result), Style::PaddingRight, 47);
    // Give the painted Div a stable ID distinct from the nested switch.
    DivId(&card, &result, info.tile.text, info.tile.size);
    if (click) PushClick(Interactivity(&card) + 0x2e8, click, Prefs.methods);
    append(&tile, &card);
    sourceLabel(&tile, custom, (flags & 32) != 0);
    if (flags & 8) {
        auto& id = Badges.view->community.cards[index - communityToggle].info;
        tileButton(&tile, ctx, index, const_cast<const char*>(id), sizeof(id) - 1, false, Panel::Failure);
    }
    if ((!blocked || custom) && info.panel != Panel::None)
        tileButton(&tile, ctx, index, info.gear.text, info.gear.size, grid->favorites, info.panel);
    tileButton(&tile, ctx, index, info.star.text, info.star.size, grid->favorites);
    grid->add(&tile);
}

template <Word N> static SharedString cardString(const volatile char (&value)[N]) {
    Word n = 0;
    while (n < N && value[n]) ++n;
    return {24, const_cast<const char*>(value), n};
}

__declspec(noinline) static void communityTiles(PluginGrid* grid, Context* ctx, Query query, const Word* slots) {
    for (unsigned i = 0; i < 256; ++i) {
        if (!(slots[i / 64] & (Word(1) << (i % 64)))) continue;
        auto& card = Badges.view->community.cards[i];
        pluginTile(grid, ctx, query, communityToggle + i,
                   {PluginIcon::Default, Panel::Community, cardString(card.id), cardString(card.tile),
                    cardString(card.star), cardString(card.gear), cardString(card.name),
                    cardString(card.description)});
    }
}

__declspec(noinline) static void pluginSection(Div* parent, Context* ctx, Query query, bool favorites,
                                              const Word* customFavorites) {
    if (favorites)
        sectionText(parent, "Favorites");
    else
        sectionText(parent, "CordPlus Plugins");
    PluginGrid grid;
    grid.start(favorites);
#if CP_COUNT
#define CP_ROW(n, id, label, about, initial)                                                                 \
    if (Plugins.favorite[n] == favorites)                                                                    \
        pluginTile(&grid, ctx, query, n,                                                                     \
                   {glyph(#id), builtins::Plugin_##id::panel, literal("cordplus-" #id),                      \
                    literal("cordplus-tile-" #id), literal("cordplus-star-" #id),                            \
                    literal("cordplus-gear-" #id), literal(label), literal(about)});
    CP_EACH(CP_ROW)
#undef CP_ROW
#endif
    if (favorites) communityTiles(&grid, ctx, query, customFavorites);
    grid.finish(parent);
}

__declspec(noinline) static void communitySection(Div* parent, Context* ctx, Query query, const Word* slots) {
    Div row, heading, result;
    stack(&row, false, 10);
    fullWidth(&row);
    DivStyle(&row)[Style::AlignItems] = Style::Center;
    stack(&heading, true, 0);
    grow(&heading);
    sectionText(&heading, "Custom Plugins");
    append(&row, &heading);
    Button add;
    action(&add, ctx, addCommunity, "cp-add-plugin", "+ Add Plugin");
    add.variant = 0;
    add.capture->value.change = {false, false};
    AddButton(&result, &row, &add);
    append(parent, &result);
    auto view = Badges.view;
    if (!view) {
        if (query.size) sectionText(parent, "No plugins found", true);
        return;
    }
    if (view->community.error)
        sectionText(parent, "A community plugin failed. Check its settings.", true);
    PluginGrid grid;
    grid.start();
    communityTiles(&grid, ctx, query, slots);
    if (grid.count || query.size) grid.finish(parent);
}

static bool libraryMatches(Query query, const volatile LibraryCard& card) {
    if (!card.status) return false;
    if (!query.size) return true;
    auto name = cardString(card.name);
    auto description = cardString(card.description);
    auto author = cardString(card.author);
    return query.matches(name.text, name.size) || query.matches(description.text, description.size) ||
           query.matches(author.text, author.size);
}

__declspec(noinline) static void libraryTile(PluginGrid* grid, Context* ctx,
                                            const volatile LibraryCard& card, unsigned index) {
    unsigned status = card.status;
    if (!status) return;
    auto name = cardString(card.name);
    auto description = cardString(card.description);
    auto author = cardString(card.author);

    Div tile, body, row, copy, footer, byline, labeled, result;
    tileSlot(&tile);
    stack(&body, true, 12);
    fullWidth(&body);
    stack(&row, false, 10);
    fullWidth(&row);
    DivStyle(&row)[Style::AlignItems] = Style::Center;
    pluginIcon(&row, PluginIcon::Default, false);
    TextBlock(&copy, &name, &description);
    grow(&copy);
    append(&row, &copy);
    append(&body, &row);

    stack(&footer, false, 8);
    fullWidth(&footer);
    DivStyle(&footer)[Style::AlignItems] = Style::Center;
    stack(&byline, true, 0);
    grow(&byline);
    Label label;
    MakeLabel(&label, 0x12, &author, &SettingsLocation);
    label.tone = 2;
    AddLabel(&labeled, &byline, &label);
    append(&footer, &labeled);
    if (status == 3) {
        versionButton(&footer, "Installed", false);
        append(&body, &footer);
    } else {
        Button button;
        auto id = cardString(card.button);
        auto caption = status == 2 ? literal("Update") : literal("Review");
        MakeButton(&button, id.text, id.size, &caption);
        button.variant = 1;
        button.capture = capture(ctx, libraryReview + index);
        button.capture->value.change = {false, false};
        button.methods = Prefs.methods;
        Div actions;
        AddButton(&actions, &footer, &button);
        append(&body, &actions);
    }
    surface(&result, &body, false);
    append(&tile, &result);
    grid->add(&tile);
}

__declspec(noinline) static void librarySection(Div* parent, Context* ctx, Query query) {
    sectionText(parent, "Community Plugins");
    auto view = Badges.view;
    if (!view) return;
    auto& library = view->library;
    if (!Prefs.libraryRequested) {
        Prefs.libraryRequested = true;
        Prefs.libraryLimit = 32;
        library.request = library.request + 1;
    }
    // Search the full catalog, even when only the first page is visible.
    Word filter = 0;
    for (Word i = 0; i < query.size; ++i) filter = filter * 31 + Byte(Query::lower(query.text[i]));
    if (Prefs.libraryFilter != filter) {
        Prefs.libraryFilter = filter;
        Prefs.libraryLimit = 32;
    }
    unsigned state = library.state;
    if (!state) {
        sectionText(parent, "Loading plugins...", true);
        return;
    }
    if (state == 2) sectionText(parent, "Library unavailable. Showing the bundled example.", true);
    PluginGrid grid;
    grid.start();
    bool more = false;
    for (unsigned i = 0; i < 2048; ++i) {
        if (!libraryMatches(query, library.cards[i])) continue;
        if (grid.count == Prefs.libraryLimit) { more = true; break; }
        libraryTile(&grid, ctx, library.cards[i], i);
    }
    grid.finish(parent);
    if (more) {
        Div row, result;
        stack(&row, false, 0);
        fullWidth(&row);
        DivStyle(&row)[Style::JustifyContent] = Style::Center;
        Button button;
        action(&button, ctx, libraryMore, "cordplus-library-more", "Load More");
        button.variant = 1;
        button.capture->value.change = {false, false};
        AddButton(&result, &row, &button);
        append(parent, &result);
    }
}
