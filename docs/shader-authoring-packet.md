# Shader authoring packet — inventing and shipping new visualizer scenes

> **Audience:** a fresh model session tasked with creating new `.hlsl` visualizer scenes for
> Lanternfish. This is a cold-start packet: read this, then the files it defers to, then work.
>
> **Authority split, if documents ever disagree:**
> [`XboxMusicPlayer/Visualizer/Scenes/CLAUDE.md`](../XboxMusicPlayer/Visualizer/Scenes/CLAUDE.md)
> owns the *HLSL contract and authoring rules*. This packet owns the *operating mode* (§0.5),
> the *build / packaging / verification chain*, and the *ideation procedure* (§5).
> [`visualizer-scene-manifest.md`](visualizer-scene-manifest.md) owns *what already exists* and is
> the only thing that can answer the novelty gate. `_common.hlsli` on disk owns the cbuffer — read
> the file, never a doc's copy of it.

## 0. Read order

1. This file, whole.
2. `XboxMusicPlayer/Visualizer/Scenes/CLAUDE.md` — every section **except** "Historical
   workflow — retired harness" (`VisualizerHarness` was deleted 2026-08-10; its GLSL traps,
   contract, hard rules, and bug catalogue are live law, its run instructions are dead).
   ⚠ Do not confuse that dead harness with `VisualizerDesktop/`, a *different* and permanent PC
   preview added 2026-08-16 — see §0.6.
3. `XboxMusicPlayer/Visualizer/Scenes/_common.hlsli` — the real constant buffer and helpers.
4. [`visualizer-scene-manifest.md`](visualizer-scene-manifest.md) — all 74 existing scenes by
   structure family, **and the literal retired template you must not reproduce.** Read its top
   section before you invent anything; read its table again at the novelty gate.
5. Three or four existing scenes from *different* families, to calibrate structure and length.
   Pick from the manifest so you don't sample the same family twice. Reasonable defaults:
   - `audio-prism.hlsl` — Noah's benchmark ("golden... simple and amazing"), and short.
   - `mandala-blueprint.hlsl` — `EXACT-2D-SDF`, a ⭐ scene, and shows analytic antialiasing.
   - `serpent-tunnel.hlsl` — `RAYMARCH-SDF`, Noah's "A++++".
   - `celestial-sound-rings.hlsl` — the default scene, and small enough to read in a minute.

   ⚠ `gameoflife.hlsl` is 316 lines and is referenced here as a *cautionary tale* (§3.4), not as a
   model. Don't spend your context reading it unless you are deliberately writing a `FEEDBACK`
   scene.

## 0.5. Which mode are you in? Decide this first

Two modes exist and they have **different definitions of done**. Assume **author-only** unless the
prompt explicitly puts you in integrated mode.

### Author-only mode (the default; used for batch generation)

You write `.hlsl` files and nothing else. You do **not** build, deploy, render, or measure.

- Produce the scene file and its `scenes.json` entry text. Stop there.
- **Claim no verification label at all.** Not "build-clean," not "verified," not "should compile."
  You have not compiled anything. Say "unbuilt — not compiled, not rendered, not measured."
- `notes` in `scenes.json` is `"unmeasured"`. Never invent a millisecond figure.
- Do not ask for review between scenes. In batch generation the review happens once, over the
  whole batch, by Noah. **This overrides the "author 2–3 scenes and get them looked at" working
  rule in the folder guide and §4 below** — that rule governs hands-on sessions, not batches.
- One scene per session. If you are asked for several in one context, you will drift toward your
  own earlier answers; say so and deliver one.

The batch is filtered downstream, and the filters are real: `fxc` rejects every contract violation
mechanically, and the manifest catches the template. Your job is to be *interesting and legal*, not
to be pre-verified.

### Integrated mode (a hands-on session with the repo and a dev box)

Everything in author-only, plus the build and verification duties in §6.

## 0.6. `VisualizerDesktop` — the PC preview, and its two blind spots

`VisualizerDesktop/` (added 2026-08-16, confirmed permanent 2026-08-17) hot-reloads one `.hlsl`,
compiles it at `ps_5_0`, and drives it from WASAPI loopback so real music from any app feeds the
scene. It links the UWP project's own `AudioPipeline`/`FftProcessor`/`LoudnessMeter`/
`ShelfAnalyzer` sources, so **the audio values it hands your shader are the app's values** — which
makes it a legitimate instrument for the thing §3.9 says to build a lab for, and for judging
whether a scene reads at all.

