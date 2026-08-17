# Visualizer harness & scene library — dev log

> Extracted from HANDOFF.md 2026-08-08 during a doc-sprawl cleanup pass. This whole
> thread is explicitly parallel to the main app's work (Noah: it "does not block or
> interact" with the app) — see CLAUDE.md's "VisualizerHarness — a different stack,
> different rules" section for the standing rules (net10.0 WinForms/CoreCLR, throwaway
> dev infra, never ships). This file is that thread's own running log, kept separate so
> it stops crowding HANDOFF.md's "what's happening right now for the app" purpose. Read
> this when picking up harness/scene work specifically; otherwise HANDOFF.md's short
> pointer is enough.

## Harness dropped in, contract-reviewed, measurement fixed (2026-08-07)

Noah dropped `XboxMusicPlayer/VisualizerHarness/` into the repo: a standalone WinForms +
D3D11 dev harness (Vortice.Windows), authored externally (Gemini), plus **32 `.hlsl`
scenes** against `design/visualizer-scene-contract.md`. This is §5's throwaway dev infra
— never ships — the `.hlsl` files under `scenes/` are the actual deliverable. Does not
touch or block any main-app work — this was a parallel thread from day one.

### Contract-compliance sweep (review only at the time, since partly fixed — see below)

- **Audio pipeline matches the contract exactly** — band spacing, the −60dB floor, the
  0.55/0.10 ballistics, and all four Bass/Mid/Treble/Level index ranges all line up
  against §4. This was the highest-risk part to get wrong and it's right.
- **One real mistune-on-port risk, since FIXED (see below)**: `AudioPipeline.cs` ran the
  FFT on non-overlapping 2048-sample blocks (~23 updates/sec), but the contract's
  ballistics are specified *per frame* (~60Hz). Same constants, different update rate.
- **`SmoothAudio`/`WriteAudioMemAlpha` in `_common.hlsli`** (16 of 32 scenes depend on
  it): stashes a slow-smoothed audio envelope in four fixed texels of `PreviousFrame`'s
  alpha channel, round-tripped frame to frame. Not in the contract. Real problem it's
  solving (the 0.55/0.10 ballistics are percussive-tuned; flowing scenes read as jumpy on
  them) — real costs to this particular fix: makes `t1` load-bearing for 16 scenes that
  don't otherwise use feedback, will corrupt on any future crossfade (§1 promises the
  host will build one), and 8-bit alpha quantizes the memory (~3% steps at the common
  `rate=4.0`). Better fix, not yet done: move slow envelopes into the constant buffer
  host-side (e.g. register 3 = `{BassSlow, MidSlow, TrebleSlow, LevelSlow}`), keep
  `SmoothAudio(dt, rate)` as the scene-facing API so no scene needs editing, reimplement
  its body to blend the host's fast/slow envelopes. Cheapest to do now, before more
  scenes are authored against the current hack. **Still open.**
- **9 scenes exceed the ≤64-step raymarch guidance** (§2.4, corrected count — see below):
  `gems-journey-2` (130), `serpent-tunnel` (110), `gems-journey-1`/`hypercube-grid`/
  `psychedelic-magma`/`wormhole-portal`/`haiku-ribbon-storm`/`dna-helix` (100),
  `haiku-the-object` (90). Real numbers now available — see the measurement-fix section.
- **`scenes.json` covers 3 of 32 files**, every `notes` field still `"TBD ms @1080p on
  TBD GPU"` as of this writing, and one entry points at `cymatic-fold.hlsl`, which
  doesn't exist (the real files are `cymatic-fold-nebula.hlsl`/`cymatic-fold-radiant.hlsl`).
  Needs a real pass now that real ms numbers exist (unblocked, not yet done).
  **UPDATE 2026-08-08**: the dangling `cymatic-fold` entry has been deleted from
  `scenes.json` (confirmed pre-existing since the very first VisualizerHarness commit, not
  a regression) — Noah's call, mechanical fix, no creative judgment involved. The two real
  files it never matched, `cymatic-fold-nebula.hlsl` and `cymatic-fold-radiant.hlsl`,
  **still have no manifest entries at all** and are sitting inert on disk — deliberately
  **not** wired in, since `displayName`/measured `notes` are your call as the author, and
  `id` is documented as permanent once picked. Two entries following the existing pattern
  (id/file matching the filename, `tier: "both"`, `"TBD ms @1080p on TBD GPU"`) would make
  them load in the harness whenever you're ready to name and measure them.
