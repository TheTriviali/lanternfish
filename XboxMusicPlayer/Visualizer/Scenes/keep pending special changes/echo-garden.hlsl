#include "_common.hlsli"

float3 EchoGardenColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.42, 0.70, 0.12))); }

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float band = SpectrumAt(saturate(0.10 + (p.x + 1.0) * 0.38));
    float stem = exp(-32.0 * abs(p.x - 0.22 * sin(p.y * 4.0 + Time * 0.3) - band * 0.08));
    float bloom = exp(-30.0 * abs(p.y + 0.12 - 0.18 * sin(p.x * 5.0 - Time * 0.6))) * stem;
    float3 col = float3(0.002, 0.012, 0.025);
    col += EchoGardenColor(0.08 + band * 0.78) * stem * (0.05 + band * 1.5);
    col += float3(0.18, 1.0, 0.50) * bloom * (0.06 + Treble * 1.4);
    col += float3(0.02, 0.11, 0.20) * exp(-1.5 * max(p.y, 0.0));
    return float4(saturate(col * smoothstep(1.7, 0.28, length(p))), 1.0);
}