⚠ It is **not** the retired `VisualizerHarness`. None of that harness's run instructions apply.

Two blind spots, and they decide what you may claim:

- **It presents uncapped (`Present(0, …)`) where the app is vsync-locked to 60.** Anything
  expressed *per frame* rather than per second — feedback trail multipliers, `SmoothAudio`
  constants, decay rates — changes character completely at 1500–2000 fps. This is precisely the
  configuration that produced a whole audit's worth of bogus "too fast" verdicts (§3.5). **Judge
  pacing, trails, and decay in it only once it is capped.** `Time`/`DeltaTime`-driven motion is
  unaffected and is safe to judge now.
- **Runtime `D3DCompile` is legal on PC and forbidden on Xbox.** A scene that renders here is not
  proven to build in the app — the `fxc` line in the build log is the only proof of that.

And a labelling rule: a preview render is **not** `render-verified`. That label means a capture
from the real app per `dev-box-render-check.md`. Say "previewed in VisualizerDesktop" and state
what that did and did not cover.

## 1. The chain your scene travels

### Build: fxc at csproj time, no manual wiring

- Author one file: `XboxMusicPlayer/Visualizer/Scenes/<your-scene-id>.hlsl`, kebab-case.
  (`Calamari.hlsl` predates the rule and survives as the counterexample — don't copy it.)
- **No csproj edit is needed for the shader.** `CompileVisualizerScenes` globs
  `Visualizer\Scenes\*.hlsl` at build time — the repo's famous "explicit `<Compile Include>`"
  trap applies to `.cs` files, *not* to scenes. Each scene is compiled with
  `fxc /T ps_5_0 /E main /O3` (include dir = the Scenes folder) into
  `XboxMusicPlayer\Scenes\<id>.cso` — a generated, gitignored, project-relative folder.
- **Incremental:** a scene is skipped when its `.cso` is newer than both its `.hlsl` and the
  shared `_common.hlsli`. To force a recompile, touch the `.hlsl` or delete the stale `.cso`.
- ⚠ **A failed scene compile is a *warning*, not an error** (`ContinueOnError`), so the build
  "succeeds" with your scene silently absent, and at runtime the Player skips the missing `.cso`
  and keeps showing the previous scene — no crash, no message. Whoever builds must **grep the log
  for the scene's name** and confirm the `.cso` exists and is newer than the `.hlsl`. (Missing
  `fxc.exe` itself *is* a hard build error by design — keep that pattern sacred.)
- Package side: `CollectVisualizerSceneContent` (always runs) globs `Scenes\*.cso` as Content;
  `scenes.json` ships as Content too. Both land in the package's `Scenes/` folder.

### Discovery: the filename is the identity

- At runtime `VisualizerSceneCatalog` scans the packaged `.cso` files; **the scene id is the
  filename stem** and it is **permanent** — it becomes a saved registry key
  (`ApplicationData.LocalSettings["VisualizerSceneId"]` and the settings' disabled/favorite
  lists). Never rename a shipped id. Pick a new one deliberately.
- `scenes.json` is a metadata overlay, not a registry: it can add `displayName`,
  `releaseEligible: false`, and `curatedFallbackRank`, but it cannot conjure a missing `.cso`,
  and a `.cso` with no entry works fine with mechanical defaults. `file`, `tier` and `notes` are
  **human-only** — no code parses them. Fill them in honestly anyway, and keep `file` present so
  new entries match the 74 existing ones.
- Any id starting with `debug-` is hidden from the release-eligible set by a string-prefix
  check. Diagnostic scenes (the lab pattern, §3.9) are welcome — name them `debug-*`.
- Every release-eligible, non-disabled scene automatically joins the Player's scene picker and
  the timed/dynamic rotation pools (no-repeat shuffle bag). You do not wire a new scene into
  any selection code; packaging it is enough. Curated-fallback ranks 1–3 are currently
  `celestial-sound-rings`, `chladni-cymatics`, `audio-prism` — don't touch those ranks.

### Render: what the native renderer actually does

From `native/XmpVisualizer/Renderer.cpp` and `Visualizer/ScenePresenter.cs` — these are the
shipped behaviors your scene lives inside:

- **Ping-pong feedback.** The scene renders into frame texture N+1 while reading N as
  `PreviousFrame` (t1), both `B8G8R8A8_UNORM`. On scene switch and on resize the pair is
  **cleared to transparent black `(0,0,0,0)`** — a feedback scene always starts from nothing.
