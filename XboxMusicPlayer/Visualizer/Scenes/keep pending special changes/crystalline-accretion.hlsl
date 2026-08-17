#include "_common.hlsli"

// CRYSTALLINE ACCRETION - a snowflake built the way snowflakes are actually built: one
// dendrite arm, mirrored. Real snowflakes are six-fold because a single growth habit is
// repeated by the hexagonal ice lattice, so here exactly one arm is authored (a spine with
// side-branches at 60 degrees, the classic stellar dendrite) and an angular MIRROR fold
// produces the other five. Mirroring rather than plain repetition is what makes the result
// bilaterally symmetric within each arm, which is the thing the eye reads as "snowflake".
//
// Everything is exact 2D SDFs - segments and hexagons - so edges stay crisp at any zoom
// instead of going soft the way accumulated splats do.
//
// NOTE ON THE ORIGINAL BRIEF: sub-bass driving a "kaleidoscope zoom" is safe only if it is
// a zoom OFFSET, not a zoom RATE. The continuous inward travel here is pure Time; bass adds
// a bounded offset on top. The lattice is self-similar per unit of log-zoom, so the travel
// loops seamlessly and can run forever without the scale drifting off.

#define PI 3.14159265

float2 Rot(float2 v, float a)
{
    float s, c;
    sincos(a, s, c);
    return float2(v.x * c - v.y * s, v.x * s + v.y * c);
}

float sdSegment(float2 p, float2 a, float2 b)
{
    float2 pa = p - a, ba = b - a;
    float h = saturate(dot(pa, ba) / dot(ba, ba));
    return length(pa - ba * h);
}

float sdHexagon(float2 p, float rad)
{
    const float3 k = float3(-0.8660254, 0.5, 0.5773503);
    p = abs(p);
    p -= 2.0 * min(dot(k.xy, p), 0.0) * k.xy;
    p -= float2(clamp(p.x, -k.z * rad, k.z * rad), rad);
    return length(p) * sign(p.y);
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.58, 0.48, 0.32)));
}

// One dendrite arm lying along +x: a spine plus side-branches at +/-60 degrees, each
// branch shorter as it goes out. `complexity` gates how many branches have grown in.
float Dendrite(float2 p, float len, float complexity, float thick)
{
    float d = sdSegment(p, float2(0.0, 0.0), float2(len, 0.0)) - thick;

    [unroll]
    for (int i = 1; i <= 6; i++)
    {
        float fi = (float)i;
        float at = len * (fi / 7.0);
        float grow = saturate((complexity - fi / 7.0) * 4.0);
        if (grow <= 0.0) continue;

        // Branch length tapers toward the tip; mirrored across the spine via abs().
        float bl = len * 0.30 * (1.0 - fi / 8.5) * grow;
        float2 bp = p - float2(at, 0.0);
        bp.y = abs(bp.y);
        bp = Rot(bp, -PI / 3.0);
        d = min(d, sdSegment(bp, float2(0.0, 0.0), float2(bl, 0.0)) - thick * 0.7);

        // A small hexagonal plate where each branch meets the spine.
        d = min(d, sdHexagon(p - float2(at, 0.0), thick * 2.2 * grow));
    }
    return d;
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sa = SmoothAudio(dt, 4.0);

    // Continuous inward travel: pure Time, plus a BOUNDED bass offset (not a rate).
    float zoom = Time * 0.16 + max(sa.bass, 0.0) * 0.35;
    float layerBlend = frac(zoom);

    float3 col = float3(0.0, 0.0, 0.0);

    // Two self-similar layers one octave apart, crossfaded, so the zoom never ends.
    [unroll]
    for (int L = 0; L < 2; L++)
    {
        float fl = (float)L;
        float scale = exp2(layerBlend + fl);
        // Fade each layer in as it enters and out as it fills the screen.
        float fade = (L == 0) ? (1.0 - layerBlend) : layerBlend;

        float2 p = uv * scale;
        p = Rot(p, Time * 0.07 + fl * 0.5);

        float r  = length(p);
        float th = atan2(p.y, p.x);

        // Six-fold MIRROR fold (not plain repetition) - this is what yields bilateral
        // symmetry inside each arm, the signature of a real stellar dendrite.
        float seg = 2.0 * PI / 6.0;
        th = abs(th - seg * floor(th / seg + 0.5));
        float2 q = float2(cos(th), sin(th)) * r;

        // Mid-range controls how many side-branches have accreted.
        float complexity = 0.35 + saturate(max(sa.mid, 0.0)) * 0.65;
        float d = Dendrite(q, 0.95, complexity, 0.012);

        // Central hexagonal nucleus every flake grows from.
        d = min(d, sdHexagon(q, 0.085));

        float band = SpectrumAt(saturate(r * 0.75));
        float edge = 0.006 / (abs(d) + 0.006);
        float fill = (1.0 - smoothstep(0.0, 0.012, d)) * 0.35;

        float3 tint = Palette(0.05 + r * 0.22 + fl * 0.10 + Time * 0.015);
        col += tint * (edge * edge * (0.5 + band * 2.2) + fill) * fade / scale;
    }

    // Frost bloom at the centre.
    float rr = length(uv);
    col += Palette(0.12) * exp(-rr * 3.2) * 0.10 * (0.5 + max(sa.treble, 0.0) * 2.4);

    col *= smoothstep(2.1, 0.2, rr);
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    float4 outCol = float4(col, 1.0);
    outCol.a = WriteAudioMemAlpha(pos.xy, sa, outCol.a);
    return outCol;
}
