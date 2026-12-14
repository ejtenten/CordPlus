#pragma once

#include "../gpui/widgets.hpp"
#include "../runtime/imports.hpp"

#include "version.h"

// The same link builder as Privacy Policy and Terms of Service. Leave the
// original version row, including its click-to-copy handler, intact.
extern "C" Div* VersionFooter(Div* out, Div* column, Div* versions) {
    static constexpr char id[] = "cordplus-footer-version";
    static constexpr char url[] = "https://www.cord.plus";
    auto label = literal("CordPlus " CP_DISPLAY);
    Any link;
    FooterLink(&link, id, sizeof(id) - 1, &label, url, sizeof(url) - 1);
    Div row;
    stack(&row, false, 0);
    length(DivStyle(&row), Style::PaddingBottom, 3);
    PushChild(row.data + 0x40, &link);
    append(column, &row);
    AddDiv(out, column, versions);
    return out;
}
