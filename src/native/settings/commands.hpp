#pragma once

#include "actions.hpp"
#include "../badges/presence.hpp"
#include "local.hpp"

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

static bool currentDialog(const Capture* item) {
    return item->prompt == Prefs.prompt && item->entity == Prefs.frame && item->generation == Prefs.generation;
}

static void pluginSettingsClick(Capture* item, void* app) {
    if (ShowPlugins != 1) return;
    if (item->index < dismissOptions) {
        unsigned panel = item->index - gearBase;
#ifdef CP_IMAGE_BACKGROUND
        if (panel == unsigned(Panel::Images) && !PromptOpen) {
            if (!Badges.view || !Badges.worker || WaitProcess(Badges.worker, 0) != 258) {
                if (Badges.worker) CloseObject(Badges.worker);
                Badges.worker = nullptr;
                if (!startWorker()) {
                    Dialog(nullptr, L"Could not open the background editor.", L"CordPlus", 16);
                    return;
                }
            }
            Badges.view->editor = Badges.view->editor + 1;
            return;
        }
#endif
        if (PromptOpen || panel < unsigned(Panel::Devices) || panel > unsigned(Panel::Replies)) return;
        PromptOpen = Byte(panel);
        Prefs.optionFailed = false;
    } else {
        if (PromptOpen < Byte(Panel::Devices) || !currentDialog(item)) return;
        if (item->index == dismissOptions) {
            PromptOpen = 0;
        } else {
            unsigned action = item->index - optionBase;
            unsigned i = action / 2;
            if (i >= optionCount || Byte(options[i].panel) != PromptOpen) return;
            bool enabled = (action & 1) != 0;
            Prefs.optionFailed = !writeChoice(L"PluginOptions", options[i].key, enabled);
            if (!Prefs.optionFailed) Plugins.disabled[i] = !enabled;
        }
    }
    // Each rendered dialog owns its callbacks, including after a failed write.
    ++Prefs.prompt;
    Notify(app, Prefs.frame, Prefs.generation);
}

extern "C" void CheckPlugin(Capture* item, Word, void* window, void* app) {
    if (!item) return;
    if (item->index & 0x80000000u) {
        if (app) {
#ifdef CP_101989
            static_cast<Byte*>(app)[0x5f8] = 0;
#else
            static_cast<Byte*>(app)[0x5f0] = 0;
#endif
        }
        auto view = Badges.view;
        if (view && unsigned(view->accountGeneration) == item->prompt)
            view->bridge.click(item->index & 0x7fffffffu,(Word(item->generation) << 32) | item->entity);
        return;
    }
    if (item->index >= selectCommand) {
        commandClick(item, app);
        return;
    }
    if (item->index >= addCommunity) {
        if (ShowPlugins != 1 || PromptOpen || item->change.handled || item->index >= communityInfo + 256)
            return;
        item->change.handled = true;
        if (item->index == libraryMore) {
            if (Prefs.libraryLimit < 1024) Prefs.libraryLimit += 32;
            Notify(app, item->entity, item->generation);
            return;
        }
        auto view = Badges.view;
        if (!view || !Badges.worker || WaitProcess(Badges.worker, 0) != 258) {
            if (Badges.worker) CloseObject(Badges.worker);
            Badges.worker = nullptr;
            if (!startWorker()) {
                Dialog(nullptr, L"Could not open the plugin manager.", L"CordPlus", 16);
                return;
            }
            view = Badges.view;
        }
        auto& state = view->community;
        if (item->index >= communityInfo) {
            unsigned flags = state.cards[item->index - communityInfo].flags;
            if ((flags & 9) != 9) return;
            // Snapshot only the diagnostic codes. Never borrow script data across frames.
            Prefs.failure = flags >> 8;
            PromptOpen = Byte(Panel::Failure);
            ++Prefs.prompt;
            if (state.command != state.handled) {
                Notify(app, item->entity, item->generation);
                return;
            }
        }
        if (state.command != state.handled) return;
        // A new serial distinguishes consecutive clicks on the same target.
        state.command = ((state.command + 65536) & 0xffff0000) | item->index |
                        (item->change.enable ? 16384 : 0);
        Notify(app, item->entity, item->generation);
        return;
    }
    if (item->index >= gearBase) {
        pluginSettingsClick(item, app);
        return;
    }
    if (item->index == badgeLink) {
        if (Badges.share && Badges.show && Badges.owner) openBadgeSettings(window, app);
        return;
    }
    if (item->index == showSelf || item->index == showOthers || item->index == download) {
        if (ShowPlugins != 2 || PromptOpen || item->change.handled) return;
        item->change.handled = true;
        if (item->index == download) {
            if (!Badges.view || !canOpenDownload(static_cast<UpdateState>(Badges.view->version))) return;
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
            PromptOpen = Byte(Panel::Removal);
        } else {
            if (PromptOpen != Byte(Panel::Removal) || !currentDialog(item)) return;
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
    if (PromptOpen || index >= CP_COUNT || item->change.handled) return;
    item->change.handled = true;
    Plugins.saveFailed = !(star ? favorite(index, item->change.enable) : toggle(index, item->change.enable));
    Notify(app, item->entity, item->generation);
#endif
}
