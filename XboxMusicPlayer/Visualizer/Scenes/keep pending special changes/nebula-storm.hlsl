#include "_common.hlsli"

// NEBULA STORM - a volumetric raymarch, not a surface raymarch: instead of finding a
// hard boundary and shading it, the ray steps through a bounding sphere accumulating
// density * colour from a 3D fbm field at every step (front-to-back alpha compositing
// via a transmittance term that only ever multiplies down, so it can't blow up). Neon
// lightning flashes strike on a Time-scheduled cadence (bounded fade envelope, position
// fixed per schedule bucket) with Bass able to lower the odds of an extra strike - the
// same "amplitude gates a discrete pure-Time event" pattern gameoflife uses for its
// bass-triggered colonies, not a continuous phase multiply.

static const float Radius = 2.3;
static const int   Steps  = 46;

float Hash13(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.yzx + 33.33);
    return frac((p.x + p.y) * p.z);
}

float3 Hash33(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.xxy + p.yxx) * p.zyx);
}

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float Noise3(float3 p)
{
    float3 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);

    float n000 = Hash13(i + float3(0, 0, 0)), n100 = Hash13(i + float3(1, 0, 0));
    float n010 = Hash13(i + float3(0, 1, 0)), n110 = Hash13(i + float3(1, 1, 0));
    float n001 = Hash13(i + float3(0, 0, 1)), n101 = Hash13(i + float3(1, 0, 1));
    float n011 = Hash13(i + float3(0, 1, 1)), n111 = Hash13(i + float3(1, 1, 1));

    float nx00 = lerp(n000, n100, f.x), nx10 = lerp(n010, n110, f.x);
    float nx01 = lerp(n001, n101, f.x), nx11 = lerp(n011, n111, f.x);
    float nxy0 = lerp(nx00, nx10, f.y), nxy1 = lerp(nx01, nx11, f.y);
    return lerp(nxy0, nxy1, f.z);
}

float Fbm3(float3 p)
{
    float v = 0.0, amp = 0.5;
    [unroll]
    for (int i = 0; i < 4; i++) { v += amp * Noise3(p); p *= 2.05; amp *= 0.5; }
    return v;
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.0, 0.33, 0.67)));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float camDist = 4.4;
    float tCam = Time * 0.08;
    float3 ro = float3(sin(tCam) * camDist, sin(Time * 0.11) * 0.7, cos(tCam) * camDist);
    float3 ta = float3(0.0, 0.0, 0.0);

    float3 ww = normalize(ta - ro);
    float3 uu = normalize(cross(ww, float3(0.001, 0.999, 0.0)));
    float3 vv = cross(uu, ww);
    float3 rd = normalize(uv.x * uu + uv.y * vv + 1.3 * ww);

    // Sphere entry/exit for the bounding volume.
    float b = dot(ro, rd);
    float c = dot(ro, ro) - Radius * Radius;
    float h = b * b - c;

    float3 col = float3(0.0, 0.0, 0.015);
    float transmittance = 1.0;

    if (h > 0.0)
    {
        h = sqrt(h);
        float tNear = max(-b - h, 0.0);
        float tFar  = -b + h;
        float stepSize = (tFar - tNear) / (float)Steps;

        // Lightning schedule: a fixed-length bucket, most buckets silent, a hashed
        // position per bucket. Bass only lowers the bar for a bucket to fire - it can't
        // change the bucket's own timing or fade curve.
        float period = 1.5;
        float cyc = floor(Time / period);
        float roll = Hash11(cyc * 7.13 + 3.0);
        float threshold = 0.62 - saturate(Bass) * 0.28;
        float fires = step(threshold, roll);
        float phase = frac(Time / period);
        float flashEnv = fires * smoothstep(0.0, 0.025, phase) * (1.0 - smoothstep(0.05, 0.24, phase));
        float3 flashCenter = (Hash33(float3(cyc, cyc * 1.7, cyc * 2.3)) * 2.0 - 1.0) * Radius * 0.55;

        float3 drift = float3(Time * 0.03, -Time * 0.022, Time * 0.026);

        [loop]
        for (int i = 0; i < Steps; i++)
        {
            float tt = tNear + (i + 0.5) * stepSize;
            if (tt > tFar) break;

            float3 p = ro + rd * tt;
            float dens = Fbm3(p * 1.25 + drift);
            dens = smoothstep(0.36, 0.80, dens);

            if (dens > 0.002)
            {
                float radial = saturate(1.0 - length(p) / Radius);
                float hue = dens * 0.5 + radial * 0.32 + Time * 0.015 + Mid * 0.18;
                float3 baseCol = Palette(hue) * (0.5 + Level * 0.7);

                float distToFlash = length(p - flashCenter);
                float flashGlow = flashEnv * exp(-distToFlash * distToFlash * 2.0) * 3.2;
                baseCol += float3(1.0, 0.96, 0.88) * flashGlow;

                float absorb = dens * stepSize * 1.7;
                col += transmittance * baseCol * absorb;
                transmittance *= exp(-absorb);
                if (transmittance < 0.03) break;
            }
        }
    }

    // Starfield showing through wherever the cloud didn't fully absorb the ray.
    float2 sg = uv * 26.0;
    float2 scell = floor(sg);
    float2 sf = frac(sg) - 0.5;
    float present = step(0.93, Hash13(float3(scell, 4.7)));
    float star = pow(saturate(1.0 - length(sf) * 3.0), 18.0);
    col += transmittance * star * present * float3(0.75, 0.85, 1.0)
         * (0.5 + 0.5 * sin(Time * 2.5 + Hash13(float3(scell, 9.1)) * 6.28));

    col *= smoothstep(1.9, 0.2, length(uv));
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
