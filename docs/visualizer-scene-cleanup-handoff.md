# Visualizer scene cleanup — handoff

> ## ✅ CLOSED 2026-08-09 — this work order is DONE. Read it as history.
>
> Every authorized item shipped, and Noah then lifted the STOP markers ("just do it all") so
> §4's items 3–5 went too. Items 1–2 (`ModPositive`, family C), item 3 (families A/B, the 90di
> seam) — all done. The audit-file reconciliation and the 60 fps cap were already done when
> this was written.
>
> ⚠️ **§5's "re-check every 'too fast' verdict" warning is STILL LIVE and got worse.** Those
> verdicts have now been invalidated a second time — the audio pipeline changed in seven ways
> after this document was written. Do not act on `visualizer-audit.txt`'s reactivity notes.
>
> ⚠️ **§2's fix-option advice is superseded.** Option 1 (mirror) was applied uniformly, and it
> *caused a regression* — the real cause of the reported symptom was missing per-band
> normalization upstream, not the angle mapping. See
> [`docs/visualizer-harness-log.md`](visualizer-harness-log.md)'s 2026-08-09 section.
>
> §3 (half the library is one template) and the per-scene creative requests in §4 item 5 remain
> genuinely open. Everything else here is finished.

**Written 2026-08-09 by Opus 5 for a Sonnet session.** This is mostly still a work order, not a
changelog — the only things actually implemented so far are the audit-file reconciliation
(§1), the `string-matrix.hlsl` recovery (§1), and the 60fps harness cap (§5, done). **Items 1–2
in §4 (the `ModPositive` helper and the family-C `fmod` fixes) are now explicitly authorized —
Noah asked for this handoff to get that mechanical work started.** Item 3 (the 90di seam fix,
§2) still needs his sign-off on which option before a sweep — see §2's own note. Items 4–5 are
unauthorized; don't start them without asking.

**UPDATE 2026-08-09 (Sonnet session, same day) — Items 1 and 2 are DONE.**
- `ModPositive(x, y)` added to `_common.hlsli`, right next to `SpectrumAt`, matching
  `scenes/CLAUDE.md`'s prescribed signature exactly.
- All three family-C sites fixed (§2C): `metaloil.hlsl` (all 3 — `suitAngle`, `suitID`,
  `kaleiAng`), `cymatic-fold-radiant.hlsl` (the kaleidoscope fold `ang`), `glitter-scales.hlsl`
  (the row-stagger `gridUV.x`). `gameoflife.hlsl` and `mandala-blueprint.hlsl` were left
  untouched, as instructed — their `fmod` calls are already correct.
- **Verified by compiling, not just by reading.** Live music-reactive re-verification per §4
  item 2's own instruction ("hot-reload, confirm the seam is gone... with real music playing")
  was **not done** — that needs a display and ears, which this pass didn't have. What *was*
  done: all 69 `.hlsl` files (all of them, not just the 3 touched) were compiled offline as
  `ps_5_0` through `Vortice.D3DCompiler`, using the identical string-replace `#include`
  preprocessing `VisualizerHost.ReloadShader()` uses, so this is a real proxy for "does the
  harness accept this file," just not "does the seam actually look fixed." 69/69 compiled clean.
- **`scenes.json` was also pruned** (mentioned in §1 as "raise it before the port," but Noah
  authorized it directly in this session): the 31 dangling entries for already-deleted scenes
  are gone. 69 entries for 69 files now, 1:1. No `id`/`displayName`/`notes` changed on the
  surviving 69 — this was a subtraction only, nothing renamed, so no permanent `id` was touched.
- **Still open, unauthorized, not started**: the `Calamari.hlsl` vs `calamari-crystal.hlsl`
  naming decision, `Time`-not-reset-on-scene-switch, the `SmoothAudio`→cbuffer rewrite, and
  re-judging any "too fast" audit verdicts under the cap. **Next real step is Noah running
  the harness himself** — no pass in this thread has had eyes on a screen yet.

