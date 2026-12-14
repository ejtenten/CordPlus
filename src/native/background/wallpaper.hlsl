// Phoenix 2.0.101321 supplies a 160-byte record per GPUI quad at t1.
struct Quad {
    uint order, borderStyle;
    float2 origin, size;
    float4 mask;
    uint fill, colorSpace;
    float4 hsla;
    float4 gradient[3];
    float4 border, radii, widths;
};
StructuredBuffer<Quad> quads : register(t1);
Texture2D<float4> image : register(t7);
cbuffer Window : register(b5) {
    float4 gammaRatios;
    float2 viewport;
};

float4 Wallpaper(nointerpolation uint index : TEXCOORD0, nointerpolation uint fill : TEXCOORD2,
                 nointerpolation float outset : AAOUTSET, float4 position : SV_Position) : SV_Target {
    // The top bit selects the fast, flat-color path in the host vertex shader.
    Quad q = quads[index & 0x7fffffff];
    if (fill != 0 || q.hsla.a < 0.96 || q.size.x < 44 || q.size.y < viewport.y * 0.44)
        discard;
    float2 p = position.xy - q.origin;
    float2 edge = min(p, q.size - p);
    if (any(p < q.widths.wx) || any(q.size - p < q.widths.yz)) discard;
    float radius = p.y < q.size.y / 2 ? (p.x < q.size.x / 2 ? q.radii.x : q.radii.y)
                                       : (p.x < q.size.x / 2 ? q.radii.w : q.radii.z);
    float2 corner = max(0, radius - edge);
    if (dot(corner, corner) > radius * radius) discard;
    uint w, h;
    image.GetDimensions(w, h);
    // WPF composes premultiplied BGRA. GPUI uses SRC_ALPHA, INV_SRC_ALPHA.
    float4 color = image.Load(int3(position.xy * float2(w, h) / viewport, 0));
    if (color.a == 0) discard;
    return float4(color.rgb / color.a, color.a);
}
