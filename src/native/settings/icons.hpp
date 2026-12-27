#pragma once

#include "../gpui/widgets.hpp"

template <Word N> static constexpr bool sameId(const char* id, const char (&name)[N]) {
    for (Word i = 0; i < N; ++i)
        if (id[i] != name[i]) return false;
    return true;
}

enum class PluginIcon : unsigned { Default, Mention, Devices, Keyboard, Chat, Clock, Zoom, Image, Edit };

static constexpr PluginIcon glyph(const char* id) {
    if (sameId(id, "no_reply_mention")) return PluginIcon::Mention;
    if (sameId(id, "platform_indicators")) return PluginIcon::Devices;
    if (sameId(id, "silent_typing")) return PluginIcon::Keyboard;
    if (sameId(id, "message_logger")) return PluginIcon::Chat;
    if (sameId(id, "edit_history")) return PluginIcon::Edit;
    if (sameId(id, "better_timestamps")) return PluginIcon::Clock;
    if (sameId(id, "image_zoom")) return PluginIcon::Zoom;
    if (sameId(id, "image_background")) return PluginIcon::Image;
    return PluginIcon::Default;
}

static void pluginIcon(Div* parent, PluginIcon glyph, bool blocked) {
    constexpr unsigned gray = 0x969daacc;
    if (glyph == PluginIcon::Mention)
        icon(parent, "icons/At.svg", blocked ? gray : 0x959cffff, 21);
    else if (glyph == PluginIcon::Devices)
        icon(parent, "icons/LaptopPhone.svg", blocked ? gray : 0x42c995ff, 21);
    else if (glyph == PluginIcon::Keyboard)
        icon(parent, "icons/Keyboard.svg", blocked ? gray : 0xe7a1f7ff, 21);
    else if (glyph == PluginIcon::Chat || glyph == PluginIcon::Edit)
        icon(parent, "icons/Chat.svg", blocked ? gray : (glyph == PluginIcon::Edit ? 0xffa447ff : 0xff6875ff), 21);
    else if (glyph == PluginIcon::Clock)
        icon(parent, "icons/Clock.svg", blocked ? gray : 0xf3bd59ff, 21);
    else if (glyph == PluginIcon::Zoom)
        icon(parent, "icons/MagnifyingGlassPlus.svg", blocked ? gray : 0x58c9faff, 21);
    else if (glyph == PluginIcon::Image)
        icon(parent, "icons/Image.svg", blocked ? gray : 0xa999ffff, 21);
    else
        icon(parent, "icons/Screen.svg", blocked ? gray : 0x959cffff, 21);
}
