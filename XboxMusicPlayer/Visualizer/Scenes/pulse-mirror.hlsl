#include "_common.hlsli"

float3 PulseMirrorColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.58, 0.20, 0.78))); }

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float2 q = abs(p);
    float band = SpectrumAt(saturate(0.12 + q.x * 0.25 + q.y * 0.38));
    float mirror = exp(-30.0 * abs(q.y - 0.16 - 0.12 * sin(q.x * 9.0 - Time * 1.1) - band * 0.10));
    float crossGlow = exp(-45.0 * abs(q.x - 0.28 - 0.04 * cos(q.y * 8.0 + Time)));
    float3 col = PulseMirrorColor(0.08 + band * 0.76) * mirror * (0.08 + band * 1.8);
    col += float3(0.10, 0.46, 1.0) * crossGlow * (0.05 + Treble * 1.1);
    col += float3(0.14, 0.03, 0.42) * exp(-1.5 * length(p)) * (0.05 + Bass * 0.7);
    return float4(saturate(col * smoothstep(1.7, 0.25, length(p))), 1.0);
}
