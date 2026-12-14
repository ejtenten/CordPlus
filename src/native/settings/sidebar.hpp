#pragma once

#include "../gpui/widgets.hpp"

// Phoenix builds the sidebar as a flat list. At the end of its render
// loop the input allocation is still live. Read only the inline header
// bytes and variant tags, never any moved strings or callbacks.
struct SidebarItem {
    unsigned kind, padding;
    Byte label[24];
    Byte body[0xb0 - 32];

    bool cordPlus() const {
        constexpr char title[] = "CordPlus";
        if (kind != 2 || label[0] != sizeof(title) - 1) return false;
        for (unsigned i = 0; i < sizeof(title) - 1; ++i)
            if (label[1 + i] != title[i]) return false;
        return true;
    }

    bool page() const { return kind <= 1 || kind == 6; } // Includes the active page.
};

static_assert(sizeof(SidebarItem) == 0xb0);

struct SidebarItems {
    SidebarItem *start, *cursor;
    Word capacity;
    SidebarItem* end;
};

struct SidebarRows {
    Word capacity;
    Any* data;
    Word size;
};

extern "C" void DropSidebarItems(SidebarItems*);

static void sidebarAccent(SidebarRows* rows, Word first, Word end) {
    Div group, stripe, painted;
    stack(&group, true, 0);
    fullWidth(&group);
    length(DivStyle(&group), Style::PaddingLeft, 8); // leave room outside the clickable rows
    for (Word i = first; i < end; ++i)
        PushChild(group.data + 0x40, &rows->data[i]);

    // Both vertical edges follow the group, including the last Settings row.
    stack(&stripe, false, 0);
    auto style = DivStyle(&stripe);
    style[Style::Position] = Style::Absolute;
    length(style, Style::Top, 3);
    length(style, Style::Bottom, 0);
    length(style, Style::Left, 0);
    length(style, Style::Width, 3);
    for (unsigned i = 0; i < 4; ++i)
        length(style, Style::CornerRadii + 8 * i, 2);
    Hsla fill;
    Color(&fill, 0xff765eff);
    Background(&painted, &stripe, &fill);
    append(&group, &painted);

    // Move the existing widgets into one parent. Each retains its native
    // selection highlight, hover state and original click callback.
    IntoAny(&rows->data[first], &group);
    Word next = first + 1;
    for (Word i = end; i < rows->size; ++i)
        rows->data[next++] = rows->data[i];
    rows->size = next;
}

extern "C" void FinishSidebar(SidebarItems* items, SidebarRows* rows) {
    if (items->cursor == items->end && rows->size >= 3 && rows->size <= items->capacity &&
        rows->size <= rows->capacity && items->end == items->start + rows->size) {
        for (Word i = 0; i + 2 < rows->size; ++i) {
            if (!items->start[i].cordPlus()) continue;
            Word end = i + 1;
            while (end < rows->size && items->start[end].page())
                ++end;
            if (end >= i + 3) sidebarAccent(rows, i, end);
            break;
        }
    }
    DropSidebarItems(items);
}