**UPDATE 2026-08-09 (same session, later) — Noah said "just do it all, forget the STOP
markers," so families A/B are now also fixed, pending his eyes-on review + a planned Opus
pass to catch regressions.**

- **All 18 family-A/B scenes fixed with fix option 1 (mirror: `abs(a) / PI`)** — the
  cheapest of §2's three options, applied uniformly rather than picked per-scene, since no
  one had watched any of them run yet to judge the trade-off. Family A's `SpectrumAt`
  lookups became `SpectrumAt(abs(a) / 3.14159265)`; family B's palette-phase terms became
  `abs(a) * k` (or `abs(a) / 6.2831853` where the original divided by 2*PI). Every edited
  line carries a `// 90di fix` comment pointing back here.
- **`rainbow-archway.hlsl` had the family-A pattern too** (`frac(0.5 + a / 6.2831853)` —
  same bug, addends swapped) but wasn't in the original 12-scene list — found and fixed in
  this pass, so families A/B are now 19 sites across 18 files, not 18.
- **`neon-maelstrom.hlsl` had a second, previously-uncataloged 90di site**: its `swirl`
  variable (`a + 1.6/r + Time*(...)`) feeds both `sin(swirl*3.0)` (safe — the `*3` makes the
  jump an exact multiple of `2*PI`) and a palette phase `swirl*0.025` (not safe — arbitrary
  coefficient). Fixed by mirroring `a` before building `swirl` for the palette use only, so
  the `sin` term's phase is untouched. Flagging because it means the original 18/20-scene
  count in §2 (from a grep-shaped sweep, not a semantic one) may have missed others in scenes
  outside these 18 — not re-swept beyond what this pass touched.
- **`nautilus-echo.hlsl`'s `shell` term deliberately left alone** — its `0.055 * a` is the
  spiral's own geometry (unwrapped angle isn't available from `atan2`, so any single-turn
  spiral has this by construction), not the reported hue-clip bug. Only its separate palette
  line was mirrored. Don't "fix" the spiral term without treating it as a design decision
  first — mirroring it would flatten the spiral into a static ring.
- **Verified the same way as items 1–2**: all scenes (72, after the new files below)
  recompiled clean offline through the harness's own `Compiler.Compile` path. **Not**
  verified: whether the mirror fix actually reads well once the seam is gone and whether it
  changes the art too much (it's the "cheapest, but a real aesthetic change" option per §2 —
  some of these 18 may want option 2 or 3 instead once someone's looked). That judgment call
  is exactly what the planned Opus pass is for.

**Also done this pass, unrelated to the seam fix: three `audio-prism` shape variants**,
Noah's favorite scene, per his direct request —
`audio-prism-triangle.hlsl`/`audio-prism-octagon.hlsl`/`audio-prism-starburst.hlsl`. All
three keep the original's audio pipeline (`SmoothAudio`, prism color dispersion, distant
core light, corner vignette) and swap only the tunnel cross-section: triangle and octagon
just change the original's `sides` fold constant (3 and 8 instead of 6 — this fold is
provably 90di-safe already, since `frac` in HLSL is always non-negative and `segment` evenly
divides `2*PI`, so nothing needed fixing there). Starburst is a structurally different
family: a continuous `cos(angle * points)` radius ripple (a gear/star silhouette) instead of
a folded flat-walled polygon, with `points`/pulse depth breathing on `Bass`. Each has a
distinct color dispersion (amber, cyan, emerald/violet) so they don't read as reskins of
each other or the original. Added to `scenes.json` with placeholder notes flagging they're
in the same no-loop cost class as the original. **Not yet seen running** — same caveat as
everything else in this update.

**Read `XboxMusicPlayer/Visualizer/Scenes/CLAUDE.md` first.** Its old harness workflow is historical:
the HLSL source now compiles through the Lanternfish app project.
That folder is a separate world from the UWP app: plain HLSL, its own rules, none of the
.NET Native constraints. The repo-root `CLAUDE.md` does not apply to shader files.

