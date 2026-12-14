#pragma once

#include "../gpui/widgets.hpp"

template <Word N> static constexpr bool sameId(const char* id, const char (&name)[N]) {
    for (Word i = 0; i < N; ++i)
        if (id[i] != name[i]) return false;
    return true;
}

enum class PluginIcon : unsigned { Default, Mention, Devices, Keyboard, Chat, Clock, Zoom };

static constexpr PluginIcon glyph(const char* id) {
    if (sameId(id, "no_reply_mention")) return PluginIcon::Mention;
    if (sameId(id, "platform_indicators")) return PluginIcon::Devices;
    if (sameId(id, "silent_typing")) return PluginIcon::Keyboard;
    if (sameId(id, "message_logger")) return PluginIcon::Chat;
    if (sameId(id, "better_timestamps")) return PluginIcon::Clock;
    if (sameId(id, "image_zoom")) return PluginIcon::Zoom;
    return PluginIcon::Default;
}

template <PluginIcon G> static void pluginIcon(Div* parent) {
    if constexpr (G == PluginIcon::Mention)
        icon(parent, "icons/At.svg", 0x959cffff, 21);
    else if constexpr (G == PluginIcon::Devices)
        icon(parent, "icons/LaptopPhone.svg", 0x42c995ff, 21);
    else if constexpr (G == PluginIcon::Keyboard)
        icon(parent, "icons/Keyboard.svg", 0xe7a1f7ff, 21);
    else if constexpr (G == PluginIcon::Chat)
        icon(parent, "icons/Chat.svg", 0xff6875ff, 21);
    else if constexpr (G == PluginIcon::Clock)
        icon(parent, "icons/Clock.svg", 0xf3bd59ff, 21);
    else if constexpr (G == PluginIcon::Zoom)
        icon(parent, "icons/MagnifyingGlassPlus.svg", 0x58c9faff, 21);
    else
        icon(parent, "icons/Screen.svg", 0x959cffff, 21);
}
