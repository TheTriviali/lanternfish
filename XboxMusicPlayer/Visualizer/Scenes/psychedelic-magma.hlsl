#include "_common.hlsli"

// PSYCHEDELIC MAGMA - a fantasy lava lamp: glowing neon wax blobs melt, rise and fall
// inside a glass tube capped top and bottom with chrome. Replaces three earlier "lavalamp
// adjacent" scenes (amoeba colony, jelly swarm, liquid light bloom) with one unified,
// purpose-built piece. The blob field is smooth-min blended spheres (Invariant 4: exact
// SDF, not soft splats) whose vertical bob/drift are pure functions of Time (Invariant 1)
// - Bass only swells radius and brightens glow. The glass tube is NOT raymarched; its
// rim is found with a closed-form ray/cylinder quadratic (still exact, just analytic
// instead of iterative) and drawn as a cheap non-physical fresnel/highlight overlay on
// top of the raymarched wax + chrome caps, the same kind of practical cheat already used
// for ambient fill elsewhere in this pack.

static const int BlobCount = 8;
static const float TubeR = 0.82;
static const float TubeHalfH = 1.55;

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.55, 0.20, 0.75)));
}

float smin(float a, float b, float k)
{
    float h = saturate(0.5 + 0.5 * (b - a) / k);
    return lerp(b, a, h) - k * h * (1.0 - h);
}

float sdCappedCylinder(float3 p, float h, float r)
{
    float2 d = float2(length(p.xz) - r, abs(p.y) - h);
    return min(max(d.x, d.y), 0.0) + length(max(d, 0.0));
}

float3 BlobCenter(float fi, out float radius)
{
    float rate = 0.09 + Hash11(fi * 3.7) * 0.06;
    float phase = Hash11(fi * 2.1) * 6.28318;
    // Vertical travel spans nearly the full tube height, one full up/down cycle per blob.
    float y = sin(Time * rate + phase) * (TubeHalfH - 0.35);
    float driftX = sin(Time * (0.06 + Hash11(fi * 5.3) * 0.05) + fi * 1.7) * (TubeR - 0.35);
    float driftZ = cos(Time * (0.05 + Hash11(fi * 8.1) * 0.05) + fi * 2.3) * (TubeR - 0.35);
    float swell = 1.0 + max(Bass, 0.0) * 0.22;
    radius = (0.22 + Hash11(fi * 6.6) * 0.10) * swell
            * (1.0 + 0.08 * sin(Time * (0.5 + Hash11(fi * 9.2) * 0.4) + fi));
    return float3(driftX, y, driftZ);
}

// matId: 0 = wax, 1 = chrome
float Map(float3 p, out float matId, out float3 hitColor, out float heightHint)
{
    float field = 1e5;
    float nearestIdx = 0.0;
    float nearestD = 1e5;

    [loop]
    for (int i = 0; i < BlobCount; i++)
    {
        float fi = (float)i;
        float r;
        float3 c = BlobCenter(fi, r);
        float d = length(p - c) - r;

        field = smin(field, d, 0.34);
        if (d < nearestD) { nearestD = d; nearestIdx = fi; }
    }

    float baseCap = sdCappedCylinder(p - float3(0.0, -TubeHalfH - 0.10, 0.0), 0.12, TubeR + 0.10);
    float topCap  = sdCappedCylinder(p - float3(0.0,  TubeHalfH + 0.10, 0.0), 0.12, TubeR + 0.10);
    float metal = min(baseCap, topCap);

    if (field < metal)
    {
        matId = 0.0;
        // Hue driven by height + which blob is nearest, so neighbouring merged blobs
        // still read as distinct colours even where they've melted together.
        float t = saturate((p.y + TubeHalfH) / (2.0 * TubeHalfH));
        hitColor = Palette(t * 0.75 + nearestIdx * 0.09 + Time * 0.02);
        heightHint = p.y;
        return field;
    }
    else
    {
        matId = 1.0;
        hitColor = float3(0.75, 0.78, 0.82);
        heightHint = p.y;
        return metal;
    }
}

float3 Normal(float3 p)
{
    float2 e = float2(0.003, 0.0);
    float m; float3 c; float h;
    return normalize(float3(
        Map(p + e.xyy, m, c, h) - Map(p - e.xyy, m, c, h),
        Map(p + e.yxy, m, c, h) - Map(p - e.yxy, m, c, h),
        Map(p + e.yyx, m, c, h) - Map(p - e.yyx, m, c, h)
    ));
}

