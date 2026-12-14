// The COFF linker expects a single C++ object. Keep these includes in release
// order so moving a view into its own file does not change the installed image.
#include "gpui/widgets.hpp"
#include "gpui/search.hpp"
#include "runtime/manager.hpp"
#include "runtime/composer.hpp"
#include "version.h"

#include "settings/sidebar.hpp"
#include "runtime/optional_plugins.hpp"
#include "badges/rows.hpp"
#include "settings/footer.hpp"
#include "runtime/preferences.hpp"
#include "settings/commands.hpp"
#include "settings/dialogs.hpp"
#include "settings/icons.hpp"
#include "settings/general.hpp"
#include "settings/grid.hpp"

static void render(Any* out, Context* ctx, bool settings, void* window) {
    BootPlugins();
    Div parent;
    stack(&parent, true, 14);
    fullWidth(&parent);
    Prefs.methods[0] = 0; // trivial Capture, owned by the native Rc
    Prefs.methods[1] = sizeof(Capture);
    Prefs.methods[2] = alignof(Word);
    Prefs.methods[3] = Prefs.methods[4] = Prefs.methods[5] = reinterpret_cast<Word>(&CheckPlugin);
    if (settings) {
        badgeSettings(&parent, ctx);
        removal(&parent, ctx);
        IntoAny(out, &parent);
        return;
    }
#if CP_COUNT
    if (Plugins.saveFailed) {
        Div notice, next;
        textRow(&notice, "Change not saved",
                "The plugin could not start or its preferences could not be saved.");
        AddDiv(&next, &parent, &notice);
        parent = next;
    }
    Query query = searchBox(&parent, ctx, window);
    bool favorites = false;
    for (unsigned i = 0; i < CP_COUNT; ++i)
        favorites |= Plugins.favorite[i];
    if (favorites) pluginSection(&parent, ctx, query, true);
    pluginSection(&parent, ctx, query, false);
#else
    (void)window;
    (void)ctx;
    Query query = {};
    sectionText(&parent, "CordPlus Plugins");
    sectionText(&parent, "No plugins found", true);
#endif
    sectionText(&parent, "Custom Plugins");
    if (query.size)
        sectionText(&parent, "No plugins found", true);
    else
        sectionText(&parent, "Coming soon! ;p", true);
    IntoAny(out, &parent);
}

extern "C" void RenderPlugins(Any* out, Context* ctx, void* window) {
    render(out, ctx, false, window);
}

extern "C" void RenderSettings(Any* out, Context* ctx) {
    render(out, ctx, true, nullptr);
}

#ifdef CP_IMAGE_BACKGROUND
#include "background/render.hpp"
#endif