- **A 0.6 s crossfade** blends the frozen outgoing frame into your scene's live output on every
  switch (skipped when the OS "animations" setting is off). Your first frames are visible
  through a blend — don't front-load anything precious into them.
- **`Time` does not reset on scene change** — it's seconds since the presenter started,
  monotonic across every switch. Never build an intro that only reads correctly from `t = 0`.
- **`DeltaTime` is clamped to 0.05 s.** A stall cannot hand your integrator a huge step; equally,
  don't expect sub-frame precision from it.
- **Vsync-locked**: `Present(1, 0)` — the app runs at 60 fps by construction. Per-frame decay
  constants (trail multipliers, `SmoothAudio`) tuned against 60 fps are correct for the
  shipped app. (This is the opposite of the retired harness, which ran uncapped — see §3.5.)
- **The render target is the SwapChainPanel's effective-pixel size** — on Xbox that's the
  960×540 epx canvas; the compositor upscales to the TV. That is ¼ the pixels of 1080p, which
  is headroom — but the **≤ 12 ms frame ceiling stays the stated budget** until a console pass
  measures otherwise. Report ms, never fps, with resolution + adapter name attached.
- The cbuffer size is verified by exact byte count at every `Render` call — a struct/hlsli
  mismatch fails loudly *there*, but values would still scramble silently if you reordered
  fields. **Never reorder or extend the cbuffer** as part of scene work. ⚠ It is now hand-matched
  across **four** places — `Visualizer/SceneConstants.cs`, `Scenes/_common.hlsli`, the native
  renderer's allocation, and `VisualizerDesktop/SceneConstants.cs`. The preview's copy is a
  separate host with **no** byte-count check, so a drifted field there renders scrambled values
  with no error at all.
- Full GPU scenes run **only on the Player** (and its full-screen variant). Home/Browse keep a
  lightweight spectrum preview — your scene will never appear there.

## 2. The contract, compressed

Full version: the folder CLAUDE.md. The non-negotiables:

- One file, one pixel shader: `#include "_common.hlsli"` (the only include), exact `main`
  signature, Shader Model 5.0. No vertex/compute shaders, no textures, no external assets —
  everything procedural.
- **HLSL, not GLSL.** The conversion table and the `mod`/`fmod` sign trap in the folder guide
  are the single biggest failure mode. Use `ModPositive` for domain repetition. `uv` origin is
  **top-left**.
- You return final display-ready color; nothing is tonemapped afterwards.
- The audio inputs are **heavily conditioned** (per-band adaptive normalization, spectral tilt,
  upward compression, program-dependent ballistics, heavy output smoothing). Consequences:
  don't add your own smoothing for ordinary motion; don't expect scope-like snap from
  `Bass`/`Mid`/`Treble`; the whole `SpectrumAt(t)` range is alive and usable.
- **`Beat`/`BeatTime` are permanently 0. For a transient, use the cbuffer's `Punch` field.**
  It is BS.1770 momentary-over-short-term, `[0,1]`, costs nothing, and needs no setup. The
  folder guide also documents a hand-rolled `Bass − SmoothAudio(...).bass` recipe; it predates
  `Punch` and you should not reach for it. ⚠ If you use `SmoothAudio` for *anything*, you must
  also write the memory back at the very end of `main`:

  ```hlsl
  SmoothedAudio sm = SmoothAudio(DeltaTime, 4.0);   // near the top
  // ...
  col.a = WriteAudioMemAlpha(pos.xy, sm, col.a);    // REQUIRED, last thing before return
  ```

  Omit that line and there is **no error of any kind** — the alpha memory is never written, so
  `SmoothAudio` returns the cleared value forever and every "smoothed" band silently reads as a
  constant. Reserve `SmoothAudio` for genuine multi-second drift; for ordinary motion the
  pipeline already smoothed it for you.
- Prefer section-relative drivers (`ShelfPos`, `ShelfIndex`, `ShelfAge`, `Headroom`, `Punch`)
  over absolute `Level` — they stay expressive in quiet passages. `ShelfJump` is a late
  confirmation, not a hit-synced trigger.
- Hard rules: loop bounds compile-time constant; raymarch ≤ 64 steps; feedback multipliers
  < 1; guard every division; no runtime codegen; **no strobing / rapid full-screen flashing**
  (photosensitivity on a TV, not aesthetics); original work only (§3.8).
