#include "_common.hlsli"

// STRING MATRIX - sixty-four strings, one per FFT band, each vibrating as a real standing
// wave: displacement = A_i * sin(h_i * pi * y) * sin(omega_i * t). The band amplitude sets
// A_i (how hard that string is driven), the harmonic number h_i sets how many antinodes it
// bows into, and omega_i is a fixed per-string frequency so the phase is a pure function of
// Time. Strings therefore go slack and taut with the music but never jump position.
//
// WHY NOT AN OSCILLOSCOPE: the brief asked to feed raw time-domain waveform data into a
// texture and displace the lines by it. The audio pipeline exposes no such texture - AudioPipeline
// exposes only 64 log-spaced FFT MAGNITUDE bands (t0), the phase information is gone. A
// scope trace is therefore not implementable here as specified. Driving each string's own
// standing-wave mode from its own band is arguably the better instrument anyway: it is what
// a struck harp actually does, and it uses all 64 bands instead of a single mono trace.
//
// Nodes (where sin(h*pi*y) = 0) stay pinned no matter how loud the band gets, so the
// brighter the music the more clearly the harmonic structure of each string reads.

#define PI 3.14159265

static const int StringCount = 64;
static const float MaxDisp = 0.30;   // conservative bound used for the early-out test

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.60, 0.42, 0.22)));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    float aspect = Resolution.x / Resolution.y;
    uv.x *= aspect;

    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sa = SmoothAudio(dt, 6.0);

    float yNorm = saturate(tex.y);          // 0 at top, 1 at bottom - string runs full height
    float halfW = aspect * 0.94;

    float3 col = float3(0.0, 0.0, 0.0);
    float energy = 0.0;

    [loop]
    for (int i = 0; i < StringCount; i++)
    {
        float fi = (float)i;
        float u = (fi + 0.5) / (float)StringCount;
        float baseX = lerp(-halfW, halfW, u);

        // Early-out: nothing this string can do will reach a pixel further than MaxDisp.
        if (abs(uv.x - baseX) > MaxDisp + 0.03) continue;

        float amp = SpectrumAt(u);

        // Higher bands bow into higher harmonics - more antinodes up the string.
        float h = 1.0 + floor(u * 4.0);
        // Fixed per-string frequency: phase is pure Time (invariant 1).
        float omega = 5.0 + u * 16.0 + Hash11(fi * 3.3) * 2.0;
        float phase = Hash11(fi * 9.1) * 6.28318;

        float mode = sin(h * PI * yNorm);
        float disp = amp * MaxDisp * mode * sin(Time * omega + phase);

        float x = baseX + disp;
        float d = abs(uv.x - x);

        // Taut strings are thinner and hotter; slack ones fatter and dimmer.
        float w = 0.0018 + 0.0035 * (1.0 - saturate(amp));
        float glow = w / (d + w * 0.55);
        glow *= glow;

        float3 tint = Palette(0.02 + u * 0.62);
        col += tint * glow * (0.35 + amp * 3.2);

        // Antinode flare - brightest where the string is moving fastest.
        float belly = abs(mode) * amp;
        col += tint * glow * belly * 1.4;

        energy += amp * glow * 0.02;
    }

    // Bridge and nut: the terminating hardware, so the strings read as an instrument.
    float bridgeTop = 1.0 - smoothstep(0.0, 0.02, abs(tex.y - 0.035));
    float bridgeBot = 1.0 - smoothstep(0.0, 0.02, abs(tex.y - 0.965));
    float3 hardware = Palette(0.55) * 0.22;
    col += hardware * (bridgeTop + bridgeBot) * (0.5 + max(sa.level, 0.0) * 1.4);

    // Sympathetic resonance haze behind the array.
    col += Palette(0.72) * energy * 0.5;
    col += Palette(0.68) * exp(-abs(uv.y) * 1.6) * 0.025 * (0.4 + max(sa.bass, 0.0) * 1.8);

    col *= smoothstep(1.35, 0.35, abs(uv.y) * 0.55 + abs(uv.x) / max(aspect, 0.001) * 0.5);
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    float4 outCol = float4(col, 1.0);
    outCol.a = WriteAudioMemAlpha(pos.xy, sa, outCol.a);
    return outCol;
}