---

## 1. Where things stand

Noah audited all 100 scenes by hand on real hardware and wrote one line of verdict per scene
into `scenes/visualizer-audit.txt`. He then **deleted 32 of them himself**. One was recovered
(below), so **69 scenes remain** and the audit has 69 entries.

The audit file has been reconciled against the folder:

- **32 entries for deleted scenes were removed.** They were noise — the file now describes
  only what exists.
- **One entry (`string-matrix-aurora.hlsl`) said exactly `dupe` and nothing else.** The scene
  it duplicated had been deleted, so "dupe" no longer referred to anything. Per Noah's
  instruction it now reads **`re-evaluation pending`** — judge it on its own merits. He rates it
  highly: *"string-matrix-aurora is badass."*
- **`string-matrix.hlsl` was recovered from git** (`e377315`) and is back on disk with a fresh
  audit line. Noah thought it was lost and was ready to have it recreated from memory; it was
  only deleted, never lost. He calls it *"a little boring"* next to the aurora variant, but the
  concept is intact and specific — 64 vertical strings, one per FFT band, each vibrating as a
  real standing wave — so it is worth a second look rather than a rewrite.
- Every surviving scene has an audit line. There are no unaudited files.

⚠️ **`scenes.json` was not pruned and now has 100 entries for 69 files — 31 are dangling.**
The harness doesn't care (it discovers `.hlsl` by scanning the folder), so this is invisible
today and will become a real bug the moment the scenes are ported into the app, which *will*
read that registry. Left alone deliberately: Noah asked for no changes beyond the frame cap,
and pruning a registry whose `id` values are permanent saved-settings keys is not a thing to do
unasked. **Raise it before the port.**

Two other surviving entries mention "dupe" but say more than that
(`velvet-ribbon.hlsl - boring/dupe`, `wormhole-halo.hlsl - flower, dupe`). Those were left
exactly as written — the instruction was specifically about notes that say *only* "dupe".

---

## 2. ⚠️ The "90di" root cause — read this before touching any scene

"90di" is Noah's shorthand, coined mid-audit, for a defect he reports on roughly fifteen
scenes: *"the color clips radially at 90 degrees left on the circle."*

**It is one bug with two expressions, and the first theory about it was wrong.** The initial
guess was HLSL's `fmod` (which truncates toward zero, so it returns negative values where GLSL's
`mod` would not — the trap `scenes/CLAUDE.md` already documents). That theory does not survive
contact with the data: **only 5 scenes use `fmod` at all**, and most of the 90di-flagged scenes
are not among them.

The actual cause is **`atan2`'s branch cut**. `atan2(p.y, p.x)` returns `(-π, π]`, and it jumps
by a full `2π` across the **negative-x axis — the left horizontal ray**, which is exactly where
Noah sees the seam. Any scene that feeds that raw angle into something periodic inherits a hard
discontinuity along that ray. Two families, and a scene can be in both:

### A. Angular spectrum lookup — 12 scenes

```hlsl
float band = SpectrumAt(frac(a / 6.2831853 + 0.5));   // a = atan2(p.y, p.x)
```

At `a = ±π` the argument wraps `1 → 0`, so the sampled band jumps from the **highest**
frequency straight to the **lowest** across that ray. Reads as a hard radial cut.

`color-centrifuge`, `electric-bloom`, `glass-radiance`, `helix-cascade`, `lunar-torus`,
`neon-maelstrom`, `orbital-bloom`, `rainbow-fan`, `serpent-lattice`, `solar-flare`,
`velvet-singularity`, `wormhole-halo`

### B. Palette phase keyed on raw `a` — 8 scenes

```hlsl
float3 col = SomeColor(0.06 + band * 0.82 + a * 0.04);   // cosine palette
```

