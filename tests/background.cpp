// Run the actual wallpaper pass with the pinned GPUI vertex and pixel shaders
// on a software D3D11 device. No desktop, account or running client required.
#include "../src/native/background/gpu.hpp"
#include <wrl/client.h>
#include <stdio.h>

using Microsoft::WRL::ComPtr;
BackgroundState Wallpaper;
static BackgroundFrame frame;
static unsigned draws, invalidations;
static unsigned drawCount = 3;
static ID3D11Buffer* batch;
static bool split, failDraw;
static BackgroundRenderer renderer;

extern "C" void InvalidateScene(void* damage) {
    if (damage == renderer.damage) ++invalidations;
}

extern "C" Word GeneralQuads(BackgroundRenderer* r, Word first, Word count) {
    if (failDraw) return 7;
    unsigned start[4] = {unsigned(first), 0, 0, 0};
    r->context->UpdateSubresource(batch, 0, nullptr, start, 0, 0);
    PaintBackground(&r->context, 4, unsigned(count), 0, 0);
    return 0;
}

extern "C" Word RenderScene(BackgroundRenderer* r, const BackgroundSceneView*, Byte) {
    if (r->unmerged != (r == Wallpaper.renderer)) return 8;
    if (!split) return BackgroundQuads(r, 0, drawCount);
    for (unsigned i = 0; i < drawCount; ++i)
        if (Word error = BackgroundQuads(r, i, 1)) return error;
    return 0;
}

extern "C" void DrawQuads(ID3D11DeviceContext** handle, unsigned vertices, unsigned count,
                          unsigned first, unsigned instance) {
    (*handle)->DrawInstanced(vertices, count, first, instance);
    ++draws;
}

#define CHECK(test) if (!(test)) return __LINE__

int wmain(int argc, wchar_t** argv) {
#ifdef CP_101989
    CHECK(argc == 3);
#else
    CHECK(argc == 2);
#endif
    WindowSize desktop = {1440, 900};
    PanelQuad q = {};
    q.color.a = 1;
    q.y = 32;
    q.width = 64;
    q.height = 802;
    CHECK(desktop.panel(q)); // server rail
    q.width = 900;
    q.height = 48;
    CHECK(!desktop.panel(q)); // channel header
    q.y = 180;
    q.width = 440;
    q.height = 530;
    CHECK(!desktop.panel(q)); // floating card
    q.y = 0;
    q.width = 1440;
    q.height = 900;
    q.color.a = .5f;
    CHECK(!desktop.panel(q)); // scrim
    q.color.a = 1;
    q.fill = 1;
    CHECK(desktop.panel(q)); // gradient
    // Reported desktop layout. Neither a wide bar close to the title,
    // nor a full-width bottom input, nor a tall popover is wallpaper.
    WindowSize wide = {2090, 1376};
    q.x = 11;
    q.y = 102;
    q.width = 2062;
    q.height = 42;
    CHECK(!wide.panel(q));
    q.fill = 0;
    CHECK(!wide.panel(q));
    q.y = 1300;
    q.height = 76;
    CHECK(!wide.panel(q));
    q.x = 68;
    q.width = 370;
    q.y = 40;
    q.height = 1290;
    CHECK(wide.panel(q));
    q.mask[1] = 102;
    q.mask[3] = 42;
    CHECK(!wide.panel(q)); // oversized fill clipped to a banner
    q.mask[1] = 0;
    q.mask[3] = 1376;
    for (float& radius : q.radii) radius = 8;
    CHECK(!wide.panel(q));

    PanelQuad panels[7] = {};
    for (auto& box : panels) {
        box.width = 2090;
        box.height = 1376;
        box.color.a = 1;
    }
    panels[1].y = 40;
    panels[1].width = 68;
    panels[2].x = 68;
    panels[2].width = 370;
    panels[2].y = 40;
    panels[3].mask[0] = 438;
    panels[3].mask[2] = 1652;
    panels[3].fill = 1;
    panels[4].x = 1760;
    panels[4].width = 330;
    panels[4].y = 102;
    panels[5].color = settingsMarker();
    panels[6].width = 40; // Settings sidebar must not change the workspace.
    BackgroundSceneView workspace = {};
    workspace.quads = panels;
    workspace.count = 7;
    PreviewMetrics metrics = {};
    checkEditorFrame(workspace, metrics, 1);
    CHECK(metrics.closed == 0);
    CHECK(wide.measure(workspace, 42, metrics));
    CHECK(metrics.revision == 2 && metrics.window == 42 && metrics.servers == 68 &&
          metrics.chat == 438 && metrics.members == 1760 && metrics.top == 40 && metrics.header == 102);
    workspace.count = 4;
    checkEditorFrame(workspace, metrics, 1);
    CHECK(metrics.closed == 1);
    workspace.count = 7;
    checkEditorFrame(workspace, metrics, 2);
    CHECK(metrics.closed == 1);
    workspace.count = 4;
    panels[2].width = 250;
    panels[3].mask[0] = 318;
    panels[3].mask[2] = 1772;
    CHECK(wide.measure(workspace, 42, metrics) && metrics.members == 2090 && metrics.chat == 318);
    workspace.count = 1;
    CHECK(!wide.measure(workspace, 42, metrics) && metrics.revision == 4 && metrics.chat == 318);
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    CHECK(SUCCEEDED(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr, 0, nullptr, 0,
                                      D3D11_SDK_VERSION, &device, nullptr, &context)));
    FILE* file = nullptr;
    CHECK(!_wfopen_s(&file, argv[1], L"rb"));
