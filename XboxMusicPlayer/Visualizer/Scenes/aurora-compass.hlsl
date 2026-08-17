#include "_common.hlsli"

// Four slow auroral curtains cross above an invisible magnetic compass. Their paths
// are deliberately broad and architectural: silence leaves a quiet polar glow, while
// each frequency slice bends and brightens a different curtain when music arrives.
float3 AuroraPalette(float t)
{
    return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.35, 0.58, 0.84)));
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float3 col = float3(0.002, 0.004, 0.018);
    float curtains = 0.0;

    [unroll]
    for (int i = 0; i < 4; i++)
    {
        float fi = (float)i;
        float bandCoord = saturate(0.10 + fi * 0.25 + p.x * 0.08);
        float band = SpectrumAt(bandCoord);
        float drift = sin(p.x * (1.4 + fi * 0.26) + Time * (0.10 + fi * 0.018) + fi * 1.7);
        drift += 0.38 * sin(p.x * 3.0 - Time * 0.06 + fi * 2.3);
        float crest = p.y - (0.12 * drift + (fi - 1.5) * 0.16 + Mid * 0.025 * sin(fi + Time * 0.15));
        float width = 0.035 + band * (0.045 + Bass * 0.025);
        float veil = exp(-abs(crest) / max(width, 0.001));
        float edge = exp(-26.0 * abs(abs(crest) - width * 0.64));
        float3 hue = AuroraPalette(0.10 + fi * 0.16 + band * 0.25 + Treble * 0.12);
        col += hue * veil * (0.035 + band * 0.56);
        col += hue * edge * (0.08 + band * 1.6);
        curtains += veil * band;
    }

    float compassRing = exp(-42.0 * abs(length(p) - (0.22 + Bass * 0.06)));
    float compassNeedle = exp(-75.0 * abs(p.y - p.x * 0.34)) * smoothstep(0.68, 0.08, length(p));
    col += float3(0.08, 0.34, 0.76) * compassRing * (0.14 + Level * 0.8);
    col += float3(0.48, 0.82, 1.0) * compassNeedle * (0.08 + Treble * 1.3);
    col += float3(0.02, 0.08, 0.20) * curtains * exp(-2.4 * length(p));
    col += float3(0.03, 0.08, 0.24) * exp(-3.0 * max(p.y + 0.35, 0.0));
    col *= smoothstep(1.7, 0.22, length(p * float2(0.78, 0.90)));

    return float4(saturate(col), 1.0);
}