- The scene must look alive at silence (values decay to calm, not black) and visibly *different*
  with music — "same muted" is a failed scene.
- `PreviousFrame`'s **alpha is reserved** for `SmoothAudio`. Never store state in it.

## 3. Lessons this project already paid for

Each is real; pointers go to the full story.

1. **GLSL-shaped HLSL is a rewrite, not a port.** Walk the conversion table line by line.
   Almost every historical pipeline bug came from eyeballing this. (Scenes CLAUDE.md.)
2. **The "90di" seam is `atan2`'s branch cut.** `atan2` jumps 2π across the left horizontal
   ray; feeding that raw angle into anything periodic (spectrum lookups, palette phases) cuts
   a hard seam there — 18 scenes had it. Fixes: mirror (`abs(a)/PI`), blend across the seam,
   or drop the angle. And the meta-lesson, from the regression that followed: **when one fix
   produces the same complaint on every file it touched, suspect the shared input, not the
   edit** — the true root cause was missing per-band normalization upstream.
   (`docs/visualizer-scene-cleanup-handoff.md` §2, `docs/visualizer-harness-log.md` 2026-08-09.)
3. **The full-screen white wash has three recipes**, all shipped once: degenerate parameter
   combinations that make a field identically zero (`n == m` standing waves); feedback gain
   ≥ 1 that blooms to white; unguarded division leaking `inf`/`NaN`. Check degenerate cases by
   hand whenever parameters vary. (Scenes CLAUDE.md, "Bugs this project has actually hit".)
4. **Feedback alpha is not yours.** A cellular automaton stored state in `PreviousFrame.a`;
   the host then cleared alpha to 1 and every cell read "alive" — a full-screen flash on each
   scene switch. The clear is now `(0,0,0,0)`, but the rule stands. (Harness log.)
5. **Per-frame behavior is frame-rate behavior.** Trail decays and smoothing constants change
   character with fps; an uncapped harness at 1500–2000 fps once corrupted a whole audit
   ("too fast" verdicts that were really fps). ⚠ **This is not just history — `VisualizerDesktop`
   presents uncapped today** (§0.6), so the same trap is live in the current tooling. In the app,
   vsync makes 60 fps the truth — but
   the lesson generalizes: prefer time-based (`Time`/`DeltaTime`) motion, and treat per-frame
   constants as tuned-for-60. Also: **every "too fast"/"not reactive" verdict in
   `visualizer-audit.txt` predates a seven-way audio-pipeline rebuild and is stale** — never
   act on those notes without re-viewing under the current build.
6. **The signal only means what the pipeline measured.** A 1/N vs 2/N FFT convention
   difference would have made every band read +6 dB hotter in-app than where scenes were
   tuned — invisible by reading code, found only by measuring. Verify signals empirically
   (the visualizer debug panel, Settings → Visualizer, shows the exact values reaching the
   GPU), not by assumption.
7. **Half the library is one template, and it still is.** Of the first 100 scenes: 65 shared the
   identical aspect-setup line, 51 the same cosine-palette one-liner, 20 the same byte-level
   angular spectrum lookup. Noah's audit names the result: *"another flower"*, *"more damn
   flowers"*, *"does not seem unique"*. A re-count on 2026-08-16 across the current 74 files
   found 35 aspect-line clones, 15 palette-line clones, 41 sharing the closing vignette pair —
   **30 of 70 release-eligible scenes are still that one template.** It is written out literally
   at the top of [`visualizer-scene-manifest.md`](visualizer-scene-manifest.md). **New scenes
   must differ in structure, not constants.** (Cleanup handoff §3.)
8. **Licensing is a hard rule, not a style rule.** MIT project. Never copy/port/derive from
   MilkDrop `.milk` presets, `ns-eel2`, or `MDropDX12`; Shadertoy's default license
   (CC BY-NC-SA) is incompatible and translating GLSL→HLSL does not launder a derivative.
   *Techniques* aren't copyrightable — implement from written descriptions, from first
   principles. (Scenes CLAUDE.md rule 3; cleanup handoff §5.)
9. **For "which feels right" questions, build a lab, don't guess.** Three rounds of guessing
   smoothing constants from prose produced three wrong answers; `debug-smoothing-lab.hlsl`
   (8 candidates, one signal, human picks by eye) settled it in one pass. Two rules make a lab
   readable: never show lag through something already oscillating (use a scrolling time
   trace), and draw the raw input behind every lane. (Harness log, 2026-08-09.)
