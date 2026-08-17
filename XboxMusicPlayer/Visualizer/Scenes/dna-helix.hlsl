#include "_common.hlsli"

// DNA HELIX - raymarched
//
// An endless double helix of glossy tubing turning in space, with base-pair rungs that
// act as a vertical spectrum analyzer, over a drifting nebula and a field of soft
// out-of-focus cells.
//
// WHY RAYMARCHED: earlier passes at this scene drew the strand as accumulated gaussian
// splats. That approach cannot produce a sharp image - the output is a sum of soft
// exponential falloffs, so there is no edge anywhere in it by construction, and tuning
// the falloff only makes it dimmer, not crisper. Here the ray actually finds a surface
// and shades it, so silhouettes are hard and the highlights carry real detail. There is
// also deliberately NO PreviousFrame feedback: the trail layer was smearing every frame
// into the next, which was the other half of the softness.
//
// THE HELIX IS INFINITE. Rather than a fixed-height molecule that has to be fitted into
// frame (badly, in earlier attempts), the geometry repeats forever along Y and scrolls.
// Framing is then unconditional - it always fills the shot - and ViewSpan below is
// derived from the camera rather than guessed.
//
// SPECTRUM MAPPING: bands are keyed to WORLD HEIGHT, not to rung identity. The analyzer
// is a field fixed in space that the DNA flows through, so bass stays at the bottom of
// the screen and treble at the top while the molecule scrolls past.
//
// AUDIO HIERARCHY (unchanged from earlier versions, it worked):
//   combo = min(Bass, Treble) - both ends at once, weighted hardest
//   then Bass alone, then Treble as seasoning.
// Audio drives amplitude only. Every phase is a pure constant-rate function of Time:
// multiplying an instantaneous audio value by elapsed time makes the whole scene's
// phase jump on each transient instead of flowing.

#define PI 3.14159265

static const int   MaxSteps  = 100;
static const float MaxDist   = 26.0;
static const float StepScale = 0.85;   // safe because Map divides out the twist stretch

static const float CamDist   = 3.6;
static const float Focal     = 1.25;
static const float ViewSpan  = CamDist / Focal;   // half-height of world visible at the axis

static const float Twist     = 2.1;    // radians of coil per world unit of height
static const float HelixR    = 1.10;   // axis to strand centre
static const float TubeR     = 0.14;
static const float RungSpace = 0.45;   // world units between base pairs
static const float RungR     = 0.050;
static const float GeneLen   = 3.0;    // world units per gene (~one full turn)
static const float FlowSpeed = 0.55;

// Per-invocation scene parameters, set once at the top of main so Map and its callers
// do not need to thread a long argument list through every call.
static float gFlow, gBass, gTreble, gCombo, gPulse;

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

// Cheap stand-in for the spectrum inside the distance field. A real SpectrumAt() here
// would mean a texture fetch on every one of the ~150 Map calls per pixel; the exact
// per-band value is used later, once, at the shading point.
float BandApprox(float t)
{
    return lerp(lerp(gBass, (gBass + gTreble) * 0.5, saturate(t * 2.0)),
                gTreble, saturate(t * 2.0 - 1.0));
}

