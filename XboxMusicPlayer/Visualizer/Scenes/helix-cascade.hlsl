#include "_common.hlsli"

float3 HelixCascadeColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.68, 0.30, 0.02))); }

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p), a = atan2(p.y, p.x);
    // 90di fix: mirror instead of wrap - see docs/visualizer-scene-cleanup-handoff.md.
    float band = SpectrumAt(abs(a) / 3.14159265);
    float strandA = exp(-26.0 * abs(r - 0.26 - 0.10 * sin(a * 2.0 - Time * 1.1) - band * 0.10));
    float strandB = exp(-26.0 * abs(r - 0.48 - 0.08 * sin(a * 2.0 - Time * 1.1 + 3.14159) - band * 0.06));
    float3 col = HelixCascadeColor(0.06 + band * 0.80) * (strandA + strandB * 0.72) * (0.08 + band * 1.7);
    col += float3(0.10, 0.42, 1.0) * exp(-18.0 * r) * (0.05 + Bass * 0.9);
    col += float3(0.04, 0.02, 0.20) * exp(-1.1 * r);
    return float4(saturate(col * smoothstep(1.8, 0.2, r)), 1.0);
}
