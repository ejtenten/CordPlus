#pragma once

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <d3d11.h>
#include "wallpaper.h"

// Matches BackgroundSession.cs. The UI owns the mapping for the lifetime of
// the process. It is first allocated on enable, independently of badge data.
struct BackgroundFrame {
    volatile Word revision;
    volatile unsigned width, height;
    Byte pixels[4 * 3840 * 2160];
};
static_assert(sizeof(BackgroundFrame) == 16 + 4 * 3840 * 2160);

struct BackgroundState {
    BackgroundFrame* frame;
    ID3D11PixelShader* shader;
    ID3D11ShaderResourceView* texture;
    ID3D11DepthStencilState* equalDepth;
    ID3D11DeviceContext* context;
    Word revision;
    volatile long painting;
};
static_assert(sizeof(BackgroundState) <= 1024);
extern "C" BackgroundState Wallpaper;

template <typename T> static void releaseImage(T*& object) {
    if (object) object->Release();
    object = nullptr;
}

static void resetWallpaper() {
    releaseImage(Wallpaper.texture);
    releaseImage(Wallpaper.shader);
    releaseImage(Wallpaper.equalDepth);
    Wallpaper.context = nullptr;
    Wallpaper.revision = 0;
}

static bool uploadWallpaper(ID3D11DeviceContext* context, BackgroundFrame* frame, Word revision) {
    if (Wallpaper.context != context) resetWallpaper();
    if ((revision & 1) || Wallpaper.revision == revision) return Wallpaper.texture != nullptr;
    unsigned width = frame->width, height = frame->height;
    if (!width || !height || width > 8192 || height > 8192 || Word(width) * height > 3840 * 2160) {
        resetWallpaper();
        return false;
    }
    ID3D11Device* device = nullptr;
    context->GetDevice(&device);
    if (!device) return false;
    if (!Wallpaper.shader)
        device->CreatePixelShader(WallpaperPS, sizeof(WallpaperPS), nullptr, &Wallpaper.shader);
    ID3D11Texture2D* texture = nullptr;
    ID3D11ShaderResourceView* view = nullptr;
    D3D11_TEXTURE2D_DESC desc = {width, height, 1, 1, DXGI_FORMAT_B8G8R8A8_UNORM, {1, 0},
                                 D3D11_USAGE_IMMUTABLE, D3D11_BIND_SHADER_RESOURCE, 0, 0};
    D3D11_SUBRESOURCE_DATA data = {frame->pixels, width * 4, 0};
    if (Wallpaper.shader && SUCCEEDED(device->CreateTexture2D(&desc, &data, &texture))) {
        device->CreateShaderResourceView(texture, nullptr, &view);
        texture->Release();
    }
    device->Release();
    if (frame->revision != revision) {
        releaseImage(view);
        return Wallpaper.texture != nullptr;
    }
    releaseImage(Wallpaper.texture);
    Wallpaper.texture = view;
    Wallpaper.context = context;
    Wallpaper.revision = revision;
    return view != nullptr;
}

// When the first draw wrote a depth value, the second pass must match it.
// Keep the host's read-only depth/clip state in all other cases.
static void matchDepth(ID3D11DeviceContext* context, ID3D11DepthStencilState* depth, unsigned ref) {
    D3D11_DEPTH_STENCIL_DESC desc;
    if (depth) {
        depth->GetDesc(&desc);
        if (!desc.DepthEnable || desc.DepthWriteMask == D3D11_DEPTH_WRITE_MASK_ZERO ||
            desc.StencilEnable || desc.DepthFunc == D3D11_COMPARISON_NEVER)
            return;
    }
    if (!Wallpaper.equalDepth) {
        ID3D11Device* device = nullptr;
        context->GetDevice(&device);
        CD3D11_DEPTH_STENCIL_DESC match(D3D11_DEFAULT);
        match.DepthFunc = D3D11_COMPARISON_EQUAL;
        match.DepthWriteMask = D3D11_DEPTH_WRITE_MASK_ZERO;
        device->CreateDepthStencilState(&match, &Wallpaper.equalDepth);
        device->Release();
    }
    if (Wallpaper.equalDepth) context->OMSetDepthStencilState(Wallpaper.equalDepth, ref);
}

// Reuse GPUI's vertex shader, clip and blend state. Only the large
// opaque panel fills receive the wallpaper. Glyphs and media use other batches.
extern "C" void DrawQuads(ID3D11DeviceContext**, unsigned, unsigned, unsigned, unsigned);
static void drawWallpaper(ID3D11DeviceContext** handle, unsigned vertices, unsigned count,
                          unsigned first, unsigned instance, volatile unsigned* active) {
    DrawQuads(handle, vertices, count, first, instance);
    if (!active || !*active || InterlockedExchange(&Wallpaper.painting, 1)) return;
    auto frame = Wallpaper.frame;
    auto context = *handle;
    Word revision = frame ? frame->revision : 0;
    if (revision && uploadWallpaper(context, frame, revision)) {
        ID3D11PixelShader* shader = nullptr;
        ID3D11DepthStencilState* depth = nullptr;
        unsigned stencil = 0;
        ID3D11ShaderResourceView* resource = nullptr;
        ID3D11Buffer *globals = nullptr, *buffer = nullptr;
        context->VSGetConstantBuffers(0, 1, &globals);
        context->PSGetConstantBuffers(5, 1, &buffer);
        context->PSGetShaderResources(7, 1, &resource);
        context->PSGetShader(&shader, nullptr, nullptr);
        context->OMGetDepthStencilState(&depth, &stencil);
        matchDepth(context, depth, stencil);
        context->PSSetConstantBuffers(5, 1, &globals);
        context->PSSetShaderResources(7, 1, &Wallpaper.texture);
        context->PSSetShader(Wallpaper.shader, nullptr, 0);
        DrawQuads(handle, vertices, count, first, instance);
        context->OMSetDepthStencilState(depth, stencil);
        releaseImage(depth);
        context->PSSetShader(shader, nullptr, 0);
        context->PSSetShaderResources(7, 1, &resource);
        context->PSSetConstantBuffers(5, 1, &buffer);
        releaseImage(shader);
        releaseImage(resource);
        releaseImage(buffer);
        releaseImage(globals);
    }
    if (!*active) resetWallpaper();
    InterlockedExchange(&Wallpaper.painting, 0);
}