// Scene distance field. Returns (distance, materialId).
//   1 = strand A   2 = strand B   3 = base-pair rung
//
// The helix is built by "untwisting" space: rotating the query point about Y by
// -Twist*y maps the two helical tubes onto a pair of straight vertical lines, so their
// distance is a plain 2D circle test. That rotation shears space, making the result a
// non-Lipschitz distance underestimate, which is corrected at the end.
float2 Map(float3 p)
{
    float ym = p.y + gFlow;                 // material coordinate: geometry scrolls
    float2 q = Rot(p.xz, -Twist * ym);

    float band = BandApprox(saturate((p.y + ViewSpan) / (2.0 * ViewSpan)));
    float R    = HelixR * (1.0 + gBass * 0.07);

    float dA = length(q - float2(R, 0.0)) - TubeR;
    float dB = length(q + float2(R, 0.0)) - TubeR;

    // Rungs repeat along the material coordinate. Their thickness follows the local
    // band, so the molecule physically swells where the spectrum is hot.
    float ry = ym - RungSpace * round(ym / RungSpace);
    float3 rp = float3(q.x, ry, q.y);
    float3 ra = float3(-R, 0.0, 0.0);
    float3 rb = float3( R, 0.0, 0.0);
    float3 pa = rp - ra, ba = rb - ra;
    float  h  = saturate(dot(pa, ba) / dot(ba, ba));
    float  dR = length(pa - ba * h) - RungR * (0.6 + band * 1.5);

    float2 res = float2(dA, 1.0);
    if (dB < res.x) res = float2(dB, 2.0);
    if (dR < res.x) res = float2(dR, 3.0);

    // Undo the shear introduced by the untwist so the marcher gets a conservative
    // bound. Without this the ray overshoots into the surface and the silhouette
    // breaks up; with it, StepScale can stay near 1 instead of crawling.
    float r   = length(p.xz);
    res.x /= sqrt(1.0 + Twist * Twist * r * r);
    return res;
}

float3 Normal(float3 p)
{
    float2 e = float2(1.0, -1.0) * 0.0009;
    return normalize(e.xyy * Map(p + e.xyy).x + e.yyx * Map(p + e.yyx).x +
                     e.yxy * Map(p + e.yxy).x + e.xxx * Map(p + e.xxx).x);
}

float AmbientOcclusion(float3 p, float3 n)
{
    float occ = 0.0, sca = 1.0;
    [unroll]
    for (int i = 0; i < 5; i++)
    {
        float hr = 0.012 + 0.13 * i / 4.0;
        occ += (hr - Map(p + n * hr).x) * sca;
        sca *= 0.72;
    }
    return saturate(1.0 - 2.6 * occ);
}

float SoftShadow(float3 ro, float3 rd)
{
    float res = 1.0, t = 0.03;
    [loop]
    for (int i = 0; i < 20; i++)
    {
        float h = Map(ro + rd * t).x;
        if (h < 0.001) return 0.0;
        res = min(res, 9.0 * h / t);
        t += clamp(h, 0.02, 0.30);
        if (t > 5.0) break;
    }
    return saturate(res);
}

// ---- Background ---------------------------------------------------------------------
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
    float v = 0.0, a = 0.5;
    [unroll]
    for (int i = 0; i < 5; i++) { v += a * Noise2(p); p *= 2.03; a *= 0.5; }
    return v;
}

