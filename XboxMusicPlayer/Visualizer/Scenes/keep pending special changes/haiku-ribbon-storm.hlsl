#include "_common.hlsli"

// HAIKU RIBBON STORM - flowing silk-like ribbons twisting through space, built from
// domain-repeated flat bands rather than full volumetric raymarch (cheaper, still reads
// as cloth). Each ribbon is a sine-wave surface: distance to a thin slab whose centre
// height undulates as a pure function of (world position, Time). Bass thickens the
// ribbons; the wave phase itself never depends on audio, so motion always flows smoothly
// per Invariant 1.

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.30, 0.60, 0.90)));
}

// Height field for ribbon index i at world (x, z)
float RibbonHeight(float x, float z, float idx)
{
    float ph = idx * 3.71;
    return sin(x * 1.3 + z * 0.6 + Time * 0.5 + ph) * 0.5
         + sin(x * 0.7 - z * 1.1 + Time * 0.33 + ph * 1.7) * 0.35
         + cos(z * 0.9 + Time * 0.21 + ph * 0.6) * 0.25;
}

static const int RibbonCount = 6;

float Map(float3 p, out float3 hitColor)
{
    float thickness = 0.045 + max(Bass, 0.0) * 0.025;
    float best = 1e5;
    hitColor = float3(0.5, 0.6, 0.9);

    [loop]
    for (int i = 0; i < RibbonCount; i++)
    {
        float fi = (float)i;
        float laneOffset = (fi - (float)(RibbonCount - 1) * 0.5) * 0.55;
        float x = p.x - laneOffset;
        float h = RibbonHeight(x * 0.8, p.z, fi) * 0.6 + laneOffset * 0.15;

        float d = abs(p.y - h) - thickness;
        // Taper thickness with distance from ribbon's own x-lane so it reads as a band, not an infinite sheet
        float laneDist = abs(x) - 0.22;
        d = max(d, laneDist);

        if (d < best)
        {
            best = d;
            float grad = RibbonHeight(x * 0.8 + 0.02, p.z, fi) - h;
            hitColor = Palette(fi / (float)RibbonCount + grad * 0.5 + Time * 0.02);
        }
    }
    return best;
}

float3 Normal(float3 p)
{
    float2 e = float2(0.003, 0.0);
    float3 dc;
    return normalize(float3(
        Map(p + e.xyy, dc) - Map(p - e.xyy, dc),
        Map(p + e.yxy, dc) - Map(p - e.yxy, dc),
        Map(p + e.yyx, dc) - Map(p - e.yyx, dc)
    ));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;
    uv.y = -uv.y; // flip the whole storm upside down

    float3 ro = float3(0.0, 1.6, -3.6 + sin(Time * 0.05) * 0.4);
    float3 ta = float3(sin(Time * 0.04) * 0.6, 0.0, 0.0);

    float3 ww = normalize(ta - ro);
    float3 uu = normalize(cross(ww, float3(0.0, 1.0, 0.0)));
    float3 vv = cross(uu, ww);
    float3 rd = normalize(uv.x * uu + uv.y * vv + 1.3 * ww);

    float t = 0.0;
    bool found = false;
    float3 col = lerp(float3(0.01, 0.0, 0.04), float3(0.02, 0.02, 0.08), saturate(uv.y * 0.5 + 0.5));
    float3 hitColor;

    [loop]
    for (int i = 0; i < 100; i++)
    {
        float3 p = ro + rd * t;
        float d = Map(p, hitColor);

        if (d < 0.0015) { found = true; break; }
        t += max(d * 0.55, 0.0025);
        if (t > 12.0) break;
    }

    if (found)
    {
        float3 p = ro + rd * t;
        float3 n = Normal(p);
        float3 lightDir = normalize(float3(0.4, 0.8, -0.5));
        float diff = max(dot(n, lightDir), 0.0);
        float3 halfV = normalize(lightDir - rd);
        float spec = pow(max(dot(n, halfV), 0.0), 24.0);
        float rim = pow(1.0 - max(dot(-rd, n), 0.0), 3.0);

        col = hitColor * (diff * 0.55 + 0.20);
        col += float3(1.0, 1.0, 1.0) * spec * (0.5 + Treble * 0.8);
        col += hitColor * rim * (0.6 + Mid * 0.5);
    }

    // Fine sparkle dust drifting through the storm
    [loop]
    for (int m = 0; m < 10; m++)
    {
        float fm = (float)m;
        float ph = Hash11(fm * 13.7);
        float3 wp = float3((Hash11(fm * 2.1) - 0.5) * 3.0,
                            frac(ph + Time * 0.05) * 3.0 - 1.0,
                            (Hash11(fm * 6.6) - 0.5) * 3.0);
        float3 rel = wp - ro;
        float depth = dot(rel, normalize(ta - ro));
        float2 proj = float2(dot(rel, uu), dot(rel, vv)) / max(depth, 0.5);
        float sparkle = exp(-dot(uv - proj, uv - proj) * 1400.0);
        col += Palette(ph) * sparkle * (0.3 + Level * 0.7);
    }

    col *= smoothstep(2.2, 0.3, length(uv));
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
