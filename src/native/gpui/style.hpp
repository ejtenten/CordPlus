#pragma once

// StyleRefinement in Phoenix 2.0.101321. Length values occupy eight bytes.
// Insets and padding run clockwise, starting with the top edge.
namespace Style {
    constexpr unsigned TextColor = 0x88;
    constexpr unsigned FontStyle = 0xcc;
    constexpr unsigned char Italic = 1;
    constexpr unsigned FlexGrow = 0xf0;
    constexpr unsigned FlexShrink = 0xf8;
    constexpr unsigned CornerRadii = 0x130;
    constexpr unsigned PaddingTop = 0x198;
    constexpr unsigned PaddingRight = 0x1a0;
    constexpr unsigned PaddingBottom = 0x1a8;
    constexpr unsigned PaddingLeft = 0x1b0;
    constexpr unsigned GapX = 0x1b8;
    constexpr unsigned GapY = 0x1c0;
    constexpr unsigned Top = 0x1c8;
    constexpr unsigned Right = 0x1d0;
    constexpr unsigned Bottom = 0x1d8;
    constexpr unsigned Left = 0x1e0;
    constexpr unsigned Width = 0x1e8;
    constexpr unsigned Height = 0x1f0;
    constexpr unsigned MinWidth = 0x1f8;
    constexpr unsigned OverflowX = 0x270;
    constexpr unsigned Position = 0x275;
    constexpr unsigned FlexWrap = 0x276;
    constexpr unsigned FlexDirection = 0x278;
    constexpr unsigned AlignItems = 0x279;
    constexpr unsigned JustifyContent = 0x27c;
    constexpr unsigned Cursor = 0x27d;

    constexpr unsigned char Absolute = 1;
    constexpr unsigned char Wrap = 1;
    constexpr unsigned char FlexEnd = 3;
    constexpr unsigned char Center = 4;
    constexpr unsigned char Pointer = 5;
} // namespace Style
