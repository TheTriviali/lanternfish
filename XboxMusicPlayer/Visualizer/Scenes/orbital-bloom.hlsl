#include "_common.hlsli"

// A single deep-space bloom made from offset orbital petals. Low frequencies expand
// the orbit, the midrange turns the flower, and the spectrum paints each petal with
// its own energy. The slow time phase keeps silence composed rather than frozen.
float3 OrbitalPalette(float t)
{
    return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.00, 0.28, 0.63)));
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    // Toned down 2026-08-09 (Noah: "a little too reactive"). The scene drove every term off
    // raw Bass/Mid/Level, which carry the pipeline's percussive 0.55 attack; routing them
    // through SmoothAudio keeps the bloom breathing instead of snapping.
    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sm = SmoothAudio(dt, 3.0);

    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p);
    float a = atan2(p.y, p.x);
    float petals = 7.0;
    // 90di fix: mirror instead of wrap - see docs/visualizer-scene-cleanup-handoff.md. The
    // integer `petals` multiplier doesn't save this: atan2's branch-cut jump in `a` still
    // lands frac() on opposite sides of an integer boundary either side of the seam.
    float petalCoord = frac(abs(a) / 3.14159265 * petals + 0.5 + sm.mid * 0.06 + Time * 0.008);
    float band = SpectrumAt(petalCoord);
    float adjacent = SpectrumAt(frac(petalCoord + 0.5 / petals));

    // Radial colour blending (2026-08-09, Noah: "can we radially blend colors instead of
    // these drastic borders?"). petalCoord is a SAWTOOTH - it snaps 1 -> 0 at every petal
    // boundary, and feeding that straight into the palette is what drew the hard wedge
    // edges. Folding it into a TRIANGLE wave gives the same per-petal variation but is
    // continuous across the wrap (both ends meet at 1.0), so adjacent petals share their
    // boundary hue and the colour sweeps through the flower instead of stepping.
    float petalBlend = abs(petalCoord * 2.0 - 1.0);

    float orbitRadius = 0.22 + sm.bass * 0.24;
    float flowerWave = 0.5 + 0.5 * cos(a * petals - Time * (0.22 + sm.mid * 0.18));
    float petalRadius = orbitRadius + flowerWave * (0.12 + band * 0.30);
    float petal = exp(-34.0 * abs(r - petalRadius));
    float petalSoft = exp(-12.0 * abs(r - petalRadius));
    float innerOrbit = exp(-26.0 * abs(r - (0.11 + sm.bass * 0.12 + flowerWave * 0.025)));
    float outerHalo = exp(-5.5 * abs(r - petalRadius)) * (0.05 + adjacent * 0.35);

    // Hue now also drifts with radius, so colour grades outward along each petal as well as
    // around the flower - the "radial" half of the blend.
    float3 hue = OrbitalPalette(0.08 + petalBlend * 0.42 + r * 0.30 + sm.mid * 0.15);
    float3 col = float3(0.002, 0.004, 0.014);
    col += hue * outerHalo * (0.35 + sm.level * 0.8);
    col += hue * petal * (0.45 + band * 2.0);
    col += lerp(float3(0.15, 0.32, 0.90), hue, 0.5) * innerOrbit * (0.25 + sm.bass * 1.4);
    col += float3(0.70, 0.45, 1.0) * exp(-18.0 * r) * (0.08 + sm.bass * 0.9);

    float ring = exp(-90.0 * abs(r - (0.56 + sm.treble * 0.05))) * (0.08 + sm.treble * 1.0);
    col += float3(0.22, 0.68, 1.0) * ring * (0.35 + adjacent);
    col *= smoothstep(1.45, 0.20, r);

    // Required whenever SmoothAudio() is called - see scenes/CLAUDE.md. Without it the
    // smoothing memory is never written back and sm.* silently stays pinned at zero.
    return float4(saturate(col), WriteAudioMemAlpha(pos.xy, sm, 1.0));
}
