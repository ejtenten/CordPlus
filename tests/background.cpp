// Run the actual wallpaper pass with the pinned GPUI vertex and pixel shaders
// on a software D3D11 device. No desktop, account or running client required.
using Byte = unsigned char;
using Word = unsigned long long;
#include "../src/native/background/gpu.hpp"
#include <wrl/client.h>
#include <stdio.h>

using Microsoft::WRL::ComPtr;
BackgroundState Wallpaper;
static BackgroundFrame frame;
static unsigned draws;

extern "C" void DrawQuads(ID3D11DeviceContext** handle, unsigned vertices, unsigned count,
                          unsigned first, unsigned instance) {
    (*handle)->DrawInstanced(vertices, count, first, instance);
    ++draws;
}

#define CHECK(test) if (!(test)) return __LINE__

int wmain(int argc, wchar_t** argv) {
    CHECK(argc == 2);
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    CHECK(SUCCEEDED(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr, 0, nullptr, 0,
                                      D3D11_SDK_VERSION, &device, nullptr, &context)));
    FILE* file = nullptr;
    CHECK(!_wfopen_s(&file, argv[1], L"rb"));
    Byte vs[10772], ps[10912];
    CHECK(!fseek(file, 0x165bb6e0, SEEK_SET) && fread(vs, 1, sizeof(vs), file) == sizeof(vs));
    CHECK(fread(ps, 1, sizeof(ps), file) == sizeof(ps));
    fclose(file);
    ComPtr<ID3D11VertexShader> vertex;
    ComPtr<ID3D11PixelShader> pixel;
    CHECK(SUCCEEDED(device->CreateVertexShader(vs, sizeof(vs), nullptr, &vertex)));
    CHECK(SUCCEEDED(device->CreatePixelShader(ps, sizeof(ps), nullptr, &pixel)));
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

    // A black panel plus a small white button.
    float boxes[80] = {};
    boxes[4] = boxes[5] = boxes[8] = boxes[9] = 128;
    boxes[15] = 1;
    boxes[44] = boxes[45] = 24;
    boxes[48] = boxes[49] = 128;
    boxes[54] = boxes[55] = 1;
    buffer = {sizeof(boxes), D3D11_USAGE_DEFAULT, D3D11_BIND_SHADER_RESOURCE, 0,
              D3D11_RESOURCE_MISC_BUFFER_STRUCTURED, 160};
    data.pSysMem = boxes;
    ComPtr<ID3D11ShaderResourceView> quads;
    CHECK(SUCCEEDED(device->CreateBuffer(&buffer, &data, &records)));
    CHECK(SUCCEEDED(device->CreateShaderResourceView(records.Get(), nullptr, &quads)));
    context->VSSetShaderResources(1, 1, quads.GetAddressOf());
    context->PSSetShaderResources(1, 1, quads.GetAddressOf());
    Wallpaper.frame = &frame;
    frame.revision = 2;
    frame.width = 1;
    frame.height = 1;
    frame.pixels[2] = frame.pixels[3] = 108;

    desc.Format = DXGI_FORMAT_D32_FLOAT;
    desc.Usage = D3D11_USAGE_DEFAULT;
    desc.BindFlags = D3D11_BIND_DEPTH_STENCIL;
    desc.CPUAccessFlags = 0;
    ComPtr<ID3D11Texture2D> depth;
    ComPtr<ID3D11DepthStencilView> depthView;
    CHECK(SUCCEEDED(device->CreateTexture2D(&desc, nullptr, &depth)));
    CHECK(SUCCEEDED(device->CreateDepthStencilView(depth.Get(), nullptr, &depthView)));
    for (unsigned pass = 0; pass <= 2; ++pass) {
        unsigned active = pass > 0;
        if (pass == 2) {
            context->OMSetRenderTargets(1, target.GetAddressOf(), depthView.Get());
            context->ClearDepthStencilView(depthView.Get(), D3D11_CLEAR_DEPTH, 1, 0);
        }
        float clear[4] = {0, 1, 0, 1};
        context->ClearRenderTargetView(target.Get(), clear);
        draws = 0;
        drawWallpaper(context.GetAddressOf(), 4, 1, 0, 0, &active);
        CHECK(draws == 1 + active);
        context->CopyResource(stage.Get(), surface.Get());
        D3D11_MAPPED_SUBRESOURCE mapped;
        CHECK(SUCCEEDED(context->Map(stage.Get(), 0, D3D11_MAP_READ, 0, &mapped)));
        auto center = static_cast<Byte*>(mapped.pData) + mapped.RowPitch * 64 + 64 * 4;
        CHECK(center[0] == (active ? 108 : 0) && center[1] == 0 && center[2] == 0 && center[3] == 255);
        context->Unmap(stage.Get(), 0);
        ComPtr<ID3D11PixelShader> restored;
        context->PSGetShader(&restored, nullptr, nullptr);
        CHECK(restored.Get() == pixel.Get());
    }
    // A standalone small control stays white, even under a full-screen photo.
    unsigned enabled = 1;
    unsigned batch[] = {1, 0, 0, 0};
    buffer = {sizeof(batch), D3D11_USAGE_DEFAULT, D3D11_BIND_CONSTANT_BUFFER, 0, 0, 0};
    data.pSysMem = batch;
    ComPtr<ID3D11Buffer> start;
    CHECK(SUCCEEDED(device->CreateBuffer(&buffer, &data, &start)));
    context->VSSetConstantBuffers(1, 1, start.GetAddressOf());
    context->OMSetRenderTargets(1, target.GetAddressOf(), nullptr);
    drawWallpaper(context.GetAddressOf(), 4, 1, 0, 0, &enabled);
    context->CopyResource(stage.Get(), surface.Get());
    D3D11_MAPPED_SUBRESOURCE sample;
    CHECK(SUCCEEDED(context->Map(stage.Get(), 0, D3D11_MAP_READ, 0, &sample)));
    auto corner = static_cast<Byte*>(sample.pData) + sample.RowPitch * 12 + 12 * 4;
    CHECK(corner[0] == 255 && corner[1] == 255 && corner[2] == 255);
    context->Unmap(stage.Get(), 0);
    resetWallpaper();
    CHECK(!Wallpaper.texture && !Wallpaper.shader);
    return 0;
}
