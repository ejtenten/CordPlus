#pragma once

#include "types.hpp"
#include "style.hpp"

// Native GPUI monochrome SVG. The asset name is a borrowed static string.
struct Hsla {
    float h, s, l, a;
};

struct alignas(8) StyleRefinement {
    Byte data[0x280];
};

struct Svg {
    Word reserved[2];
    Word mode;
    const char* path;
    Word length;
    unsigned tint;
    Hsla color;
    Byte unused[0xa8 - 0x3c];
    float width, height, opacity, rotation;
};

static_assert(sizeof(Svg) == 0xb8);
extern "C" {
    void SvgAny(Any*, Svg*);
    void Color(Hsla*, unsigned rgba);
    void PushChild(void*, Any*);
    Byte* DivStyle(Div*);
    void Background(Div*, Div*, Hsla*);
    void MakeStyle(StyleRefinement*);
    void StyleBackground(StyleRefinement*, StyleRefinement*, Hsla*);
    void DivHover(Div*, Div*, StyleRefinement*);
}

template <Word N> static void icon(Div* row, const char (&path)[N], unsigned rgba, float size) {
    Svg asset;
    asset.mode = 2;
    asset.path = path;
    asset.length = N - 1;
    asset.tint = 1;
    Color(&asset.color, rgba);
    asset.width = asset.height = size;
    asset.opacity = 1;
    asset.rotation = 0;
    Any child;
    SvgAny(&child, &asset);
    PushChild(row->data + 0x40, &child);
}

// Only write refinements on a fresh Div, before moving it into the tree.
struct Length {
    unsigned unit;
    float value;
};

static void length(Byte* style, unsigned offset, float px, unsigned unit = 0) {
    *reinterpret_cast<Length*>(style + offset) = {unit, px};
}

static void stack(Div* out, bool vertical, float gap) {
    Div seed;
    DivNew(&seed, &SettingsLocation);
    Flex(out, &seed);
    auto style = DivStyle(out);
    style[Style::FlexDirection] = vertical ? 1 : 0;
    length(style, Style::GapX, gap);
    length(style, Style::GapY, gap);
}

static void append(Div* group, Div* child) {
    Div next;
    AddDiv(&next, group, child);
    *group = next;
}

static void grow(Div* div) {
    auto style = DivStyle(div);
    length(style, Style::FlexGrow, 1, 1);
    length(style, Style::FlexShrink, 1, 1);
    length(style, Style::MinWidth, 0);
}

static void fullWidth(Div* div) {
    auto style = DivStyle(div);
    length(style, Style::Width, 1, 2); // 100% of the settings pane
    length(style, Style::MinWidth, 0); // allow shrinking below the intrinsic row width
}

static void wrap(Div* row) {
    // FlexWrap::Wrap. The preceding byte is Position and must stay relative.
    fullWidth(row);
    DivStyle(row)[Style::FlexWrap] = Style::Wrap;
}

// Use GPUI's hover state on the same hitbox that handles the click.
static void hoverBackground(Div* out, Div* button, unsigned rgba) {
    StyleRefinement base, hover;
    Hsla fill;
    Color(&fill, rgba);
    MakeStyle(&base);
    StyleBackground(&hover, &base, &fill);
    DivHover(out, button, &hover);
}

static void sectionDivider(Div* row) {
    Div line, painted;
    stack(&line, false, 0);
    grow(&line);
    length(DivStyle(&line), Style::Height, 1);
    Hsla fill;
    Color(&fill, 0x858ea359);
    Background(&painted, &line, &fill);
    append(row, &painted);
}

// Mana text control also used by Phoenix's two-line settings rows.
struct alignas(8) Label {
    Byte body[0x2d8];
    unsigned tone;
    unsigned rgba; // Mana's explicit color payload (tone 10), after the theme selector.
#ifdef CP_101652
    Byte rest[0x328 - 0x2e0];
#else
    Byte rest[0x310 - 0x2e0];
#endif
};

extern "C" {
    void MakeLabel(Label*, unsigned short, SharedString*, const void*);
    void AddLabel(Div*, Div*, Label*);
}

template <Word N>
__declspec(noinline) static void sectionText(Div* parent, const char (&text)[N], bool centered = false) {
    Div row, result;
    stack(&row, false, centered ? 0.0f : 12.0f);
    fullWidth(&row);
    auto style = DivStyle(&row);
    length(style, Style::PaddingTop, 8);
    if (centered) {
        style[Style::JustifyContent] = Style::Center;
        length(style, Style::PaddingBottom, 12);
    } else {
        style[Style::AlignItems] = Style::Center; // vertically center the divider on the title
    }
    auto value = literal(text);
    Label label;
    // Mana body-md/normal (16px) and heading-md/semibold (18px).
    MakeLabel(&label, centered ? 0x12 : 0x05, &value, &SettingsLocation);
    label.tone = centered ? 2 : 1;
    AddLabel(&result, &row, &label);
    if (!centered) sectionDivider(&result);
    append(parent, &result);
}

constexpr float starInset = 7, starSize = 34;

static void surface(Div* out, Div* content, bool controls = true) {
    auto style = DivStyle(content);
    for (unsigned i = 0; i < 4; ++i) {
        length(style, Style::CornerRadii + i * 8, 10);
        length(style, Style::PaddingTop + i * 8, i % 2 ? 16.0f : 12.0f);
    }
    if (controls) length(style, Style::PaddingBottom, starInset + starSize);
    Hsla fill;
    Color(&fill, 0x858ea31f);
    Background(out, content, &fill);
}
