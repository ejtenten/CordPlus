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
#include "runtime/community.hpp"
#include "settings/footer.hpp"
#include "runtime/preferences.hpp"
#include "settings/commands.hpp"
#include "settings/dialogs.hpp"
#include "settings/icons.hpp"
#include "settings/general.hpp"
#include "settings/grid.hpp"
#include "runtime/outgoing.hpp"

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
        appendActions(&parent,0,128);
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
#else
    (void)window;
    Query query = {};
    bool favorites = false;
#endif
    if (hasActions(2048)) {
        sectionText(&parent, "Plugin actions");
        appendActions(&parent,0,2048);
    }
    localCommands(&parent, ctx, window, query);
    // Take one snapshot so a star change cannot duplicate a tile between sections.
    Word custom[4] = {}, starred[4] = {};
    if (Badges.view) {
        auto& state = Badges.view->community;
        // The click notifies GPUI before the helper saves the star. Use its
        // target until the helper acknowledges success or rolls back a failed save.
        unsigned command = state.command;
        unsigned pendingAction = command != state.handled ? (command & 16383) : 0;
        for (unsigned i = 0; i < 256; ++i) {
            unsigned flags = state.cards[i].flags;
            if (!(flags & 1)) continue;
            bool selected = pendingAction == communityStar + i ? (command & 16384) != 0 : (flags & 4) != 0;
            (selected ? starred : custom)[i / 64] |= Word(1) << (i % 64);
            favorites |= selected;
        }
    }
    if (favorites) pluginSection(&parent, ctx, query, true, starred);
    pluginSection(&parent, ctx, query, false, 0);
    communitySection(&parent, ctx, query, custom);
    librarySection(&parent, ctx, query);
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
