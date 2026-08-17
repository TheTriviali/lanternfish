#include "_common.hlsli"

// VOID CORE - "go a little wild" pass.
//
// The clean silhouette that made this read as a logo mark is untouched: a hard
// pitch-black disc (coreMask) surrounded by a glow. Everything layered around it is new:
// a turbulent, temperature-graded accretion disk (hot white-blue at the horizon cooling
// to orange-red further out) instead of one flat swirl term, a thin bright photon ring
// hugging the horizon, Doppler beaming (one side of the spinning disk reads brighter,
// like the approaching-material side of a real accretion disk), a lensed starfield
// behind it all that stretches into an Einstein-ring smear near the horizon, and
// noise-broken jet filaments instead of a plain sine fan. Audio goes through
// SmoothAudio() so the horizon breathes with the bass instead of stepping.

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

float Noise2(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = Hash21(i), b = Hash21(i + float2(1, 0));
    float c = Hash21(i + float2(0, 1)), d = Hash21(i + float2(1, 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float Fbm(float2 p)
{
    float v = 0.0, amp = 0.5;
    [unroll]
    for (int i = 0; i < 4; i++) { v += amp * Noise2(p); p *= 2.05; amp *= 0.5; }
    return v;
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sm = SmoothAudio(dt, 3.0);

    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float r = length(uv);
    float angle = atan2(uv.y, uv.x);

    // Stable pitch-black centre - unchanged silhouette.
    float eventHorizon = 0.27 + sm.bass * 0.07;
    float coreMask = smoothstep(eventHorizon - 0.015, eventHorizon, r);

    // ---- Lensed starfield behind the disk ------------------------------------------
    // Cheap fake gravitational lensing: pull the sample coordinate toward the horizon
    // the closer r gets to it, so stars smear into a bright ring right at the edge
    // instead of just stopping.
    float lensK = 0.05;
    float2 lensedUV = uv * (1.0 + lensK / max(r - eventHorizon, 0.03));
    float2 sg = lensedUV * 14.0;
    float2 scell = floor(sg);
    float2 sf = frac(sg) - 0.5;
    float present = step(0.90, Hash21(scell + 5.1));
    float star = pow(saturate(1.0 - length(sf) * 3.0), 18.0);
    float starVisibility = smoothstep(eventHorizon + 0.03, eventHorizon + 0.55, r);
    float3 starColor = float3(0.8, 0.88, 1.0) * star * present * starVisibility
                      * (0.5 + 0.5 * sin(Time * 3.0 + Hash21(scell) * 6.28));

    // ---- Accretion disk: turbulent, temperature-graded, Doppler-beamed -------------
    // Turbulence is sampled from cos(angle)/sin(angle) rather than raw angle - angle
    // itself jumps by 2*PI at the atan2 seam (due left of centre), and multiplying that
    // jump by a non-integer coefficient before feeding it into Fbm() left a hard seam
    // exactly there. cos/sin have no discontinuity anywhere, so this reads the same
    // turbulence field but seamlessly all the way around.
    float2 angXY = float2(cos(angle), sin(angle));
    float ringDist = max(r - eventHorizon, 0.0);
    float turb = Fbm(angXY * 3.2 + float2(r * 4.0, -Time * 0.6));

    float diskProfile = exp(-ringDist * 5.5);
    float swirl = angle * 3.0 + Time * 2.6 + turb * 2.0;
    float diskGlow = diskProfile * (0.55 + 0.45 * sin(swirl)) * (0.7 + turb * 0.6);

    // Photon ring: a thin bright edge hugging the horizon.
    float photonRing = (0.007 / (ringDist + 0.004)) * smoothstep(0.16, 0.0, ringDist);

    // Blackbody-ish gradient: hot near the horizon, cooling outward.
    float3 hotColor  = float3(1.00, 0.97, 0.90);
    float3 coolColor = float3(1.00, 0.32, 0.05);
    float3 diskColor = lerp(hotColor, coolColor, saturate(ringDist * 2.4));

    // Doppler beaming: the side of the disk rotating toward the viewer reads brighter.
    // Pure-Time phase, so it spins smoothly rather than snapping with the beat.
    float beaming = 1.0 + 0.45 * cos(angle - Time * 1.1);

    float3 fireColor = diskColor * diskGlow * beaming * (0.9 + sm.bass * 0.6);
    fireColor += float3(0.75, 0.88, 1.0) * photonRing * beaming * (0.8 + sm.bass * 0.5);

    // ---- Outer jets: noise-broken filaments instead of a plain sine fan ------------
    // Same seam fix as the disk turbulence above - angXY instead of raw angle.
    float jetNoise = Fbm(angXY * 4.0 + float2(Time * 0.3, Time * 1.2));
    float jets = max(sin(angle * 8.0 + Time * 2.0 + jetNoise * 3.0), 0.0) * sm.treble;
    float3 jetColor = lerp(float3(0.2, 0.5, 1.0), float3(0.65, 0.3, 1.0), jetNoise)
                     * jets * (1.0 / max(r, 0.1));

    float3 finalColor = (fireColor + jetColor) * coreMask;
    finalColor += starColor;

    return float4(saturate(finalColor), WriteAudioMemAlpha(pos.xy, sm, 1.0));
}
