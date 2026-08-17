#include "_common.hlsli"

// HYPERCUBE GRID - a raymarched infinite lattice of tumbling wireframe cubes, each one
// carrying a smaller counter-rotating cube nested inside it (a cheap tesseract illusion:
// a cube whose inside is itself a rotating cube reads as one more dimension than it is).
// Every cell gets exactly ONE rigid rotation (a per-cell constant, from a hash seeded by
// its cell index) applied to the whole cell before the edge SDF runs - the same rigid-
// instancing rule that fixed the "oil slick" bug in an earlier scene in this pack: rotate
// the CELL, never rotate individual pixels by a spatially-varying angle, or the wireframe
// smears instead of staying crisp.
//
// The camera stays parked near the origin and the lattice scrolls past via a material
// coordinate (gFlow), exactly like dna-helix and serpent-tunnel - world coordinates stay
// bounded no matter how long the scene runs.

static const float CellPeriod = 1.7;
static const float FlySpeed   = 2.2;

static float gFlow;

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float Hash13(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.yzx + 33.33);
    return frac((p.x + p.y) * p.z);
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.0, 0.33, 0.67)));
}

float3x3 rotateX(float a) { float c = cos(a), s = sin(a); return float3x3(1, 0, 0,  0, c, -s,  0, s, c); }
float3x3 rotateY(float a) { float c = cos(a), s = sin(a); return float3x3(c, 0, s,  0, 1, 0,  -s, 0, c); }

// Inigo Quilez's exact box-frame (wireframe cube edges) SDF.
float sdBoxFrame(float3 p, float3 b, float e)
{
    p = abs(p) - b;
    float3 q = abs(p + e) - e;
    return min(min(
        length(max(float3(p.x, q.y, q.z), 0.0)) + min(max(p.x, max(q.y, q.z)), 0.0),
        length(max(float3(q.x, p.y, q.z), 0.0)) + min(max(q.x, max(p.y, q.z)), 0.0)),
        length(max(float3(q.x, q.y, p.z), 0.0)) + min(max(q.x, max(q.y, p.z)), 0.0));
}

float2 Map(float3 p)
{
    float3 wp = p;
    wp.z -= gFlow;

    float3 cellIndex = round(wp / CellPeriod);
    float3 rp = wp - cellIndex * CellPeriod;

    float seed = Hash13(cellIndex + 11.0);
    float rotAngle = seed * 6.28318 + Time * 0.28;

    float sizePulse = 1.0 + max(Bass, 0.0) * 0.10;

    float3 op = mul(rotateY(rotAngle), mul(rotateX(rotAngle * 0.7), rp));
    float outer = sdBoxFrame(op, float3(0.44, 0.44, 0.44) * sizePulse, 0.035);

    float3 ip = mul(rotateX(-rotAngle * 1.6), mul(rotateY(rotAngle * 1.3), rp));
    float inner = sdBoxFrame(ip, float3(0.22, 0.22, 0.22) * sizePulse, 0.028);

    float2 res = float2(outer, 1.0);
    if (inner < res.x) res = float2(inner, 2.0);

    // orbit/cell identity travels along for colouring
    res.y = res.y + seed * 0.001;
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

    gFlow = Time * FlySpeed + max(Bass, 0.0) * 1.0;

    float3 ro = float3(sin(Time * 0.12) * 0.5, cos(Time * 0.10) * 0.4, 0.0);
    float steerX = sin(Time * 0.07) * 0.16;
    float steerY = cos(Time * 0.085) * 0.13;
    float3 fwd = normalize(float3(steerX, steerY, 1.0));
    float3 rgt = normalize(cross(float3(0.0, 1.0, 0.0), fwd));
    float3 up  = cross(fwd, rgt);
    float3 rd  = normalize(fwd * 1.6 + rgt * uv.x + up * uv.y);

    float t = 0.0;
    float2 hit = float2(0.0, 0.0);
    bool found = false;
    float3 glow = float3(0.0, 0.0, 0.0);

    [loop]
    for (int i = 0; i < 100; i++)
    {
        float3 p = ro + rd * t;
        hit = Map(p);

        float cellHue = frac(hit.y * 1000.0);
        glow += Palette(cellHue + Time * 0.05) * (0.0055 / (0.006 + abs(hit.x))) * (0.18 + Level * 0.75);

        if (hit.x < 0.0018) { found = true; break; }
        t += max(hit.x * 0.8, 0.004);
        if (t > 42.0) break;
    }

    float3 col = float3(0.0, 0.0, 0.02);

    if (found)
    {
        float3 p = ro + rd * t;
        float3 n = Normal(p);
        float cellHue = frac(hit.y * 1000.0);

        float3 lightDir = normalize(float3(0.5, 0.8, -0.6));
        float diff = max(dot(n, lightDir), 0.0);
        float rim = pow(1.0 - max(dot(-rd, n), 0.0), 3.0);

        int mat = (int)floor(hit.y);
        float hue = cellHue + Time * 0.06 + (mat == 2 ? 0.5 : 0.0) + Treble * 0.2;
        float3 edgeColor = Palette(hue);

        col = edgeColor * (0.20 + diff * 0.25);
        col += edgeColor * rim * (1.2 + Treble * 1.5);
        col += edgeColor * 0.6;   // neon edges are self-emissive
    }

    col += glow * 0.4;
    col *= smoothstep(1.9, 0.2, length(uv));
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