**This is the one that names the bug.** The palette is `cos(2π · t)`, so a `2π` jump in `a`
scaled by `0.04` shifts the palette argument by `≈ 0.25` — **a quarter of the cycle, i.e. 90° of
hue**, on the left ray. "90 degrees left" is a *hue* rotation, not a geometric angle. That match
is what confirms this diagnosis rather than merely fitting it.

`chromatic-pulse`, `color-centrifuge`, `liquid-neon`, `nautilus-echo`, `prism-storm`,
`prism-velocity`, `rainbow-archway`, `rainbow-fan`

**18 distinct scenes across both families** (some appear twice).

### C. Genuine `fmod` misuse — 3 scenes, a separate real bug

- **`metaloil.hlsl`** — 3 sites, segment size `PI * 0.5`, and
  `suitID = floor(fmod(ang / (PI*0.5), 4.0))` goes negative on half the screen → wrong sector
  colors. Noah's note says *"it was a mistake in the first place... might be doing unnecessary,
  malformed calculations"* — he's right.
- **`cymatic-fold-radiant.hlsl`** — `abs(fmod(ang, seg) - seg*0.5)`, kaleidoscope fold breaks on
  the negative half. Matches his *"the glow overlapping clips in some places, where the radially
  symmetrical cuts occur is obvious."*
- **`glitter-scales.hlsl`** — `step(1.0, fmod(gridUV.y, 2.0))`; the row stagger silently stops
  applying on one half. Milder, reads as a seam.

**Not bugs, don't 'fix' them**: `gameoflife.hlsl` (uses the `+ gridSize` positive-bias guard
correctly) and `mandala-blueprint.hlsl` (`fmod` on a loop index, always non-negative).

### Suggested fix direction — confirm with Noah before a sweep

The safe general move is to stop feeding a discontinuous angle into a continuous function.
Options, roughly in order of how little they change the art:

1. **Mirror instead of wrap**: use `abs(a) / PI` (`[0,1]`, continuous at `±π`, discontinuous
   nowhere). Cheapest, but makes the scene left-right symmetric — a real aesthetic change.
2. **Blend across the seam**: sample the band twice and crossfade over a narrow angular window.
   Preserves the look, costs one extra sample.
3. **Drop the angle entirely** where the scene doesn't need it — several of these read fine on a
   radial lookup (`chromatic-pulse` already uses one for its band and still has family-B's hue
   jump, so it only needs the palette term fixed).

`scenes/CLAUDE.md` prescribes a `ModPositive` helper for the family-C cases but **it is not
defined in `_common.hlsli`, and zero scenes use it**. Adding it there would make the correct
thing the easy thing and is worth doing regardless of which option above is chosen.

**Do 2–3 scenes, get them looked at, then batch.** That is the folder's own working rule and it
applies doubly here, because every option above changes how the art looks.

---

## 3. The other structural finding: half the library is one template

Measured across the original 100 (proportions hold for the surviving 69):

| Signal | Count |
|---|---|
| Identical aspect-correct setup line | 65 / 100 |
| Same cosine-palette one-liner | 51 / 100 |
| Byte-identical `SpectrumAt(frac(a/TAU + 0.5))` | 20 / 100 |
| ≤ 25 lines total | 49 / 100 |

`neon-orbit` and `rainbow-fan` were the *same shader with different constants* — same palette
helper, same `r`/`a`, same band lookup, two `exp(-k*abs(r-…))` ring terms, same vignette. This is
the mechanical explanation for Noah's recurring audit complaints: *"another flower"*, *"more damn
flowers"*, *"does not seem unique to me"*, *"i blame gpt"*. He has already deleted many of them.

**Do not mass-produce more scenes from this template.** New scenes should differ in structure,
not in constants.

---

## 4. Suggested order of work

0. ~~Cap the harness to 60fps.~~ **Done** — see §5. Everything below should be judged capped.
1. **▶ START HERE — add `ModPositive` to `_common.hlsli`.** Authorized. Small, unblocks family
   C, prevents recurrence. Signature per `scenes/CLAUDE.md`'s own prescription:
   `float ModPositive(float x, float y) { return x - y * floor(x / y); }`. Add it once, next to
   `SpectrumAt`, don't redefine it per-scene.
