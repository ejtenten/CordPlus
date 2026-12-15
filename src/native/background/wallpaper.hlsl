// Phoenix 2.0.101321 supplies a 160-byte record per GPUI quad at t1.
struct Quad {
    uint order, borderStyle;
    float2 origin, size;
    float4 mask;
    uint fill, colorSpace;
    float4 hsla;
    float angle;
    float4 stopColor0;
    float stop0;
    float4 stopColor1;
    float stop1;
    uint layer;
    float4 border, radii, widths;
};
StructuredBuffer<Quad> quads : register(t1);
Texture2D<float4> image : register(t7);
cbuffer GlobalParams : register(b0) {
    float4 gammaRatios, viewport;
    uint2 rendering;
    int packedOffset;
};
cbuffer SceneClips : register(b3) {
    float4 clips[1024];
};
cbuffer WallpaperParams : register(b5) {
    uint2 windowSize;
};

// GPUI's vertex shader has already converted the two endpoints to the
// requested interpolation space. Convert Oklab back after interpolation.
float3 fromOklab(float3 lab) {
    float3 lms = mul(float3x3(1,  0.39633778,  0.21580376,
                              1, -0.10556135, -0.06385417,
                              1, -0.08948418, -1.29148555), lab);
    float3 rgb = mul(float3x3( 4.07674166, -3.30771159,  0.23096993,
                              -1.26843800,  2.60975740, -0.34131940,
                              -0.00419609, -0.70341861,  1.70761470), lms * lms * lms);
    return pow(max(rgb, 0), 1.0 / 2.2);
}

float4 gradientFill(Quad q, float2 pos, float4 start, float4 end) {
    float angle = radians(fmod(q.angle, 360) - 90);
    float2 axis = float2(cos(angle), sin(angle)) * q.size;
    float extent = abs(axis.x) > abs(axis.y) ? q.size.x : q.size.y;
    float t = 0.5 + dot(pos - q.origin - q.size * 0.5, normalize(axis)) / extent;
    float span = q.stop1 - q.stop0;
    float fraction = span == 0 ? step(q.stop0, t) : saturate((t - q.stop0) / span);
    float4 color = lerp(start, end, fraction);
    if (q.colorSpace == 1) color.rgb = fromOklab(color.rgb);
    float noise = frac(52.982918 * frac(dot(floor(pos), float2(.06711056, .00583715))));
    color.rgb += (noise - 0.5) / 255;
    return color;
}

// Signed distance to a rounded rectangle. Radii start at the top left
// and run clockwise. Layer masks are in window space, panels in local space.
float distanceToBox(float2 p, float4 bounds, float4 radii) {
    float2 halfSize = bounds.zw * 0.5;
    float2 d = p - bounds.xy - halfSize;
    float2 pair = d.y < 0 ? radii.xy : radii.wz;
    float r = d.x < 0 ? pair.x : pair.y;
    float2 edge = abs(d) - halfSize + r;
    return min(max(edge.x, edge.y), 0) + length(max(edge, 0)) - r;
}

float4 Wallpaper(nointerpolation uint index : TEXCOORD0, nointerpolation uint fill : TEXCOORD2,
                 nointerpolation float outset : AAOUTSET, float4 position : SV_Position,
                 nointerpolation float4 border : COLOR0, nointerpolation float4 base : COLOR1,
                 nointerpolation float4 other : COLOR2, float2 local : LOCALPOSITION) : SV_Target {
    // SV_Position is relative to the current render target. Partial redraws
    // use a packed, signed translation and can have a much smaller viewport.
    int2 offset = int2((packedOffset << 16) >> 16, packedOffset >> 16);
    float2 screen = position.xy + offset;
    uint width, height;
    image.GetDimensions(width, height);
    float2 uv = screen * float2(width, height) / windowSize;
    float4 photo = image.Load(int3(uv, 0));
    Quad q = quads[index & 0x7fffffff];
    if (fill == 1) base = gradientFill(q, local, base, other);

    // Keep each theme layer's coverage. With premultiplied photo P, the
    // transform P.rgb + (1 - P.a) * color commutes with source-over blending
    // of the layers. Even a stack of gradients gets the photo opacity once.
    base.rgb = photo.rgb + saturate(base.rgb) * (1 - photo.a);

    if (!(index & 0x80000000)) {
        float edge = distanceToBox(local, float4(q.origin, q.size), q.radii);
        if (any(q.widths > 0)) {
            float2 side = local - q.origin < q.size * 0.5 ? q.widths.wx : q.widths.yz;
            float2 gap = min(local - q.origin, q.origin + q.size - local);
            float thickness = gap.x < gap.y ? side.x : side.y;
            base.rgb = lerp(base.rgb, border.rgb, border.a * saturate(0.5 + edge + thickness));
        }
        base.a *= saturate(0.5 - edge);
    }
    uint clipIndex = min(q.layer >> 16, 255) * 4;
    if (clipIndex) {
        float edge = distanceToBox(screen, clips[clipIndex], clips[clipIndex + 1]);
        if (clips[clipIndex + 2].z > 0)
            edge = max(edge, distanceToBox(screen, clips[clipIndex + 2], clips[clipIndex + 3]));
        base.a *= saturate(0.5 - edge);
    }
    return base;
}
