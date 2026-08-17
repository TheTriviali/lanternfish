#include "_common.hlsli"

// FRACTAL BLOOM - v2. The first pass used a hand-improvised "polar fold" IFS (fold into
// a wedge, rotate, scale, translate, repeat) that looked reasonable on paper but doesn't
// actually have the right contraction property: for points near the camera it either
// diverges or collapses toward a single small fixed point instead of building up a rich
// attractor, which is exactly why it rendered as "a little disc guy" instead of a bloom.
//
// This version uses the canonical Mandelbulb distance estimator (power-8, the standard
// formula - convert to spherical, raise r to the power, scale the angles by the power,
// convert back, add the original point, repeat) instead of an improvised recipe. It is
// one of the most thoroughly verified fractal DEs there is, and at power 8 it naturally
// produces exactly the lobed, blooming, flower/coral silhouette this scene wants.

static const int MaxIter = 9;

float mandelbulbDE(float3 pos, float power, out float trap)
{
    float3 z = pos;
    float dr = 1.0;
    float r = 0.0;
    trap = 1000.0;

    [loop]
    for (int i = 0; i < MaxIter; i++)
    {
        r = length(z);
        if (r > 2.0) break;

        trap = min(trap, r);

        float theta = acos(clamp(z.z / max(r, 1e-5), -1.0, 1.0));
        float phi = atan2(z.y, z.x);
        dr = pow(r, power - 1.0) * power * dr + 1.0;

        float zr = pow(r, power);
        theta *= power;
        phi *= power;

        z = zr * float3(sin(theta) * cos(phi), sin(theta) * sin(phi), cos(theta));
        z += pos;
    }
    return 0.5 * log(max(r, 1e-5)) * r / max(dr, 1e-5);
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.0, 0.33, 0.67)));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    // Slow constant breathing (pure Time) plus a small bounded Bass nudge - never enough
    // to destabilise the DE, just enough to make the lobe count visibly pulse.
    float power = 7.6 + 0.6 * sin(Time * 0.15) + max(Bass, 0.0) * 0.7;

    float camDist = 2.5 - max(Bass, 0.0) * 0.10;
    float tCam = Time * 0.10;
    float3 ro = float3(sin(tCam) * camDist, sin(Time * 0.13) * 0.5, cos(tCam) * camDist);
    float3 ta = float3(0.0, 0.0, 0.0);

    float3 ww = normalize(ta - ro);
    float3 uu = normalize(cross(ww, float3(0.001, 0.999, 0.0)));
    float3 vv = cross(uu, ww);
    float3 rd = normalize(uv.x * uu + uv.y * vv + 1.5 * ww);

    float t = 0.0;
    float maxDist = 6.0;
    float3 col = float3(0.02, 0.0, 0.04);
    float3 glow = float3(0.0, 0.0, 0.0);
    bool found = false;
    float hitTrap = 0.0;

    [loop]
    for (int i = 0; i < 90; i++)
    {
        float3 p = ro + rd * t;
        float trap;
        float d = mandelbulbDE(p, power, trap);

        glow += Palette(trap * 2.2 + Time * 0.08) * (0.009 / (0.010 + abs(d))) * (0.20 + Level * 0.8);

        if (d < 0.0012)
        {
            found = true;
            hitTrap = trap;
            break;
        }
        t += max(d * 0.65, 0.0025);
        if (t > maxDist) break;
    }

    if (found)
    {
        float3 p = ro + rd * t;
        float2 e = float2(0.0018, 0.0);
        float td;
        float3 n = normalize(float3(
            mandelbulbDE(p + e.xyy, power, td) - mandelbulbDE(p - e.xyy, power, td),
            mandelbulbDE(p + e.yxy, power, td) - mandelbulbDE(p - e.yxy, power, td),
            mandelbulbDE(p + e.yyx, power, td) - mandelbulbDE(p - e.yyx, power, td)
        ));

        float3 lightDir = normalize(float3(0.6, 1.1, -0.7));
        float diff = max(dot(n, lightDir), 0.0);
        float rim = pow(1.0 - max(dot(-rd, n), 0.0), 3.0);
        float spec = pow(max(dot(n, normalize(lightDir - rd)), 0.0), 44.0);

        float3 hue = Palette(hitTrap * 2.2 + Time * 0.10 + Treble * 0.3);
        col = hue * (diff * 0.72 + 0.22);
        col += Palette(hitTrap * 2.2 + 0.5) * rim * (1.0 + Treble * 1.8);
        col += spec * 1.1;
    }

    col += glow * 0.32;
    col *= smoothstep(1.7, 0.2, length(uv));
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