#ifdef CP_101989
    // Read the stock GPUI shaders from each real reference, not the legacy fixture.
    bool stable = argc == 3 && wcscmp(argv[2], L"102170") == 0;
    Byte vs[10812], ps[10964], layered[14072];
    CHECK(!fseek(file, stable ? 0x19a20418 : 0x19a1ab08, SEEK_SET) && fread(vs, 1, sizeof(vs), file) == sizeof(vs));
    CHECK(!fseek(file, stable ? 0x19a2654c : 0x19a20c3c, SEEK_SET) && fread(ps, 1, sizeof(ps), file) == sizeof(ps));
    CHECK(!fseek(file, stable ? 0x19a22e54 : 0x19a1d544, SEEK_SET) && fread(layered, 1, sizeof(layered), file) == sizeof(layered));
#else
    Byte vs[10772], ps[10912], layered[13980];
    CHECK(!fseek(file, 0x165bb6e0, SEEK_SET) && fread(vs, 1, sizeof(vs), file) == sizeof(vs));
    CHECK(fread(ps, 1, sizeof(ps), file) == sizeof(ps));
    CHECK(!fseek(file, 0x166162e7, SEEK_SET) && fread(layered, 1, sizeof(layered), file) == sizeof(layered));
#endif
    fclose(file);
    ComPtr<ID3D11VertexShader> vertex;
    ComPtr<ID3D11PixelShader> pixel, layerPixel;
    CHECK(SUCCEEDED(device->CreateVertexShader(vs, sizeof(vs), nullptr, &vertex)));
    CHECK(SUCCEEDED(device->CreatePixelShader(ps, sizeof(ps), nullptr, &pixel)));
    CHECK(SUCCEEDED(device->CreatePixelShader(layered, sizeof(layered), nullptr, &layerPixel)));
    context->VSSetShader(vertex.Get(), nullptr, 0);
    context->PSSetShader(pixel.Get(), nullptr, 0);
    context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP);
    D3D11_VIEWPORT viewport = {0, 0, 128, 128, 0, 1};
    context->RSSetViewports(1, &viewport);
    D3D11_TEXTURE2D_DESC desc = {128, 128, 1, 1, DXGI_FORMAT_R8G8B8A8_UNORM, {1, 0},
                                 D3D11_USAGE_DEFAULT, D3D11_BIND_RENDER_TARGET, 0, 0};
    ComPtr<ID3D11Texture2D> surface, stage;
    ComPtr<ID3D11RenderTargetView> target;
    CHECK(SUCCEEDED(device->CreateTexture2D(&desc, nullptr, &surface)));
    CHECK(SUCCEEDED(device->CreateRenderTargetView(surface.Get(), nullptr, &target)));
    context->OMSetRenderTargets(1, target.GetAddressOf(), nullptr);
    D3D11_BLEND_DESC blend = {};
    blend.RenderTarget[0] = {TRUE, D3D11_BLEND_SRC_ALPHA, D3D11_BLEND_INV_SRC_ALPHA, D3D11_BLEND_OP_ADD,
                             D3D11_BLEND_ONE, D3D11_BLEND_INV_SRC_ALPHA, D3D11_BLEND_OP_ADD, 15};
    ComPtr<ID3D11BlendState> blending;
    CHECK(SUCCEEDED(device->CreateBlendState(&blend, &blending)));
    context->OMSetBlendState(blending.Get(), nullptr, ~0u);
    desc.Usage = D3D11_USAGE_STAGING;
    desc.BindFlags = 0;
    desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    CHECK(SUCCEEDED(device->CreateTexture2D(&desc, nullptr, &stage)));

    float params[12] = {0, 0, 0, 0, 128, 128};
    D3D11_BUFFER_DESC buffer = {sizeof(params), D3D11_USAGE_DEFAULT, D3D11_BIND_CONSTANT_BUFFER, 0, 0, 0};
    D3D11_SUBRESOURCE_DATA data = {params, 0, 0};
    ComPtr<ID3D11Buffer> globals, records;
    CHECK(SUCCEEDED(device->CreateBuffer(&buffer, &data, &globals)));
    context->VSSetConstantBuffers(0, 1, globals.GetAddressOf());

    context->PSSetConstantBuffers(0, 1, globals.GetAddressOf());
    ComPtr<ID3D11Buffer> start;
    buffer.ByteWidth = 16;
    CHECK(SUCCEEDED(device->CreateBuffer(&buffer, nullptr, &start)));
    batch = start.Get();
    context->VSSetConstantBuffers(1, 1, start.GetAddressOf());

    // Two adjoining black panels with a white button between them in draw order.
    PanelQuad boxes[8] = {};
    for (auto& box : boxes) {
        box.width = 64;
        box.height = box.mask[2] = box.mask[3] = 128;
        box.color.a = 1;
    }
    boxes[1].width = boxes[1].height = 24;
    boxes[1].color.l = 1;
    boxes[2].x = 64;
    boxes[3].color = settingsMarker();
    boxes[3].width = boxes[3].height = 2;
    BackgroundSceneView scene = {};
    scene.quads = boxes;
    scene.count = 3;
    buffer = {sizeof(boxes), D3D11_USAGE_DEFAULT, D3D11_BIND_SHADER_RESOURCE, 0,
              D3D11_RESOURCE_MISC_BUFFER_STRUCTURED, sizeof(PanelQuad)};
    data.pSysMem = boxes;
    ComPtr<ID3D11ShaderResourceView> quads;
    CHECK(SUCCEEDED(device->CreateBuffer(&buffer, &data, &records)));
    CHECK(SUCCEEDED(device->CreateShaderResourceView(records.Get(), nullptr, &quads)));
    context->VSSetShaderResources(1, 1, quads.GetAddressOf());
    context->PSSetShaderResources(1, 1, quads.GetAddressOf());
    // Bind nonempty resources at both borrowed slots to check exact restoration.
    context->PSSetShaderResources(7, 1, quads.GetAddressOf());
    context->PSSetConstantBuffers(5, 1, globals.GetAddressOf());
    Wallpaper.frame = &frame;
    frame.revision = 2;
    renderer.window = frame.window = 42;
    renderer.device = 1;
    renderer.context = context.Get();
    renderer.size = {128, 128};
    frame.width = frame.height = 4;
    for (unsigned i = 0; i < 16; ++i) {
        frame.pixels[4 * i + 2] = Byte(40 + i);
        frame.pixels[4 * i + 3] = 108;
    }

    desc.Format = DXGI_FORMAT_D32_FLOAT;
    desc.Usage = D3D11_USAGE_DEFAULT;
    desc.BindFlags = D3D11_BIND_DEPTH_STENCIL;
    desc.CPUAccessFlags = 0;
    ComPtr<ID3D11Texture2D> depth;
    ComPtr<ID3D11DepthStencilView> depthView;
    CHECK(SUCCEEDED(device->CreateTexture2D(&desc, nullptr, &depth)));
    CHECK(SUCCEEDED(device->CreateDepthStencilView(depth.Get(), nullptr, &depthView)));
    // Increasing instance depth. The last control must stay in front.
    CD3D11_DEPTH_STENCIL_DESC depthDesc(D3D11_DEFAULT);
    depthDesc.DepthFunc = D3D11_COMPARISON_GREATER;
    ComPtr<ID3D11DepthStencilState> z;
    CHECK(SUCCEEDED(device->CreateDepthStencilState(&depthDesc, &z)));
    context->OMSetDepthStencilState(z.Get(), 0);
    params[9] = .125f;

    for (unsigned pass = 0; pass < 48; ++pass) {
        bool enabled = pass != 0 && pass != 47;
        bool settings = pass >= 28 && pass < 35;
        bool popup = pass >= 36 && pass < 39;
        bool otherWindow = pass == 39;
        bool active = enabled && !otherWindow && pass < 46;
        // Hold the previous texture for an in-progress update and invalid input.
        if (pass == 6) {
            frame.revision = 3;
            frame.pixels[2] = 0;
            frame.width = 0;
        }
        // The helper has not finished recomposing for the new window yet.
        // Scale the same complete image across the changed viewport.
        if (pass == 7) renderer.size.width = 160;
        if (pass == 9) renderer.size.width = 128;
        if (pass == 10) {
            frame.width = 9000;
            frame.revision = 4;
        }
        if (pass == 18) {
            frame.width = 4;
            frame.pixels[2] = 40;
            frame.revision = 6;
        }
        if (pass == 46) {
            frame.width = frame.height = 0;
            frame.revision = 8;
        }
        renderer.window = otherWindow ? 100 : 42;
        // The workspace remains stationary through opening and closing.
        // Draw an opaque, full-height native page after the settings marker
        // or a modal scrim. No global hiding or invalidation on either path.
        scene.count = drawCount = settings || popup ? 5 : 3;
        boxes[3].color = popup ? Hsla{0, 0, 0, .5f} : settingsMarker();
        boxes[3].width = boxes[3].height = popup ? 128.f : 2.f;
        boxes[4].x = settings ? float(80 - (pass - 28) * 8) : 32.f;
        boxes[4].color.l = 1;
        if (settings || popup) CHECK(renderer.size.firstOverlay(scene) == 3);
        // Simulate scrolling content over a stationary panel. Its old
        // position must reveal the same wallpaper pixel as every other frame.
        int scroll = int(pass * 11 % 104);
        boxes[1].y = float(scroll);
        context->UpdateSubresource(records.Get(), 0, nullptr, boxes, 0, 0);
        split = pass % 2 == 0;
        auto native = pass % 3 ? pixel.Get() : layerPixel.Get();
        context->PSSetShader(native, nullptr, 0);
        context->OMSetRenderTargets(1, target.GetAddressOf(), split ? depthView.Get() : nullptr);
        context->ClearDepthStencilView(depthView.Get(), D3D11_CLEAR_DEPTH, 0, 0);
        float clear[4] = {0, 1, 0, 1};
        context->ClearRenderTargetView(target.Get(), clear);

        // A dirty tile can be smaller than the window with a signed origin.
        int dx = pass % 4 == 1 ? 32 : pass % 4 == 2 ? -8 : 0;
        int dy = pass % 4 == 1 ? 48 : pass % 4 == 2 ? -4 : 0;
        int side = dx ? 64 : 128;
        unsigned packed = (unsigned(dx) & 65535) | (unsigned(dy) << 16);
        memcpy(params + 10, &packed, 4);
        params[4] = params[5] = viewport.Width = viewport.Height = float(side);
        context->RSSetViewports(1, &viewport);
        context->UpdateSubresource(globals.Get(), 0, nullptr, params, 0, 0);
        draws = 0;
        renderer.redraw = 0;
        CHECK(renderWallpaper(&renderer, &scene, 0, enabled) == 0);
        CHECK(draws == (split ? drawCount : !active ? 1u : settings || popup ? 4u : 3u));
        CHECK(renderer.redraw == (pass == 1 || pass == 7 || pass == 9 || pass == 18 || pass == 46));
        CHECK(!renderer.unmerged && !Wallpaper.renderer && !Wallpaper.scene && !Wallpaper.panel);
        context->CopyResource(stage.Get(), surface.Get());
        D3D11_MAPPED_SUBRESOURCE mapped;
        CHECK(SUCCEEDED(context->Map(stage.Get(), 0, D3D11_MAP_READ, 0, &mapped)));
        for (int y = 0; y < side; ++y)
            for (int x = 0; x < side; ++x) {
                int u = x + dx, v = y + dy;
                if (u < 0 || v < 0) continue;
                auto p = static_cast<Byte*>(mapped.pData) + mapped.RowPitch * y + x * 4;
                bool button = u < 24 && v >= scroll && v < scroll + 24;
                int red = active ? 40 + u * 4 / renderer.size.width + v / 32 * 4 : 0;
                bool page = (settings || popup) && u >= boxes[4].x && u < boxes[4].x + boxes[4].width;
                for (int c = 0; c < 3; ++c) {
                    int expected = button ? 255 : c == 0 ? red : 0;
                    if (popup) expected /= 2;
                    CHECK(abs(p[c] - (page ? 255 : expected)) <= (popup && !page ? 1 : 0));
                }
                CHECK(p[3] == 255);
            }
        context->Unmap(stage.Get(), 0);
        ComPtr<ID3D11PixelShader> restored;
        ComPtr<ID3D11ShaderResourceView> resource;
        ComPtr<ID3D11Buffer> saved;
        context->PSGetShader(&restored, nullptr, nullptr);
        context->PSGetShaderResources(7, 1, &resource);
        context->PSGetConstantBuffers(5, 1, &saved);
        CHECK(restored.Get() == native && resource.Get() == quads.Get() && saved.Get() == globals.Get());
    }
    CHECK(invalidations == 5 && !Wallpaper.texture && !Wallpaper.shader && !Wallpaper.dimensions);
    params[4] = params[5] = viewport.Width = viewport.Height = 128;
    context->RSSetViewports(1, &viewport);

    // Compare with a stock render at every pixel. Stack gradients with
    // transparent ends, a translucent left pane and native foreground UI.
    // Run both shader paths and a dirty tile inside a wide desktop.
    static Byte reference[128][128][4];
    static const Byte photo[] = {65, 41, 18, 77}; // slider 100%, actual opacity 30%
    frame.width = 8;
    frame.height = 4;
    for (unsigned i = 0; i < 32; ++i) {
        auto p = frame.pixels + i * 4;
        p[0] = photo[2];
        p[1] = photo[1];
        p[2] = photo[0];
        p[3] = photo[3];
        if (i % 8 == 0 || i % 8 == 7) memset(p, 0, 4);
    }
    frame.revision = 10;
    drawCount = 8;
    scene.count = drawCount;
    for (unsigned pass = 0; pass < 6; ++pass) {
        bool tile = pass >= 4;
        unsigned dx = tile ? 1000 : 0, dy = tile ? 64 : 0;
        renderer.size = tile ? wide : WindowSize{128, 128};
        split = pass % 2 == 1;
        context->PSSetShader((tile || split) ? layerPixel.Get() : pixel.Get(), nullptr, 0);
        context->OMSetRenderTargets(1, target.GetAddressOf(), split ? depthView.Get() : nullptr);
        params[9] = .0625f;
        unsigned packed = dx | (dy << 16);
        memcpy(params + 10, &packed, 4);
        context->UpdateSubresource(globals.Get(), 0, nullptr, params, 0, 0);
        float width = float(renderer.size.width), height = float(renderer.size.height);
        auto box = [&](int i, float x, float y, float w, float h, Hsla color) {
            auto& b = boxes[i];
            b = {};
            b.x = x;
            b.y = y;
            b.width = w;
            b.height = h;
            b.mask[2] = width;
            b.mask[3] = height;
            b.color = color;
        };
        box(0, 0, 0, width, height, {.6f, .4f, .23f, 1});
        for (int i = 1; i <= 2; ++i) {
            box(i, 0, 0, width, height, {});
            auto& b = boxes[i];
            b.fill = 1;
            b.colorSpace = (i + pass) % 2;
            b.angle = i == 1 ? 125.f : (pass >= 2 ? -40.f : 90.f);
            b.stops[0] = {{.67f, .6f, .45f, i == 1 && pass < 2 ? 1.f : 0.f}, .12f};
            b.stops[1] = {{.01f, .85f, .36f, 1}, i == 1 ? .9f : .45f};
        }
        box(3, 0, 0, 40, height, {0, 0, 0, .35f});
        box(4, 1, tile ? 102.f : 8.f, width - 2, tile ? 42.f : 14.f, {.645f, .8f, .62f, 1});
        box(5, 0, height - 18, width, 18, {.32f, .6f, .4f, 1});
        box(6, 48, 36, 16, 16, {0, 0, 1, 1});
        box(7, 24, 67, 80, 36, {});
        boxes[7].fill = 1;
        boxes[7].angle = 40;
        boxes[7].stops[0] = {{.2f, .8f, .4f, 1}, 0};
        boxes[7].stops[1] = {{.5f, .8f, .6f, 1}, 1};
        context->UpdateSubresource(records.Get(), 0, nullptr, boxes, 0, 0);
        for (int enabled = 0; enabled <= 1; ++enabled) {
            float clear[4] = {};
            context->ClearRenderTargetView(target.Get(), clear);
            context->ClearDepthStencilView(depthView.Get(), D3D11_CLEAR_DEPTH, 0, 0);
            CHECK(!renderWallpaper(&renderer, &scene, 0, enabled != 0));
            context->CopyResource(stage.Get(), surface.Get());
            D3D11_MAPPED_SUBRESOURCE mapped;
            CHECK(SUCCEEDED(context->Map(stage.Get(), 0, D3D11_MAP_READ, 0, &mapped)));
            for (unsigned y = 0; y < 128; ++y) {
                auto row = static_cast<Byte*>(mapped.pData) + mapped.RowPitch * y;
                if (!enabled) {
                    memcpy(reference[y], row, sizeof(reference[y]));
                    continue;
                }
                for (unsigned x = 0; x < 128; ++x) {
                    bool control = tile ? (y + dy >= 102 && y + dy < 144) :
                        ((x >= 1 && x < 127 && y >= 8 && y < 22) || y >= 110 ||
                         (x >= 48 && x < 64 && y >= 36 && y < 52) ||
                         (x >= 24 && x < 104 && y >= 67 && y < 103));
                    bool covered = !control && (tile || (x >= 16 && x < 112));
                    for (int c = 0; c < 4; ++c) {
                        int expected = reference[y][x][c];
                        if (covered && c < 3) expected = photo[c] + (expected * (255 - photo[3]) + 127) / 255;
                        int actual = row[4 * x + c];
                        // Only the background can differ by rounding between passes.
                        if (abs(actual - expected) > (control ? 0 : 2)) {
                            printf("pass %u at %u,%u channel %d: %d != %d\n", pass, x, y, c, actual, expected);
                            return __LINE__;
                        }
                    }
                }
            }
            context->Unmap(stage.Get(), 0);
        }
    }
    frame.width = frame.height = 4;
    frame.revision = 12;
    failDraw = true;
    CHECK(renderWallpaper(&renderer, &scene, 0, true) == 7);
    CHECK(!renderer.unmerged && !Wallpaper.renderer && !Wallpaper.panel && !Wallpaper.painting);
    resetWallpaper();
    return 0;
}
