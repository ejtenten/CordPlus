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
    volatile unsigned params[4 + 12 * 10];
    Byte pixels[4 * 3840 * 2160];
};
static_assert(sizeof(BackgroundFrame) == 520 + 4 * 3840 * 2160);

// Use the same full-scene invalidation as Phoenix after
// a surface change. The original drawing code owns all of these fields.
struct BackgroundRenderer {
#ifdef CP_101989
    // 101989 / 102170 moved damage, batch flags, the swap chain and size
    // independently. Dimensions are only 4-byte aligned in this layout.
    Byte prefix[0x988], damage[0xab6 - 0x988];
    Byte redraw, beforeMode[0x1430 - 0xab7];
    Byte unmerged, beforeWindow[0x1548 - 0x1431];
    Word window, device;
    Byte beforeContext[0x10];
    ID3D11DeviceContext* context;
    Byte beforeSize[0x160c - 0x1570];
#else
    Byte prefix[0x9c0], damage[0xaee - 0x9c0];
    Byte redraw, beforeMode[0x1428 - 0xaef];
    Byte unmerged, beforeWindow[0x1540 - 0x1429];
    Word window, device;
    Byte beforeContext[0x10];
    ID3D11DeviceContext* context;
    Byte beforeSize[0x15b0 - 0x1568];
#endif
    WindowSize size;
};
#ifdef CP_101989
static_assert(offsetof(BackgroundRenderer, redraw) == 0xab6);
static_assert(offsetof(BackgroundRenderer, unmerged) == 0x1430);
static_assert(offsetof(BackgroundRenderer, window) == 0x1548);
static_assert(offsetof(BackgroundRenderer, context) == 0x1568);
static_assert(offsetof(BackgroundRenderer, size) == 0x160c);
#else
static_assert(offsetof(BackgroundRenderer, context) == 0x1560);
static_assert(offsetof(BackgroundRenderer, size) == 0x15b0);
#endif

struct BackgroundState {
    BackgroundFrame* frame;
    ID3D11PixelShader* shader;
    ID3D11SamplerState* sampler;
    ID3D11ShaderResourceView *texture, *spare;
    unsigned textureWidth, textureHeight;
    ID3D11Buffer* dimensions;
    ID3D11DeviceContext* context;
    WindowSize size;
    unsigned params[4 + 12 * 10];
    Word revision, visible, nextMeasurement;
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
    releaseImage(Wallpaper.sampler);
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
    if (!w.sampler) {
        D3D11_SAMPLER_DESC desc = {};
        desc.Filter = D3D11_FILTER_MIN_MAG_LINEAR_MIP_POINT;
        desc.AddressU = desc.AddressV = desc.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
        desc.ComparisonFunc = D3D11_COMPARISON_NEVER;
        desc.MaxAnisotropy = 1;
        device->CreateSamplerState(&desc, &w.sampler);
    }
    bool updateSize = !w.dimensions || w.size.width != size.width || w.size.height != size.height;
    if (!w.dimensions) {
        D3D11_BUFFER_DESC desc = {sizeof(w.params), D3D11_USAGE_DEFAULT, D3D11_BIND_CONSTANT_BUFFER, 0, 0, 0};
        device->CreateBuffer(&desc, nullptr, &w.dimensions);
    }


    // Only swap a complete upload. Keep drawing the previous texture during
    // a resize, a concurrent publication or a transient GPU allocation error.
    if (update && w.shader && w.sampler && w.dimensions) {
        unsigned width = frame->width, height = frame->height;
        unsigned params[4 + 12 * 10];
        for (unsigned i = 2; i < 124; ++i) params[i] = frame->params[i];
        if (!width && !height && frame->revision == revision) {
            releaseImage(w.texture);
            releaseImage(w.spare);
            w.revision = revision;
        } else if (width && height && width <= 8192 && height <= 8192 &&
                   Word(width) * height <= 3840 * 2160) {
            // Ping-pong two textures of the same size. Never overwrite the
            // visible one until the shared revision has been checked again.
            bool same = w.textureWidth == width && w.textureHeight == height;
            if (!same) releaseImage(w.spare);
            if (w.spare) {
                ID3D11Resource* image = nullptr;
                w.spare->GetResource(&image);
                context->UpdateSubresource(image, 0, nullptr, frame->pixels, width * 4, 0);
                image->Release();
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
                w.textureWidth = width;
                w.textureHeight = height;
                w.revision = revision;
                for (unsigned i = 2; i < 124; ++i) w.params[i] = params[i];
                updateSize = true;
            } else if (!same) releaseImage(w.spare);
        }
    }
    if (w.dimensions && updateSize) {
        w.params[0] = size.width;
        w.params[1] = size.height;
        context->UpdateSubresource(w.dimensions, 0, nullptr, w.params, 0, 0);
        w.size = size;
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
    ID3D11SamplerState* sampler = nullptr;
    ID3D11Buffer* buffer = nullptr;
    context->PSGetConstantBuffers(5, 1, &buffer);
    context->PSGetShaderResources(7, 1, &resource);
    context->PSGetSamplers(7, 1, &sampler);
    context->PSGetShader(&shader, nullptr, nullptr);
    context->PSSetConstantBuffers(5, 1, &w.dimensions);
    context->PSSetShaderResources(7, 1, &w.texture);
    context->PSSetSamplers(7, 1, &w.sampler);
    context->PSSetShader(w.shader, nullptr, 0);
    DrawQuads(handle, vertices, count, first, instance);
    context->PSSetShader(shader, nullptr, 0);
    context->PSSetShaderResources(7, 1, &resource);
    context->PSSetSamplers(7, 1, &sampler);
    releaseImage(sampler);
    context->PSSetConstantBuffers(5, 1, &buffer);
    releaseImage(shader);
    releaseImage(resource);
    releaseImage(buffer);
}
