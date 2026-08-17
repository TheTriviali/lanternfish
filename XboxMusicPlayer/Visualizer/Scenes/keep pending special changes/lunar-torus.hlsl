#include "_common.hlsli"

float3 LunarTorusColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.72, 0.54, 0.20))); }

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p), a = atan2(p.y, p.x);
    // 90di fix: mirror instead of wrap - see docs/visualizer-scene-cleanup-handoff.md.
    float band = SpectrumAt(abs(a) / 3.14159265);
    float torus = exp(-38.0 * abs(r - 0.40 - 0.06 * sin(a * 4.0 + Time * 0.7) - band * 0.12));
    float moon = exp(-50.0 * abs(r - 0.18 - Bass * 0.08));
    float3 col = LunarTorusColor(0.08 + band * 0.78) * torus * (0.09 + band * 2.1);
    col += float3(0.25, 0.52, 1.0) * moon * (0.05 + Treble * 1.0);
    col += float3(0.08, 0.04, 0.30) * exp(-1.1 * r);
    return float4(saturate(col * smoothstep(1.8, 0.2, r)), 1.0);
}