10. **Measure honestly or don't cite the number.** GPU ms means resolution + adapter name,
    always. VM/WARP adapters are meaningless. An Iris Xe is roughly ¼–½ a Series S — a rough
    screen, not a verdict. Console measurement is the only authority; every `tier` value in
    `scenes.json` today is an unverified guess. **In author-only mode you have measured nothing
    — write `"unmeasured"` and move on.** (Harness log; cleanup handoff §5.)

## 4. The taste ledger

From Noah's hand audit of the library (`Visualizer/Scenes/visualizer-audit.txt`). Reactivity
verdicts in that file are stale (§3.5); **structural** preferences are not.

### What he loved, and the structural reason it worked

Not the adjectives — the mechanism. This section exists to be *generative*, so each entry says
what to reuse:

- **`serpent-tunnel` ("A++++")** — one hero object, unambiguous, with the camera *inside* the
  scene rather than looking at it from outside. The tunnel gives infinite depth for free and the
  serpent gives the eye a single thing to track. **Reusable move:** one protagonist + one
  environment that implies infinity.
- **`hypercube-grid` ("epic")** — rigid instancing. Every cell gets *one* rotation applied to the
  whole cell, so edges stay razor-crisp instead of smearing. Structure reads as built, not
  painted. **Reusable move:** transform whole instances, never per-pixel angles.
- **`gameoflife` ("epic")** — it has actual *state*. Something persists and evolves across frames,
  so the screen has history and the viewer can watch a thing develop. No stateless scene can fake
  that. **Reusable move:** a real simulation in `PreviousFrame` RGB (never alpha, §3.4).
- **`mandala-blueprint` ("perfect")** — an emergent mechanic. Layers rotate at *integer ratios*,
  so they drift apart and then periodically snap into perfect alignment with no trigger and no
  audio dependency. The scene has an event structure of its own. **Reusable move:** let a
  rhythm emerge from arithmetic rather than from a threshold.
- **`haiku-the-object` ("strange")** — density and strangeness. A hyper-detailed object that
  doesn't resolve into a familiar noun. **Reusable move:** don't over-explain the motif.
- **`audio-prism` ("golden... simple and amazing")** — restraint, and near-zero cost. No loops at
  all. **Reusable move:** one idea executed exactly, not five layered into mud.

Note what is *not* on that list: nothing radial-symmetric, nothing decorative, nothing built from
the template.

### Rejected shapes and comfort ceilings

- **Rejected:** radial "flowers" and fidget-spinner dupes; scenes that don't fill the screen
  (`nautilus-echo` "kinda small... take up most of the screen"); circular viewport crops
  (`nebula-storm` — "fill the screen"); scenes reducible to a spectrum-analyzer graph;
  wiggly-line scenes without a justification.
- **Universal asks:** more reactivity, always — and bind *motion itself* to the music, not
  just color (`electric-dunes`). Keep silhouettes stable unless morph is the point
  (`gems-journey-1`). Anti-alias what shimmers (`psychedelic-magma`).
- **Comfort ceilings:** nothing that swallows the whole screen in one blob (`Calamari`), no
  runaway brightness (`schrodinger`, `maxwells`), no flashing wash (`cymatic-fold-nebula`).

## 5. The entropic research model — inventing the scene

Noah's ideation procedure: seed from genuine entropy, decode to letters, mine the letters for
meaning, and grow whatever survives into a scene. The point of the entropy is **forcing
divergence** — it walks you away from the template attractor (§3.7) and from your own habits.
Treat it as a creativity *constraint generator*, not an oracle: the letters supply the seed, you
supply the art.

### Step 1 — Get your seed. Do not draw it yourself.

**Your seed is supplied in the prompt.** [`shader-entropy-seeds.txt`](shader-entropy-seeds.txt)
holds 40 pre-drawn strings; the operator hands you exactly one and strikes it off. This is
deliberate: a model asked to "draw entropy and log it" can produce a plausible-looking log without
drawing anything, and nobody downstream can tell. Supplying the seed makes the divergence real
rather than reported.

If no seed was supplied, **stop and ask for one** rather than inventing a string. If you have a
shell and are told to draw your own, the honest draw is:

