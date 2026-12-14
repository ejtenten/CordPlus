#pragma once

#include "actions.hpp"
#include "../badges/presence.hpp"

__declspec(noinline) void checkUpdates() {
    Badges.share = readChoice(L"Badges", L"Share", true);
    Badges.show = readChoice(L"Badges", L"Show", true);
    if (Badges.seen && startWorker()) return;
    // BootPlugins runs on the UI thread. Never wait for the checker or do network IO here.
    wchar_t args[] = L"Update-" CP_TEXT(CP_VERSION) L".exe --check-updates";
    // The local checker owns its notification. Phoenix has no work to do per frame.
    auto process = startHelper(L"\\CordPlus\\Update-" CP_TEXT(CP_VERSION) L".exe", args);
    if (process) CloseObject(process);
}

static void requestRemoval() {
    wchar_t args[] = L"Uninstall.exe --confirmed";
    Prefs.removing = startHelper(L"\\CordPlus\\Uninstall.exe", args);
    if (Prefs.removing) return;
    Dialog(nullptr, L"Could not open Uninstall CordPlus. Use the installer to restore Discord.", L"CordPlus",
           16);
}

static void openBadgeSettings(void* window, void* app);

extern "C" void CheckPlugin(Capture* item, Word, void* window, void* app) {
    if (!item) return;
    if (item->index == badgeLink) {
        if (Badges.share && Badges.show && Badges.owner) openBadgeSettings(window, app);
        return;
    }
    if (item->index == showSelf || item->index == showOthers || item->index == download) {
        if (ShowPlugins != 2 || PromptOpen || item->change.handled) return;
        item->change.handled = true;
        if (item->index == download) {
            if (!Badges.view || Badges.view->version != 2) return;
            wchar_t args[] = L"Update-" CP_TEXT(CP_VERSION) L".exe --download";
            auto process = startHelper(L"\\CordPlus\\Update-" CP_TEXT(CP_VERSION) L".exe", args);
            if (process) CloseObject(process);
            return;
        }
        bool self = item->index == showSelf;
        if (!self && !Badges.share) return;
        bool enabled = item->change.enable;
        Badges.failed = !writeChoice(L"Badges", self ? L"Share" : L"Show", enabled);
        // Even a read-only settings file must not prevent hiding in this session.
        if (!Badges.failed || !enabled) {
            (self ? Badges.share : Badges.show) = enabled;
            syncVisibility();
        }
        Notify(app, item->entity, item->generation);
        return;
    }
    if (item->index >= uninstall && item->index < favoriteBase) {
        if (ShowPlugins != 2 || item->index > confirmRemoval || removalRunning()) return;
        if (item->index == uninstall) {
            if (PromptOpen) return;
            ++Prefs.prompt;
            PromptOpen = 1;
        } else {
            if (!PromptOpen || item->prompt != Prefs.prompt || item->entity != Prefs.frame ||
                item->generation != Prefs.generation)
                return;
            PromptOpen = 0;
            if (item->index == confirmRemoval) requestRemoval();
        }
        Notify(app, Prefs.frame, Prefs.generation);
        return;
    }
#if CP_COUNT
    // Both the switch and its card can receive the same click. Use the
    // target from this render, since only the switch passes a boolean.
    bool star = item->index >= favoriteBase;
    unsigned index = star ? item->index - favoriteBase : item->index;
    if (index >= CP_COUNT || item->change.handled) return;
    item->change.handled = true;
    Plugins.saveFailed = !(star ? favorite(index, item->change.enable) : toggle(index, item->change.enable));
    Notify(app, item->entity, item->generation);
#endif
}
