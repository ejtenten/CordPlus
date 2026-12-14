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

// The flat optimization omits the quad index in its vertex output. Use the
// host's general path for these same records while a background is active.
extern "C" Word GeneralQuads(void*, Word, Word);
extern "C" Word FlatQuads(void*, Word, Word);
extern "C" Word BackgroundQuads(void* renderer, Word first, Word count) {
    if (Badges.view && Badges.view->background && Wallpaper.frame && Wallpaper.frame->width)
        return GeneralQuads(renderer, first, count);
    return FlatQuads(renderer, first, count);
}

extern "C" void PaintBackground(ID3D11DeviceContext** handle, unsigned vertices, unsigned count,
                                unsigned first, unsigned instance) {
    auto view = Badges.view;
    drawWallpaper(handle, vertices, count, first, instance, view ? &view->background : nullptr);
}
