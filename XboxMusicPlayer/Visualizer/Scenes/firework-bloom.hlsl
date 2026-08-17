#include "_common.hlsli"

// Original procedural firework: three asynchronously cycling shells share the frame,
// with spectrum bands shaping the spokes and bass controlling the launch scale.
float3 FireworkPalette(float t)
{
    return 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.02, 0.36, 0.72)));
}

float3 FireworkBurst(float2 p, float2 center, float phase, float hue)
{
    float2 q = p - center;
    float r = length(q);
    float a = atan2(q.y, q.x);
    float age = frac(Time * (0.115 + phase * 0.012) + phase * 0.37);
    float life = smoothstep(0.015, 0.12, age) * (1.0 - smoothstep(0.62, 0.96, age));
    float radius = age * (0.38 + Bass * 0.16);
    float band = SpectrumAt(frac(a / 6.2831853 + 0.5 + phase * 0.07));
    float shell = exp(-48.0 * abs(r - radius)) * life;
    float spokes = pow(saturate(abs(cos(a * (10.0 + phase * 2.0) + phase * 8.0))), 17.0);
    float ember = exp(-18.0 * abs(r - radius + 0.012 * sin(a * 9.0 + Time * 0.8)));
    float3 color = FireworkPalette(hue + band * 0.65 + age * 0.12);
    return color * (shell * (0.08 + band * 2.5) * (0.35 + spokes * 1.6)
                  + ember * spokes * life * (0.015 + Treble * 0.30));
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float3 col = float3(0.001, 0.002, 0.009);

    col += FireworkBurst(p, float2(-0.34, 0.16), 1.0, 0.04);
    col += FireworkBurst(p, float2(0.25, -0.08), 2.7, 0.34);
    col += FireworkBurst(p, float2(0.02, 0.27), 4.6, 0.68);

    float launch = exp(-18.0 * abs(p.x + 0.34)) * smoothstep(0.18, -0.42, p.y);
    col += float3(0.08, 0.20, 0.60) * launch * (0.02 + Bass * 0.18);
    col += float3(0.025, 0.035, 0.12) * exp(-1.2 * length(p));
    col *= smoothstep(1.75, 0.25, length(p));

    return float4(saturate(col), 1.0);
}
