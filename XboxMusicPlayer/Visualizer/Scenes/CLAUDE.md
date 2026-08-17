# Visualizer scene authoring — read this before writing any shader

You are writing **HLSL pixel shaders** for the visualizer in *Triviali's Xbox Music Player*,
a Microsoft Store music player for Xbox Series S/X. Each shader is one full-screen
"scene" that reacts to the music playing.

**If you also loaded a `CLAUDE.md` from the repository root** — that one is about the UWP
music-player app (XAML, .NET Native, C#). **None of it applies here.** This folder is a
separate world: plain HLSL files, compiled by `fxc` at build time and rendered by the app's
native D3D11 renderer on the Player page. Follow *this* file only.

Your output is **`.hlsl` files in this folder**. Nothing else. You never write C#, never
modify the renderer, never write a vertex shader.

**Companion docs:**
[`docs/shader-authoring-packet.md`](../../../docs/shader-authoring-packet.md) covers what this
file deliberately doesn't — **which operating mode you are in** (author-only vs. integrated —
read that first, it changes your definition of done), the build/packaging/discovery chain (fxc,
`.cso` packaging, `scenes.json`, id permanence), the shipped renderer's actual behaviors, the
lessons digested from `docs/`, and the entropic ideation procedure for inventing new scenes.
[`docs/visualizer-scene-manifest.md`](../../../docs/visualizer-scene-manifest.md) lists all 74
existing scenes by structure family, and writes out the retired template that half this folder
still is. Read both when authoring new scenes, not just editing existing ones.

---

## ⚠️ The single biggest mistake: writing GLSL instead of HLSL

Almost every shader example on the internet (Shadertoy, GLSL Sandbox, most tutorials) is
**GLSL**. This project is **HLSL**. They look deceptively similar and translate badly.
A GLSL scene is a rewrite, not a port — it cannot be used.

Before you write a line, internalize these:

| GLSL (wrong here) | HLSL (correct) |
|---|---|
| `vec2` / `vec3` / `vec4` | `float2` / `float3` / `float4` |
| `mat2` / `mat3` | `float2x2` / `float3x3` |
| `fract(x)` | `frac(x)` |
| `mix(a,b,t)` | `lerp(a,b,t)` |
| `mod(x,y)` | ⚠️ **see the trap below** |
| `texture(s, uv)` | `Tex.Sample(LinearClamp, uv)` |
| `iTime`, `iResolution` | `Time`, `Resolution` |
| `fragCoord` (pixels, **bottom**-left origin) | `uv` (0-1, **top**-left origin) |
| `void mainImage(out vec4 o, in vec2 c)` | `float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target` |
| `a * b` for matrix multiply | `mul(a, b)` |
| `atan(y,x)` | `atan2(y,x)` |
| `inversesqrt` | `rsqrt` |
| `dFdx` / `dFdy` | `ddx` / `ddy` |

### ⚠️ The `mod` / `fmod` trap — this one silently corrupts art

GLSL's `mod(x,y)` and HLSL's `fmod(x,y)` **are not the same function.**
- GLSL `mod` = `x - y*floor(x/y)` → result always has the **sign of y** (positive for
  positive `y`, even when `x` is negative).
- HLSL `fmod` truncates toward zero → result takes the **sign of x** (negative when `x`
  is negative).

Domain repetition (`mod(p, 2.0) - 1.0`, the basis of most tiled/kaleidoscopic fractals)
therefore **breaks on the left/bottom half of the screen** if you use `fmod`. It looks
like a seam, mirror glitch, or a hard discontinuity through the center.

If you want GLSL-style behaviour, write it explicitly:

```hlsl
float ModPositive(float x, float y) { return x - y * floor(x / y); }
```

Use that for domain repetition. Reserve `fmod` for cases where you actually want
truncation.

### Top-left origin

`uv.y = 0` is the **top** of the screen. Shadertoy is bottom-left. Anything you adapt
from a GLSL reference has y flipped — "up" is `-y` here.

---

## The exact shader contract

Every scene file is exactly this shape:

```hlsl
#include "_common.hlsli"

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    // ... your scene ...
    return float4(col, 1.0);
}
```

