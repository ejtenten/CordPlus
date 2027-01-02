#pragma once
#include "gpu.hpp"

static bool setImageBackground(bool enabled) {
    if (enabled && !Badges.view && !startWorker()) return false;
    if (enabled && !Wallpaper.frame) {
        auto kernel = Module(L"kernel32.dll");
        auto pid = api<unsigned (*)()>(kernel, "GetCurrentProcessId");
        if (!pid) return false;
        wchar_t name[48] = L"Local\\CordPlus.Wallpaper2.";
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
    if (view && renderer->window) {
        auto& preview = view->preview;
        // Keep a recent workspace if settings later cover the whole scene.
        // The helper tracks dividers during editing and for saved panel anchors.
        bool tracking = preview.target == renderer->window;
        if (tracking && view->editor != preview.closed) checkEditorFrame(*scene, preview, view->editor);
        if (tracking || (view->background && Wallpaper.frame && Wallpaper.frame->window == renderer->window &&
                        Badges.tick && Badges.tick() >= Wallpaper.nextMeasurement)) {
            renderer->size.measure(*scene, renderer->window, preview);
            if (!tracking) Wallpaper.nextMeasurement = Badges.tick() + 500;
        }
    }
    return renderWallpaper(renderer, scene, transparent, view && view->background);
}
