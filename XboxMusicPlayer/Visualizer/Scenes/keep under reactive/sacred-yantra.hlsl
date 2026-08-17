#include "_common.hlsli"

// SACRED YANTRA - a flat, intricate neon mandala built entirely from EXACT 2D SDFs (line
// segments and circle outlines, no soft splats) layered five deep: two counter-rotating
// hexagrams, a Flower-of-Life ring, a bead ring, radial spokes, and a pulsing bindu at
// the centre. Each layer is rotated exactly ONCE per frame (a single constant angle
// applied to the whole coordinate before that layer's SDF runs) rather than rotating
// individual primitives by a spatially-varying angle - the rigid-instancing rule that
// fixed the "oil slick" bug in an earlier scene in this pack, so every line stays a
// crisp straight edge instead of smearing.

#define PI 3.14159265

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float Hash21(float2 p)
{
    float3 p3 = frac(p.xyx * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.0, 0.33, 0.67)));
}

float2 Rot(float2 v, float a)
{
    float s, c;
    sincos(a, s, c);
    return float2(v.x * c - v.y * s, v.x * s + v.y * c);
}

float sdSegment(float2 p, float2 a, float2 b)
{
    float2 pa = p - a, ba = b - a;
    float h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
    return length(pa - h * ba);
}

float sdCircleOutline(float2 p, float r, float w)
{
    return abs(length(p) - r) - w;
}

float2 HexVertex(int i, float r, float phase)
{
    float a = phase + (float)i * (2.0 * PI / 6.0);
    return float2(cos(a), sin(a)) * r;
}

float Hexagram(float2 p, float r, float w, float phase)
{
    float2 a0 = HexVertex(0, r, phase), a2 = HexVertex(2, r, phase), a4 = HexVertex(4, r, phase);
    float2 b1 = HexVertex(1, r, phase), b3 = HexVertex(3, r, phase), b5 = HexVertex(5, r, phase);

    float d = sdSegment(p, a0, a2);
    d = min(d, sdSegment(p, a2, a4));
    d = min(d, sdSegment(p, a4, a0));
    d = min(d, sdSegment(p, b1, b3));
    d = min(d, sdSegment(p, b3, b5));
    d = min(d, sdSegment(p, b5, b1));
    return d - w;
}

float FlowerOfLife(float2 p, float r, float w)
{
    float d = sdCircleOutline(p, r, w);
    [loop]
    for (int i = 0; i < 6; i++)
    {
        float2 c = HexVertex(i, r, 0.0);
        d = min(d, sdCircleOutline(p - c, r, w));
    }
    return d;
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float bassPulse = 1.0 + max(Bass, 0.0) * 0.06;
    float aa = max(fwidth(length(uv)), 0.0025);

    float3 col = float3(0.01, 0.0, 0.025);

    // ---- Radial spokes (drawn in a static frame, N is an integer multiplier so the
    // angular pattern stays exactly seamless all the way around) ------------------------
    float ang = atan2(uv.y, uv.x);
    float r = length(uv);
    float spokes = pow(abs(sin(ang * 12.0)), 30.0);
    float spokeMask = spokes * smoothstep(0.02, 0.10, r) * (1.0 - smoothstep(0.80, 0.95, r));
    col += Palette(Time * 0.03) * spokeMask * 0.35;

    // ---- Bead ring: small glowing dots evenly spaced, gentle constant-rate spin -------
    float beadAngle = Time * 0.06;
    float2 pBeads = Rot(uv, -beadAngle);
    float beadR = 0.90 * bassPulse;
    [loop]
    for (int i = 0; i < 24; i++)
    {
        float a = (float)i * (2.0 * PI / 24.0);
        float2 c = float2(cos(a), sin(a)) * beadR;
        float d = length(pBeads - c) - 0.018;
        float mask = 1.0 - smoothstep(0.0, aa, d);
        float3 beadHue = Palette((float)i / 24.0 + Time * 0.05);
        col += beadHue * mask * (0.8 + Level * 0.6);
        col += beadHue * (0.006 / (abs(d) + 0.008)) * 0.10;
    }

    // ---- Outer hexagram, slow clockwise spin -------------------------------------------
    float outerAngle = Time * 0.10;
    float2 pOuter = Rot(uv, -outerAngle);
    float dHex1 = Hexagram(pOuter, 0.72 * bassPulse, 0.010, 0.0);
    float3 hexColor1 = Palette(0.05 + Time * 0.04);
    float hexFill1 = 1.0 - smoothstep(0.0, aa, dHex1);
    col += hexColor1 * hexFill1 * (0.9 + Level * 0.6);
    col += hexColor1 * (0.006 / (abs(dHex1) + 0.006)) * (0.35 + Treble * 0.6);

    // ---- Inner hexagram, counter-rotating at a different rate --------------------------
    float innerAngle = -Time * 0.16;
    float2 pInner = Rot(uv, -innerAngle);
    float dHex2 = Hexagram(pInner, 0.46 * bassPulse, 0.009, PI / 6.0);
    float3 hexColor2 = Palette(0.55 + Time * 0.05);
    float hexFill2 = 1.0 - smoothstep(0.0, aa, dHex2);
    col += hexColor2 * hexFill2 * (0.9 + Level * 0.6);
    col += hexColor2 * (0.006 / (abs(dHex2) + 0.006)) * (0.35 + Treble * 0.6);

    // ---- Flower of Life, slowest spin, innermost ring ----------------------------------
    float flowerAngle = Time * 0.045;
    float2 pFlower = Rot(uv, -flowerAngle);
    float dFlower = FlowerOfLife(pFlower, 0.19 * bassPulse, 0.007);
    float3 flowerColor = Palette(0.30 + Time * 0.03);
    float flowerFill = 1.0 - smoothstep(0.0, aa, dFlower);
    col += flowerColor * flowerFill * (0.85 + Level * 0.5);
    col += flowerColor * (0.005 / (abs(dFlower) + 0.006)) * 0.30;

    // ---- Bindu: pulsing centre point ---------------------------------------------------
    float binduR = 0.045 * (1.0 + 0.18 * sin(Time * 2.0) + max(Bass, 0.0) * 0.25);
    float dBindu = length(uv) - binduR;
    float binduFill = 1.0 - smoothstep(0.0, aa, dBindu);
    float3 binduColor = float3(1.0, 0.97, 0.9);
    col += binduColor * binduFill;
    col += Palette(Time * 0.08) * (0.02 / (abs(dBindu) + 0.015)) * (0.6 + Level * 1.0);

    col *= smoothstep(1.9, 0.15, r);
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