- **`Calamari.hlsl` vs `calamari-crystal.hlsl`**: two different files (117 vs 135 lines),
  confusingly close names; the capitalized one also violates §6's kebab-case `id` rule.
  Needs a decision (keep both under clearer names, or one was a draft of the other). Still
  open.
- Everything else — `#include "_common.hlsli"`, the `main()` signature (30/32 scenes name
  the UV parameter `tex` not `uv`; harmless, it's a semantic-bound `TEXCOORD0`, not a
  contract violation) — checked out clean.

### Harness measurement fix — done, verified live

**The harness could not actually measure anything before this fix.** `Present(1, ...)`
(vsync-locked) meant every scene read 60fps regardless of true cost, and the title bar
showed fps only — contract §2.4 explicitly requires ms, never fps, because fps doesn't
survive being measured on different hardware. §5.1's adapter/WARP reporting and the
1080p/720p/540p toggles were also unbuilt. This mattered immediately: several scenes
already exceeded the loop-count guidance and there was no way to tell if any were
actually over budget.

Fixed in `VisualizerHost.cs`/`Program.cs`:
- **D3D11 disjoint timestamp queries** (8-deep ring, non-blocking poll) give real GPU ms
  per frame, independent of vsync/present — this is now the authoritative number.
- **`Present(0, ...)`** — uncapped, so the fps figure in the title stops lying too.
- **Adapter + feature-level reported on startup** (§5.1) — see the environment finding
  below; this is exactly the case that requirement exists for.
- **1080p/720p/540p resolution cycling on `R`**, resize handled through one path
  (`Form.ClientSizeChanged` → `VisualizerHost.Resize`) shared with organic window drag.
- **Pause on `P`** — freezes the `Time`/`DeltaTime` uniforms without stopping rendering
  or audio capture, so a scene can be inspected at one instant.

Verified by actually running it (not just building):
- fps is no longer pinned at 60 — observed range ~6fps (heavy scene) to ~220fps (trivial
  scene, paused).
- GPU ms tracks real cost correctly: `audio-prism.hlsl` measured 0.01–0.32ms; the
  130-step `gems-journey-2.hlsl` measured 2.7–2.9ms — same order-of-magnitude jump the
  loop-count difference predicts.
- Resolution cycling confirmed through a full wrap (720p→540p→1080p→720p) and pause
  toggled on/off cleanly, both without crashing, after the WinForms resize-recursion fix
  (see CLAUDE.md's VisualizerHarness section for that bug's own writeup).

### Environment finding — the VM caveat, and its resolution

The harness's D3D11 adapter originally reported **"VMware SVGA 3D"** — the tool-execution
environment used for this early work was itself a VM, not Noah's physical Iris Xe box.
Every ms figure from that period was a virtualized-GPU number, not evidence about Series
S readiness. The fps/ms *mechanism* was confirmed working; what it reports on real
hardware was, at that point, a separate unmeasured question.

**RESOLVED later the same day (2026-08-07)** — the harness was published self-contained
and launched on native Windows, and it reported:

```
=== D3D11 Adapter ===
  Intel(R) Iris(R) Xe Graphics
  Hardware adapter confirmed - GPU ms below is real.
```

Not VMware SVGA 3D — the real Iris Xe. This retired the VM caveat for anything measured
from that point on:
- GPU ms from the harness is a real number, so the `scenes.json` measurement pass is
  unblocked — record as `"N.Nms @720p, Intel Iris Xe"`.
