#include "_common.hlsli"

// A vaulted room of luminous ribs. The spectrum is laid around the nave so a bass
// hit lifts the broad architecture while individual bands animate the stained-glass
// windows and the treble edge detail.
float3 CathedralPalette(float t)
{
    return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.58, 0.38, 0.12)));
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p);
    float angle = atan2(p.y, p.x);
    float bandCoord = frac(angle / 6.2831853 + 0.5);
    float band = SpectrumAt(bandCoord);
    float nearBand = SpectrumAt(frac(bandCoord + 0.035));
    float farBand = SpectrumAt(frac(bandCoord + 0.5));

    float depth = 1.0 / max(0.16 + r, 0.001);
    float ribPhase = angle * 10.0 + sin(depth * 1.7 - Time * 0.28) * 0.35;
    float rib = pow(saturate(abs(sin(ribPhase))), 18.0);
    float ribHalo = exp(-7.0 * abs(sin(ribPhase)));
    float vault = exp(-2.4 * r) * (0.12 + band * 2.4 + nearBand * 0.7);

    float archPhase = depth * 2.15 - Time * (0.25 + farBand * 0.12);
    float arch = pow(saturate(abs(sin(archPhase))), 22.0);
    float window = pow(saturate(0.5 + 0.5 * cos(angle * 5.0 + depth * 0.8)), 5.0);
    float3 color = CathedralPalette(0.06 + bandCoord * 0.38 + Mid * 0.12);

    float3 col = float3(0.003, 0.006, 0.018);
    col += color * ribHalo * vault * 0.22;
    col += color * rib * (0.35 + band * 2.8) * exp(-0.9 * r);
    col += lerp(float3(0.10, 0.20, 0.42), color, 0.55) * arch * window
         * (0.12 + farBand * 1.7) * exp(-0.65 * r);
    col += float3(0.20, 0.32, 0.80) * exp(-10.0 * r) * (0.05 + Bass * 0.9);
    col *= smoothstep(2.0, 0.35, r);

    return float4(saturate(col), 1.0);
}
