#include "_common.hlsli"

// SHADOW SWARM - a murder of shadow-creatures (angular dart-bodies, rim-lit silhouettes,
// no fill light, a hot glow at the nose) banking and diving through a vast dark void.
// Each creature is a hashed rigid instance: position and velocity come from a sum of
// pure-Time sinusoids (a cheap boid stand-in, no per-frame simulation state), and the
// body is oriented along its own analytic velocity so the whole swarm visibly banks
// into its turns instead of just drifting through a fixed pose.
//
// Composition leans on negative space on purpose: the swarm is spread wide and deep
// (some creatures near-camera and huge, most distant and small) rather than clustered
// at one size in the center, a slow-drifting camera keeps the empty void itself in
// motion, and each creature trails a short comet streak so the black gaps between
// creatures carry a sense of where they've been, not just where they are.

static const int SwarmCount = 14;

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.75, 0.35, 0.10)));
}

float2 Rot(float2 v, float a)
{
    float s, c;
    sincos(a, s, c);
    return float2(v.x * c - v.y * s, v.x * s + v.y * c);
}

float sdOctahedron(float3 p, float s)
{
    p = abs(p);
    return (p.x + p.y + p.z - s) * 0.57735027;
}

// 2D value noise + fbm for the screen-space nebula backdrop. Sine-free hash to avoid the
// lattice banding a plain frac(sin(...)) hash produces on grid-aligned input.
float Hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float Noise2(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float a = Hash21(i);
    float b = Hash21(i + float2(1.0, 0.0));
    float c = Hash21(i + float2(0.0, 1.0));
    float d = Hash21(i + float2(1.0, 1.0));
    float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float Fbm(float2 p)
{
    float sum = 0.0;
    float amp = 0.5;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        sum += amp * Noise2(p);
        p = p * 2.02 + 17.1;
        amp *= 0.5;
    }
    return sum;
}

// Position and analytic velocity of instance fi at an arbitrary time, both pure functions
// of time (and audio amplitude only) so phase never depends on the audio envelope - see
// invariant 1. Takes time explicitly so trail streaks can re-evaluate it in the past.
void CreatureKinematics(float fi, float time, out float3 pos, out float3 vel)
{
    float freqX = 0.10 + Hash11(fi * 3.1) * 0.08;
    float freqY = 0.08 + Hash11(fi * 5.5) * 0.07;
    float freqZ = 0.09 + Hash11(fi * 7.9) * 0.06;
    float phX = Hash11(fi * 2.2) * 6.28318;
    float phY = Hash11(fi * 4.4) * 6.28318;
    float phZ = Hash11(fi * 6.6) * 6.28318;
    float ampX = 1.6 + Hash11(fi * 1.1) * 2.0;
    float ampY = 0.8 + Hash11(fi * 8.8) * 1.1;
    float ampZ = 1.0 + Hash11(fi * 9.9) * 2.0;

    float ax = time * freqX + phX;
    float ay = time * freqY + phY;
    float az = time * freqZ + phZ;

    pos = float3(sin(ax) * ampX, sin(ay) * ampY, cos(az) * ampZ - 1.4);
    vel = float3(cos(ax) * freqX * ampX, cos(ay) * freqY * ampY, -sin(az) * freqZ * ampZ);
}