// Nebula, stars and drifting out-of-focus cells. Screen-anchored with a parallax offset
// driven by camera yaw, which gives depth without the seam an atan2 wrap would put
// through the middle of the frame as the camera orbits.
float3 Background(float2 sc, float camA, float level, float mid)
{
    float2 bg = sc * 0.6 + float2(camA * 0.18, 0.0);

    // The whole sky cycles hue slowly, a half-cycle offset top to bottom, so the frame
    // is never resting on one colour scheme.
    float skyHue = Time * 0.045;
    float3 col = lerp(Palette(skyHue) * 0.055, Palette(skyHue + 0.5) * 0.075,
                      saturate(sc.y * 0.5 + 0.5));

    // Two nebula layers drifting at different rates so the cloud never looks flat. Each
    // carries its own slowly rotating hue, running counter to the other so the pair
    // keeps crossing through complementary pairings.
    float n1 = Fbm(bg * 1.6 + float2(0.0,  Time * 0.010));
    float n2 = Fbm(bg * 3.1 - float2(Time * 0.014, 0.0));
    col += Palette(skyHue + 0.15 + n1 * 0.30) * pow(saturate(n1), 2.6) * (0.55 + mid * 0.8) * 0.85;
    col += Palette(skyHue - 0.40 + n2 * 0.25) * pow(saturate(n2), 3.4) * (0.40 + level * 0.9) * 0.85;

    // Sharp stars: one per grid cell, most cells empty, each twinkling on its own phase.
    float2 sg = sc * 26.0;
    float2 cell = floor(sg);
    float2 f = frac(sg) - 0.5;
    float present = step(0.90, Hash21(cell + 3.1));
    float star = pow(saturate(1.0 - length(f - (Hash21(cell) - 0.5) * 0.6) * 3.2), 18.0);
    col += star * present * (0.6 + 0.4 * sin(Time * 3.0 + Hash21(cell) * 6.28)) * float3(0.85, 0.92, 1.0);

    // Soft cells drifting through, echoing the biological subject. Deliberately blurry:
    // they read as out-of-focus foreground and give the sharp helix something to sit
    // against.
    [unroll]
    for (int i = 0; i < 7; i++)
    {
        float fi = (float)i;
        float2 c = (float2(Hash11(fi * 3.1), Hash11(fi * 7.7)) - 0.5) * 2.6;
        c.y += sin(Time * 0.13 + fi * 2.1) * 0.20;
        c.x += cos(Time * 0.09 + fi * 1.7) * 0.16;
        float rad = 0.20 + Hash11(fi * 11.3) * 0.26;
        float d = length(sc - c);
        float rim = smoothstep(rad, rad * 0.80, d) * smoothstep(rad * 0.45, rad * 0.78, d);
        col += Palette(Hash11(fi * 5.5) * 0.4 + 0.55 + Time * 0.06) * rim * 0.065;
    }

    return col;
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float aspect = Resolution.x / max(Resolution.y, 1.0);
    float2 sc = (uv - 0.5) * 2.0;
    sc.x *= aspect;
    sc.y = -sc.y;                       // uv.y runs down the screen; world Y runs up

    // Audio hierarchy. Amplitude only - never rate.
    gBass   = Bass;
    gTreble = Treble;
    gCombo  = min(Bass, Treble);
    float hit = saturate(gCombo * 2.4 + Bass * 1.1 + Treble * 0.30);

    gFlow = Time * FlowSpeed;

    // Camera orbits at a constant rate and bobs gently; both pure functions of Time.
    float camA = Time * 0.22;
    float3 ro  = float3(sin(camA) * CamDist, sin(Time * 0.21) * 0.35, cos(camA) * CamDist);
    float3 fwd = normalize(-ro);
    float3 rgt = normalize(cross(float3(0, 1, 0), fwd));
    float3 up  = cross(fwd, rgt);
    float3 rd  = normalize(fwd * Focal + rgt * sc.x + up * sc.y);

    // Energy pulses travelling up the strand, spaced one gene apart.
    gPulse = Time * 1.7;

    // ---- March ----
    float t = 0.0;
    float2 hit2 = float2(0.0, 0.0);
    bool  found = false;

    [loop]
    for (int i = 0; i < MaxSteps; i++)
    {
        float3 p = ro + rd * t;
        hit2 = Map(p);
        // Epsilon grows with distance so far geometry does not shimmer.
        if (hit2.x < 0.0006 * t + 0.0008) { found = true; break; }
        t += hit2.x * StepScale;
        if (t > MaxDist) break;
    }

    float3 col;

    if (found)
    {
        float3 p = ro + rd * t;
        float3 n = Normal(p);

        float ym = p.y + gFlow;

        // Genes: colour-coded runs along the strand, with a darker seam at each join.
        // The hue sweeps continuously along the strand as well as cycling in time, so
        // colour visibly travels through the molecule instead of each gene sitting on
        // one fixed tint. Treble nudges the whole cycle forward on bright passages.
        float geneId = floor(ym / GeneLen);
        float gf     = frac(ym / GeneLen);
        float seam   = smoothstep(0.0, 0.05, gf) * smoothstep(1.0, 0.95, gf);
        float hueBase = Hash11(geneId) * 0.55      // per-gene identity
                      + ym * 0.055                 // sweep along the strand
                      + Time * 0.11                // steady cycle
                      + Treble * 0.18;             // brightness pushes hue forward
        float3 gene  = Palette(hueBase);

        // Exact per-band level at this height - the analyzer proper.
        float bandT = saturate((p.y + ViewSpan) / (2.0 * ViewSpan));
        float band  = SpectrumAt(bandT);

        // Travelling pulses, one per gene length.
        float pd = ym - gPulse;
        pd -= GeneLen * round(pd / GeneLen);
        float pulse = exp(-pd * pd * 2.2) * (0.35 + gCombo * 2.2 + Bass * 0.8);

        float3 albedo;
        float  gloss, emissive;

        // The two strands sit a third of the palette apart rather than being tinted
        // copies of one hue, so the pair reads as complementary colours the whole way
        // round the cycle. Rungs run a further third out and shift with their own band.
        float3 geneB = Palette(hueBase + 0.34);
        float3 rungC = Palette(hueBase + 0.62 + band * 0.25);

        // Tiny surface grain on the tubes only (not the rungs, which stay clean as the
        // EQ readout). Cheap hash sampled at the hit point, well below the amplitude that
        // would read as noise - just enough to break up the otherwise perfectly smooth
        // plastic look.
        float grain = 0.92 + 0.08 * Hash11(dot(p, float3(37.1, 91.7, 53.3)) + floor(ym * 30.0));

        if (hit2.y < 1.5)        { albedo = gene  * 0.95 * grain; gloss = 0.55; emissive = 0.10; }
        else if (hit2.y < 2.5)   { albedo = geneB * 0.95 * grain; gloss = 0.55; emissive = 0.10; }
        else                     { albedo = rungC;
                                   gloss = 0.35; emissive = 0.35 + band * 1.5; }

        albedo *= (0.35 + seam * 0.65);

        // Lighting: a warm key with a soft shadow, a cool fill from the opposite side,
        // and a rim term that separates the tubes from the background.
        float3 lightDir = normalize(float3(0.55, 0.70, -0.45));
        float  shadow   = SoftShadow(p + n * 0.02, lightDir);
        float  ao       = AmbientOcclusion(p, n);

        float  diff = saturate(dot(n, lightDir));
        float3 hv   = normalize(lightDir - rd);
        float  spec = pow(saturate(dot(n, hv)), 48.0) * gloss;
        float  fillScalar = saturate(dot(n, normalize(float3(-0.6, -0.2, 0.5))));
        float  rim  = pow(1.0 - saturate(dot(n, -rd)), 3.0);

        // Iridescence: the specular hue shifts with viewing angle, so highlights slide
        // through the spectrum as the tubes turn rather than staying a fixed white.
        float3 specTint = lerp(float3(1.0, 0.95, 0.88), Palette(hueBase + rim * 0.5 + 0.20), 0.55);

        // Computed once and reused for both the ambient fill below and the distance fog
        // blend at the end, so this costs nothing extra over the original.
        float3 bgCol = Background(sc, camA, Level, Mid);

        col  = albedo * (0.16 * ao + diff * shadow * 1.15);
        // Fill light now picks up the actual nebula colour behind the strand instead of
        // a flat neutral tint, so the shadow side visibly belongs to its surroundings
        // rather than reading as a harder-edged cutout pasted over the background.
        col += bgCol * fillScalar * 0.45;
        col += specTint * spec * shadow * 1.6;
        col += Palette(hueBase + 0.48) * rim * (0.40 + hit * 0.5);   // complementary rim
        col += albedo * emissive * (0.7 + band * 1.2);
        col += Palette(hueBase + 0.75) * pulse * seam;               // pulse flares off-hue

        // Fade into the background with distance so the endless helix has depth.
        float fog = 1.0 - exp(-0.055 * t * t);
        col = lerp(col, bgCol, saturate(fog));
    }
    else
    {
        col = Background(sc, camA, Level, Mid);
    }

    // Vignette, then a filmic curve so bright highlights roll off instead of clipping
    // to flat white.
    col *= 1.0 - 0.28 * dot(sc, sc) * 0.35;
    col *= 1.25;
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