- **Shader Model 5.0, pixel shader only.** No compute shaders. No vertex shader.
- `uv` is `[0,1]²`, origin top-left.
- `pos.xy` is the pixel coordinate (only needed for `WriteAudioMemAlpha`, below).
- Return **final display-ready colour**. No tonemapping or gamma is applied afterwards —
  what you return is what appears. Values outside `[0,1]` are allowed (they're clamped on
  present), so overbright values are fine as a glow feed.
- `#include "_common.hlsli"` is the **only** include permitted. No texture files, no
  lookup tables, no external assets of any kind. Everything is procedural.

### What `_common.hlsli` gives you (do not redeclare or modify it)

```hlsl
cbuffer SceneConstants : register(b0)
{
    float2 Resolution;   // render target size in pixels
    float  Time;         // seconds (see caveat below)
    float  DeltaTime;    // seconds since previous frame
    float  Bass;         // [0,1] mean of bands  0..16 (~40-180 Hz)
    float  Mid;          // [0,1] mean of bands 17..41 (~200-1900 Hz)
    float  Treble;       // [0,1] mean of bands 42..63 (~2-15 kHz)
    float  Level;        // [0,1] mean of all 64 bands
    float  Beat;         // RESERVED — always 0 today, see below
    float  BeatTime;     // RESERVED — always 0 today

    float  ShelfPos;     // section-level dynamics — see "the shelf signals" below
    float  ShelfLevel;
    float  ShelfIndex;
    float  ShelfAge;
    float  ShelfJump;
    float  Headroom;

    float  LoudnessMomentary;  // ITU-R BS.1770 loudness — see "Loudness" below
    float  LoudnessShort;
    float  Punch;              // [0,1] transient — use this, NOT a hand-rolled onset
    float  _pad1;
};

Texture2D<float>  Spectrum      : register(t0);  // 64x1, low freq at u=0
Texture2D<float4> PreviousFrame : register(t1);  // last frame, for feedback/trails
SamplerState      LinearClamp   : register(s0);

float SpectrumAt(float t);   // t in [0,1]; 0 = lowest band, 1 = highest
```

**Never reorder or extend the cbuffer.** It's byte-matched against a C# struct; a
mismatch produces silently scrambled values, not a compile error.

### Audio values — what they actually mean

They are *not* raw FFT output. Already applied for you:
- 64 log-spaced bands, **40 Hz → 8 kHz** (was 16 kHz until 2026-08-09 — the top bands never
  moved, because streamed audio's codec lowpass sits right there. The bands were *respanned*,
  not trimmed, so there are still 64 and the midrange got finer).
- dB-mapped: **−60 dB → 0.0**, 0 dB → 1.0. So quiet passages sit low but nonzero.
- **Per-band adaptive normalization**, added 2026-08-09: each band is scaled against its own
  recent loudness rather than one shared floor. Without it, music's natural rolloff left the
  treble bands pinned near zero, so any scene that mapped band index onto an axis (angle, x,
  radius) had one end permanently dark. **What this means for you:** `SpectrumAt(t)` is now
  usefully alive across the whole `t` range, so mapping the spectrum around a circle or across
  the screen actually works. It also means the spectrum is somewhat flatter than a normal EQ —
  a quiet band and a loud band read closer together than they physically are, by design.
- **Spectral tilt**, added 2026-08-09: the highs get a fixed ~2.4 dB/octave lift, because
  music's own spectrum slopes downward and a flat analyzer therefore always shows bass as
  dominant and treble as nearly absent. With this, `Bass`/`Mid`/`Treble` are roughly
  comparable in magnitude, so binding three different visual elements to them actually gives
  three visibly active elements.
- **Upward compression**, added 2026-08-09: quiet passages get a gentle overall boost (never
  more than 2.6×, and loud material is never reduced), gated off into true silence. A quiet
  intro will fill the screen rather than looking broken — but it still won't look identical
  to the chorus, which is deliberate.
- **Ballistics: program-dependent attack, slow release (0.085).** The attack rate scales with
  how big the jump is — gentle (0.30) for small changes, snappy (0.78) for a real transient.
