#include "_common.hlsli"

// MANDALA BLUEPRINT - a drafting-table mandala: concentric circles, squares, triangles and
// hexagons on a technical-drawing grid, drawn as exact 2D SDFs with fwidth() analytic
// antialiasing so every stroke stays a hairline at any resolution.
//
// THE ALIGNMENT MECHANIC is the point of this one. The brief wanted the shapes to snap into
// perfect alignment "when the audio hits a drop". Two problems with doing it literally:
// Beat/BeatTime are declared but never populated by the audio pipeline (they always read 0), and
// threshold-triggered rotation would make phase depend on audio, which invariant 1 forbids.
//
// The fix is nicer than the original: every layer rotates at an INTEGER MULTIPLE of one
// base rate. Layer k turns at k*w0, so all layers simultaneously return to their starting
// orientation every 2*pi/w0 seconds - the mandala assembles itself into perfect concentric
// alignment on a fixed cadence, drifts apart into structural chaos, and reassembles, purely
// from Time. `align` below is that closed-form proximity-to-alignment, and audio is spent
// on ink weight and glow instead of on timing.
//
// Overlaps sacred-yantra.hlsl in subject, but that scene is a neon glow mandala; this one
// is a cyanotype blueprint - flat hairlines, drafting grid, no bloom until alignment.

#define PI 3.14159265

static const int LayerCount = 7;

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float2 Rot(float2 v, float a)
{
    float s, c;
    sincos(a, s, c);
    return float2(v.x * c - v.y * s, v.x * s + v.y * c);
}

float sdCircleOutline(float2 p, float r) { return abs(length(p) - r); }

float sdBoxOutline(float2 p, float b)
{
    float2 d = abs(p) - b;
    return abs(length(max(d, 0.0)) + min(max(d.x, d.y), 0.0));
}

float sdTriangleOutline(float2 p, float r)
{
    const float k = 1.73205081;
    p.x = abs(p.x) - r;
    p.y = p.y + r / k;
    if (p.x + k * p.y > 0.0) p = float2(p.x - k * p.y, -k * p.x - p.y) * 0.5;
    p.x -= clamp(p.x, -2.0 * r, 0.0);
    return abs(length(p) * sign(p.y));
}

float sdHexOutline(float2 p, float r)
{
    const float3 k = float3(-0.8660254, 0.5, 0.5773503);
    p = abs(p);
    p -= 2.0 * min(dot(k.xy, p), 0.0) * k.xy;
    p -= float2(clamp(p.x, -k.z * r, k.z * r), r);
    return abs(length(p) * sign(p.y));
}

