#include "_common.hlsli"

// MOBIUS DROSTE SINGULARITY - moderate overhaul.
//
// The core trick stays exactly as it was: a conformal Mobius transform bends the plane
// around two moving poles, a quadratic term (Z + k*Z^2) morphs the straight conformal
// lines into the parabolic sweep that gives this scene its identity, and a complex log
// turns that into an infinite Droste spiral grid. None of that changed.
//
// What was wrong: (1) raw Bass fed straight into the Droste scroll offset, so with the
// audio envelope's fast attack the whole spiral teleported forward on every transient
// instead of surging - fixed by smoothing every audio input through SmoothAudio() (see
// _common.hlsli). (2) the grid was a single hairline-thin AA edge over a fully black
// field, which is both hard to see on non-OLED panels and just looks empty - fixed with
// a soft glow pass under the hairline, a faint depth-tinted ambient field so the void
// isn't pure black, and a glassy lit "node" sphere at every lattice intersection (same
// technique gameoflife uses for its beads) so the grid now reads as an actual 3D lattice
// of joints rather than a flat wireframe.

// Complex Arithmetic Helpers
float2 complexMul(float2 a, float2 b)
{
    return float2(a.x * b.x - a.y * b.y, a.x * b.y + a.y * b.x);
}

float2 complexDiv(float2 a, float2 b)
{
    float denom = max(dot(b, b), 0.00001);
    return float2(dot(a, b), a.y * b.x - a.x * b.y) / denom;
}

float2 complexLog(float2 z)
{
    return float2(log(max(length(z), 0.00001)), atan2(z.y, z.x));
}

// Distance-ish (in grid-value units) to the nearest integer gridline - used both for the
// crisp hairline AA and for a softer glow halo underneath it.
float gridLineDist(float value)
{
    return abs(frac(value - 0.5) - 0.5);
}

float aaGridLine(float value, float width)
{
    float dist = gridLineDist(value);
    float delta = fwidth(value);
    return smoothstep(width * delta, 0.0, dist);
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sm = SmoothAudio(dt, 3.2);

    // Aspect-ratio normalized coordinates
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float r = length(uv);
    float safeR = max(r, 0.001);

    // Mild coordinate lensing
    float lensFactor = 1.0 + (pow(max(sm.bass, 0.0), 2.0) * 0.4) / (safeR * safeR + 0.2);
    float2 z = uv * lensFactor;

    // --- Quadratic Parabolic Warp ---
    // Adds a subtle second-order complex term (Z + k*Z^2) to morph straight
    // conformal lines into parabolic curves without heavy performance cost.
    float2 zSquared = complexMul(z, z);
    z = z + 0.18 * zSquared * (1.0 + sm.mid * 0.4);

    // Conformal Mobius Transformation
    float2 poleA = float2(sin(Time * 0.4) * 0.4, cos(Time * 0.3) * 0.3) * (1.0 + sm.mid * 0.4);
    float2 poleB = float2(cos(Time * 0.2) * 0.3, sin(Time * 0.5) * 0.3);

    float2 num = z - poleA;
    float2 den = complexMul(poleB, z) + float2(1.0, 0.0);
    z = complexDiv(num, den);

    // Infinite Droste Log-Polar Mapping
    float2 logZ = complexLog(z);

    float twistAngle = 0.523598; // ~30 degree spiral rotation
    float2 spiralAngle = float2(cos(twistAngle), sin(twistAngle));

    float2 drosteUv = complexMul(logZ, spiralAngle);
    // Scroll rate is now driven by smoothed Bass - still surges with the music, just
    // glides into it instead of teleporting.
    drosteUv.x -= Time * 0.4 + pow(max(sm.bass, 0.0), 1.5) * 0.3;
    drosteUv.y += Time * 0.1;

    drosteUv *= 3.14159265 / 2.0;

    // --- Grid: crisp hairline + soft glow underneath so it isn't a bare thread ---------
    float gridX = aaGridLine(drosteUv.x, 2.2);
    float gridY = aaGridLine(drosteUv.y, 2.2);
    float lattice = max(gridX, gridY);

    float lineDist = min(gridLineDist(drosteUv.x), gridLineDist(drosteUv.y));
    float glowLine = 0.030 / (lineDist * 8.0 + 0.05);

    // Treble-reactive intersection glints
    float nodeSparks = gridX * gridY * (1.0 + sm.treble * 4.0);

    // Spectral phase color palette
    float phase = atan2(z.y, z.x) + Time * 0.3;
    float3 colorA = float3(0.5, 0.5, 0.5);
    float3 colorB = float3(0.5, 0.5, 0.5);
    float3 colorC = float3(1.0, 1.0, 1.0);
    float3 colorD = float3(0.00, 0.33, 0.67);

    float3 spectralColor = colorA + colorB * cos(6.28318 * (colorC * phase + colorD + sm.treble * 0.2));

    // Faint depth-tinted ambient field, a pure function of the log-radius, so the void
    // between lines isn't flat black - it breathes gently with distance from the pole.
    float ambient = 0.028 + 0.018 * sin(logZ.x * 1.6 + Time * 0.12);
    float3 ambientColor = (colorA + colorB * cos(6.28318 * (colorC * (logZ.x * 0.1 + Time * 0.02) + colorD))) * ambient;

    // --- 3D lattice nodes: a lit glass sphere sitting at every grid intersection -------
    float2 nodeLocal = drosteUv - round(drosteUv);
    float  nodeRadius = 0.15;
    float  nodeD = length(nodeLocal);
    float  nodeMask = 1.0 - smoothstep(nodeRadius * 0.75, nodeRadius, nodeD);

    float2 nl = nodeLocal / nodeRadius;
    float  h  = sqrt(saturate(1.0 - dot(nl, nl)));
    float3 n  = normalize(float3(nl, h * 0.85 + 0.25));
    float3 L  = normalize(float3(-0.45, -0.55, 0.70));
    float  diff = saturate(dot(n, L));
    float  spec = pow(saturate(dot(n, normalize(L + float3(0.0, 0.0, 1.0)))), 40.0);
    float3 nodeColor = spectralColor * (0.35 + 0.75 * diff) * (0.7 + sm.level * 0.8);
    nodeColor += spec * (1.2 + sm.treble * 1.5);

    // Final composite
    float3 finalColor = ambientColor;
    finalColor += spectralColor * glowLine * (0.35 + sm.level * 0.7);
    finalColor += spectralColor * lattice * (0.6 + sm.level * 1.0);
    finalColor += float3(1.0, 0.9, 0.7) * nodeSparks;
    finalColor = lerp(finalColor, nodeColor, nodeMask);

    // Outer edge vignette
    finalColor *= smoothstep(1.8, 0.3, r);

    return float4(saturate(finalColor), WriteAudioMemAlpha(pos.xy, sm, 1.0));
}