- **Output smoothing**, added 2026-08-09 and deliberately heavy: after the ballistics, the
  signal passes through a blend of an EMA and a slew limiter. It takes ~500 ms to reach 90% of
  a sustained change and removes about 57% of the jitter on a sustained note.

  **What this means for you, and it is important:** the signal you receive is now *smooth and
  predictable rather than detailed*. That was a deliberate product call — scenes reacting
  predictably was judged worth more than scenes reacting precisely. So:
  - Do **not** add your own smoothing on top for ordinary motion. It is already smoothed, and
    `SmoothAudio()` on top of this will feel sluggish. Reserve `SmoothAudio` for things that
    should drift over many seconds.
  - If a scene needs genuine detail or snap (a fast strobe of individual bands, a scope-like
    readout), be aware you cannot get it back from `Bass`/`Mid`/`Treble` — the information is
    filtered out upstream. Say so rather than fighting it.
- On silence the values decay to calm — **your scene must look good at rest**, not go
  black or freeze.

**A beat/onset signal, since `Beat` is always 0: use the cbuffer's `Punch`.** It is a
standards-based transient measure (BS.1770 momentary sitting above short-term), `[0,1]`, already
computed, and it needs no setup at all.

⚠ **The older hand-rolled recipe is deprecated.** Before `Punch` existed, scenes derived an onset
as `saturate((Bass - SmoothAudio(dt, 3.5).bass) * 3.0)` — see `cymatic-fold-nebula.hlsl`, which
still uses it. Don't copy that into a new scene: it costs a `SmoothAudio` round-trip you otherwise
wouldn't need, and if you forget the mandatory `WriteAudioMemAlpha` line at the end of `main` it
degrades **silently** into `Bass * 3.0` forever, with no compile error and no visible symptom
other than a scene that doesn't react.

### Loudness — `LoudnessMomentary`, `LoudnessShort`, `Punch` (added 2026-08-09)

`Level` is the mean of *our* band envelopes. These three are **ITU-R BS.1770 loudness** — the
same standard broadcast and streaming use — measured through a K-weighting filter that models
what the ear is actually sensitive to. Both are useful, for different questions:

- **"How loud does this sound?"** → `LoudnessMomentary` (400 ms) or `LoudnessShort` (3 s).
- **"How much energy is in this frequency range?"** → `Level` / `Bass` / `Mid` / `Treble`.
- **`Punch`** = how far momentary sits above short-term, `[0,1]`. A cheap, well-founded
  transient signal: high when this instant is louder than the last few seconds.

Both are normalized `[0,1]` over −40…0 LUFS. K-weighting is applied *before* the FFT, so the
spectrum bands already carry it — you don't need to compensate for it yourself.

### Section-level dynamics — the shelf signals (added 2026-08-09)

Songs sit on a loudness plateau for a section, then step to a new one at a drop or a
breakdown. The pipeline now detects those plateaus ("shelves") and exposes where the current
moment sits relative to the one you're on. **These are often better drivers than raw
`Bass`/`Level`**, because they're *relative to the section* rather than absolute:

| value | meaning |
|---|---|
| `ShelfPos` | `[0,1]` position within the current shelf — **the expressive one** |
| `ShelfLevel` | `[0,1]` loudness of the shelf itself |
| `ShelfIndex` | `[0,1]` 0 = quietest section this song uses, 1 = loudest |
| `ShelfAge` | seconds since the section changed (unbounded) |
| `ShelfJump` | signed size of the last change, decaying to 0 — an event pulse |
| `Headroom` | `[0,1]` distance up to the next shelf; 0 on the loudest |

**Why `ShelfPos` beats `Level` for most purposes:** a scene driven by `Level` is dull in a
quiet verse and saturated in a loud chorus. `ShelfPos` uses its full range in both, because
the reference moves with the music. A quiet intro can still be visually rich.

**Good pairings**: `ShelfIndex` for things that should differ between verse and chorus
(palette, density, how many elements exist); `ShelfAge` to build something slowly across a
section that resets at the boundary; `Headroom` falling toward 0 to anticipate a drop *before*
it lands; `ShelfJump` to trigger a one-off flourish.

