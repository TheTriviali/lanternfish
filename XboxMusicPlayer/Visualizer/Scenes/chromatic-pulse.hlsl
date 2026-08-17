#include "_common.hlsli"

float3 ChromaticPulseColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.04, 0.44, 0.80))); }

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p), a = atan2(p.y, p.x);
    float band = SpectrumAt(frac(0.08 + r * 0.92));
    float pulse = exp(-42.0 * abs(r - 0.18 - 0.20 * band - 0.04 * sin(a * 5.0 - Time * 1.2)));
    float aura = exp(-9.0 * abs(r - 0.18 - 0.20 * band)) * band;
    // 90di fix: mirror instead of wrap - see docs/visualizer-scene-cleanup-handoff.md.
    float3 col = ChromaticPulseColor(0.06 + band * 0.82 + abs(a) * 0.04) * (pulse * 1.6 + aura * 0.35);
    col += float3(0.08, 0.48, 1.0) * exp(-18.0 * r) * (0.05 + Bass * 1.1);
    col += float3(0.03, 0.05, 0.22) * exp(-1.2 * r);
    return float4(saturate(col * smoothstep(1.8, 0.2, r)), 1.0);
}
