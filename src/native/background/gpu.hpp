#pragma once

#include "scene.hpp"
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <d3d11.h>
#include "wallpaper.h"

// Matches BackgroundSession.cs. The UI owns the mapping for the lifetime of
// the process. It is first allocated on enable, independently of badge data.
struct BackgroundFrame {
    volatile Word revision;
    volatile unsigned width, height;
    volatile Word window;
    Byte pixels[4 * 3840 * 2160];
};
static_assert(sizeof(BackgroundFrame) == 24 + 4 * 3840 * 2160);

// Phoenix 2.0.101321. Use the same full-scene invalidation as Phoenix after
// a surface change. The original drawing code owns all of these fields.
struct BackgroundRenderer {
    Byte prefix[0x9c0], damage[0xaee - 0x9c0];
    Byte redraw, beforeMode[0x1428 - 0xaef];
    Byte unmerged, beforeWindow[0x1540 - 0x1429];
    Word window, device;
    Byte beforeContext[0x10];
    ID3D11DeviceContext* context;
    Byte beforeSize[0x15b0 - 0x1568];
    WindowSize size;
};
static_assert(offsetof(BackgroundRenderer, context) == 0x1560);
static_assert(offsetof(BackgroundRenderer, size) == 0x15b0);

struct BackgroundState {
    BackgroundFrame* frame;
    ID3D11PixelShader* shader;
    ID3D11ShaderResourceView* texture;
    ID3D11ShaderResourceView* spare;
    WindowSize textureSize;
    ID3D11Buffer* dimensions;
    ID3D11DeviceContext* context;
    WindowSize size;
    Word revision, visible;
    volatile long painting;
    // These are only valid inside the synchronous RenderScene call.
    BackgroundRenderer* renderer;
    const BackgroundSceneView* scene;
    Word overlay;
    bool panel;
};
static_assert(sizeof(BackgroundState) <= 1024);
extern "C" BackgroundState Wallpaper;

template <typename T> static void releaseImage(T*& object) {
    if (object) object->Release();
    object = nullptr;
}

static void resetWallpaper() {
    releaseImage(Wallpaper.texture);
    releaseImage(Wallpaper.spare);
    releaseImage(Wallpaper.shader);
    releaseImage(Wallpaper.dimensions);
    Wallpaper.context = nullptr;
    Wallpaper.revision = 0;
}

static bool uploadWallpaper(ID3D11DeviceContext* context, BackgroundFrame* frame, WindowSize size) {
    auto& w = Wallpaper;
    if (w.context != context) resetWallpaper();
    Word revision = frame->revision;
    if (!revision || !context || !size.width || !size.height) return false;
    bool update = !(revision & 1) && w.revision != revision;
    if (!update && !w.texture) return false;
    if (!update && w.size.width == size.width && w.size.height == size.height) return true;

    ID3D11Device* device = nullptr;
    context->GetDevice(&device);
    if (!device) return false;
    w.context = context;
    if (!w.shader) device->CreatePixelShader(WallpaperPS, sizeof(WallpaperPS), nullptr, &w.shader);
    if (!w.dimensions) {
        D3D11_BUFFER_DESC desc = {16, D3D11_USAGE_DEFAULT, D3D11_BIND_CONSTANT_BUFFER, 0, 0, 0};
        device->CreateBuffer(&desc, nullptr, &w.dimensions);
    }
    if (w.dimensions) {
        unsigned data[4] = {size.width, size.height, 0, 0};
        context->UpdateSubresource(w.dimensions, 0, nullptr, data, 0, 0);
        w.size = size;
    }

    // Only swap a complete upload. Keep drawing the previous texture during
    // a resize, a concurrent publication or a transient GPU allocation error.
    if (update && w.shader && w.dimensions) {
        unsigned width = frame->width, height = frame->height;
        if (!width && !height && frame->revision == revision) {
            releaseImage(w.texture);
            releaseImage(w.spare);
            w.revision = revision;
        } else if (width && height && width <= 8192 && height <= 8192 &&
                   Word(width) * height <= 3840 * 2160) {
            // Ping-pong during playback. A writer racing this transfer may
            // spoil the spare buffer, but never the texture being displayed.
            bool same = width == w.textureSize.width && height == w.textureSize.height;
            if (!same) releaseImage(w.spare);
            if (w.spare) {
                ID3D11Resource* resource = nullptr;
                w.spare->GetResource(&resource);
                context->UpdateSubresource(resource, 0, nullptr, frame->pixels, width * 4, 0);
                resource->Release();
            } else {
                ID3D11Texture2D* texture = nullptr;
                D3D11_TEXTURE2D_DESC desc = {width, height, 1, 1, DXGI_FORMAT_B8G8R8A8_UNORM, {1, 0},
                                             D3D11_USAGE_DEFAULT, D3D11_BIND_SHADER_RESOURCE, 0, 0};
                D3D11_SUBRESOURCE_DATA data = {frame->pixels, width * 4, 0};
                if (SUCCEEDED(device->CreateTexture2D(&desc, &data, &texture))) {
                    device->CreateShaderResourceView(texture, nullptr, &w.spare);
                    texture->Release();
                }
            }
            if (w.spare && frame->revision == revision) {
                if (!same) releaseImage(w.texture);
                auto previous = w.texture;
                w.texture = w.spare;
                w.spare = previous;
                w.textureSize = {width, height};
                w.revision = revision;
            } else if (!same) releaseImage(w.spare);
        }
    }
    device->Release();
    return w.texture != nullptr;
}