⚠️ **`ShelfJump` is a confirmation, not a trigger.** It fires ~0.7–1.5 s *after* the boundary,
because confirming a section change requires watching the level hold at its new plateau. Do
not build a hit-synchronised effect on it — it will feel late. For instant response use the
ordinary audio values; use `ShelfJump` for something that can arrive slightly after, like
changing a palette or releasing a wave.

⚠️ Detection needs a few seconds of audio to learn anything. Before it has, `ShelfPos` falls
back to plain `Level`, so scenes stay alive rather than frozen — but don't assume shelves are
meaningful in the first moments after a track starts. Shelves are also *forgotten* after ~25 s,
so `ShelfIndex` means "relative to what this song has done recently", not to the whole track.

`debug-shelves.hlsl` shows all of this against live music — the gold trace should look like a
staircase, not a wobble.

**`Beat` and `BeatTime` are always 0 right now.** Onset detection isn't built yet. You may
use `Beat` as an optional accent, but the scene must look correct and complete with
`Beat == 0` permanently. Do not build the composition around it.

### Optional: `SmoothAudio` for flowing scenes

The default ballistics are percussive-tuned. Ambient/flowing scenes can read as jumpy on
them. If you want gentler response:

```hlsl
SmoothedAudio s = SmoothAudio(DeltaTime, 4.0);   // rate ~2-6; lower = smoother
// ... use s.bass / s.mid / s.treble / s.level instead of Bass/Mid/Treble/Level ...
float4 col = float4(rgb, 1.0);
col.a = WriteAudioMemAlpha(pos.xy, s, col.a);    // REQUIRED if you called SmoothAudio
return col;
```

Use this API **exactly as written** — call `SmoothAudio` near the top, `WriteAudioMemAlpha`
at the very end. Its internals are planned to change; the *API* is guaranteed stable, so
code written this way keeps working. Do not hand-roll your own version of this.

**⚠️ Corollary: the alpha channel of `PreviousFrame` is reserved.** Never use alpha to
store your own simulation state. A scene once did (a cellular automaton) and produced a
full-screen white flash on every scene switch. Use RGB for feedback; alpha is not yours.

---

## Hard rules — a scene violating any of these can't ship

1. **Performance: ≤ 12 ms/frame at 1920×1080 on Xbox Series S** (16.6 ms is 60fps; 12
   leaves headroom for the music player itself).
   - **Raymarch loops ≤ 64 steps.** This is the single most common budget killer.
   - Avoid nested dynamic loops. Prefer `saturate` and multiply-add-friendly math.
   - **Always report cost in milliseconds, never fps.** ms is the only figure that means
     anything across different hardware.
2. **Loop counts must be compile-time constants.** Never scale a loop bound, iteration
   count, or branch depth by `Bass`/`Level`/any audio value. The GPU cost must be
   identical whether the music is loud, quiet, or muted — otherwise the frame rate
   fluctuates with the song, which reads as stuttering.
3. **Original work only (this one is legal, not stylistic).** The project is MIT-licensed.
   **Never** copy, port, translate, or derive from MilkDrop `.milk` presets, `ns-eel2`, or
   `MDropDX12` source — they're license-incompatible. Techniques described generally
   (feedback trails, kaleidoscopic folds, bloom, raymarched SDFs) are fine to implement
   from first principles. Preset files and engine source are not.
4. **No runtime code generation** of any kind (Xbox blocks it). You're writing static
   HLSL, so this is automatic — just never propose a system that builds shader source at
   runtime.
5. **No strobing or rapid full-screen flashing.** This is a photosensitivity/comfort
   issue on a large TV, not an aesthetic preference.

---

## Creative direction

- **Genuinely audio-reactive, not decorative motion.** The test: *if the scene looks
  basically the same with the audio muted, it has failed.* Motion should visibly derive
  from what you're hearing. Bind different visual elements to different signals — bloom on
  bass, detail/sparkle on treble, hue drift on mid — rather than scaling everything
  uniformly by `Level`, which reads as "twitching" rather than "listening."
- **Aesthetic: glowing, fractal, luminous.** Dark backgrounds, bright emissive structure,
  depth and bloom over flat 2D shapes.
