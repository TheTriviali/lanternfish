#include "_common.hlsli"

float3 LiquidNeonColor(float t)
{
    return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.38, 0.60, 0.90)));
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p), a = atan2(p.y, p.x);
    float band = SpectrumAt(frac(0.5 + sin(a) * 0.32 + r * 0.40));
    float liquid = sin(r * 24.0 - Time * (2.1 + Bass) + sin(a * 4.0 + Time * 0.4) * (2.0 + Mid * 3.0));
    float lineGlow = exp(-24.0 * abs(liquid)) * (0.08 + band * 2.4);
    // 90di fix: mirror instead of wrap - see docs/visualizer-scene-cleanup-handoff.md.
    float3 col = LiquidNeonColor(0.05 + abs(a) * 0.10 + band * 0.70) * lineGlow;
    col += float3(0.01, 0.08, 0.24) * exp(-1.5 * r);
    col += float3(0.02, 0.40, 0.65) * exp(-17.0 * r) * (0.04 + Treble * 0.8);
    return float4(saturate(col * smoothstep(1.7, 0.22, r)), 1.0);
}
