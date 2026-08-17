#include "_common.hlsli"

// Cosine palette (Iñigo Quílez), restricted to a band that skips red/magenta entirely so
// the plasma can't drift into the pink/flesh tones the fluid warp used to hit when the
// three colour channels were driven by independent, uncorrelated sine waves. Cycling t
// through cos() rather than frac() keeps the loop seamless (no hard seam at the wrap).
float3 SafePalette(float t)
{
    float band = 0.16 + 0.55 * (0.5 - 0.5 * cos(6.28318 * t)); // eases across [0.16, 0.71]
    return 0.5 + 0.5 * cos(6.28318 * (band + float3(0.0, 0.33, 0.67)));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    // Smoothed audio (see _common.hlsli) - the fluid warp used to fold raw Bass straight
    // into its phase offset, which snapped the whole plasma body on every transient given
    // the envelope's fast attack. Smoothed here so it surges instead of jumping.
    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sm = SmoothAudio(dt, 3.0);

    float len = length(uv);

    // Balanced 4-pass fluid warp
    float2 p = uv;
    for (int i = 1; i <= 4; i++)
    {
        float speed = Time * float(i) * 0.2 + sm.bass * 0.8;
        float fi = float(i);
        p.x += sin(p.y * 3.0 * fi + speed) / (fi * 1.5);
        p.y += cos(p.x * 3.0 * fi + speed) / (fi * 1.5);
    }

    // Main fluid plasma body
    float plasmaBase = sin(p.x * 6.0) * cos(p.y * 6.0);

    // Soft Volumetric Glow (Midway point between blurry and razor-sharp)
    float softRings = abs(sin(plasmaBase * 10.0 + Time * 2.0));
    float bloomGlow = 0.04 / (softRings + 0.08);

    // Deep, rich colour - single correlated palette instead of three independent sine
    // waves, so channels can't land on the reddish/skin-tone combination.
    float huePhase = plasmaBase * 0.35 + Time * 0.05 + sm.treble * 0.12;
    float3 color = SafePalette(huePhase);

    // Combine smooth fluid core + soft volumetric glow
    float3 finalColor = (color * (plasmaBase * 0.3 + 0.7)) + (color * bloomGlow * 0.35);

    // Relaxed Vignette (allows the scene to bleed gently into the corners)
    float relaxedVignette = smoothstep(1.8, 0.6, len);

    finalColor *= relaxedVignette * (0.4 + sm.bass * 1.2);

    return float4(finalColor, WriteAudioMemAlpha(pos.xy, sm, 1.0));
}