- **Ten-foot viewing on a TV.** Large, legible structure. Fine high-frequency detail
  dissolves at distance and over a compressed HDMI signal — it costs GPU time and delivers
  nothing. Think bold, not intricate.
- **GPU-heavy is acceptable** — this is the app's showcase feature — but the frame budget
  above is a ceiling, not a suggestion.
- Each scene should be good enough to be a store screenshot on its own.

---

## Bugs this project has actually hit — don't repeat them

These are real, from a shader-math sweep of the existing library. All produced the same
symptom: **a sudden full-screen white/bright wash that overwhelms the scene.**

1. **Degenerate parameter combinations.** A scene picked two random integers `n` and `m`
   from overlapping ranges to build a standing-wave pattern. When `n == m`, the field is
   algebraically zero *everywhere*, turning a thin glowing curve into a full-screen blowout
   at max brightness. It happened on roughly 1 roll in 5.
   → **When you pick random/varying parameters, check the degenerate cases by hand.** Ask:
   is there a combination where my denominator vanishes, my pattern collapses, or a
   difference-of-two-terms becomes identically zero?
2. **Feedback gain ≥ 1.** `PreviousFrame` trails must converge, not accumulate:
   `col + prev * 0.85` is safe; `col + prev * 1.02` blooms to white over a few seconds and
   never recovers. Keep the multiplier **< 1**, always.
3. **Division without a guard.** `1.0 / d` where `d` can reach 0 produces `inf`, which
   spreads through subsequent math and lands as a white pixel or a NaN hole. Use
   `1.0 / max(d, 1e-4)` or an `exp(-k*d)` falloff instead — the latter is usually both
   safer and prettier.