2. **▶ Fix family C** (`metaloil.hlsl`, `cymatic-fold-radiant.hlsl`, `glitter-scales.hlsl` —
   §2C). Authorized. Narrow and mechanical: replace each flagged `fmod(x, y)` with
   `ModPositive(x, y)`, rebuild, hot-reload, confirm the seam is gone with the harness running
   **capped** (§5) and real music playing. **Do not touch `gameoflife.hlsl` or
   `mandala-blueprint.hlsl`** — their `fmod` calls are already correct (§2C explains why); a
   blind find-and-replace across the folder would break them.
   - Leave `metaloil.hlsl`'s "might be doing unnecessary, malformed calculations" concern for a
     separate pass — fix the seam, don't rewrite the scene, unless something else looks visibly
     broken once the seam is gone.
3. **✋ STOP before this one — families A/B (§2), 18 scenes.** Not authorized yet. Three fix
   options are listed in §2 and they are not equivalent — they change how the art looks by
   different amounts. Report back with 1–2 scenes fixed under whichever option seems most
   promising and let Noah pick before sweeping the rest.
4. **✋ Contact-sheet exporter** — proposed, not authorized. Don't build it unasked.
5. **✋ Per-scene creative requests in `visualizer-audit.txt`** — not authorized, and most of
   them depend on re-judging under the 60fps cap first (§5) anyway.

---

## 5. Things not to get wrong

- ✅ **The 60fps cap is DONE** (2026-08-09) — it is the one thing on this page that has been
  implemented. CPU frame pacing in `Program.cs`, **ON by default**, **F** toggles it, and the
  title bar always states the mode. Chosen over `Present(1, …)` vsync because vsync locks to
  the monitor (a 144Hz panel wouldn't give 60) and because a previous session uncapped Present
  deliberately so wall-clock fps couldn't mask real cost. GPU ms comes from timestamp queries
  and measures GPU work, not wall clock, so it stays authoritative either way.
- ⚠️ **Therefore: re-check every "too fast" verdict in the audit before acting on it.**
  Noah caught this himself mid-audit — *"i need the visualizer harness to be limited, if i said
  slow it down before it might just be because the fps was 1500+"*. `prism-velocity` (~2000fps),
  `serpent-lattice` (~2000fps) and `holographic-koi` are explicitly suspect, and any note about
  trails, smoothing or speed may be an artifact. **Do not "slow down" a scene without re-viewing
  it capped first.** Time-driven motion was never affected; per-frame work — `PreviousFrame`
  trail decay and `SmoothAudio` — was.
- **Every `tier` value in `scenes.json` is an unverified guess**, and the 12 ms budget has never
  been measured on a console. The authoring machine reports a **VMware SVGA 3D** adapter, so GPU
  timings from it are meaningless — `scenes/CLAUDE.md` says to check the adapter line on startup
  for exactly this reason.
- **These scenes do not ship yet.** They live only in the harness; the app currently renders the
  ambient `SpectrumVisualizerControl`. Porting them in is a separate, larger piece of work
  (registry, picker UI with a design gate, Xbox perf pass).
- **Licensing, if third-party shaders come up**: attribution satisfies BY and does nothing for NC
  or SA. Shadertoy's default with no stated license is **CC BY-NC-SA 3.0** — NonCommercial is
  incompatible with a Store app and ShareAlike with this MIT repo. Translating GLSL→HLSL does not
  launder it; a rewrite from someone's source is still a derivative work. Permissive only (CC0 /
  MIT / BSD / Apache-2.0), license text preserved in-file. Techniques and algorithms aren't
  copyrightable — implementing one from a written description is unrestricted, and that's the
  route to use. Note this would also amend rule 3 in `scenes/CLAUDE.md`, which currently forbids
  derived work outright.
