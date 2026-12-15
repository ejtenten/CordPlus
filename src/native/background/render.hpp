#pragma once
#include "gpu.hpp"

static bool setImageBackground(bool enabled) {
    if (enabled && !Badges.view && !startWorker()) return false;
    if (enabled && !Wallpaper.frame) {
        auto kernel = Module(L"kernel32.dll");
        auto pid = api<unsigned (*)()>(kernel, "GetCurrentProcessId");
        if (!pid) return false;
        wchar_t name[48] = L"Local\\CordPlus.Wallpaper.";
        Wallpaper.frame = static_cast<BackgroundFrame*>(
            sharedView(kernel, pid(), name, sizeof(BackgroundFrame)));
        if (!Wallpaper.frame) return false;
    }
    if (Badges.view) Badges.view->background = enabled;
    if (!enabled && !InterlockedExchange(&Wallpaper.painting, 1)) {
        resetWallpaper();
        InterlockedExchange(&Wallpaper.painting, 0);
    }
    return true;
}

extern "C" Word BackgroundScene(BackgroundRenderer* renderer, const BackgroundSceneView* scene,
                                 Byte transparent) {
    auto view = Badges.view;
    return renderWallpaper(renderer, scene, transparent, view && view->background);
}