4. **`Time` does not reset on scene change** — by design, in the shipped renderer. It is seconds
   since the presenter started, monotonic across every switch, so anything keyed to "seconds
   since this scene started" begins at an arbitrary phase. Don't design an intro animation that
   only looks right from `t=0`. (Your first frames are also blended through a 0.6 s crossfade
   from the outgoing scene — see the packet's "Render" section.)

---

## Historical workflow — retired harness

> **Do not follow the instructions below as an active workflow.** The standalone
> `VisualizerHarness` was retired on 2026-08-10 and stays retired. The retained HLSL source is
> compiled by `XboxMusicPlayer.csproj`; author or modify a scene here, build the UWP app, and
> validate it through the Player on the dev box and ultimately on Xbox hardware. This section is
> preserved only as historical evidence for previous scene-audit findings.
>
> ⚠ **There IS a live PC preview again, and it is not this one.** `VisualizerDesktop/` (added
> 2026-08-16, confirmed permanent 2026-08-17) hot-reloads a single `.hlsl` against real loopback
> audio and shares the app's actual DSP sources. **None of the key bindings, device-picker steps,
> or run instructions below apply to it** — see its own `README.md`, and the root
> `CLAUDE.md` section "Visualizer scene source, and the two PC preview tools" for what it can and
> cannot verify. In particular it presents **uncapped**, so the 60fps-cap warning further down
> this section is not merely historical: it is a live hazard in the new tool too.

**Run `VisualizerHarness.exe`** (it sits in the folder just above this one). If you have
the full source repo instead of the prebuilt exe, `dotnet run` from that folder does the
same thing.

### First: pick the right audio device

On startup it prints a numbered list of audio devices and waits for you to **type a number
and press Enter** in the console window. This uses "loopback" capture, meaning it listens
to whatever is *coming out of* a device.

**Pick the device you actually hear music through** — normally your speakers or
headphones. If you pick the wrong one the visuals will simply never react, with no error
message, which is a confusing way to lose an hour. If nothing reacts, restart and pick a
different device.

### Then

- It renders whatever `.hlsl` files are in this `scenes/` folder.
- **It hot-reloads on save** — edit a file, save, the window updates immediately. This is
  the main iteration loop; keep it running while you work.
- **New `.hlsl` files are picked up without restarting** — create one, then press → to
  cycle to it.
- Put on **real music from any app** — far better for judging a scene than silence.
- Keys: **← / → / Space** = change scene, **R** = cycle 1080p/720p/540p, **P** = pause time,
  **F** = toggle the 60fps cap.
- ⚠ **The 60fps cap is ON by default and you should judge scenes with it ON.** Before it
  existed the harness ran at 1500-2000fps, and that silently corrupted part of a real scene
  audit - several scenes were marked "too fast" when the framerate, not the art, was the
  problem. Anything a scene does **per frame** rather than per second changes character with
  framerate: `PreviousFrame` trail decay (a 0.9 multiplier is a ~7-frame half-life, i.e. 110ms
  at 60fps but 3ms at 2000fps, so trails just vanish) and `SmoothAudio`'s smoothing both do.
  Time-driven motion is framerate-independent and was never affected. Uncap with **F** only
  for a deliberate stress read - the title bar always says which mode you're in.
- The title bar shows **GPU ms** — that's the number that matters, not fps.
- A shader compile error prints to the console as `[SHADER ERROR]` and the previous
  version keeps rendering, so a typo never black-screens the window.
- Windows may show a blue **"Windows protected your PC"** box the first time (the exe
  isn't code-signed). Click **More info → Run anyway**.

### Judging performance honestly

The authoring PC is not an Xbox. Check the **adapter name the harness prints on startup**:
- If it says **WARP** or **"Microsoft Basic Render Driver"** or a VM adapter like
  **"VMware SVGA 3D"**, GPU timings are meaningless — everything will be slow regardless
  of quality. Don't tune against those numbers.
- On a real GPU: a typical laptop integrated GPU is roughly ¼–½ of a Series S. A scene
  holding **~12 ms at 720p** on an integrated GPU is a plausible 1080p/60 candidate on
  Series S. Treat that as a rough screen, not a verdict.
- **Record raw numbers, not conclusions**: `"7.8ms @720p, Intel Iris Xe"`.

---

## Deliverable checklist — verify before calling a scene done

- [ ] File is `kebab-case.hlsl` in this folder, and the name is unique.
- [ ] Starts with `#include "_common.hlsli"` and has the exact `main` signature.
- [ ] **Zero GLSL leftovers** — no `vec`/`mix`/`fract`/`iTime`/`fragCoord`; re-check `mod`.
- [ ] Every loop bound is a compile-time constant, and raymarch loops are ≤ 64 steps.
- [ ] Any feedback multiplier is < 1; no unguarded divisions.
- [ ] Looks *different* with music playing vs. muted — and still looks good at rest.
- [ ] No strobing/rapid full-screen flashing.
- [ ] Not the retired template — state your structure family and check it against
      [`docs/visualizer-scene-manifest.md`](../../../docs/visualizer-scene-manifest.md).
- [ ] Measured GPU ms recorded, with the resolution and the adapter name — **only if you actually
      measured.** In author-only mode you did not; write `"unmeasured"` and never a guessed number.
- [ ] Added an entry to `scenes.json`:

```json
{
  "id": "your-scene-name",
  "file": "your-scene-name.hlsl",
  "displayName": "Your Scene Name",
  "tier": "both",
  "notes": "7.8ms @720p, Intel Iris Xe"
}
```

`id` is permanent (it becomes a saved registry key) — pick it deliberately, never rename
it later. `tier` is `"both"` or `"seriesX"` (too heavy for Series S); it's a provisional
guess until someone measures on a real console, so don't agonize over it.

---

## Working style

- **In a hands-on session: start with 2–3 scenes and get them reviewed before authoring a
  batch.** Cheap to correct now, expensive after twenty files. ⚠ **This does not apply in
  author-only batch mode** (packet §0.5) — there, review happens once over the whole batch, so
  deliver your one scene and don't ask for notes mid-run.
- Prefer one bold, well-tuned idea per scene over five effects layered into mud.
- **One scene per session.** Asking one context for several scenes makes the later ones
  regress toward the earlier ones; that self-conditioning is a bigger uniqueness risk than
  anything in the contract.
- When adapting a technique you know from a GLSL reference, **translate deliberately** —
  walk the conversion table above line by line rather than eyeballing it. That's where
  almost every bug in this pipeline comes from.
