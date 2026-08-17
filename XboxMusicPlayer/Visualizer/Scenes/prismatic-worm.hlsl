#include "_common.hlsli"

float3 PrismaticWormColor(float t)
{
    return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.52, 0.18, 0.70)));
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p), a = atan2(p.y, p.x);
    float band = SpectrumAt(frac(0.18 + r * 0.9));
    float ring = exp(-24.0 * abs(sin(r * 20.0 - Time * (2.6 + Bass * 0.6))));
    float bend = sin(a * 2.0 + r * 9.0 - Time * 0.9);
    float body = exp(-26.0 * abs(r - 0.32 - bend * 0.09 - band * 0.12));
    float3 col = PrismaticWormColor(0.15 + r * 0.85 + Treble * 0.20) * ring * (0.03 + band * 1.1);
    col += PrismaticWormColor(0.55 + band * 0.35) * body * (0.08 + band * 2.0);
    col += float3(0.04, 0.08, 0.30) * exp(-1.6 * r);
    return float4(saturate(col * smoothstep(1.75, 0.2, r)), 1.0);
}
