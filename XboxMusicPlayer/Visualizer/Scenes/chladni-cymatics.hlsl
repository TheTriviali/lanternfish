#include "_common.hlsli"

// CHLADNI CYMATICS - the actual physics, not a kaleidoscope that resembles it. A square
// plate clamped at its centre has standing-wave solutions
//
//     s(x,y) = cos(n*pi*x)*cos(m*pi*y) - cos(m*pi*x)*cos(n*pi*y)
//
// for integer mode numbers (n,m). Sand on a real plate migrates away from the antinodes
// and piles up on the NODAL LINES where s = 0, which is why the figures look drawn. That
// is exactly what is rendered here: brightness is a function of |s| approaching zero.
//
// WHY THE MODES ARE QUANTIZED: the brief asked to map "predominant pitch" straight into
// the frequency variables. Real plates cannot do that - they only resonate at discrete
// (n,m), and a continuously swept n turns the figure into meaningless swimming moire. So
// modes are integers here, cycling on pure Time, and the audio instead CROSSFADES between
// a low-order and a high-order figure using the spectral balance (treble vs bass). Bright
// music resolves toward the dense high-mode figure, bassy music toward the broad one -
// the requested behaviour, but physically honest and stable frame to frame.
//
// Note this is genuinely different math from the existing cymatic-fold-* scenes, which are
// iterated abs-fold kaleidoscopes rather than plate resonances.

#define PI 3.14159265

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.62, 0.45, 0.25)));
}

// Chladni field for integer mode (n,m) on the unit square.
float Chladni(float2 p, float n, float m)
{
    return cos(n * PI * p.x) * cos(m * PI * p.y)
         - cos(m * PI * p.x) * cos(n * PI * p.y);
}

// Pick an integer mode pair for slot `k`. Low slot = broad figure, high slot = dense one.
void ModePair(float k, float lowHigh, out float n, out float m)
{
    float a = Hash11(k * 13.7 + lowHigh * 91.3);
    float b = Hash11(k * 27.1 + lowHigh * 57.9);
    if (lowHigh < 0.5)
    {
        n = 1.0 + floor(a * 3.0);        // 1..3
        m = 2.0 + floor(b * 3.0);        // 2..4
    }
    else
    {
        n = 5.0 + floor(a * 5.0);        // 5..9
        m = 6.0 + floor(b * 5.0);        // 6..10
    }

    // n == m is not a plain-figure degenerate case, it is a TOTAL one: the standing-wave
    // field cos(n*pi*x)cos(m*pi*y) - cos(m*pi*x)cos(n*pi*y) is algebraically zero
    // everywhere when n==m, which makes the "nodal line" fill the entire screen at max
    // brightness instead of a thin curve - this was the full-screen glow-overwhelm bug.
    // Hash21-independent collision, ~2/9 low slot and ~4/25 high slot per roll, so it
    // was never rare enough to ignore. +1 is sufficient (no wraparound/clamp needed):
    // m's collidable values are strictly below the top of its own range in both slots
    // (low: collides at m in {2,3}, range is {2,3,4}; high: collides at m in {6..9},
    // range is {6..10}), so bumping m away from n can neither leave its bracket nor
    // land back on n. Re-verify this if the ranges above ever change.
    if (n == m) m += 1.0;
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sa = SmoothAudio(dt, 3.0);

    // Plate coordinates. Bass swells the plate slightly - an amplitude scale on position,
    // never a rate, so the figure breathes without its phase being recomputed.
    float2 p = uv / (1.05 + max(sa.bass, 0.0) * 0.10);

    // --- Mode cycling on pure Time, crossfaded so figures morph rather than pop --------
    const float Dwell = 7.0;
    float slot = Time / Dwell;
    float k0 = floor(slot);
    float blend = smoothstep(0.72, 1.0, frac(slot));   // hold, then transition

    float nA0, mA0, nA1, mA1, nB0, mB0, nB1, mB1;
    ModePair(k0,       0.0, nA0, mA0);
    ModePair(k0 + 1.0, 0.0, nA1, mA1);
    ModePair(k0,       1.0, nB0, mB0);
    ModePair(k0 + 1.0, 1.0, nB1, mB1);

    float sLow  = lerp(Chladni(p, nA0, mA0), Chladni(p, nA1, mA1), blend);
    float sHigh = lerp(Chladni(p, nB0, mB0), Chladni(p, nB1, mB1), blend);

    // --- Spectral balance selects which figure the plate settles into -----------------
    float bassE = max(sa.bass, 0.0);
    float trebE = max(sa.treble, 0.0);
    float bright = saturate(trebE / (bassE + trebE + 0.08));
    float s = lerp(sLow, sHigh, bright);

    // Plate is driven, so the standing wave breathes in place. Pure Time; the audio only
    // scales how hard it is driven.
    float drive = 0.55 + 0.45 * sin(Time * 1.9);
    float amp = 0.30 + max(sa.level, 0.0) * 1.5;
    s *= drive * (0.6 + amp);

    // --- Sand on the nodal lines -------------------------------------------------------
    float aa = fwidth(s) + 1e-4;
    float nodal = 1.0 - smoothstep(0.0, aa * 2.4, abs(s));       // crisp AA'd node line
    float halo  = 0.045 / (abs(s) + 0.045);                       // soft pile-up either side

    float3 sandCol = Palette(0.06 + bright * 0.30);
    float3 col = float3(0.0, 0.0, 0.0);
    col += sandCol * nodal * (1.3 + trebE * 2.2);
    col += sandCol * halo * halo * 0.55;

    // Faint render of the vibrating plate itself so antinodes aren't dead black.
    float3 plateCol = Palette(0.72 + bright * 0.15);
    col += plateCol * (0.5 + 0.5 * sin(s * 3.0)) * 0.045 * (0.5 + amp * 0.5);

    // Per-band ring accents: a few resonance circles keyed to the spectrum, for readability.
    float r = length(uv);
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        float fi = (float)i;
        float rr = 0.30 + fi * 0.32;
        float b = SpectrumAt(saturate(0.12 + fi * 0.28));
        float d = abs(r - rr);
        col += Palette(0.55 + fi * 0.07) * (0.0035 / (d + 0.0035)) * b * 0.55;
    }

    col *= smoothstep(2.3, 0.3, r);
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    float4 outCol = float4(col, 1.0);
    outCol.a = WriteAudioMemAlpha(pos.xy, sa, outCol.a);
    return outCol;
}
