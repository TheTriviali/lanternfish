#include "_common.hlsli"

float3 PrismStormColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.12, 0.46, 0.80))); }

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p), a = atan2(p.y, p.x);
    float band = SpectrumAt(frac(0.5 + r * 0.8));
    float shards = pow(saturate(abs(cos(a * 11.0 + r * 18.0 - Time * 2.0))), 17.0);
    float stormRadius = 0.30 + 0.08 * sin(a * 5.0 + Time) + band * 0.14;
    float storm = exp(-27.0 * abs(r - stormRadius));
    // Inside-out transparency falloff (2026-08-09, Noah's request): the storm disc used to
    // be uniformly opaque, hiding the shard field behind it. Its opacity now ramps from
    // nearly clear at the centre to full at its own rim, so the trippy background reads
    // through the middle and the disc still has a defined edge. smoothstep on r/stormRadius
    // rather than r alone, so the gradient tracks the disc as it breathes with the audio.
    float discFade = smoothstep(0.0, 1.0, r / max(stormRadius, 0.001));
    // 90di fix: mirror instead of wrap - see docs/visualizer-scene-cleanup-handoff.md.
    float3 col = PrismStormColor(0.06 + band * 0.82 + abs(a) * 0.03) * shards * (0.04 + band * 1.6);
    col += float3(0.10, 0.40, 1.0) * storm * discFade * (0.08 + Level * 1.0);
    col += float3(0.16, 0.03, 0.42) * exp(-1.3 * r);
    return float4(saturate(col * smoothstep(1.8, 0.2, r)), 1.0);
}
