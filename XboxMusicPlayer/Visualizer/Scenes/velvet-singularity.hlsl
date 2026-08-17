#include "_common.hlsli"

float3 VelvetSingularityColor(float t)
{
    return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.74, 0.48, 0.12)));
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p), a = atan2(p.y, p.x);
    // 90di fix: mirror instead of wrap - see docs/visualizer-scene-cleanup-handoff.md.
    float band = SpectrumAt(abs(a) / 3.14159265);
    float horizon = 0.16 + Bass * 0.08;
    float disk = exp(-10.0 * abs(r - horizon - 0.12 * sin(a * 3.0 - Time * 1.2)));
    float orbit = exp(-44.0 * abs(r - horizon - 0.22 - band * 0.18));
    float threads = pow(saturate(abs(sin(a * 7.0 + 1.0 / max(r, 0.001) - Time * 1.4))), 13.0);
    float3 col = float3(0.001, 0.001, 0.008);
    col += VelvetSingularityColor(0.08 + band * 0.82) * disk * (0.08 + band * 1.5);
    col += float3(0.45, 0.18, 1.0) * orbit * (0.08 + Treble * 1.5);
    col += float3(0.12, 0.04, 0.30) * threads * exp(-1.2 * r);
    col *= smoothstep(horizon - 0.01, horizon + 0.02, r);
    return float4(saturate(col * smoothstep(1.8, 0.18, r)), 1.0);
}
