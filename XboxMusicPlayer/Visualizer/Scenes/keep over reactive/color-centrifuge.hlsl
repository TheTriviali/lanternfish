#include "_common.hlsli"

float3 CentrifugeColor(float t)
{
    return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.04, 0.38, 0.72)));
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p), a = atan2(p.y, p.x);
    // 90di fix: mirror instead of wrap - see docs/visualizer-scene-cleanup-handoff.md.
    float band = SpectrumAt(abs(a) / 3.14159265);
    float spin = a + 1.8 * sin(r * 5.0) + Time * (1.5 + Mid * 0.8);
    float spokes = pow(saturate(abs(cos(spin * 6.0))), 16.0);
    float disk = exp(-18.0 * abs(r - 0.34 - Bass * 0.16));
    float3 col = CentrifugeColor(abs(a) / 6.2831853 + band * 0.32) * spokes * (0.05 + band * 1.7);
    col += CentrifugeColor(0.42 + r) * disk * (0.08 + Level * 1.0);
    col += float3(0.08, 0.04, 0.28) * exp(-2.0 * r);
    return float4(saturate(col * smoothstep(1.8, 0.2, r)), 1.0);
}