```powershell
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$bytes = New-Object byte[] 256; $rng.GetBytes($bytes)
$letters = -join ($bytes | Where-Object { $_ -lt 234 } |
    ForEach-Object { [char](65 + ($_ % 26)) })
```

Base-26, keeping bytes `< 234` (26 × 9 — rejection sampling removes modulo bias). One draw yields
~230 letters.

### Step 2 — Mine for meaning (a few passes, a few letters at a time)

Scan the string in passes, loosest match last:

1. **Exact words**, length ≥ 3.
2. **Near-words** — one substitution/insertion away (`CRIX` → *crickets*).
3. **Pronounceable fragments** that suggest a word or a pairing.
4. **Visual patterns in the letters themselves** — doubles (`OO` → rings/eyes), mirrors,
   runs — these seed *geometry*, not nouns.

Work the *whole* string, not the first forty letters. Apply the filters **now, before you get
attached**: the idea must be **family-friendly** (a Store app on a living-room TV — nothing
violent, frightening, or gross-out) and **comfort-safe** (no strobe-compatible concepts, §2).
Compound two fragments if one alone is thin. Discard rather than talk yourself into a marginal
concept — but you get **one** seed, so mine it properly before declaring it barren.

### Step 3 — Gate the hit before expanding

Three questions, answered in one line each, *before* any art direction. **Answer them in writing;
an unanswered gate is a failed scene.**

- **Feasible?** Expressible as a procedural ps_5_0 pixel shader: constant loop bounds,
  ≤ 64 raymarch steps, no assets, legible at ten feet, alive at silence.
- **Novel?** Open [`visualizer-scene-manifest.md`](visualizer-scene-manifest.md). Name your
  scene's **structure family** and the 2–3 closest existing ids *from that table*, then state the
  structural difference — geometry family, motion, state, feedback use. Not palette constants.
  ⚠ **If your family is `TEMPLATE-POLAR` or `TEMPLATE-CARTESIAN`, you have failed the gate.**
  Those two families are 30 of 70 scenes and are closed. Redraw from the concept, targeting one
  of the families the manifest's census marks underused.
- **Does it earn a look?** Which of the six reusable moves in §4 does it use — a protagonist, an
  implied infinity, rigid instancing, real persistent state, an emergent mechanic, or deliberate
  strangeness? "None" is a legal answer exactly once, if the idea is genuinely doing something
  else; it is not a legal answer twice.

### Step 4 — Expand along fixed axes

Grow the fragment into a concept by filling every axis — the reactivity map is the axis that
makes it a music visualizer rather than a screensaver:

| Axis | Question |
|---|---|
| **Motif** | The one bold shape/character, legible at ten feet |
| **Signature motion** | One movement that belongs to this scene alone |
| **Palette story** | 2–4 hues *with a reason* |
| **Reactivity map** | ≥ 3 distinct signals visibly driving ≥ 3 distinct elements, at least one of which moves *geometry*, not just brightness |
| **Personality** | A name and one behavioral quirk |
| **Rest state** | What silence looks like — designed first, not as a fallback |

The id comes last and is **permanent** (§1): kebab-case, from the concept, not from the raw
fragment unless the fragment is genuinely right.

### Worked draws — three, deliberately unlike each other

⚠ **These illustrate the *procedure*, not the *destination*.** Three are shown rather than one
because a single example is a magnet: with one firefly scene on the page, the next twelve scenes
come back as swarms. **Do not build any of these three, and treat their motifs — fireflies,
tide-pools, cartography — as used up.** What to copy is the shape of the reasoning: mine, gate,
name the family, name the difference.

**Draw A → agent field.** Fragments `CRIX` → crickets, `ZHTAR` → star, exact run `YIPPY`.
Compound: a dark summer meadow where each cricket chirp is a blink of light. Family
`CLOSED-FORM-SIM` (hashed agents, pure-`Time` paths, no loop over audio). Nearest:
`firework-bloom`, `void-core` — both radial burst/starfield geometry; this is free-drift agents
with blink synchrony. Move used: real emergent mechanic (synchrony). Rest state: dim ember drift.

**Draw B → physical field.** Fragments `TIDL` → tidal, `POOL`, doubled `LL`. Compound: a
rock-pool surface seen from directly above, with interference rings from drips. Family
`CLOSED-FORM-SIM` — superposed circular wavefronts, closed-form, plus caustic bands from the
gradient. Nearest: `chladni-cymatics` (also a standing-wave field, but quantized plate modes and
monochrome nodal lines), `neon-ripple` (ring train, but no interference). Difference: *interfering*
sources, so the pattern is never radially symmetric. Move used: emergent mechanic — beat patterns
appear where sources fall in and out of phase. Rest state: one slow drip every few seconds.