// d = signed distance, hitColor = base surface color, hitCore = 0..1 "how close to the
// nose" for the hot-spot shading term, hitIdx = which creature (for spectrum-driven
// shading in main). A single octahedron per creature - no fused sub-parts - keeps the
// silhouette a clean dart instead of warping into a lumpy, welded-on shape.
float Map(float3 p, out float3 hitColor, out float hitCore, out float hitIdx)
{
    float best = 1e5;
    hitColor = float3(1.0, 0.4, 0.1);
    hitCore = 0.0;
    hitIdx = 0.0;
    float swell = 1.0 + max(Bass, 0.0) * 0.2;

    [loop]
    for (int i = 0; i < SwarmCount; i++)
    {
        float fi = (float)i;
        float3 center, vel;
        CreatureKinematics(fi, Time, center, vel);
        float3 lp = p - center;

        // Orient the body along its own velocity (banking dart) instead of an arbitrary
        // spin, plus a small per-instance roll so the swarm doesn't move in lockstep.
        float3 fwd = normalize(vel + 1e-4);
        float3 upRef = (abs(fwd.y) > 0.99) ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
        float3 right = normalize(cross(upRef, fwd));
        float3 up = cross(fwd, right);
        float roll = sin(Time * 0.5 + fi * 2.0) * 0.35;
        float2 rr = Rot(float2(dot(lp, right), dot(lp, up)), roll);
        float3 bp3 = float3(rr.x, rr.y, dot(lp, fwd));

        float scale = (0.24 + Hash11(fi * 17.7) * 0.16) * swell;
        float speed = length(vel);
        float3 bp = bp3 / scale;
        bp.z *= 2.2 + saturate(speed * 6.0) * 1.4; // stretch into the turn for motion feel

        float d = sdOctahedron(bp, 1.0) * scale;

        if (d < best)
        {
            best = d;
            hitColor = Palette(Hash11(fi * 4.4) + fi * 0.31);
            // The octahedron's own forward vertex is the nose - light it from proximity
            // to that tip rather than fusing in separate geometry for a "core".
            hitCore = smoothstep(0.4, 0.9, saturate(bp.z));
            hitIdx = fi;
        }
    }
    return best;
}

float3 Normal(float3 p)
{
    float2 e = float2(0.002, 0.0);
    float3 dc; float dcore, didx;
    return normalize(float3(
        Map(p + e.xyy, dc, dcore, didx) - Map(p - e.xyy, dc, dcore, didx),
        Map(p + e.yxy, dc, dcore, didx) - Map(p - e.yxy, dc, dcore, didx),
        Map(p + e.yyx, dc, dcore, didx) - Map(p - e.yyx, dc, dcore, didx)
    ));
}

// Cheap ambient occlusion: sample the field a few steps out along the normal and see
// how much closer it is than free space would suggest.
float AmbientOcclusion(float3 p, float3 n)
{
    float occ = 0.0;
    float weight = 1.0;
    float3 dc; float dcore, didx;
    [unroll]
    for (int k = 1; k <= 4; k++)
    {
        float dist = 0.06 * (float)k;
        float d = Map(p + n * dist, dc, dcore, didx);
        occ += weight * saturate(dist - d) / dist;
        weight *= 0.6;
    }
    return saturate(1.0 - occ * 1.1);
}

