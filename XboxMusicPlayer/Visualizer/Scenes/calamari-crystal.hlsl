#include "_common.hlsli"

// CALAMARI CRYSTAL - a variant of calamari.hlsl requested to explore a different 3D
// structural tendency. The original folds space with a Mandelbox (box-fold + sphere-
// fold), which always relaxes toward smooth, rounded, "egg-ish" blobs - that's an
// intrinsic property of the sphere-fold term, not a tuning choice, so no amount of
// retuning calamari.hlsl itself would change the silhouette family. This variant swaps
// in a Sierpinski tetrahedron IFS (fold toward the nearest of four fixed vertices each
// iteration) instead, which is a fundamentally different attractor: sharp, angular,
// self-similar branching toward four fixed points, so the result reads as jagged
// crystal shards rather than biological eggs.

float3x3 rotateX(float a) { float c = cos(a), s = sin(a); return float3x3(1, 0, 0,  0, c, -s,  0, s, c); }
float3x3 rotateY(float a) { float c = cos(a), s = sin(a); return float3x3(c, 0, s,  0, 1, 0,  -s, 0, c); }
float3x3 rotateZ(float a) { float c = cos(a), s = sin(a); return float3x3(c, -s, 0,  s, c, 0,  0, 0, 1); }

static const float3 kVA = float3( 0.0,  0.57735,  0.0);
static const float3 kVB = float3( 0.0, -1.0,  1.15470);
static const float3 kVC = float3( 1.0, -1.0, -0.57735);
static const float3 kVD = float3(-1.0, -1.0, -0.57735);

// Sierpinski tetrahedron distance estimator. Each iteration folds toward whichever of
// the four fixed vertices is nearest, then rescales - the classic "chaos game" IFS, run
// as a deterministic per-point distance field instead of a random point cloud.
float SierpinskiDE(float3 p, float scale, out float orbit)
{
    float3 z = p;
    float dr = 1.0;
    orbit = 1000.0;

    [loop]
    for (int i = 0; i < 9; i++)
    {
        float3 nearest = kVA;
        float  dist    = length(z - kVA);
        float  d0;

        d0 = length(z - kVB); if (d0 < dist) { nearest = kVB; dist = d0; }
        d0 = length(z - kVC); if (d0 < dist) { nearest = kVC; dist = d0; }
        d0 = length(z - kVD); if (d0 < dist) { nearest = kVD; dist = d0; }

        z  = scale * z - nearest * (scale - 1.0);
        dr *= scale;
        orbit = min(orbit, dist);
    }
    return length(z) / dr;
}

float map(float3 p, out float3 shardColor)
{
    float scale = 2.0 + max(Bass, 0.0) * 0.10;   // small, bounded - keeps the DE well-formed

    float3 rotVec = float3(Time * 0.05, Time * 0.07 + Mid * 0.2, Time * 0.03);
    float3x3 rotMat = mul(rotateX(rotVec.x), mul(rotateY(rotVec.y), rotateZ(rotVec.z)));

    // Zoom the fractal IN (< 1) rather than out - the object sat too small/distant in
    // the original pass and there wasn't enough room to actually examine the shards.
    float orbit;
    float d = SierpinskiDE(mul(rotMat, p) * 0.8, scale, orbit) / 0.8;

    float colorPhase = orbit * 0.9 + Time * 0.15 + Treble * 0.4;
    // Icy crystal palette: cyan/violet/white rather than the original's warm cosmic hues.
    shardColor = 0.55 + 0.45 * cos(6.28318 * (colorPhase + float3(0.55, 0.70, 0.95)));

    return d;
}

float3 calcNormal(float3 p)
{
    float2 e = float2(0.004, 0.0);
    float3 dummy;
    return normalize(float3(
        map(p + e.xyy, dummy) - map(p - e.xyy, dummy),
        map(p + e.yxy, dummy) - map(p - e.yxy, dummy),
        map(p + e.yyx, dummy) - map(p - e.yyx, dummy)
    ));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    // Pulled the camera in close (was 3.4/1.3) so the shards fill the frame the way the
    // original calamari.hlsl does - it should feel like you're inside the structure, not
    // looking at it from across the room.
    float camDist = 1.9 - pow(max(Bass, 0.0), 2.0) * 0.25;
    float tCam = Time * 0.10;
    float3 ro = float3(cos(tCam) * camDist, sin(tCam * 0.7) * 0.55, sin(tCam) * camDist);
    float3 ta = float3(0.0, 0.0, 0.0);

    float3 ww = normalize(ta - ro);
    float3 uu = normalize(cross(ww, float3(0.001, 0.999, 0.0)));
    float3 vv = cross(uu, ww);
    float3 rd = normalize(uv.x * uu + uv.y * vv + 1.1 * ww);

    float t = 0.0;
    float maxDist = 8.0;
    float3 col = float3(0.005, 0.01, 0.02);
    float3 volumetricGlow = float3(0.0, 0.0, 0.0);

    [loop]
    for (int i = 0; i < 26; i++)
    {
        float3 p = ro + rd * t;
        float3 shardColor;
        float d = map(p, shardColor);

        volumetricGlow += shardColor * (0.008 / (0.007 + abs(d))) * (0.25 + Level * 1.0);

        if (abs(d) < 0.0035)
        {
            float3 N = calcNormal(p);
            float3 lightDir = normalize(float3(0.8, 1.6, -1.2));
            float diff = max(dot(N, lightDir), 0.0);
            float rim = pow(1.0 - max(dot(-rd, N), 0.0), 3.0);

            col = shardColor * (diff * 0.75 + 0.25);
            col += float3(0.6, 0.8, 1.0) * rim * (1.0 + Treble * 2.0);

            // Faceted specular flash - crystal, not organic gloss.
            float3 H = normalize(lightDir - rd);
            col += pow(max(dot(N, H), 0.0), 60.0) * 1.3;
            break;
        }

        t += max(d * 0.75, 0.006);
        if (t > maxDist) break;
    }

    col += volumetricGlow * 0.18;
    col *= smoothstep(1.6, 0.3, length(uv));

    return float4(saturate(col), 1.0);
}
