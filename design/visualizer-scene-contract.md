# Visualizer Scene Contract — external authoring spec

**Purpose.** This is the interface between visualizer *scenes* (authored externally, e.g.
with Gemini, in a standalone harness) and the *host* (the UWP/Xbox app, authored here).
Scenes written to this contract drop into the app with **no translation step** — the
`.hlsl` file is copied in and registered, nothing rewritten.

Hand this whole file to whoever is authoring scenes. Everything they need is here;
everything they must NOT do is here too.

---

## 0. Context — read first (assumes you know nothing about this project)

**The product.** A background music player for Xbox Series S/X — a Microsoft Store app
(UWP, C#, MIT-licensed) that plays music from USB drives and self-hosted media servers
while a game runs in the foreground. It runs on a **TV, viewed from ten feet away, driven
by a game controller**.

**What scenes are for.** The visualizer is the app's headline feature, not decoration.
The goal is a *library* of many selectable full-screen scenes that react to the music.
Each one should be good enough to be a store screenshot on its own.

**Creative direction:**
- **Genuinely audio-reactive, not decorative motion.** Motion should visibly derive from
  what you're hearing. A scene that looks identical with the audio muted has failed.
- **Aesthetic: glowing, fractal, luminous.** Dark backgrounds, bright emissive structure.
  Depth and bloom over flat 2D shapes.
- **GPU-heavy is acceptable** — this is the showcase feature — but §2's frame budget is
  a hard ceiling, not a suggestion.
- **Ten-foot viewing.** Large, legible structure. Fine high-frequency detail dissolves at
  TV viewing distance and on a compressed HDMI signal. No flashing/strobing.

**Where scenes run.** The app renders them full-screen via Direct3D 11. You are writing
**only** the pixel shaders; the surrounding engine already exists.

### The vertex stage (fixed — you never write one)

The host draws a fullscreen triangle and provides `TEXCOORD0` to your pixel shader.
`uv` is `[0,1]²`, **origin top-left**. Scenes must not declare a vertex shader.

### Color output (harness must match exactly)

Write **final display-ready color**. The host clamps to `[0,1]` and presents to a standard
8-bit BGRA sRGB swap chain with **no additional tonemapping or gamma applied**. The
harness must do the identical thing — a mismatch here mistunes every scene's brightness
the same way an audio-pipeline mismatch mistunes its motion (§4).

### Complete minimal example

`_common.hlsli` — one copy, `#include`d by every scene (see §6):

```hlsl
cbuffer SceneConstants : register(b0)
{
    float2 Resolution;   // render target size in pixels
    float  Time;         // seconds since this scene started (resets on scene change)
    float  DeltaTime;    // seconds since previous frame
    float  Bass;         // [0,1] mean of bands  0..16 (~40-180 Hz)
    float  Mid;          // [0,1] mean of bands 17..41 (~200-1900 Hz)
    float  Treble;       // [0,1] mean of bands 42..63 (~2-15 kHz)
    float  Level;        // [0,1] mean of all 64 bands
    float  Beat;         // [0,1] decaying pulse; RESERVED, always 0 today — see §4
    float  BeatTime;     // seconds since last onset; RESERVED — see §4
    float2 _pad0;        // explicit padding: keeps total size a 16-byte multiple
};

Texture2D<float>  Spectrum      : register(t0);
Texture2D<float4> PreviousFrame : register(t1);
SamplerState      LinearClamp   : register(s0);

// t in [0,1]; 0 = lowest frequency band, 1 = highest.
float SpectrumAt(float t)
{
    return Spectrum.SampleLevel(LinearClamp, float2(saturate(t), 0.5), 0);
}
```

`aurora-fold.hlsl` — a scene file. Every scene starts this way:

```hlsl
#include "_common.hlsli"

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    // Aspect-corrected centered coords.
    float2 p = (uv - 0.5) * float2(Resolution.x / Resolution.y, 1.0);
    float  r = length(p);
    float  a = atan2(p.y, p.x) / 6.2831853 + 0.5;

    // Radial spectrum ring: angle selects a band, band displaces the radius.
    float band = SpectrumAt(a);
    float ring = exp(-40.0 * abs(r - 0.18 - 0.25 * band));

    float3 col = ring * lerp(float3(0.1, 0.4, 1.0), float3(1.0, 0.3, 0.8), band);
    col += 0.35 * Bass * exp(-8.0 * r);           // bass bloom at center

    // Feedback trail (t1 is last frame; black on frame 1).
    float3 prev = PreviousFrame.SampleLevel(LinearClamp, uv, 0).rgb;
    return float4(col + prev * 0.85, 1.0);
}
```

That example is deliberately simple. Real scenes should be considerably more ambitious —
it exists to pin down the interface, not to set the quality bar.

## 1. Division of labour

**Scene author builds:**
- One `.hlsl` pixel shader per scene, conforming to §3.
- A `scenes.json` manifest (§6).
- A standalone desktop **harness** to preview/iterate (§5). Dev-only, never ships.

**Host (this repo) builds — do not attempt these:**
- The WinRT component + `SwapChainPanel`, D3D11 device/swap chain.
- Scene registry, selection UI, auto-cycling, crossfade.
- Feeding `SampleBus`/`SpectrumSource` into the spectrum texture.
- `fxc` build integration and per-console quality tiers.

---

## 2. Hard constraints — violating these makes a scene unshippable

1. **HLSL, Shader Model 5.0, pixel shader only.** No compute shaders in v1. No GLSL —
   a GLSL scene is a rewrite, not a port.
2. **No runtime code generation of any kind.** Xbox retail's code-integrity sandbox
   blocks it. This is the exact reason MilkDrop-family engines were rejected. Shaders are
   compiled by `fxc` at build time in the real app.
3. **No external dependencies.** No texture files, no lookup tables. The one exception:
   the §0 preamble (cbuffer + resource declarations + `SpectrumAt`) should live in a
   single shared `_common.hlsli` that every scene `#include`s, rather than being
   copy-pasted into each file — see §6. That's the only include permitted. Everything
   else is procedural, generated in-shader.
4. **Performance budget: 60 fps at 1920×1080 on Xbox Series S** — i.e. **≤ 16.6 ms/frame**,
   and realistically ≤ 12 ms to leave headroom for the app itself. Series S is ~4 TFLOPs;
   Series X ~12. Practical guidance: raymarch loops ≤ 64 steps, avoid nested dynamic
   loops, prefer `saturate`/MAD-friendly math.
   **Always record frame time in milliseconds, never fps** — ms is the only figure that
   survives being measured on different hardware (see §5.1 — the authoring machine is
   much weaker than a console, so raw fps there means nothing).
5. **Licensing — MIT, and this one is legal, not stylistic.** Original work only.
   **Do not copy, port, translate, or derive from MilkDrop `.milk` presets, `ns-eel2`, or
   `MDropDX12` source** (CC-BY-NC + restrictively-licensed bundled code — incompatible
   with this project's MIT license). Techniques described in general terms
   (render-to-texture feedback, kaleidoscopic folds, bloom) are fine to reimplement from
   first principles. Preset files and engine source are not.

---

## 3. The shader contract

Every scene is a full-screen pixel shader with this exact signature:

```hlsl
float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
```

- `uv` is `[0,1]²`, origin top-left. Supplied by the host's vertex stage (§0).
- Return **final display-ready color**, alpha ignored — see §0's colour-output rule. No
  tonemap or gamma is applied downstream.
- Values outside `[0,1]` are permitted (useful as bloom feeds); the host clamps on
  present.

### Constant buffer — fixed layout, never change it

```hlsl
cbuffer SceneConstants : register(b0)
{
    float2 Resolution;   // render target size in pixels
    float  Time;         // seconds since this scene started (resets on scene change)
    float  DeltaTime;    // seconds since previous frame

    float  Bass;         // [0,1]  mean of bands  0..16  (~40-180 Hz)
    float  Mid;          // [0,1]  mean of bands 17..41  (~200-1900 Hz)
    float  Treble;       // [0,1]  mean of bands 42..63  (~2-15 kHz)
    float  Level;        // [0,1]  mean of all 64 bands

    float  Beat;         // [0,1]  decaying pulse: 1.0 at onset, falls to 0 — RESERVED, see §4
    float  BeatTime;     // seconds since last onset — RESERVED, see §4
    float2 _pad0;        // explicit padding: keeps total size a 16-byte multiple
};
```

This packs into exactly **48 bytes, 3 registers, no implicit compiler padding** —
`{Resolution.x, Resolution.y, Time, DeltaTime}` fills register 0 exactly,
`{Bass, Mid, Treble, Level}` fills register 1, `{Beat, BeatTime, _pad0}` fills register
2. That only holds if fields stay in this exact order — **do not reorder them.**

The harness's C# (or C++) upload struct must match this **byte-for-byte** — a constant
buffer is an untyped blob; a mismatched struct produces silently scrambled values at
runtime, not a compile error, and is easy to misdiagnose later as "the scene looks
glitchy." For a C# harness:

```csharp
[StructLayout(LayoutKind.Sequential)]
struct SceneConstants
{
    public Vector2 Resolution;
    public float Time;
    public float DeltaTime;
    public float Bass;
    public float Mid;
    public float Treble;
    public float Level;
    public float Beat;
    public float BeatTime;
    public Vector2 _pad0;
}
// sizeof(SceneConstants) must equal 48. Assert this at startup.
```

### Resources

| Slot | Contents |
|---|---|
| `t0` | **Spectrum.** 64×1 `R32_FLOAT`. Sample at `float2((band + 0.5)/64.0, 0.5)`. Low frequencies at u=0. |
| `t1` | **Previous frame.** Full-res RGBA. For feedback/trail effects. Black on frame 1 and on scene change. |
| `s0` | Linear sampler, clamp address mode. |

```hlsl
Texture2D<float>  Spectrum     : register(t0);
Texture2D<float4> PreviousFrame : register(t1);
SamplerState      LinearClamp  : register(s0);
```

---

## 4. Audio semantics — match these exactly or scenes mistune on port

The band values are **not** raw FFT output. The host applies this pipeline, and the
harness **must replicate it identically** or a scene tuned in the harness will look wrong
in the app. Constants taken from `XboxMusicPlayer/Visualizer/SpectrumSource.cs`:

- **FFT window:** 2048 samples (~43 ms at 48 kHz).
- **Bands:** 64, **log-spaced** from **40 Hz** to **min(8000 Hz, Nyquist × 0.95)**.
  Band edge *b* = `40 * pow(fHi/40, b/64)`. Each band owns ≥ 1 bin.
- **Magnitude → value:** average magnitude across the band's bins, then
  `db = 20*log10(avg + 1e-9)`, then `value = saturate((db - (-60)) / 60)`.
  So **−60 dB maps to 0.0**, 0 dB maps to 1.0.
- **K-weighting (ITU-R BS.1770):** applied to the mono signal *before* the FFT, so the bands
  inherit perceptual weighting. Coefficients are **derived from the standard's analog design
  parameters per sample rate**, not table-looked-up — verified to reproduce the Recommendation's
  published 48 kHz values to 14 decimal places, and therefore correct at 44.1 kHz too.
- **Spectral tilt:** `+8.4 dB` linearly across the band index (bands are log-spaced, so a
  constant dB/octave). This is **pink-noise display compensation, not perceptual weighting** —
  a distinct job from K-weighting, which contributes a further +9.6 dB of slope across the same
  span. Total ≈ 18 dB, unchanged from before K-weighting existed, but now two-thirds standard.
- **Loudness (ITU-R BS.1770):** momentary (400 ms) and short-term (3 s) LUFS, exposed to scenes
  normalized over −40…0 LUFS, plus `Punch` (momentary above short-term). Section detection runs
  on momentary loudness rather than the band mean.
- **Per-band adaptive normalization:** each band is divided by `pow(max(peak_b, 0.12), 0.6)`,
  where `peak_b` tracks that band's own recent maximum (instant rise, ~7.7 s half-life decay).
- **Upward compression:** one gain across all bands lifting quiet passages toward a 0.40 mean,
  ratio 0.55, capped at 2.6×, **never reducing loud material**, and gated to zero into silence
  so the noise floor is never amplified.
- **Ballistics are program-dependent here:** attack rate scales with the size of the rise —
  `0.30` for a small change ramping to `0.78` for a jump of `0.25`+ in one step — and release
  is `0.085`. A single fixed attack forced a compromise between punch and jitter.
- **Output smoothing stage** (runs *after* ballistics): the mean of an EMA (rate 6) and a
  2.2/sec slew limiter, mixed 25% toward the mean of (raw + EMA rate 1.5). Chosen by Noah from
  `debug-smoothing-lab.hlsl` rather than guessed. Measured: ~500 ms to 90% on a sustained
  change, 57% of sustain jitter removed, a short drum hit reaching ~63% of its peak.
  **This is deliberately heavy** — the stated goal was scenes reacting *predictably*, accepting
  that detail-oriented scenes (string-matrix) lose some character for it.

> ⚠️ **Everything above except the FFT window changed 2026-08-09 and the APP HAS NOT CAUGHT
> UP.** All of it was done in `VisualizerHarness/AudioPipeline.cs` only;
> `XboxMusicPlayer/Visualizer/SpectrumSource.cs` still runs 40 Hz–16 kHz, 0.55/0.10 ballistics,
> no tilt, no normalization, no compression. That is a **direct violation of this section's own
> "must replicate it identically" rule**, taken knowingly:
>
> - **The upper limit dropped 16 kHz → 8 kHz** because the top ~5 bands never moved on real
>   streamed audio (YouTube's codec lowpass sits right there), wasting 8% of the axis every
>   angular scene maps onto. Bands are *respanned*, not trimmed — still 64, now with finer
>   midrange resolution.
> - **Normalization was added** because without it, music's natural spectral rolloff leaves
>   treble bands pinned near the floor, so any scene mapping band index onto an axis renders
>   one end permanently dark. This was a real, reported bug across ~9 scenes.
>
> **Port both into `SpectrumSource` before porting any scene**, or every scene tuned in the
> harness will mistune in the app — precisely the failure this section exists to prevent.
> Strength `0.6` is partial whitening: full division (`1.0`) was tried first and
> over-amplified, reading as brighter *and* twitchier than raw.
- **Ballistics (per band, per frame):** `alpha = (target > current) ? 0.55 : 0.10`;
  `current += alpha * (target - current)`. Fast attack, slow decay — beats hit
  instantly, bars sink rather than strobe.
- **Silence/underrun:** when no fresh audio is available the host keeps the previous
  values and lets decay run. Scenes should degrade gracefully to a calm idle state, not
  freeze or go black.

> **Section-level dynamics (added 2026-08-09).** Six new cbuffer values — `ShelfPos`,
> `ShelfLevel`, `ShelfIndex`, `ShelfAge`, `ShelfJump`, `Headroom` — expose the song's current
> loudness plateau and where the moment sits within it. A decaying 32-bin loudness histogram
> finds the plateaus as its modes; see `VisualizerHarness/ShelfAnalyzer.cs`. **The cbuffer grew
> 48 → 64 bytes** and `float2 _pad0` is gone; `SceneConstants.cs` and `_common.hlsli` are
> byte-matched and must be edited together. Verified: 64 bytes, 16-byte aligned, every field
> at the offset HLSL's packing rules predict.
>
> Deliberately **no tempo or bar tracking**, despite sections tending to fall on 2-bar
> multiples: real-time downbeat detection is a much harder and less reliable problem, and
> nothing here needs it. A bar grid would only quantize transitions — polish on top, not
> foundation underneath. Kept uncoupled on purpose.

> `Beat` / `BeatTime` are host-derived and **not yet implemented** — the app currently
> computes bands only, and onset detection is real DSP work that doesn't exist yet.
> Treat them as reserved and higher-risk. Author scenes primarily against
> `Bass`/`Mid`/`Treble`/`Level`/`Spectrum`; use `Beat` as an accent if wanted, but a
> scene must look correct with `Beat` permanently 0.
>
> `Bass`/`Mid`/`Treble`/`Level` are **also not yet computed by the host today** — they
> don't exist in the app's current code any more than `Beat` does. The difference is
> risk: they're a trivial mean over a slice of `Bands`, so getting host and harness to
> agree is low-risk arithmetic, not undetermined DSP design. The harness must compute
> them by averaging `Bands[0..16]` / `Bands[17..41]` / `Bands[42..63]` / `Bands[0..63]`
> respectively — the exact index ranges above, not just "roughly low/mid/high," since
> the Hz labels are only approximate and the indices are what's authoritative.

---

## 5. Historical harness (retired)

> The standalone harness described below was retired on 2026-08-10. The app now owns the scene
> source at `XboxMusicPlayer/Visualizer/Scenes/` and compiles it at build time. Retain this section as
> the provenance of the original authoring contract; do not recreate the harness unless a new,
> explicitly approved fast-preview workflow is needed.

A standalone Windows desktop app that renders one full-screen D3D11 pixel shader. Not
UWP, not shipped, not ported — throwaway dev infrastructure. See the language
recommendation below before starting; don't default to a raw Win32/C++ app.

Requirements:
1. Loads every `.hlsl` in a `scenes/` folder; **hot-reloads on file change** — this is
   the single biggest iteration-speed factor, don't skip it.
2. Compiles shaders **at runtime via `D3DCompile`** (legal here precisely because the
   harness never ships; the real app uses `fxc` at build time on identical source).
3. **WASAPI loopback capture** so whatever is playing on the PC drives the visuals —
   far better for judging a scene than a synthetic tone.
4. Implements §4's pipeline **exactly**, and exposes the same `b0`/`t0`/`t1`/`s0` as §3.
5. Keys: next/prev scene, pause time, toggle 1080p/720p, on-screen fps + frame-ms.
6. Displays frame time prominently — the Series S budget in §2 is the design constraint,
   and it's easy to author past it without noticing.

**Language — prefer C#, not C++.** Use **C# + [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows)**
(NuGet D3D11 bindings, exposes `D3DCompile` for hot-reload) on the .NET SDK. Rationale:
the project owner works primarily in C#, and this needs only `dotnet` — **no Visual Studio
C++ desktop workload install**, which is otherwise a real setup hurdle before a single
shader can be seen. A C++ Win32 harness is acceptable if strongly preferred, but it must
come with **exact, step-by-step build setup instructions** (workload/component names,
project or CMake file, build command), because getting the harness to build at all is the
first blocker in this whole loop.

The harness is throwaway infrastructure; **the `.hlsl` files are the deliverable.** Its
language has zero effect on portability — only the HLSL crosses over.

### 5.1 Measuring performance without console hardware

The authoring machine is **substantially weaker than an Xbox** — an integrated GPU, and
possibly a virtual machine. This breaks naive performance judgement, so:

1. **Report the adapter.** The harness must print the D3D11 adapter description and
   feature level on startup, and say clearly whether it is a **software adapter
   (WARP / "Microsoft Basic Render Driver")**. If it is, GPU timings are meaningless and
   complex scenes may run at single-digit fps regardless of quality — this must be
   established before anyone tunes anything.
2. **Test at reduced resolution.** Add 1080p / 720p / 540p toggles. A modern integrated
   GPU is roughly **¼ to ½ of a Series S**, so a scene holding ~12 ms at **720p** on the
   iGPU is a plausible 1080p/60 candidate on Series S. Treat that as a rough screen, not
   a verdict.
3. **Record raw numbers, not conclusions.** In `scenes.json` `notes`, write the measured
   ms, the resolution, and the exact adapter string — e.g.
   `"7.8ms @720p, Intel Iris Xe"`. That lets the real tier be assigned later from data
   instead of re-measuring from scratch.
4. **`tier` is provisional until console measurement.** Author deliberately across the
   cost range (some cheap, some expensive) and mark best guesses — final
   `both` / `seriesX` assignment happens on real hardware, host-side. Do not discard a
   scene for being slow on an iGPU; annotate it and move on.

---

## 6. Deliverable format

```
scenes/
  _common.hlsli       <- the §3 preamble, exactly once, #included by every scene below
  aurora-fold.hlsl
  fractal-bloom.hlsl
  ...
  scenes.json
```

```json
{
  "scenes": [
    {
      "id": "aurora-fold",
      "file": "aurora-fold.hlsl",
      "displayName": "Aurora Fold",
      "tier": "both",
      "notes": "heavy bloom; ~3.1ms @1080p on GTX 1660"
    }
  ]
}
```

- `id` — stable, kebab-case, becomes the registry key. Never reuse or rename.
- `tier` — `"both"` | `"seriesX"` (too heavy for Series S at 1080p).
- `notes` — measured frame time and the GPU it was measured on. Include this; it's what
  decides tiering.

---

## 7. Porting checklist (host side, for reference)

When scenes come back, porting is:
1. Copy `_common.hlsli` into the visualizer component's shader folder **once**.
2. Copy each `.hlsl` into the same folder.
3. Add each to the `fxc` build item group (`ps_5_0`).
4. Register `id` → compiled bytecode in the scene registry.
5. Verify Release/.NET Native build, then measure on real hardware.

No shader source edits should be required. **If a port needs the shader rewritten, this
contract was violated — fix the contract, not the scene**, so the next batch doesn't hit
the same thing.

---

## 8. Open items to resolve before a large batch

Author **2–3 scenes first**, port them end-to-end, and confirm the round trip before
committing to volume. Cheap now, expensive after twenty scenes:

- `Beat`/`BeatTime` onset detection isn't built yet (§4).
- 64 bands is a deliberate change from the bar visualizer's 48 (power-of-two, texture
  friendly). `SpectrumSource` takes band count as a constructor arg, so this is a
  one-line host change — but it must be made, and the harness must use 64.
- Feedback buffer (`t1`) format/precision may need to become `R16G16B16A16_FLOAT` if
  trails band badly at 8-bit. Flag it if you see banding.
