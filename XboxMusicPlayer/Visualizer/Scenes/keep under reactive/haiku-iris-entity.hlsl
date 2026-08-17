#include "_common.hlsli"

// HAIKU IRIS ENTITY - a massive unblinking eye that fills the frame, floating in an
// abstract swirling nebula rather than a literal bloodshot sclera. Flat 2D exact-SDF
// construction (iris wedges, pupil) rather than raymarched geometry - the "camera" never
// moves so there is no framing-derivation problem to get wrong. The pupil dilates/
// contracts with Level (bounded, smooth) and the iris wedge pattern spins at a pure-Time
// rate; audio only scales wedge brightness and swirl flicker, never phase.

#define PI 3.14159265

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float Hash21(float2 p)
{
    float3 p3 = frac(p.xyx * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.55, 0.20, 0.05)));
}

float2 Rot(float2 v, float a)
{
    float s, c;
    sincos(a, s, c);
    return float2(v.x * c - v.y * s, v.x * s + v.y * c);
}

// Simple value-noise fbm for the sclera vein texture
float Noise2(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float a = Hash21(i);
    float b = Hash21(i + float2(1.0, 0.0));
    float c = Hash21(i + float2(0.0, 1.0));
    float d = Hash21(i + float2(1.0, 1.0));
    float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float Fbm2(float2 p)
{
    float v = 0.0, amp = 0.5;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        v += amp * Noise2(p);
        p *= 2.05;
        amp *= 0.5;
    }
    return v;
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float r = length(uv);
    float ang = atan2(uv.y, uv.x);

    float pupilR = 0.16 + saturate(Level) * 0.10 - max(Bass, 0.0) * 0.03;
    pupilR = clamp(pupilR, 0.08, 0.28);
    float irisOuter = 0.55;

    float3 col = float3(0.0, 0.0, 0.0);

    // Abstract swirling nebula field filling everything outside the iris - domain-warped
    // fbm sampled through a slow rotation, so it drifts like smoke rather than reading as
    // any literal surface. Kept a pure function of (uv, Time) so it tiles cleanly with
    // the vignette at the frame edge.
    float2 swirlUv = Rot(uv, r * 0.6 + Time * 0.05);
    float2 warp = float2(Fbm2(swirlUv * 1.6 + Time * 0.03), Fbm2(swirlUv * 1.6 - Time * 0.025 + 5.2));
    float nebula = Fbm2(swirlUv * 2.2 + warp * 1.4);
    float3 nebulaColor = Palette(nebula * 0.7 + r * 0.15 + Time * 0.015 + Mid * 0.1);
    nebulaColor *= 0.35 + nebula * 0.5 + Treble * 0.15;

    float scleraMask = smoothstep(irisOuter, irisOuter + 0.02, r);
    col = lerp(col, nebulaColor, scleraMask * smoothstep(1.15, 0.85, r));

    // Iris: radial wedges, spinning at a pure-Time rate
    float irisMask = smoothstep(irisOuter, irisOuter - 0.02, r) * smoothstep(pupilR - 0.01, pupilR + 0.02, r);
    float spin = Time * 0.12;
    float wedgeAngle = ang + spin;
    float wedges = pow(abs(sin(wedgeAngle * 24.0)), 3.0);
    float radialFalloff = smoothstep(pupilR, irisOuter, r);
    float irisNoise = Fbm2(float2(cos(wedgeAngle) * 4.0, sin(wedgeAngle) * 4.0 + r * 8.0 - Time * 0.05));

    float3 irisHue = Palette(radialFalloff * 0.6 + irisNoise * 0.3 + Mid * 0.15);
    float3 irisCol = irisHue * (0.35 + wedges * 0.5 * (0.7 + Treble * 0.8));
    irisCol += irisHue * irisNoise * 0.3;

    // Fine radial fibers near pupil edge
    float fiberMask = pow(abs(sin(wedgeAngle * 60.0)), 8.0) * smoothstep(pupilR + 0.15, pupilR, r);
    irisCol += float3(1.0, 0.95, 0.85) * fiberMask * 0.4;

    col = lerp(col, irisCol, irisMask);

    // Pupil: near-black with a faint deep glow that pulses with Level
    float pupilMask = smoothstep(pupilR, pupilR - 0.015, r);
    float3 pupilGlow = Palette(0.6) * (0.03 + saturate(Level) * 0.05) * smoothstep(pupilR, 0.0, r);
    col = lerp(col, float3(0.005, 0.0, 0.01) + pupilGlow, pupilMask);

    // Specular highlight, fixed position (a light source, not audio-reactive)
    float2 highlightPos = float2(-0.18, 0.20);
    float highlight = exp(-dot(uv - highlightPos, uv - highlightPos) * 220.0);
    col += float3(1.0, 1.0, 1.0) * highlight * 0.7;

    // Vignette darkening at extreme edges, fading into the nebula rather than an eyelid
    col *= smoothstep(1.6, 0.4, r);
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
