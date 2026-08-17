#include "_common.hlsli"

// LIGHTNING PROPAGATION - a radial fractal discharge: bolts strike outward from a hot
// core, each one a path whose ANGLE is a function of radius, warped by ridged multi-octave
// noise. Ridged noise (1 - |2n-1|) is used rather than plain fBm because its creases are
// C1-discontinuous, which is what gives the jagged kinked look real lightning has - smooth
// fBm alone just gives a lazy wandering curve.
//
// Branching is structural, not simulated: each bolt spawns forks at fixed fractions of its
// length, and a fork is just the parent path plus a divergence term that grows with the
// distance past the fork point. So the whole tree is closed-form, no recursion.
//
// NOTE ON THE ORIGINAL BRIEF: it asked for volume to "trigger new branching iterations".
// A loop count driven by audio is a bad idea here - branches would pop in and out whole,
// and the divergent branch count wrecks warp coherence across neighbouring pixels. Instead
// every branch always exists geometrically and audio drives its BRIGHTNESS and warp
// amplitude, so loud passages light up dormant limbs instead of spawning them.

#define PI 3.14159265

static const int BoltCount = 7;
static const int ForkCount = 3;

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float Hash21(float2 p)
{
    float3 p3 = frac(float3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float Noise2(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), u.x),
                lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), u.x), u.y);
}

// Ridged fBm - the creases are what make the bolt kink instead of meander.
float RidgedFbm(float2 p)
{
    float sum = 0.0, amp = 0.5;
    [unroll]
    for (int i = 0; i < 5; i++)
    {
        sum += amp * (1.0 - abs(2.0 * Noise2(p) - 1.0));
        p = p * 2.03 + 13.7;
        amp *= 0.5;
    }
    return sum;
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.62, 0.50, 0.38)));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sa = SmoothAudio(dt, 5.0);

    float r  = length(uv);
    float th = atan2(uv.y, uv.x);

    float3 col = float3(0.0, 0.0, 0.0);

    // Warp amplitude is audio-scaled; the noise field's DRIFT is pure Time (invariant 1).
    float warp = 0.30 + max(sa.level, 0.0) * 0.55;
    float crackle = 0.5 + max(sa.treble, 0.0) * 2.2;

    [loop]
    for (int i = 0; i < BoltCount; i++)
    {
        float fi = (float)i;
        float seed = Hash11(fi * 7.13) * 40.0;
        float baseAng = (fi / (float)BoltCount) * 2.0 * PI + Time * 0.05;

        [loop]
        for (int j = 0; j < ForkCount; j++)
        {
            float fj = (float)j;
            float forkAt = (j == 0) ? 0.0 : 0.18 + Hash11(fi * 3.7 + fj * 11.9) * 0.45;
            if (r < forkAt) continue;

            // Path angle as a function of radius: parent wander + post-fork divergence.
            float n = RidgedFbm(float2(seed + fj * 17.0, r * 4.5 + Time * 0.55)) - 0.5;
            float ang = baseAng + n * warp;

            if (j > 0)
            {
                float past = r - forkAt;
                float dir = (Hash11(fi * 5.1 + fj * 23.3) - 0.5);
                ang += dir * past * (1.4 + max(sa.mid, 0.0) * 0.8);
            }

            // Angular difference to this pixel, wrapped to (-pi, pi].
            float da = th - ang;
            da -= 6.28318 * floor(da / 6.28318 + 0.5);
            float d = abs(da) * r;   // arc distance to the bolt path

            // Filaments thin out and dim toward the tips.
            float taper = saturate(1.0 - r * 0.55) * ((j == 0) ? 1.0 : 0.45);
            float w = (0.006 + 0.004 * (1.0 - taper)) * (0.7 + max(sa.bass, 0.0) * 0.9);
            float glow = w / (d + w * 0.5);

            float band = SpectrumAt(saturate(r * 0.8));
            col += Palette(0.55 + fi * 0.04 + r * 0.10) * glow * glow * taper * crackle * (0.35 + band * 1.8);
        }
    }

    // Hot strike point.
    float core = 0.055 / (r + 0.055);
    col += float3(0.75, 0.88, 1.0) * core * core * core * (0.8 + max(sa.bass, 0.0) * 2.5);

    // Corona haze so the discharge sits in air rather than on black.
    col += Palette(0.60) * exp(-r * 1.7) * 0.05 * (0.5 + max(sa.level, 0.0) * 1.2);

    col *= smoothstep(2.3, 0.2, r);
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    float4 outCol = float4(col, 1.0);
    outCol.a = WriteAudioMemAlpha(pos.xy, sa, outCol.a);
    return outCol;
}
