#include "_common.hlsli"

// BIOMIMETIC FACADE - a kinetic parametric wall, in the spirit of the Al Bahar towers'
// responsive mashrabiya. A Voronoi tiling gives irregular interlocking panels; each panel
// TILTS as a rigid plate, and the tilt is read straight off the FFT at the panel's own
// horizontal position. Low bands sit on the left, high bands on the right, so the 64-band
// spectrum is laid across the facade and you watch a bass hit physically heel the left
// side over while hi-hats flutter the right.
//
// The panels are never drawn as geometry - each cell just gets a synthesized surface
// NORMAL from its tilt, and is then lit with a moving key light. That is what sells them
// as physical plates: the specular hit sweeps across the wall as panels rotate through the
// mirror angle, which is exactly how a real kinetic facade catches the sun.
//
// This is the one premise in the set that uses the full spectrum texture rather than the
// four summary bands, which is why it tracks detail in the music the others miss.

#define PI 3.14159265

float2 Hash22(float2 p)
{
    float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.xx + p3.yz) * p3.zy);
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.55, 0.42, 0.28)));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sa = SmoothAudio(dt, 6.0);

    // Slow parallax drift of the whole wall - pure Time.
    float2 wall = uv * 4.5 + float2(Time * 0.10, sin(Time * 0.07) * 0.3);

    float2 gi = floor(wall);
    float2 gf = frac(wall);

    // Voronoi F1/F2 over the 3x3 neighbourhood: F1 gives the owning cell, F2-F1 gives
    // distance to the seam between panels (the gap the light leaks through).
    float f1 = 8.0, f2 = 8.0;
    float2 bestCell = float2(0.0, 0.0);
    float2 bestOff = float2(0.0, 0.0);

    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            float2 nb = float2((float)x, (float)y);
            float2 cell = gi + nb;
            float2 jitter = Hash22(cell);
            // Seed wobble is pure Time; audio never drives the rate (invariant 1).
            jitter = 0.5 + 0.42 * sin(Time * 0.35 + 6.28318 * jitter);
            float2 off = nb + jitter - gf;
            float d = dot(off, off);

            if (d < f1) { f2 = f1; f1 = d; bestCell = cell; bestOff = off; }
            else if (d < f2) { f2 = d; }
        }
    }

    f1 = sqrt(f1); f2 = sqrt(f2);
    float seam = f2 - f1;   // 0 exactly on a panel boundary

    // --- Panel state from the spectrum ------------------------------------------------
    // Cell's horizontal position across the wall picks its band: low freq left, high right.
    float xNorm = saturate((bestCell.x * 0.5 + 3.0) / 9.0);
    xNorm = frac(xNorm);                       // wall repeats, so wrap the band mapping
    float band = SpectrumAt(xNorm);

    // A travelling ripple so panels move as a wave, not independently. Pure Time phase.
    float ripple = sin(bestCell.x * 0.7 + bestCell.y * 0.4 - Time * 1.6) * 0.5 + 0.5;

    float tilt = (0.12 + band * 1.25) * (0.45 + ripple * 0.55);
    tilt = min(tilt, 1.35);

    // --- Synthesized panel normal ------------------------------------------------------
    // Each plate hinges about an axis fixed per-cell, so it rotates rigidly.
    float2 hinge = normalize(Hash22(bestCell + 7.7) - 0.5 + 1e-4);
    float2 tiltDir = float2(-hinge.y, hinge.x);
    float3 n = normalize(float3(tiltDir * sin(tilt), cos(tilt)));

    // Moving key light - pure Time.
    float3 L = normalize(float3(sin(Time * 0.31) * 0.8, cos(Time * 0.23) * 0.6, 0.85));
    float3 V = float3(0.0, 0.0, 1.0);

    float diff = saturate(dot(n, L));
    float spec = pow(saturate(dot(reflect(-L, n), V)), 46.0);
    float fres = pow(1.0 - saturate(dot(n, V)), 3.0);

    float3 panelCol = Palette(0.05 + xNorm * 0.55 + tilt * 0.12);

    float3 col = float3(0.0, 0.0, 0.0);
    col += panelCol * (0.06 + diff * 0.75);
    col += float3(1.0, 0.95, 0.88) * spec * (0.8 + max(sa.treble, 0.0) * 2.6);
    col += panelCol * fres * 0.35;

    // Light leaking through the gaps between plates - wider gap when panels open further.
    float gapWidth = 0.03 + tilt * 0.045;
    float gap = 1.0 - smoothstep(0.0, gapWidth, seam);
    col = lerp(col, float3(0.0, 0.0, 0.0), gap * 0.85);
    col += Palette(0.62 + xNorm * 0.2) * gap * band * (1.4 + max(sa.level, 0.0) * 2.0);

    // Deep interior glow behind the facade so the wall reads as a shell over something lit.
    col += Palette(0.70) * (1.0 - diff) * 0.04 * (0.5 + max(sa.bass, 0.0) * 1.5);

    col *= smoothstep(2.6, 0.5, length(uv) * 0.85);
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    float4 outCol = float4(col, 1.0);
    outCol.a = WriteAudioMemAlpha(pos.xy, sa, outCol.a);
    return outCol;
}