**Draw C → structural/graphic.** Fragments `MAPP`, `GRID`, mirrored run `XYYX`. Compound: an
antique chart of a coastline that keeps redrawing itself, contour lines migrating as the "survey"
updates. Family `EXACT-2D-SDF` (a ⭐-dense, underused family). Nearest: `mandala-blueprint`
(drafting aesthetic, but fixed concentric primitives), `sacred-yantra` (layered exact SDFs, but
radially symmetric). Difference: an *asymmetric, non-repeating* subject; contour topology changes
rather than rotating. Move used: deliberate strangeness plus real persistent state (the survey
accumulates in `PreviousFrame` RGB). Rest state: the chart sits still and only the compass rose
breathes.

## 6. Definition of done

### Author-only mode (default)

- [ ] `.hlsl` in place, kebab-case, unique against the manifest; `#include "_common.hlsli"`;
      exact `main` signature.
- [ ] Zero GLSL leftovers (re-check `mod`); constant loop bounds; raymarch ≤ 64; feedback < 1;
      guarded divisions; no alpha state in `PreviousFrame`; `WriteAudioMemAlpha` present iff
      `SmoothAudio` was called.
- [ ] Not the template. State the structure family in the header comment and confirm it is
      neither `TEMPLATE-POLAR` nor `TEMPLATE-CARTESIAN`.
- [ ] Reactivity map honored — ≥ 3 signals on ≥ 3 elements, at least one driving geometry, and a
      designed rest state.
- [ ] Header comment carries: the **seed number and the fragments mined from it**, the structure
      family, the nearest existing ids and the structural difference, and the reactivity map.
- [ ] `scenes.json` entry text supplied: `id`, `file`, `displayName`, `tier: "both"`,
      `notes: "unmeasured"`.
- [ ] Closing line: **"unbuilt — not compiled, not rendered, not measured."** No other label.

### Integrated mode (adds)

- [ ] **Debug x64 and Release x64 (`SideloadOnly`) both build**, the Release log shows both
      .NET Native stages (`Processing application code`, `Generating native code`), the build
      log shows *your scene's* fxc line with no warning, and the `.cso` exists and is newer
      than the `.hlsl`. Portable test suites run green (shader work shouldn't touch them;
      run them anyway — every checkpoint).
- [ ] Visual check goes through the real app per `docs/dev-box-render-check.md` — **ask Noah
      to put a song on the Player**; don't drive multi-step interactions with injected input.
      The visualizer debug panel (Settings → Visualizer) confirms the signals your bindings
      actually receive.
- [ ] Report with the repo's three labels, never conflated: **build-clean** (what you can
      reach yourself), **render-verified** (dev-box capture, static layout at rest), and
      **hardware-verified** (real Xbox + controller + real music — scheduled, Noah's hands).
      A build-clean stop must enumerate exactly what went unverified, as a checklist the next
      hands-on pass can execute.

## Appendix — the batch prompt

Paste this per call, one scene per fresh session, one unused seed each. Nothing else is needed.

```
You are authoring one new HLSL visualizer scene for Lanternfish.

Read, in this order and in full:
  docs/shader-authoring-packet.md
  XboxMusicPlayer/Visualizer/Scenes/CLAUDE.md   (skip "Historical workflow - retired harness")
  XboxMusicPlayer/Visualizer/Scenes/_common.hlsli
  docs/visualizer-scene-manifest.md
Then read 3 existing scenes from 3 different structure families, chosen from the manifest.

You are in AUTHOR-ONLY MODE (packet section 0.5). You do not build, deploy, render, or
measure, and you claim no verification label.

Your entropy seed is SEED <NN>:
<paste the seed's letters here>

Follow packet section 5 exactly: mine the seed, answer all three gates in writing, expand
along the six axes, then write the file. Deliver exactly ONE scene:
  1. the complete .hlsl file
  2. its scenes.json entry
  3. the section-6 author-only checklist, each box answered

Hard constraint: if your structure family is TEMPLATE-POLAR or TEMPLATE-CARTESIAN, you have
failed. Redraw from the concept into one of the families the manifest's census marks underused.
```
