#include "_common.hlsli"

// NAUTILUS RESONANCE - a logarithmic golden-ratio shell with a phyllotaxis seed field
// packed into it. Two pieces of real Fibonacci math, layered:
//
//   * The shell: r = e^(b*theta) with b = ln(phi)/(pi/2), the true golden spiral. Arms are
//     found by inverting to spiral coordinates (turns = (ln(r)/b - theta)/2pi) and taking
//     distance to the nearest integer turn, converted back to screen units by the local
//     derivative dr/dturn = 2*pi*b*r. That keeps arm thickness visually constant instead
//     of ballooning at the rim.
//   * The seeds: the 137.5-degree golden angle packing found in sunflowers and pinecones,
//     r_i = c*sqrt(i), theta_i = i*goldenAngle. Rather than loop hundreds of seeds per
//     pixel, the packing is INVERTED - r_i = c*sqrt(i) means i ~= (r/c)^2, so only the
//     handful of seeds bracketing that estimate need testing. Seven candidates covers it.
//
// NOTE ON THE ORIGINAL BRIEF: the premise asked for bass to drive "rotation speed and
// expansion rate". That is exactly the trap in invariant 1 - multiplying absolute elapsed
// Time by an instantaneous audio value re-derives the whole spiral's phase on every
// transient, so the shell snaps instead of turning. Here rotation and the outward pulse
// are pure functions of Time; audio drives arm thickness, seed size, and emissive gain.

#define PI  3.14159265
#define PHI 1.61803399
#define GOLDEN_ANGLE 2.39996323

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.00, 0.33, 0.67)));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sa = SmoothAudio(dt, 4.0);

    float r  = length(uv);
    float th = atan2(uv.y, uv.x);

    // Rotation is a pure function of Time (invariant 1). Audio never touches the rate.
    float spin = Time * 0.16;
    float thR = th + spin;

    float3 col = float3(0.0, 0.0, 0.0);

    // --- Golden spiral shell arms ---------------------------------------------------
    float b  = log(PHI) / (PI * 0.5);
    float lr = log(max(r, 1e-4));
    float turns = (lr / b - thR) / (2.0 * PI);
    float fT = frac(turns);
    float dTurn = min(fT, 1.0 - fT);
    float dArm = dTurn * (2.0 * PI * b) * r;   // back to screen units via the derivative

    // A pulse travelling outward along the shell. Phase is pure Time; Bass scales depth.
    float pulse = 0.5 + 0.5 * sin(lr * 3.0 - Time * 2.2);
    float armGain = 0.010 + 0.014 * pulse * (0.35 + max(sa.bass, 0.0) * 1.6);

    float band = SpectrumAt(saturate(r * 0.85));
    float3 armCol = Palette(0.55 + turns * 0.05 + Time * 0.01);
    col += armCol * (armGain / (dArm + armGain * 0.55)) * (0.55 + band * 2.0);

    // --- Phyllotaxis seed field (inverted packing, 7 candidates) ---------------------
    const float c = 0.075;
    float iEst = (r / c) * (r / c);
    float seedR = 0.020 + max(sa.level, 0.0) * 0.012;

    [loop]
    for (int k = -3; k <= 3; k++)
    {
        float i = floor(iEst) + (float)k;
        if (i < 1.0) continue;

        float sr = c * sqrt(i);
        float sa2 = i * GOLDEN_ANGLE - spin;
        float2 sp = float2(cos(sa2), sin(sa2)) * sr;

        float d = length(uv - sp);

        // Seeds brighten as the outward pulse sweeps past them - again pure Time phase.
        float sPulse = 0.5 + 0.5 * sin(sqrt(i) * 1.4 - Time * 2.2);
        float sBand = SpectrumAt(saturate(sr * 0.85));
        float glow = seedR / (d + seedR * 0.6);
        glow *= glow;

        col += Palette(0.08 + i * 0.004) * glow * (0.20 + sPulse * 0.5) * (0.4 + sBand * 2.4);
    }

    // --- Emissive core ----------------------------------------------------------------
    float core = 0.05 / (r + 0.05);
    col += Palette(0.15) * core * core * (0.6 + max(sa.treble, 0.0) * 3.0);

    col *= smoothstep(1.9, 0.25, r);
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    float4 outCol = float4(col, 1.0);
    outCol.a = WriteAudioMemAlpha(pos.xy, sa, outCol.a);
    return outCol;
}
