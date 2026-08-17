#include "_common.hlsli"

float3 ElectricBloomColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.04, 0.38, 0.72))); }

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p), a = atan2(p.y, p.x);
    // 90di fix: mirror instead of wrap (abs(a)/PI) - atan2's branch cut at the negative-x
    // ray used to jump the raw a/2*PI term by 1.0, snapping the sampled band from highest
    // to lowest across that seam. See docs/visualizer-scene-cleanup-handoff.md.
    float band = SpectrumAt(abs(a) / 3.14159265);
    float petals = pow(saturate(0.5 + 0.5 * cos(a * 8.0 + sin(r * 14.0) - Time * 1.1)), 10.0);
    float bloom = exp(-28.0 * abs(r - 0.22 - Bass * 0.15 - petals * 0.10));
    float3 col = ElectricBloomColor(0.06 + band * 0.78 + petals * 0.18) * bloom * (0.08 + band * 2.2);
    col += float3(0.06, 0.58, 1.0) * petals * exp(-1.3 * r) * (0.04 + Treble * 0.9);
    col += float3(0.20, 0.04, 0.52) * exp(-17.0 * r) * (0.05 + Bass * 1.0);
    return float4(saturate(col * smoothstep(1.7, 0.2, r)), 1.0);
}
