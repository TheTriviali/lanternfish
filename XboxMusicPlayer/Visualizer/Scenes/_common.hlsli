cbuffer SceneConstants : register(b0)
{
    float2 Resolution;
    float  Time;
    float  DeltaTime;
    float  Bass;
    float  Mid;
    float  Treble;
    float  Level;
    float  Beat;
    float  BeatTime;

    // Section-level dynamics - see ShelfAnalyzer.cs. Byte-matched against SceneConstants.cs;
    // edit the two together or values scramble silently.
    float  ShelfPos;     // [0,1] where the moment sits WITHIN the current loudness shelf
    float  ShelfLevel;   // [0,1] loudness of the shelf itself
    float  ShelfIndex;   // [0,1] 0 = quietest section this song uses, 1 = loudest
    float  ShelfAge;     // seconds since the section changed (unbounded)
    float  ShelfJump;    // signed size of the last change, decaying to 0 - an event pulse
    float  Headroom;     // [0,1] distance up to the next shelf; 0 when already on the loudest

    // ITU-R BS.1770 loudness - a standards-based PERCEPTUAL measure, unlike Level (which is
    // the mean of our own band envelopes). Prefer these when you want "how loud does this
    // sound"; prefer Level/Bass/Mid/Treble when you want spectral energy.
    float  LoudnessMomentary; // [0,1] 400ms window, mapped over -40..0 LUFS
    float  LoudnessShort;     // [0,1] 3s window, same mapping
    float  Punch;             // [0,1] how far momentary sits above short-term - a transient
    float  _pad1;
};

Texture2D<float>  Spectrum      : register(t0);
Texture2D<float4> PreviousFrame : register(t1);
SamplerState      LinearClamp   : register(s0);

// t in [0,1]; 0 = lowest frequency band, 1 = highest.
float SpectrumAt(float t)
{
    return Spectrum.SampleLevel(LinearClamp, float2(saturate(t), 0.5), 0);
}

// GLSL-style mod: result always takes the sign of y, unlike HLSL's fmod (which takes the
// sign of x and goes negative for negative x). Use this for any domain repetition/fold -
// see scenes/CLAUDE.md's "mod / fmod trap" for what fmod does wrong here.
float ModPositive(float x, float y)
{
    return x - y * floor(x / y);
}

// ---- Optional temporal audio smoothing -----------------------------------------------
// AudioPipeline's envelope (fast 0.55 attack, slow 0.10 release) is tuned for percussive
// scenes; some flowing/ambient scenes read as jumpy on it. A scene that wants gentler
// response can keep its own exponential moving average across frames by round-tripping
// through PreviousFrame's ALPHA channel (never displayed) at four fixed reference texels.
// Because this blends toward the raw value rather than summing it, the feedback gain is
// inherently < 1 - it converges, it cannot bloom the way an additive term would.
//
// Usage: call SmoothAudio(dt, rate) once near the top of main() (rate ~2-6; lower = more
// smoothing), use the returned fields instead of raw Bass/Mid/Treble/Level for anything
// that should not snap, then OR the memory back into your output alpha at the very end:
//     col.a = WriteAudioMemAlpha(pos.xy, smoothed, col.a);
// Every pixel other than the four reference texels just passes its own alpha through
// unchanged, so this has zero visual effect beyond the smoothing itself.
static const int2 kAudioMemBass   = int2(2, 2);
static const int2 kAudioMemMid    = int2(6, 2);
static const int2 kAudioMemTreble = int2(10, 2);
static const int2 kAudioMemLevel  = int2(14, 2);

float ReadAudioMem(int2 texel)
{
    return PreviousFrame.Load(int3(texel, 0)).a;
}

struct SmoothedAudio
{
    float bass;
    float mid;
    float treble;
    float level;
};

SmoothedAudio SmoothAudio(float dt, float rate)
{
    float k = saturate(dt * rate);
    SmoothedAudio s;
    s.bass   = lerp(ReadAudioMem(kAudioMemBass),   Bass,   k);
    s.mid    = lerp(ReadAudioMem(kAudioMemMid),    Mid,    k);
    s.treble = lerp(ReadAudioMem(kAudioMemTreble), Treble, k);
    s.level  = lerp(ReadAudioMem(kAudioMemLevel),  Level,  k);
    return s;
}

float WriteAudioMemAlpha(float2 pixelCoord, SmoothedAudio s, float passthroughAlpha)
{
    int2 px = (int2)pixelCoord;
    if (all(px == kAudioMemBass))   return s.bass;
    if (all(px == kAudioMemMid))    return s.mid;
    if (all(px == kAudioMemTreble)) return s.treble;
    if (all(px == kAudioMemLevel))  return s.level;
    return passthroughAlpha;
}