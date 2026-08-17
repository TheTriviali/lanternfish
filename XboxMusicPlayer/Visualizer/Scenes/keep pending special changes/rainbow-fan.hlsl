#include "_common.hlsli"

float3 RainbowFanColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.00, 0.33, 0.66))); }

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p), a = atan2(p.y, p.x);
    // 90di fix: mirror instead of wrap - see docs/visualizer-scene-cleanup-handoff.md.
    float band = SpectrumAt(abs(a) / 3.14159265);
    float fan = pow(saturate(abs(cos(a * 9.0 + r * 4.0 - Time * (1.7 + Bass)))), 15.0);
    float sweep = exp(-26.0 * abs(r - 0.24 - band * 0.24));
    float3 col = RainbowFanColor(0.04 + abs(a) / 6.2831853 + band * 0.52) * fan * (0.05 + band * 1.8);
    col += float3(0.12, 0.44, 1.0) * sweep * (0.05 + Mid * 0.9);
    col += float3(0.14, 0.03, 0.38) * exp(-1.45 * r);
    return float4(saturate(col * smoothstep(1.8, 0.22, r)), 1.0);
}
