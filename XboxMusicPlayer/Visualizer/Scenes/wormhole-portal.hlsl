#include "_common.hlsli"

// WORMHOLE PORTAL - an infinite chain of glowing torus rings that the camera flies
// straight through, each one crackling with neon energy arcs and framing a lensed
// starfield beyond it. The torus is Inigo Quilez's exact torus SDF, domain-repeated
// along the flight axis (round()-centred, like hypercube-grid) so each ring is a rigid,
// independently-hashed instance - no per-pixel shear. The camera stays parked near the
// origin and the ring chain scrolls past via a material coordinate (gFlow), the same
// bounded-float pattern as dna-helix/serpent-tunnel/hypercube-grid.

static const float RingPeriod = 5.0;
static const float TorusR = 1.05;
static const float TubeR  = 0.13;
static const float FlySpeed = 3.4;

static float gFlow;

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
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.0, 0.33, 0.67)));
}

float2 Rot(float2 v, float a)
{
    float s, c;
    sincos(a, s, c);
    return float2(v.x * c - v.y * s, v.x * s + v.y * c);
}

float sdTorus(float3 p, float2 t)
{
    float2 q = float2(length(p.xz) - t.x, p.y);
    return length(q) - t.y;
}

float Map(float3 p)
{
    float3 wp = p;
    wp.z -= gFlow;

    float cellIndex = round(wp.z / RingPeriod);
    wp.z -= cellIndex * RingPeriod;

    float seed = Hash11(cellIndex * 7.13 + 2.0);
    wp.xy = Rot(wp.xy, seed * 6.28318);

    float ringPulse = 1.0 + max(Bass, 0.0) * 0.06;
    return sdTorus(wp, float2(TorusR * ringPulse, TubeR));
}

float3 Normal(float3 p)
{
    float2 e = float2(1.0, -1.0) * 0.0012;
    return normalize(e.xyy * Map(p + e.xyy) + e.yyx * Map(p + e.yyx) +
                     e.yxy * Map(p + e.yxy) + e.xxx * Map(p + e.xxx));
}

// Lensed starfield: sampled with a radial swirl that intensifies toward screen centre,
// standing in for the ring's gravitational pull on the light passing through it.
float3 LensedStars(float2 uv)
{
    float r = length(uv);
    float swirlAmt = 0.35 / (r + 0.18);
    float ang = atan2(uv.y, uv.x) + swirlAmt;
    float2 swirlUV = float2(cos(ang), sin(ang)) * r;

    float2 sg = swirlUV * 24.0;
    float2 cell = floor(sg);
    float2 f = frac(sg) - 0.5;
    float present = step(0.93, Hash21(cell + 4.4));
    float star = pow(saturate(1.0 - length(f) * 3.0), 18.0);
    float3 col = star * present * float3(0.75, 0.85, 1.0)
               * (0.5 + 0.5 * sin(Time * 2.4 + Hash21(cell) * 6.28));

    // Faint nebula haze deep in the tunnel.
    col += Palette(r * 0.3 + Time * 0.02) * 0.02 * (1.0 - saturate(r));
    return col;
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    gFlow = Time * FlySpeed + max(Bass, 0.0) * 1.3;

    float3 ro = float3(sin(Time * 0.11) * 0.10, cos(Time * 0.09) * 0.09, 0.0);
    float steerX = sin(Time * 0.07) * 0.10;
    float steerY = cos(Time * 0.085) * 0.08;
    float3 fwd = normalize(float3(steerX, steerY, 1.0));
    float3 rgt = normalize(cross(float3(0.0, 1.0, 0.0), fwd));
    float3 up  = cross(fwd, rgt);
    float3 rd  = normalize(fwd * 1.5 + rgt * uv.x + up * uv.y);

    float t = 0.0;
    bool found = false;
    float3 glow = float3(0.0, 0.0, 0.0);

    [loop]
    for (int i = 0; i < 100; i++)
    {
        float3 p = ro + rd * t;
        float d = Map(p);

        float zc = p.z + gFlow;
        float ringId = round(zc / RingPeriod);
        float seed = Hash11(ringId * 7.13 + 2.0);
        glow += Palette(seed + Time * 0.05) * (0.006 / (0.006 + abs(d))) * (0.16 + Level * 0.6);

        if (d < 0.0015) { found = true; break; }
        t += max(d * 0.8, 0.004);
        if (t > 60.0) break;
    }

    float3 col = LensedStars(uv) * smoothstep(1.9, 0.1, length(uv));

    if (found)
    {
        float3 p = ro + rd * t;
        float3 n = Normal(p);

        float zc = p.z + gFlow;
        float ringId = round(zc / RingPeriod);
        float seed = Hash11(ringId * 7.13 + 2.0);

        float3 lightDir = normalize(float3(0.5, 0.8, -0.6));
        float diff = max(dot(n, lightDir), 0.0);
        float rim = pow(1.0 - max(dot(-rd, n), 0.0), 3.0);
        float spec = pow(max(dot(n, normalize(lightDir - rd)), 0.0), 40.0);

        // Crackling energy arcs around the tube, using an INTEGER multiplier on the
        // tube's own cross-section angle so it stays exactly seamless all the way
        // around (raw angle fed into a non-periodic term is what caused the seam bug
        // fixed elsewhere in this pack).
        float3 wp = p; wp.z -= gFlow; wp.z -= ringId * RingPeriod;
        wp.xy = Rot(wp.xy, seed * 6.28318);
        float tubeAngle = atan2(wp.y, length(wp.xz) - TorusR);
        float arcs = pow(abs(sin(tubeAngle * 14.0 + Time * 3.0 + seed * 20.0)), 6.0);

        float3 hue = Palette(seed + Time * 0.08 + Treble * 0.25);
        float3 ringCol = hue * (diff * 0.55 + 0.25);
        ringCol += hue * rim * (0.9 + Treble * 1.4);
        ringCol += spec * 1.0;
        ringCol += hue * arcs * (0.8 + Treble * 2.0) * (0.5 + Level * 0.8);

        col = ringCol;
    }

    col += glow * 0.4;
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
