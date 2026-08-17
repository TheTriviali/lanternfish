#include "_common.hlsli"

float3 SonicMosaicColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.56, 0.18, 0.84))); }

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float2 cell = floor(p * 6.0 + 0.5), local = frac(p * 6.0 + 0.5) - 0.5;
    float band = SpectrumAt(frac((cell.x + cell.y * 2.0) * 0.071 + 0.5));
    // Backported from facade-afterglow.hlsl before it was deleted as a near-duplicate
    // (2026-08-09): a per-cell slat angle that shears each tile, giving the grid a louvre
    // parallax as it turns. This was the only real idea that scene had over this one.
    float tilt = 0.5 + 0.5 * sin(cell.x * 1.7 + cell.y * 0.8 + Time * (0.25 + Mid * 0.18));
    local.x += (tilt - 0.5) * 0.30 * local.y;
    float tile = smoothstep(0.46, 0.08, length(local + 0.12 * sin(Time * 0.4 + cell)));
    // Also backported: a dual-axis seam, which reads as mortar between tiles rather than
    // the single square ring this scene had.
    float edge = exp(-35.0 * abs(max(abs(local.x), abs(local.y)) - 0.40));
    edge += exp(-38.0 * abs(abs(local.x) - 0.43)) + exp(-38.0 * abs(abs(local.y) - 0.43));
    float3 col = SonicMosaicColor(0.08 + band * 0.75 + tilt * 0.08 + dot(cell, float2(0.03, 0.05))) * tile * (0.03 + band * 0.55);
    col += float3(0.10, 0.42, 1.0) * edge * (0.04 + Treble * 0.7);
    col += float3(0.04, 0.03, 0.16) * (1.0 - tile);
    return float4(saturate(col * smoothstep(1.7, 0.3, length(p))), 1.0);
}