- The scenes over the 64-step raymarch guidance can be measured rather than argued about.
- Per §5.1's own rule an Iris Xe is roughly ¼–½ of a Series S, so a given ms-at-720p-here
  number is a rough proxy for 1080p/60-on-Series-S — a provisional filter, not a verdict.
- **Screenshot-based visual verification works on native Windows** — confirmed via the
  app window (Settings pane, Emby connect flow, filled album grid), retiring the earlier
  "returns unrelated content" caveat for that environment. Tooling gotcha: request access
  by the **process name** `lanternfish.exe`, not the display name (the display name
  resolves to the Store listing, not the running window).

Everything measured **before** the native-Windows move is still virtualized and still
worthless as a performance number — the `audio-prism`/`gems-journey-2` figures quoted
above only demonstrate the instrumentation works, nothing more.

### Handing scene authoring to a second author (2026-08-07)

Noah's fiancée took on scene authoring. Two things exist for this:

- **[`XboxMusicPlayer/Visualizer/Scenes/CLAUDE.md`](../XboxMusicPlayer/Visualizer/Scenes/CLAUDE.md)** —
  a self-contained authoring guide to drop into her Claude session. Leads with a
  GLSL→HLSL conversion table (incl. the `mod`/`fmod` sign trap) because Shadertoy-shaped
  GLSL is the dominant failure mode and contract §2.1 makes a GLSL scene a rewrite, not a
  port. Also carries the four full-screen-glow bugs the shader sweep found, so they don't
  get reintroduced.
- **A self-contained prebuilt harness**, so she needs no .NET SDK, no repo clone, no
  Visual Studio:
  ```
  dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
  ```
  One ~113 MB exe (~44 MB zipped). `ResolveScenesDirectory` walks up from both the CWD and
  the exe's own folder, so shipping `VisualizerHarness.exe` + a sibling `scenes/` folder
  just works.

**Getting her scenes back**: `.hlsl` files are a few KB — any channel works. If it becomes
frequent, giving her repo access beats emailing files around. **As of 2026-08-08, this is
clearly happening** — new scene files (`aurora-compass.hlsl`, `bioluminescent-reef.hlsl`,
`chromatic-vault.hlsl`, and others) have been appearing in `scenes/` as untracked files
during active work. Leave them alone; that's her thread to commit.

⚠️ Two known harness/contract mismatches were worth fixing before she tuned a batch: the
FFT hop-size/frame-rate mismatch (fixed, see below), and the `SmoothAudio` alpha-channel
hack (still open, shielded — see below). Her CLAUDE.md already tells her to use
`SmoothAudio(dt, rate)` only through its stable API, which keeps scenes forward-compatible
through the planned cbuffer rewrite.

### FFT hop-size/frame-rate reconciliation — DONE 2026-08-07 (`a77e052`)