extern "C" Word RenderScene(BackgroundRenderer*, const BackgroundSceneView*, Byte);
extern "C" void InvalidateScene(void*);
extern "C" Word GeneralQuads(BackgroundRenderer*, Word, Word);
extern "C" void DrawQuads(ID3D11DeviceContext**, unsigned, unsigned, unsigned, unsigned);

static Word renderWallpaper(BackgroundRenderer* renderer, const BackgroundSceneView* scene,
                            Byte transparent, bool enabled) {
    auto& w = Wallpaper;
    auto frame = w.frame;
    if (!frame || (!enabled && !w.visible && !w.context) || !frame->window ||
        frame->window != renderer->window || InterlockedExchange(&w.painting, 1))
        return RenderScene(renderer, scene, transparent);

    bool resized = w.size.width != renderer->size.width || w.size.height != renderer->size.height;
    bool show = enabled && renderer->device &&
                uploadWallpaper(renderer->context, frame, renderer->size);
    Word revision = show ? w.revision : 0;
    if (w.visible != revision || (show && resized)) {
        InvalidateScene(renderer->damage);
        renderer->redraw = 1;
        w.visible = revision;
    }
    // GPUI can flatten/split occluded rectangles and even move them into a
    // separate prepass. Select its normal, unmerged path for this scene so
    // every batch refers to the same original panel bounds and draw order.
    Byte previous = renderer->unmerged;
    if (show) {
        renderer->unmerged = 1;
        w.renderer = renderer;
        w.scene = scene;
        w.overlay = w.size.firstOverlay(*scene);
    }
    Word result = RenderScene(renderer, scene, transparent);
    if (show) {
        w.scene = nullptr;
        w.renderer = nullptr;
        renderer->unmerged = previous;
    }
    if (!enabled) resetWallpaper();
    InterlockedExchange(&w.painting, 0);
    return result;
}

// Preserve GPUI's batch start and order, splitting only at panel boundaries.
// The stock shader still handles controls, their gradients and overlays.
extern "C" Word BackgroundQuads(BackgroundRenderer* renderer, Word first, Word count) {
    auto& w = Wallpaper;
    if (renderer != w.renderer || !w.scene || !count || first >= w.scene->count || count > w.scene->count - first)
        return GeneralQuads(renderer, first, count);
    Word end = first + count;
    do {
        if (first >= w.overlay) return GeneralQuads(renderer, first, end - first);
        bool panel = w.size.panel(w.scene->quads[first]);
        Word next = first + 1;
        while (next < end && next < w.overlay && w.size.panel(w.scene->quads[next]) == panel) ++next;
        w.panel = panel;
        Word error = GeneralQuads(renderer, first, next - first);
        w.panel = false;
        if (error) return error;
        first = next;
    } while (first < end);
    return 0;
}

// A panel uses exactly one draw, including in the layered renderer. No depth
// replay or second alpha pass that could cover controls in the same batch.
extern "C" void PaintBackground(ID3D11DeviceContext** handle, unsigned vertices, unsigned count,
                                unsigned first, unsigned instance) {
    auto& w = Wallpaper;
    if (!w.panel || handle != &w.renderer->context) {
        DrawQuads(handle, vertices, count, first, instance);
        return;
    }
    auto context = *handle;
    ID3D11PixelShader* shader = nullptr;
    ID3D11ShaderResourceView* resource = nullptr;
    ID3D11Buffer* buffer = nullptr;
    context->PSGetConstantBuffers(5, 1, &buffer);
    context->PSGetShaderResources(7, 1, &resource);
    context->PSGetShader(&shader, nullptr, nullptr);
    context->PSSetConstantBuffers(5, 1, &w.dimensions);
    context->PSSetShaderResources(7, 1, &w.texture);
    context->PSSetShader(w.shader, nullptr, 0);
    DrawQuads(handle, vertices, count, first, instance);
    context->PSSetShader(shader, nullptr, 0);
    context->PSSetShaderResources(7, 1, &resource);
    context->PSSetConstantBuffers(5, 1, &buffer);
    releaseImage(shader);
    releaseImage(resource);
    releaseImage(buffer);
}