float3 EnvGradient(float3 dir)
{
    float t = saturate(dir.y * 0.5 + 0.5);
    float3 sky = lerp(float3(0.05, 0.03, 0.10), float3(0.55, 0.35, 0.85), t);
    float band = pow(abs(sin(dir.x * 3.0 + dir.z * 2.0 + Time * 0.2)), 8.0);
    sky += Palette(dir.y * 0.5 + Time * 0.05) * band * 0.4;
    return sky;
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float camDist = 4.2;
    float3 ro = float3(sin(Time * 0.05) * 0.35, 0.05 * sin(Time * 0.07), camDist);
    float3 ta = float3(0.0, 0.0, 0.0);

    float3 ww = normalize(ta - ro);
    float3 uu = normalize(cross(ww, float3(0.0, 1.0, 0.0)));
    float3 vv = cross(uu, ww);
    float3 rd = normalize(uv.x * uu + uv.y * vv + 1.6 * ww);

    // Background: deep abstract void with slow psychedelic drift.
    float3 col = lerp(float3(0.01, 0.0, 0.03), float3(0.03, 0.0, 0.06), saturate(uv.y * 0.5 + 0.5));
    col += Palette(length(uv) * 0.3 + Time * 0.02) * 0.03;

    float t = 0.0;
    bool found = false;
    float matId; float3 hitColor; float heightHint;

    // --- Cone-traced edge antialiasing (2026-08-09, Noah: "needs AA or an approximation") ---
    // Supersampling a 100-step marcher is not affordable, but the marcher already computes
    // everything the cheap approximation needs. Track the smallest ratio of surface distance
    // to the ray's cone radius at that depth: a ray that passes within a fraction of a pixel
    // of the silhouette without hitting is a partially-covered edge pixel, and that ratio IS
    // its coverage. Costs two ALU ops per step and no extra Map() calls.
    //
    // Pixel footprint: uv spans [-1,1] over Resolution.y pixels through a 1.6 focal length,
    // so one pixel subtends ~(2/Resolution.y)/1.6 radians, growing linearly with t.
    float pixelAngle = (2.0 / max(Resolution.y, 1.0)) / 1.6;
    float minCone = 1e5;
    float bestT = 0.0;          // depth of the closest approach, for shading edge pixels
    float bestMat = 0.0;
    float3 bestColor = float3(0.0, 0.0, 0.0);
    float bestHeight = 0.0;

    // 64 steps, down from 100: contract rule 1 caps raymarch loops there, this scene was one
    // of the flagged overruns, and the AA below recovers more perceived quality than the
    // extra 36 steps did. Step factor raised 0.6 -> 0.7 so range is preserved.
    [loop]
    for (int i = 0; i < 64; i++)
    {
        float3 p = ro + rd * t;
        float d = Map(p, matId, hitColor, heightHint);

        if (d < 0.0018)
        {
            found = true; minCone = 0.0; bestT = t;
            bestMat = matId; bestColor = hitColor; bestHeight = heightHint;
            break;
        }

        // Cone ratio at this depth. Skipped very close to the camera, where t is tiny and
        // the ratio explodes without meaning anything.
        if (t > 0.05)
        {
            float cone = d / max(t * pixelAngle, 1e-6);
            if (cone < minCone)
            {
                minCone = cone; bestT = t;
                bestMat = matId; bestColor = hitColor; bestHeight = heightHint;
            }
        }

        t += max(d * 0.7, 0.003);
        if (t > 14.0) break;
    }

    // 1 at a solid hit, falling to 0 a pixel away from the silhouette.
    float coverage = saturate(1.0 - minCone);

    // Shade the near-miss edge pixels too - they carry partial coverage, and skipping them
    // is what makes an un-antialiased marcher's silhouette hard.
    if (found || coverage > 0.001)
    {
        float3 background = col;
        float3 surf = col;
        float3 p = ro + rd * bestT;
        float3 n = Normal(p);
        float3 lightDir = normalize(float3(0.5, 0.9, 0.3));
        float diff = max(dot(n, lightDir), 0.0);
        float3 refl = reflect(rd, n);
        float3 halfV = normalize(lightDir - rd);
        float spec = pow(max(dot(n, halfV), 0.0), 40.0);
        float rim = pow(1.0 - max(dot(-rd, n), 0.0), 3.0);

        float matId = bestMat;
        float3 hitColor = bestColor;
        float heightHint = bestHeight;

        if (matId < 0.5)
        {
            // Wax: glossy, self-luminous, warms toward the heated base.
            float heatTint = smoothstep(0.4, -TubeHalfH, heightHint);
            float3 warm = float3(1.0, 0.45, 0.15);
            float3 baseCol = lerp(hitColor, warm, heatTint * 0.5);

            surf = baseCol * (diff * 0.35 + 0.30);
            surf += baseCol * rim * (1.3 + Treble * 1.4);
            surf += baseCol * 0.55; // emissive core
            surf += float3(1.0, 1.0, 1.0) * spec * 0.5; // glossy metallic-ish sheen
        }
        else
        {
            // Chrome: mostly reflective, cool neon underglow bleeding up from the wax.
            float3 env = EnvGradient(refl);
            surf = env * 0.9 + float3(1.0, 1.0, 1.0) * spec * 0.9;
            surf += diff * float3(0.08, 0.08, 0.09);
            surf += Palette(Time * 0.06) * rim * 0.5;
        }

        // The antialiasing itself: full surface colour where the ray hit solidly, a graded
        // blend toward the background across the silhouette's last pixel.
        col = lerp(background, surf, coverage);
    }

    // --- Analytic glass tube rim (closed-form ray/cylinder intersection, not raymarched) ---
    {
        float a = rd.x * rd.x + rd.z * rd.z;
        float b = 2.0 * (ro.x * rd.x + ro.z * rd.z);
        float c = ro.x * ro.x + ro.z * ro.z - TubeR * TubeR;
        float disc = b * b - 4.0 * a * c;
        if (disc > 0.0 && a > 1e-5)
        {
            float sq = sqrt(disc);
            float tg = (-b - sq) / (2.0 * a);
            if (tg > 0.0 && tg < t)
            {
                float3 gp = ro + rd * tg;
                if (abs(gp.y) < TubeHalfH + 0.10)
                {
                    float3 gn = normalize(float3(gp.x, 0.0, gp.z));
                    float fres = pow(1.0 - saturate(abs(dot(-rd, gn))), 5.0);
                    float edgeStreak = pow(abs(sin(atan2(gp.z, gp.x) * 3.0 + Time * 0.3)), 16.0);
                    col += float3(0.85, 0.95, 1.0) * fres * (0.5 + Level * 0.5);
                    col += Palette(gp.y * 0.3 + Time * 0.04) * edgeStreak * 0.5;
                }
            }
        }
    }

    col *= smoothstep(2.3, 0.3, length(uv));
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
