#pragma once

#define CP_TEXT2(x) L##x
#define CP_TEXT(x) CP_TEXT2(x)
#include "options.hpp"

// The built-in catalog remains static. Community scripts live outside Phoenix.
struct PluginState {
    bool started;
    bool enabled[64];
    bool saveFailed;
    bool favorite[64];
    bool disabled[optionCount];
    unsigned char desktopStatus;
    unsigned long long account;
};

static_assert(sizeof(PluginState) <= 1024 - 16);
extern "C" PluginState Plugins;

inline bool selected(Option option) {
    return !Plugins.disabled[unsigned(option)];
}

// Separate feature switches so the native controls never depend on catalog order.
struct Features {
    bool quietReplies;
    bool silentTyping;
};

extern "C" Features Flags;

namespace builtins {
    struct Defaults {
        static constexpr Panel panel = Panel::None;

        static bool start() { return true; }

        static void stop() {}

        static void page(unsigned, bool) {}
    };
} // namespace builtins

#ifndef CP_TEST
static void pluginEvent(unsigned kind, unsigned long long id, unsigned long long context, unsigned data);
#endif
#include "catalog.inc"

// The installer binds this byte on a staged copy only. A compatible build
// uses zero, so the user's saved choice is picked up again at the next boot.
#if defined(CP_TEST)
static bool unavailable(unsigned index) { return testUnavailable == index + 1; }
#elif defined(CP_101989)
extern "C" const unsigned char UnavailablePlugin;
static bool unavailable(unsigned index) { return (UnavailablePlugin & 0x7fu) == index + 1; }
#else
static bool unavailable(unsigned) { return false; }
#endif

bool readChoice(const wchar_t* section, const wchar_t* id, bool fallback);
bool writeChoice(const wchar_t* section, const wchar_t* id, bool enabled);
void checkUpdates();
#ifdef CP_TEST
static void publishBuiltins() {}
#else
static void publishBuiltins();
#endif

static void loadOptions(Panel panel) {
    if (panel == Panel::None) return;
    for (unsigned i = 0; i < optionCount; ++i)
        if (options[i].panel == panel)
            Plugins.disabled[i] = !readChoice(L"PluginOptions", options[i].key, true);
}

extern "C" void BootPlugins() {
    if (Plugins.started) return;
    Plugins.started = true;
    checkUpdates();
#define CP_BOOT(n, id, label, about, initial)                                                                \
    loadOptions(builtins::Plugin_##id::panel);                                                               \
    Plugins.favorite[n] = readChoice(L"Favorites", CP_TEXT(#id), false);                                     \
    if (!unavailable(n) && readChoice(L"Plugins", CP_TEXT(#id), initial))                                     \
        Plugins.enabled[n] = builtins::Plugin_##id::start();
    CP_EACH(CP_BOOT)
#undef CP_BOOT
    publishBuiltins();
}

extern "C" void OnPage(unsigned route, bool cordplus) {
    BootPlugins();
    (void)route;
    (void)cordplus;
#define CP_PAGE(n, id, label, about, initial)                                                                \
    if (Plugins.enabled[n]) builtins::Plugin_##id::page(route, cordplus);
    CP_EACH(CP_PAGE)
#undef CP_PAGE
}

#if CP_COUNT
template <class Unit> static bool change(unsigned index, const wchar_t* key, bool on) {
    if (Plugins.enabled[index] == on) return true;
    if (on && !Unit::start()) return false;
    if (!writeChoice(L"Plugins", key, on)) {
        if (on) Unit::stop();
        return false;
    }
    if (!on) Unit::stop();
    Plugins.enabled[index] = on;
    publishBuiltins();
    return true;
}

static bool toggle(unsigned index, bool on) {
    BootPlugins();
    if (unavailable(index)) return false;
#define CP_TOGGLE(n, id, label, about, initial)                                                              \
    if (index == n) return change<builtins::Plugin_##id>(n, CP_TEXT(#id), on);
    CP_EACH(CP_TOGGLE)
#undef CP_TOGGLE
    return false;
}

static bool favorite(unsigned index, bool on) {
    BootPlugins();
    if (index >= CP_COUNT) return false;
    if (Plugins.favorite[index] == on) return true;
#define CP_FAVORITE(n, id, label, about, initial)                                                            \
    if (index == n && !writeChoice(L"Favorites", CP_TEXT(#id), on)) return false;
    CP_EACH(CP_FAVORITE)
#undef CP_FAVORITE
    Plugins.favorite[index] = on;
    return true;
}
#endif
