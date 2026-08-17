#include "_common.hlsli"

// SERPENT TUNNEL - a raymarched infinite neon tube with a coiling light-serpent
// threaded down its centre. The serpent uses the same "untwist" trick as dna-helix:
// rotating the query point about the tunnel axis by -Twist*z maps the helical tube onto
// a straight line, so its distance is a plain 2D circle test - analytic and cheap, no
// capsule-chain loop needed (an earlier tentacle-chain variant in this pack was slow to
// hot-reload for exactly that reason).
//
// The camera itself never moves in Z - it stays parked near the origin and the whole
// tunnel scrolls past via a material coordinate (gFlow), exactly like dna-helix. That
// keeps world-space coordinates bounded over an arbitrarily long play session instead of
// drifting to huge floats. Wall grid lines use sin(angle * INTEGER) rather than raw
// angle, so they stay exactly seamless all the way around (see the atan2-seam fix made
// elsewhere in this pack for why that matters).

#define PI 3.14159265
static const float TunnelR    = 1.55;
static const float WallThick  = 0.05;
static const float SerpentR   = 0.52;
static const float SerpentTube = 0.15;
static const float Twist      = 1.15;
static const float FlySpeed   = 3.0;

static float gFlow;

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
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

// Returns (distance, materialId): 1 = tunnel wall, 2 = serpent.
float2 Map(float3 p)
{
    float wallD = abs(length(p.xy) - TunnelR) - WallThick;

    float zc = p.z + gFlow;
    float2 q = Rot(p.xy, -Twist * zc);
    float girth = SerpentTube * (1.0 + 0.15 * sin(zc * 0.4));
    float serpD = length(q - float2(SerpentR, 0.0)) - girth;

    float2 res = float2(wallD, 1.0);
    if (serpD < res.x) res = float2(serpD, 2.0);
    return res;
}

float3 Normal(float3 p)
{
    float2 e = float2(1.0, -1.0) * 0.0012;
    return normalize(e.xyy * Map(p + e.xyy).x + e.yyx * Map(p + e.yyx).x +
                     e.yxy * Map(p + e.yxy).x + e.xxx * Map(p + e.xxx).x);
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    gFlow = Time * FlySpeed + max(Bass, 0.0) * 1.4;   // bounded additive surge only

    float3 ro = float3(sin(Time * 0.15) * 0.16, cos(Time * 0.12) * 0.14, 0.0);
    float steerX = sin(Time * 0.09) * 0.14;
    float steerY = cos(Time * 0.11) * 0.11;
    float3 fwd = normalize(float3(steerX, steerY, 1.0));
    float3 rgt = normalize(cross(float3(0.0, 1.0, 0.0), fwd));
    float3 up  = cross(fwd, rgt);
    float3 rd  = normalize(fwd * 1.5 + rgt * uv.x + up * uv.y);

    float t = 0.0;
    float2 hit = float2(0.0, 0.0);
    bool found = false;
    float3 glow = float3(0.0, 0.0, 0.0);

    [loop]
    for (int i = 0; i < 110; i++)
    {
        float3 p = ro + rd * t;
        hit = Map(p);

        float zc = p.z + gFlow;
        float3 glowHue = (hit.y < 1.5) ? Palette(zc * 0.05 + Time * 0.04)
                                        : Palette(zc * 0.15 + Time * 0.10 + 0.5);
        glow += glowHue * (0.006 / (0.006 + abs(hit.x))) * (0.18 + Level * 0.7);

        if (hit.x < 0.0015) { found = true; break; }
        t += hit.x * 0.85;
        if (t > 45.0) break;
    }

    float3 col = float3(0.01, 0.0, 0.02);

    if (found)
    {
        float3 p = ro + rd * t;
        float3 n = Normal(p);
        float zc = p.z + gFlow;

        float3 lightDir = normalize(float3(0.4, 0.7, -0.5));
        float diff = max(dot(n, lightDir), 0.0);
        float rim = pow(1.0 - max(dot(-rd, n), 0.0), 3.0);
        float spec = pow(max(dot(n, normalize(lightDir - rd)), 0.0), 40.0);

        if (hit.y < 1.5)
        {
            // Tunnel wall: neon circuit grid. sin(angle * integer) stays exactly
            // seamless all the way around, unlike raw angle fed into a non-periodic
            // function.
            float ang = atan2(p.y, p.x);
            float ringLine = smoothstep(0.90, 1.0, abs(sin(zc * 2.2)));
            float ribLine  = smoothstep(0.94, 1.0, abs(sin(ang * 18.0)));
            float neonGrid = max(ringLine, ribLine);

            float hue = zc * 0.05 + Time * 0.04 + Treble * 0.2;
            float3 wallHue = Palette(hue);

            col = wallHue * (0.06 + diff * 0.12);
            col += wallHue * neonGrid * (1.3 + Level * 1.4);
            col += wallHue * rim * 0.3;
        }
        else
        {
            float hue = zc * 0.15 + Time * 0.10;
            float3 serpHue = Palette(hue);

            col = serpHue * (diff * 0.6 + 0.30);
            col += serpHue * rim * (0.8 + Treble * 1.6);
            col += spec * 1.3;
            col += serpHue * 0.7;   // strong self-emissive - the serpent is the light source
        }
    }

    col += glow * 0.4;
    col *= smoothstep(1.8, 0.2, length(uv));
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
