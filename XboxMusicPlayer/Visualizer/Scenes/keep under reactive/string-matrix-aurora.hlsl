#include "_common.hlsli"

float3 StringAuroraColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.46, 0.72, 0.06))); }

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float band = SpectrumAt(saturate(0.5 + p.x * 0.28));
    float stringA = exp(-38.0 * abs(p.y - 0.22 * sin(p.x * 5.0 - Time * (0.8 + Mid * 0.2)) - band * 0.10));
    float stringB = exp(-38.0 * abs(p.y + 0.18 * sin(p.x * 4.0 + Time * 0.6) + band * 0.06));
    float nodes = pow(saturate(abs(sin(p.x * 16.0 + Time * 1.6))), 15.0);
    float3 col = StringAuroraColor(0.08 + band * 0.76) * (stringA + stringB * 0.8) * (0.07 + band * 1.6);
    col += float3(0.18, 0.90, 0.72) * nodes * (stringA + stringB) * (0.04 + Treble * 1.1);
    col += float3(0.02, 0.08, 0.20) * exp(-1.3 * length(p));
    return float4(saturate(col * smoothstep(1.8, 0.25, length(p))), 1.0);
}
