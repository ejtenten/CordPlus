#define CP_TEST
static unsigned char testUnavailable;
static int starts, stops, events, checks;

void checkUpdates() {
    ++checks;
}

static bool startWorks = true, canSave = true, stored;
#include "../src/native/runtime/manager.hpp"

PluginState Plugins;
static bool starred;

bool readChoice(const wchar_t* section, const wchar_t*, bool) {
    return *section == L'F' ? starred : stored;
}

bool writeChoice(const wchar_t* section, const wchar_t*, bool on) {
    if (!canSave) return false;
    (*section == L'F' ? starred : stored) = on;
    return true;
}

#define CHECK(condition)                                                                                     \
    if (!(condition)) return __LINE__

int main() {
    BootPlugins();
    OnPage(1, false);
    CHECK(!starts && !events && !stored && checks == 1);
    CHECK(!toggle(42, true));
    CHECK(!favorite(42, true));
    CHECK(favorite(0, true) && starred && !stored && !starts);
    startWorks = false;
    CHECK(!toggle(0, true) && !stored);
    startWorks = true;
    canSave = false;
    CHECK(!favorite(0, false) && Plugins.favorite[0] && starred);
    CHECK(!toggle(0, true) && stops == 1 && !stored);
    canSave = true;
    CHECK(toggle(0, true) && stored);
    CHECK(toggle(0, true) && starts == 3);
    OnPage(15, true);
    CHECK(events == 1);
    Plugins = {};
    BootPlugins();
    BootPlugins();
    CHECK(Plugins.enabled[0] && starts == 4 && checks == 2);
    CHECK(Plugins.favorite[0] && favorite(0, false) && !starred && stored && starts == 4);
    canSave = false;
    CHECK(!toggle(0, false) && Plugins.enabled[0] && stored);
    canSave = true;
    CHECK(toggle(0, false) && !stored && stops == 2);
    OnPage(15, true);
    CHECK(events == 1);
    stored = true;
    Plugins = {};
    testUnavailable = 1;
    BootPlugins();
    CHECK(!Plugins.enabled[0] && stored && !toggle(0, true) && !toggle(0, false));
    OnPage(15, true);
    CHECK(starts == 4 && events == 1 && stored);
    testUnavailable = 0;
    Plugins = {};
    BootPlugins();
    CHECK(Plugins.enabled[0] && stored && starts == 5);
    return 0;
}
