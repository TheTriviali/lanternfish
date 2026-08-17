#include "_common.hlsli"

float3 PrismVelocityColor(float t)
{
    return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.18, 0.48, 0.78)));
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = max(length(p), 0.001), a = atan2(p.y, p.x);
    float band = SpectrumAt(frac(r * 0.62 + 0.12));
    float spokes = pow(saturate(abs(sin(a * 14.0 + r * 8.0 - Time * (2.8 + Mid)))), 12.0);
    float rings = exp(-20.0 * abs(sin(1.0 / r * 2.7 - Time * (2.2 + Bass))));
    // 90di fix: mirror instead of wrap - see docs/visualizer-scene-cleanup-handoff.md.
    float3 col = PrismVelocityColor(0.12 + abs(a) / 6.2831853 + Treble * 0.22) * spokes * (0.06 + band * 1.4);
    col += PrismVelocityColor(0.62 + band * 0.45) * rings * (0.04 + band * 0.9);
    col += float3(0.06, 0.04, 0.22) * exp(-1.4 * length(p));
    return float4(saturate(col * smoothstep(1.8, 0.22, length(p))), 1.0);
}