// Analytic hairline: constant pixel width regardless of zoom or aspect.
float Ink(float d, float w)
{
    float aa = fwidth(d) + 1e-5;
    return 1.0 - smoothstep(w, w + aa, d);
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sa = SmoothAudio(dt, 4.0);

    float r = length(uv);

    // --- Self-generating alignment cadence (pure Time) ---------------------------------
    // Halved 2026-08-09 - Noah: "spinning too quickly". Every layer's rate is k*w0, so the
    // outermost (k=7) was turning at ~0.77 rev/s. This is the only knob that can be touched:
    // the integer-multiple relationship is what guarantees periodic re-alignment, so slowing
    // one layer independently would break the mechanic. Cost of the change is that the
    // alignment cadence (1/w0) stretches from ~9s to ~20s, which suits the drafting-table
    // feel anyway. Outermost layer is now ~0.35 rev/s.
    const float w0 = 0.05;
    float alignPhase = w0 * Time;
    float align = pow(0.5 + 0.5 * cos(alignPhase * 2.0 * PI), 10.0);

    // Blueprint stock: deep cyanotype navy, slightly vignetted.
    float3 paper = float3(0.016, 0.045, 0.085);
    float3 col = paper;

    // --- Drafting grid ------------------------------------------------------------------
    float2 g = uv * 8.0;
    float2 gf = abs(frac(g) - 0.5);
    float gridD = min(gf.x, gf.y) / 8.0;
    col += float3(0.10, 0.30, 0.45) * Ink(gridD, 0.0016) * 0.35;

    float2 g2 = uv * 2.0;
    float2 gf2 = abs(frac(g2) - 0.5);
    float gridD2 = min(gf2.x, gf2.y) / 2.0;
    col += float3(0.12, 0.38, 0.55) * Ink(gridD2, 0.0020) * 0.45;

    // --- Rotating construction layers ---------------------------------------------------
    float3 ink = float3(0.45, 0.85, 1.0);
    float glowAcc = 0.0;

    [loop]
    for (int i = 0; i < LayerCount; i++)
    {
        float fi = (float)i;
        float k = fi + 1.0;

        // Integer-multiple rate: this is what guarantees periodic re-alignment.
        float ang = k * w0 * 2.0 * PI * Time;
        // Alternate spin direction so alignment reads as a genuine convergence.
        ang *= (fmod(fi, 2.0) < 0.5) ? 1.0 : -1.0;

        float2 p = Rot(uv, ang);

        // Radii breathe with amplitude only - never a rate.
        float rad = 0.16 + fi * 0.135;
        rad *= 1.0 + max(sa.bass, 0.0) * 0.05 * sin(fi * 1.7);

        float band = SpectrumAt(saturate(fi / (float)(LayerCount - 1)));

        float d;
        float shape = fmod(fi, 4.0);
        if      (shape < 0.5) d = sdCircleOutline(p, rad);
        else if (shape < 1.5) d = sdBoxOutline(p, rad * 0.80);
        else if (shape < 2.5) d = sdTriangleOutline(p, rad * 0.95);
        else                  d = sdHexOutline(p, rad * 0.88);

        float weight = 0.0018 + band * 0.0026;
        float stroke = Ink(d, weight);

        // Base blueprint hairline, plus a glow that only blooms near alignment.
        col += ink * stroke * (0.55 + band * 0.9);
        glowAcc += (0.004 / (d + 0.004)) * (0.25 + band * 0.8);

        // Construction ticks: short radial marks around each layer, drafting-style.
        float ticks = 24.0;
        float ta = atan2(p.y, p.x);
        float tf = abs(frac(ta / (2.0 * PI) * ticks) - 0.5) / ticks * 2.0 * PI * r;
        float tickBand = 1.0 - smoothstep(0.0, 0.035, abs(r - rad));
        col += ink * Ink(max(tf, 0.0), 0.0022) * tickBand * 0.35;
    }

    // Radial spokes and the centre datum.
    float spokes = 12.0;
    float sa2 = atan2(uv.y, uv.x) + Time * w0 * 2.0 * PI;
    float sf = abs(frac(sa2 / (2.0 * PI) * spokes) - 0.5) / spokes * 2.0 * PI * r;
    col += ink * Ink(sf, 0.0016) * 0.22 * smoothstep(1.25, 0.15, r);

    col += ink * Ink(sdCircleOutline(uv, 0.030), 0.0022) * 0.8;

    // Alignment bloom: the "drop". Purely scheduled by Time, scaled by how loud it is.
    float loud = 0.35 + max(sa.level, 0.0) * 1.5 + max(sa.treble, 0.0) * 0.8;
    col += ink * glowAcc * align * loud * 0.55;
    col += float3(0.55, 0.9, 1.0) * align * exp(-r * 2.4) * 0.20 * loud;

    // An expanding survey ring released at each alignment - phase from alignPhase, pure Time.
    float ringR = frac(alignPhase) * 2.0;
    float ringD = abs(r - ringR);
    col += ink * (0.0025 / (ringD + 0.0025)) * (1.0 - frac(alignPhase)) * 0.5 * loud;

    col *= smoothstep(2.4, 0.35, r);
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    float4 outCol = float4(col, 1.0);
    outCol.a = WriteAudioMemAlpha(pos.xy, sa, outCol.a);
    return outCol;
}