// Short shadow march toward the key light to darken creatures occluded by their flockmates.
float SoftShadow(float3 p, float3 lightDir)
{
    float res = 1.0;
    float t = 0.05;
    float3 dc; float dcore, didx;
    [loop]
    for (int i = 0; i < 12; i++)
    {
        float d = Map(p + lightDir * t, dc, dcore, didx);
        res = min(res, 10.0 * d / t);
        t += clamp(d, 0.02, 0.3);
        if (res < 0.02 || t > 3.0) break;
    }
    return saturate(res);
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    // The camera itself drifts slowly through the void (pure function of Time) so empty
    // black space keeps a sense of scale and motion instead of sitting static forever.
    float3 ro = float3(sin(Time * 0.05) * 0.7, 0.2 + sin(Time * 0.037) * 0.2, 4.0 + cos(Time * 0.041) * 0.5);
    float3 ta = float3(sin(Time * 0.023) * 0.35, 0.0, -1.0);

    float3 ww = normalize(ta - ro);
    float3 uu = normalize(cross(ww, float3(0.0, 1.0, 0.0)));
    float3 vv = cross(uu, ww);
    float3 rd = normalize(uv.x * uu + uv.y * vv + 1.5 * ww);

    float3 lightDir = normalize(float3(-0.4, 0.6, 1.0));

    float t = 0.0;
    bool found = false;
    float3 col = float3(0.0, 0.0, 0.0);
    float3 hitColor; float hitCore, hitIdx;

    [loop]
    for (int i = 0; i < 100; i++)
    {
        float3 p = ro + rd * t;
        float d = Map(p, hitColor, hitCore, hitIdx);

        if (d < 0.0015) { found = true; break; }
        t += max(d * 0.75, 0.003);
        if (t > 20.0) break;
    }

    if (found)
    {
        float3 p = ro + rd * t;
        float3 n = Normal(p);
        float rim = pow(1.0 - max(dot(-rd, n), 0.0), 2.2);
        float ao = AmbientOcclusion(p, n);
        float shadow = SoftShadow(p, lightDir);

        float spec = pow(saturate(dot(reflect(-lightDir, n), -rd)), 24.0);
        float band = SpectrumAt(saturate(hitIdx / (float)(SwarmCount - 1)));

        // No diffuse fill light: pure silhouette lit only from behind (rim) plus a hot nose.
        col = hitColor * rim * (1.6 + Treble * 1.8) * (0.4 + 0.6 * ao) * (0.5 + 0.5 * shadow);
        col += hitColor * 0.06 * ao;
        col += hitColor * hitCore * (1.0 + band * 2.0) * (0.8 + Mid * 1.2);
        col += float3(1.0, 0.9, 0.8) * spec * hitCore * (0.5 + Treble);
    }

    // Comet trails: each creature's own recent path, drawn as a short fading streak from
    // its current screen position back to where it was a moment ago. Cheap - closed-form
    // positions, no extra raymarching - and it's what keeps the black gaps between
    // creatures from reading as simply empty rather than as flight paths.
    [loop]
    for (int s = 0; s < SwarmCount; s++)
    {
        float fs = (float)s;
        float3 posNow, velNow, posPast, velPast;
        CreatureKinematics(fs, Time, posNow, velNow);
        CreatureKinematics(fs, Time - 0.35, posPast, velPast);

        float3 relNow = posNow - ro;
        float3 relPast = posPast - ro;
        float depthNow = dot(relNow, ww);
        float depthPast = dot(relPast, ww);
        if (depthNow < 0.3 || depthPast < 0.3) continue;

        float2 projNow = float2(dot(relNow, uu), dot(relNow, vv)) / depthNow;
        float2 projPast = float2(dot(relPast, uu), dot(relPast, vv)) / depthPast;

        float2 ab = projPast - projNow;
        float abLenSq = max(dot(ab, ab), 1e-6);
        float segT = saturate(dot(uv - projNow, ab) / abLenSq);
        float2 closest = projNow + ab * segT;
        float distToSeg = length(uv - closest);

        // Wider/brighter near the creature (segT = 0), tapering into the past.
        float width = lerp(0.006, 0.0015, segT) / max(depthNow, 0.6);
        float streak = exp(-(distToSeg * distToSeg) / (width * width)) * (1.0 - segT * 0.9);
        col += Palette(Hash11(fs * 4.4) + fs * 0.31) * streak * (0.35 + Level * 0.5);
    }

    col *= smoothstep(2.6, 0.3, length(uv));

    // Nebula backdrop: drifting fbm cloud banks in screen space (two layers at different
    // scale/speed for a little parallax) instead of a scatter of point embers. Masked to
    // bloom outward from the crowded center so it fills the wide, empty corners the swarm
    // and its trails don't reach, and its brightness only breathes with the music - the
    // drift itself is pure Time, per invariant 1.
    float2 nebUv = uv * 0.75;
    float n1 = Fbm(nebUv + float2(Time * 0.015, -Time * 0.010));
    float n2 = Fbm(nebUv * 1.8 - float2(Time * 0.009, Time * 0.021) + 11.0);
    float nebula = saturate(n1 * 0.6 + n2 * 0.4 - 0.32);
    float nebEdgeMask = smoothstep(0.15, 1.75, length(uv));
    float3 nebColor = Palette(0.52 + 0.08 * sin(Time * 0.02) + n1 * 0.3);
    col += nebColor * nebula * nebEdgeMask * (0.32 + Level * 0.22 + max(Bass, 0.0) * 0.1);

    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