The diagnosis was worse than "hop size." `AudioPipeline` applied the 0.55/0.10 ballistics
once per non-overlapping 2048-sample block (~23.4 Hz at 48kHz); the app applies the same
constants once per render tick (~60 Hz, per `SpectrumSource`'s own doc comment). Decay
time constant was **0.405s vs the app's 0.158s — ~2.5x more sluggish** — so scenes tuned
in the harness would have read as twitchy once ported. 50% overlap would NOT have fixed
it (~47 Hz at 48kHz, ~43 Hz at 44.1kHz — still wrong, now sample-rate dependent).

Ballistics are now decoupled from the audio callback onto a **fixed 60 Hz accumulator**
driven by `Update(dt)`, which also makes the envelope immune to the harness's uncapped
`Present(0)` frame rate (~6-220 fps by scene cost — per-frame ballistics would have made
audio feel depend on shader cost). Each step reads the latest 2048 samples from a ring,
i.e. a sliding ~61%-overlapped window, matching `SampleBus.FillLatest`.

Three real bugs fixed alongside: hardcoded-stereo downmix (`i += 8`) that would misread
mono/5.1/7.1 endpoints as noise, band edges that could overlap at the low end (now an
exact copy of `RebuildBandEdges`), and per-FFT recomputation of the Hann window/band
edges.

⚠️ **The 32 existing scenes were authored against the old 23 Hz envelope** — they will
feel snappier now. That's them becoming correct, not breaking.

### Shader-math sweep + two fixes applied (2026-08-07, same-day follow-up)

Noah reported chladni-cymatics occasionally "glowed so intensely it overwhelmed the
entire scene," plus lag specifically when real music played vs. quiet Discord audio.
Swept all 32 scenes for both failure classes rather than just the one named file.

**Confirmed library-wide: no scene's loop count or branching is audio-scaled.** Checked
every literal and named loop bound (`SwarmCount`, `MaxSteps`, `BlobCount`, etc. — all are
compile-time `static const int`, never touched by audio) against every audio variable,
plus every `pow()` exponent and every division denominator, across all 32 files. Nothing
found. So "lags when music plays" has no confirmed shader-arithmetic cause. Best
unconfirmed hypothesis: a jarring full-screen brightness pop (the two bugs below) can
*read* as stutter even at a steady frame rate, more visually dramatic under loud music
than quiet speech.

**Two real bugs found and fixed, both producing the "overwhelmed the entire scene"
symptom, in two different files:**

1. **`chladni-cymatics.hlsl` — degenerate mode pairs.** `ModePair()` drew `n`/`m` from
   overlapping ranges (low slot `n∈{1,2,3}`, `m∈{2,3,4}`; high slot `n∈{5..9}`,
   `m∈{6..10}`). When a roll landed on `n==m`, the standing-wave field is algebraically
   zero *everywhere* (`cos(n·π·x)cos(m·π·y) − cos(m·π·x)cos(n·π·y) ≡ 0` when `n=m`), which
   turns the nodal-line term from a thin curve into a full-screen wash at max brightness.
   ~2/9 low slot, ~4/25 high slot, per roll, and modes reroll every 7s — not a rare event
   over a real session. **Fixed**: `if (n == m) m += 1.0;` after the draw. Verified
   sufficient by hand for both ranges. Re-verify this reasoning if the ranges in
   `ModePair` ever change — the comment left in the file says so.
2. **`gameoflife.hlsl` — host/shader alpha-channel contract mismatch**, found by the
   sweep, not the complaint. This scene uses `PreviousFrame`'s alpha as real simulation
   state (`CellAlive` checks `.a > 0.75`) and its own header comment assumes it "inherits
   an empty buffer" on scene switch. `VisualizerHost.ClearFeedbackBuffers()` was clearing
   to `Color4(0,0,0,1.0)` — alpha 1.0, i.e. every cell reads alive on the first frame
   after switching into this scene, a full-screen "alive" flash before the Life rules
   kill most of it off one generation later. **Fixed**: clear alpha to `0.0` instead.
   Safe for the other 31 scenes — confirmed none of them read `PreviousFrame`'s alpha as
   anything but `SmoothAudio`'s 4-texel scratch space, which self-corrects within a few
   frames regardless of its starting value.

Both fixes build-clean. Live re-verification was a deliberate skip, not an oversight: the
specific bugs are either probabilistic (chladni's collision, ~1-in-5 to 1-in-4 per roll)
or sub-frame-timing-sensitive (gameoflife's flash — see the `Time`-reset finding below),
below what a quick manual check reliably catches on demand. Confidence rests on the
exhaustive math (chladni: hand-enumerated every collision case in both mode-slot ranges;
gameoflife: confirmed no other scene reads `PreviousFrame`'s alpha as state), not on
having watched it happen. Re-verify on real hardware if a doubt ever comes up.

**Separate finding, not fixed: `Time` is never reset on a scene switch.** Contract §3
says `Time` means "seconds since this scene started," but neither `Program.cs`'s
`sceneTime` nor `VisualizerHost.ChangeScene()` reset it — `Time` is really "seconds since
the harness process started," continuously increasing across every scene switch. Mostly
harmless for scenes whose motion is a plain periodic function of `Time` (they just start
at a random phase instead of zero), but anything keyed on absolute `Time` since
scene-start (chladni's 7s mode-dwell schedule, gameoflife's 11Hz step grid) starts at a
nondeterministic point relative to the switch. Pre-existing in the original
Gemini-authored harness. Worth fixing — `ChangeScene()` is the natural place — before it's
relied on by a scene with real start-of-life intro timing. **Still open.**

## What's still open from this whole thread

- The `SmoothAudio`/cbuffer revision (16 scenes affected). Partially shielded — the
  authoring guide pins scene authors to the stable `SmoothAudio(dt, rate)` API, whose body
  can be reimplemented against a cbuffer without touching any scene. Still worth doing
  before a crossfade exists.
- A real `scenes.json` measurement pass — unblocked (real Iris Xe adapter confirmed), not
  yet done. All 32 `notes` fields still `"TBD ms @1080p on TBD GPU"`.
- The `Calamari.hlsl`/`calamari-crystal.hlsl` naming/duplication decision.
- The `Time`-reset-on-scene-switch fix.
- Per contract §8: author 2-3 scenes' worth of round-trip (port into the real app's WinRT
  component, verify Release/.NET Native, measure on real hardware) before committing to
  porting the other 29 — **nothing has been ported into the main app yet**.

## Backlog — raised 2026-08-05, not scheduled

**A real visualizer scene library**, stretch goal, explicitly after the main app's own
work above. Noah's target shape: not one ambient effect but a selectable library of
scenes ("tons"), each polished enough to be its own marketing screenshot — genuinely
audio-reactive, not decorative motion, aesthetic direction glowing fractals, GPU-heavy is
fine (this is the showcase feature). Architectural consequence: a scene registry (each
scene its own shader/parameter set, independently selectable, probably auto-cycling with
a hard cut or crossfade), hand-authored the same way `TrivialiVisualizerEffect` was — a
native WinRT component hosting a `SwapChainPanel`, fed by the same
`SpectrumSource`/`SampleBus` data already computed for the bar visualizer. Series S vs
Series X GPU gap (~4 vs ~12 TFLOPs) will likely need a quality/resolution tier per console
family — though note the gap is more about **memory bandwidth than raw ALU** for the
technique family here (render-to-texture feedback, bloom, kaleidoscopic folds are
bandwidth-bound, not compute-bound), so the real per-scene lever is render-target
resolution and feedback pass count, not just a coarse "fewer effects on S" toggle.

**State as of 2026-08-07**: the harness and 32 scenes exist in-repo and the harness can
measure real frame cost; nothing has been ported into the actual app yet.

**Not yet designed, flagged so it isn't lost: backgrounding must explicitly release GPU
resources, not just stop the render loop.** Phase 7b already gates the render loop on an
explicit foreground/background signal, but stopping the loop doesn't free the swap chain,
render targets, feedback buffers, or compiled shader resources — those need an explicit
release/reacquire pair per scene (or per the registry, if resources are shared) to
actually hit the 128MB background ceiling. Undiscovered until real scenes with real
feedback buffers exist to test it against; worth baking into the scene registry's contract
before there are twenty scenes to retrofit.

**Evaluated and rejected as a dependency: Essentia.** Considered for deeper/more robust
cross-genre audio analysis than a plain FFT gives. Rejected on two independent grounds:
(1) licensing — AGPL-3.0, commercial license required otherwise, incompatible with this
project's MIT the same way MDropDX12 was (its optional ML models also pull TensorFlow, a
non-starter on UWP Xbox regardless); (2) not actually needed — Essentia's real value is
offline high-level analysis (genre/mood/key), but what makes a visualizer feel like it's
genuinely listening is cheap: adaptive normalization (track a rolling percentile per band
over ~5-10s, normalize against that instead of absolute level) is most of "works across
genres/loudness," and is a few lines on top of the FFT already being computed.

**Signal-bundle plan for more robust, more genre-agnostic reactivity** (design only,
nothing built) — the replacement for reaching toward Essentia. All of it is cheap
(microseconds/frame) off the FFT `SpectrumSource` already computes, on a worker, never
touching the audio path:
- **Log-frequency bands** (~24-32, Bark/Mel-spaced) instead of linear FFT bins — bass
  currently gets ~3 bins and treble ~400, which is why a raw spectrum reads as noise, not
  music.
- **Per-band envelopes with different time constants** (bass slow-decay, treble fast) —
  cheap depth.
- **Spectral flux → onset detection** (positive frame-to-frame spectral difference,
  summed) — a percussive impulse signal independent of loudness. This is the natural
  place to finally implement `Beat`/`BeatTime`, currently reserved-but-unbuilt in
  `design/visualizer-scene-contract.md` §4.
- **Beat phase** (autocorrelation/comb filter over the flux envelope) — gives scenes tempo
  *phase* so they can anticipate a beat rather than react after it; probably the single
  biggest "feels musical" upgrade available.
- **Spectral centroid** (brightness, one scalar) → natural hue driver.
- **Spectral flatness** (tonal vs. noisy) → distinguishes a cymbal from a sustained pad;
  good texture/roughness driver.
- **Stereo width / L-R correlation** — nearly free since both channels are already
  captured, almost never used by other visualizers, drives spatial spread.
- **Crest factor** (peak/RMS) — dynamics; separates a compressed master from a live
  recording.
- Optionally later, **a 12-bin chroma vector** (pitch-class profile) for key-aware
  palettes — about thirty more lines on the same FFT.

**Architectural consequence, not just a bigger cbuffer**: a scene should bind each visual
element to a *named* signal with its own smoothing, not just "the spectrum" — bloom on
bass envelope, fold count on beat phase, hue on centroid, particle jitter on flatness,
spread on stereo width. That's what separates "looks like it's listening" from "twitches
uniformly," and it keeps scenes decoupled from the analysis layer so a new signal can be
added later without touching existing scenes. Whenever this gets picked up, note it means
extending `SceneConstants`/`_common.hlsli`'s cbuffer beyond `Bass`/`Mid`/`Treble`/`Level`
— worth doing in the same pass as the already-flagged `SmoothAudio`→cbuffer revision
above, not as two separate contract-breaking changes.

**Evaluated and rejected as a starting point**: `MDropDX12` (a MilkDrop-preset-compatible
engine) — license-incompatible (CC-BY-NC + bundled restrictively-licensed code, vs. this
project's MIT), wrong platform (Win32 HWND/named-pipe IPC, not UWP), and its preset engine
JIT-compiles native code at runtime, which is exactly what forced this app onto .NET
Native AOT in the first place (Xbox retail's code-integrity sandbox blocks it). Techniques
(render-to-texture feedback, kaleidoscopic folds, bloom) are fine to reimplement from
first principles; MilkDrop's actual `.milk` presets/parameters and any
`ns-eel2`/`MDropDX12` source are not.

---

## 2026-08-09 — the shader-fix session that turned into an audio-pipeline rewrite

One session, 15 commits (`16d2316`..`5e6059b`). It began as "run through the shader work"
and ended with the audio analysis rebuilt on international standards. Recorded here because
almost none of it is visible from the scene files themselves.

### What shipped, in order

1. **`ModPositive` + the family-C `fmod` fixes** (`a120b22`) — the three genuine `fmod`
   misuses from §2C of the cleanup handoff. `scenes.json` pruned from 31 dangling entries
   to 1:1 with disk.
2. **The "90di" seam, families A/B** (`3834834`) — 18 scenes, fixed with `abs(a)/PI`.
   Found two sites the original audit missed (`rainbow-archway`, and a second one in
   `neon-maelstrom`). Plus three `audio-prism` shape variants.
3. **⚠ That fix was a REGRESSION, and its root cause was elsewhere** (`d5560b8`) — see below.
4. **Rendering defects** (`36164cb`) — `data-center`'s square artifacts and blown core,
   `psychedelic-magma` cone-traced AA (and 100→64 steps), `cymatic-fold-nebula` glow,
   `mandala-blueprint` spin, `prism-storm` transparency, `orbital-bloom` radial blending.
5. **Audio pipeline, five successive rounds** (`f3f6f4f`, `002fe80`, `97ae25f`, `0df68a5`,
   `5e6059b`) — detailed below.
6. **Section-level dynamics** (`3c80fda`) and the three debug labs.

### The most important lesson: a symptom reported on 9 scenes had ONE cause, upstream

Noah reported "right side bias / dark on left" across ~9 scenes. Those were exactly the
scenes the previous commit had "fixed". The mirror (`abs(a)/PI`) maps band 0 to screen-right
and band 63 to screen-left — and **`AudioPipeline` had no per-band normalization**, so on
real music the treble bands sit near the −60 dB floor while bass sits high. One side was
therefore always dark. The old `frac(a/2π+0.5)` put bass on the *left*, which is why the
original complaint was *clipping* there and the new one was *darkness*.

**Neither the geometry nor the mirror was the real bug.** Noah diagnosed it himself — *"i
think its actually because the audio input analysis might be observing too wide of a range"*
— and he was right. Generalisable: when one fix produces the same complaint on every file it
touched, suspect the shared input, not the edit.

### The lab pattern — build the candidates, let the human pick

Three rounds of me guessing at smoothing constants from prose ("a little more mellow")
produced three wrong answers. What worked was building **`debug-smoothing-lab.hlsl`**: eight
filters, one shared signal, numbered, judged by eye. Noah picked in one pass. Repeated for
**`debug-intensity-lab.hlsl`** (eight candidate intensity definitions).

Two things made the labs work, both learned the hard way:
- **v1 of the smoothing lab used vibrating strings and was unreadable.** Noah: *"the wobbly
  vertical lines actually dont represent very well"*. Correct — a standing wave shows
  amplitude through an envelope that is itself moving, so fast and slow filters look alike.
  **You cannot see lag in something already oscillating.** v2 is a scrolling time trace,
  where lag and overshoot become horizontal distances, which the eye is good at.
- **Draw the raw input behind every lane.** A filter's behaviour is only meaningful relative
  to the signal that drove it.

Reach for this pattern whenever the question is "which of these *feels* right" rather than
"which of these is correct".

### ⚠ The harness pipeline has now diverged from the app in SEVEN ways

Contract §4 requires the harness to replicate `SpectrumSource` *identically*. It no longer
does, in any respect. **Nothing should be ported into the app until this is paid down**, or
every scene tuned here will mistune there:

| # | harness | app's `SpectrumSource` |
|---|---|---|
| 1 | 40 Hz – **8 kHz** | 40 Hz – 16 kHz |
| 2 | ITU-R BS.1770 **K-weighting** pre-FFT | none |
| 3 | **+8.4 dB** display tilt | none |
| 4 | per-band **adaptive normalization** (`peak^0.6`) | none |
| 5 | **upward compression** (quiet passages lifted) | none |
| 6 | **program-dependent attack** 0.30→0.78, release 0.085 | fixed 0.55 / 0.10 |
| 7 | **output smoothing stage** — mean(EMA, slew) + 25% (raw, slow EMA) | none |

Plus the cbuffer grew 48 → 80 bytes (shelf signals + loudness), which
`TrivialiVisualizerEffect` will also need.

### Audio findings worth keeping

- **K-weighting ≠ a display tilt, and conflating them was my error mid-session.** K-weighting
  is +9.6 dB across 40 Hz–8 kHz and answers *"how loud does this sound"*. Music's pink-ish
  spectrum needs a *further* display slope to look balanced — a readability convention, not a
  perceptual truth. Both are legitimate; they are not substitutes. The total ~18 dB Noah
  validated by ear is now 9.6 standard + 8.4 convention.
- **BS.1770 coefficients should be DERIVED, not copied.** The Recommendation tabulates 48 kHz
  only. Deriving the biquads from its analog design parameters reproduces those published
  values to 14 decimal places *and* stays correct at 44.1 kHz — which the harness needs, since
  it takes whatever the endpoint reports.
- **`Beat` is permanently 0, but a transient signal is free**: `saturate((Bass - sm.bass)*3)`.
  Raw `Bass` has fast attack, `SmoothAudio`'s version lags; the difference spikes on onsets.
- **Simulation caught a real defect before it shipped.** The shelf detector fired 13 times for
  5 real boundaries — the section level passes *through* intermediate modes as it slews to a
  new plateau. Fixed with a refractory period plus a minimum jump. Simulate any detector
  before trusting it.
- **A decaying histogram beats an average for finding loudness plateaus**, because a
  verse/chorus song is bimodal and any single-value tracker reports a level the song never
  actually plays at.

### Licensing research (2026-08-09), for whenever DSP work resumes

| project | license | verdict |
|---|---|---|
| **NWaves** (.NET DSP) | **MIT** | ✅ compatible — spectral features, MFCC, chroma |
| **librosa** | **ISC** | ✅ compatible — good reference implementations |
| **ITU-R BS.1770-5** | published standard | ✅ implementing from a spec is unrestricted |
| **SuperFlux** onset detection | published paper | ✅ techniques aren't copyrightable |
| Essentia | AGPL-3.0 | ❌ (already rejected, see above) |
| aubio / BTrack / QM-DSP | GPL | ❌ incompatible with MIT |

**Recommendation on record: take no DSP dependency.** The app is .NET Native UWP, where
third-party AOT behaviour is a real risk — the same reasoning that rejected `SQLitePCLRaw` —
and contract §4 needs both sides running identical code. Use NWaves/librosa as
cross-references; implement from published descriptions in plain C#.

### Still open from this session

- ~~**The seven divergences above.**~~ **CLOSED 2026-08-09** — resolved in the direction the
  table did not anticipate: rather than retrofitting `SpectrumSource`, the harness's
  `AudioPipeline`/`LoudnessMeter`/`ShelfAnalyzer` were **ported into the app** and now feed the
  scenes directly, while `SpectrumSource` keeps driving the XAML bars and the ambient bed on its
  own tuning. Two consumers, two jobs, no divergence between the harness and what the scenes see.
  ⚠ **There was an EIGHTH, and only measuring found it**: NAudio's forward FFT scales by 1/N and
  this project's `FftProcessor` by 2/N, so every band would have read **+6.02 dB hotter in the
  app than where it was tuned** — ~10% on every scene, invisible by inspection, with nothing to
  indicate it. Cancelled by `AudioPipeline.FftMagnitudeScale`, pinned by a test that compares
  against NAudio directly so a future FFT swap has to re-measure rather than assume. The lesson
  generalizes past this table: a divergence audit done by *reading* two files misses the ones
  that live in a library's conventions.
- **The reactivity re-judgement never happened.** ~15 "twitchy / not reactive enough" verdicts
  in `visualizer-audit.txt` were formed against a spectrum that has since changed in seven
  ways. They are all stale. **Do not act on them without re-viewing under the current build.**
- **The intensity lab has no winner yet.** Once one is picked it moves host-side into
  `AudioPipeline` as a real `Intensity` cbuffer field.
- Not built from the research: proper triangular filterbank, SuperFlux onset, comb-filter
  tempo / beat phase.
- Untouched creative asks from Noah's review: `maxwells`, `schrodinger`, `velvet-singularity`,
  `nautilus-echo`, `kinetic-facade` reworks; `echo-garden` branching; `serpent-tunnel`
  variants; the three star-background requests; `sacred-yantra` background + variants;
  `icosahedron`, `radiant-circuit`, `string-matrix-aurora`, `electric-dunes`, `gems-journey`,
  `crystalline-accretion`, `prismatic-worm`, `neon-ripple`, `plasma-vortex`, `holographic-koi`.
- **Nothing has been ported into the app**, and nothing this session was verified visually
  except through Noah's own harness sessions.
