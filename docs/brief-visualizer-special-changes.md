# Brief — visualizer "special changes" pass

> **For:** an OpenCode model working the eight notes in
> `XboxMusicPlayer/Visualizer/Scenes/visualizer special changes.txt`.
> **Written:** 2026-08-16, after Noah's library cull and folder reorganization.
> **Prerequisite reading:** [`shader-authoring-packet.md`](shader-authoring-packet.md) (§0.5
> operating mode, §2 contract, §3 lessons), `XboxMusicPlayer/Visualizer/Scenes/CLAUDE.md`
> (skip "Historical workflow — retired harness"), `_common.hlsli`.
> You do **not** need [`visualizer-scene-manifest.md`](visualizer-scene-manifest.md) — that
> governs *inventing* scenes, and every item here edits an existing one.

## What is different about this pass

You are **modifying existing scenes**, not authoring new ones. The entropic ideation procedure
(packet §5) does not apply and you should not run it. The novelty gate does not apply. What does
apply: the HLSL contract, the hard rules, and the honesty rules about verification labels.

**You are in author-only mode** (packet §0.5) unless told otherwise: you edit `.hlsl`, you do not
claim a build, a render, or a measurement. Every diagnosis below is reasoned from source and is
labelled as such — several are confident, none are render-confirmed. Say so in your report.

### ⚠ If you are given `VisualizerDesktop` to preview with — read this first

A desktop preview project (`VisualizerDesktop/`) landed 2026-08-16. It hot-reloads a single
`.hlsl`, compiles at `ps_5_0` (the same profile the real build uses), captures WASAPI loopback so
real music drives it, and mirrors the **full current cbuffer** including the shelf and loudness
fields. That makes it a genuinely useful instrument for this pass — most of these eight notes are
about things you can only judge by looking.

Two hard caveats, and the first one is disqualifying for half the items here:

- **It runs uncapped — `_swapChain.Present(0, PresentFlags.None)`.** The shipped app is
  `Present(1, 0)`, vsync-locked to 60 fps. This is the exact configuration that corrupted a whole
  scene audit once (packet §3.5): at 1500–2000 fps, anything expressed **per frame** rather than
  per second changes character completely — a `prev * 0.84` feedback trail has a ~110 ms half-life
  at 60 fps and about 3 ms at 2000 fps, so trails simply vanish and motion reads as far too fast.
  **Items 2 (`crystalline-accretion`), 6 (`kinetic-facade`), and any judgement about pacing or
  trails cannot be assessed honestly in this preview until it is capped.** Time-driven motion
  (`Time`, `DeltaTime`) is unaffected and is safe to judge.
- **It compiles at runtime with `D3DCompile`; the app compiles ahead of time with `fxc /O3`, and
  Xbox forbids runtime shader compilation outright.** Rendering in the preview is therefore *not*
  evidence that the scene builds in the app. The `fxc` line in the build log is.

So: use it to answer "does this look right," never to answer "is this fast enough" or "does this
compile," and treat any per-frame timing verdict from it as unreliable. A preview render is still
not `render-verified` in this repo's sense — that label means a capture from the real app per
`dev-box-render-check.md`.

## Mechanics you will get wrong if you don't read this

1. **The folder these scenes live in does not compile.** `CompileVisualizerScenes` globs
   `Visualizer\Scenes\*.hlsl` — **non-recursive**. Everything under
   `keep pending special changes\`, `keep over reactive\`, and `keep under reactive\` is invisible
   to the build and ships in no package. That is deliberate; those are Noah's holding pens.
2. **So each finished item ends by moving the file to the Scenes root.** A scene in a subfolder
   cannot even be checked by `fxc`, so leaving it there means nobody finds out whether it
   compiles. Move it, then add its `scenes.json` entry. If Noah rejects the result on render he
   drags it back in two seconds — that is cheaper than an unverifiable edit.
3. **The scene id is the filename stem, and it is permanent once shipped.** Renaming a *shipped*
   id is forbidden (it is a saved registry key). The one rename below is legal precisely because
   that scene has never been release-eligible — see item 1.
4. **Do not touch the three curated fallback ranks** (`celestial-sound-rings` 1,
   `chladni-cymatics` 2, `audio-prism` 3).
5. **`scenes.json` was just rewritten** to exactly the 35 scenes now in the root. Add a row when
   you move a scene in; keep the existing key order (`id`, `file`, `displayName`, `tier`,
   `notes`), `tier: "both"`, and `notes: "unmeasured"` — never a guessed millisecond figure.
6. ⚠ **`Scenes\*.cso` output is globbed unconditionally at package time, so deleted and moved
   scenes keep shipping from stale `.cso` files until someone clears them.** 40 orphans were
   deleted on 2026-08-16 and the generated folder is correct as of that commit. If you move
   scenes around and the app still lists something you removed, that is this — delete the
   orphaned `.cso` from `XboxMusicPlayer\Scenes\`, don't go looking for a catalog bug.

## The eight items

Ordered by how much of the note is already diagnosed. Do them in this order; the first two are
the highest-value and the last one is the largest rewrite.

---

### 1. `debug-kinetic-drum` → `mad-scientists-graph`

> *"rename debug-kinetic-drum to mad-scientists-graph"* — and, from chat: *"i actually like it."*

This is the only item that is pure plumbing, and it is first because it is the one Noah has
already approved on sight.

**Why the rename is more than a rename.** `VisualizerSceneCatalog` marks any id starting with
`debug-` as **not release-eligible**, by string prefix. That is the only reason this scene has
never appeared in the Player's picker or the rotation pools. Dropping the prefix promotes it
automatically — no other code changes.

**The rename is legal.** The usual "never rename a shipped id" rule protects saved registry keys.
This id was never release-eligible, so it was never selectable and never persisted as anyone's
`VisualizerSceneId`. Rename it once, now, and then it is permanent.

Do:
- `git mv "keep pending special changes/debug-kinetic-drum.hlsl" mad-scientists-graph.hlsl`
- **Rewrite the header comment.** It currently opens *"DEBUG KINETIC DRUM - a diagnostic scene and
  a shader integration test. Never ship this."* That is now false and directly contradicts the
  build. Keep the seed log, the structure family (`CLOSED-FORM-SIM`), the nearest-neighbour
  reasoning and the reactivity map — those are the parts the packet asks for. Replace the
  diagnostic framing with what the scene actually is.
- `scenes.json`: `{"id": "mad-scientists-graph", "file": "mad-scientists-graph.hlsl",
  "displayName": "Mad Scientist's Graph", "tier": "both", "notes": "unmeasured"}`.
  Straight ASCII apostrophe, not a typographic one.

Do **not** retune the scene. Noah likes it as-is; this item is a rename and a header fix only.

---

### 2. `crystalline-accretion` — the abrupt reset

> *"really cool like a snowflake generator but it has this thing where it starts small gets big
> then resets abruptly, it would be nice if it was smoother"*

**Diagnosed, high confidence: the two crossfade layers have their fades inverted relative to their
scales.** The scene is a two-layer octave Droste zoom, which is the right technique — the header
even explains that it "loops seamlessly and can run forever." The implementation doesn't:

```hlsl
float scale = exp2(layerBlend + fl);
float fade  = (L == 0) ? (1.0 - layerBlend) : layerBlend;   // <-- backwards
```

Walk the wrap. At `layerBlend → 1⁻` the visible layer (fade 1) is L1 at `scale 4`. Immediately
after the wrap, at `layerBlend → 0⁺`, the visible layer (fade 1) is L0 at `scale 1`. The image
jumps two octaves in one frame. That is exactly "gets big then resets abruptly."

For a seamless zoom the *incoming* layer must be the small one fading **in**, and the established
layer must be the large one fading **out**, so that at the wrap the old L0 (scale 2) hands off to
the new L1 (scale 2) — identical content, identical scale, no jump. Which means:

```hlsl
float fade = (L == 0) ? layerBlend : (1.0 - layerBlend);
```

Verify the handoff arithmetic yourself before committing to it rather than trusting this brief —
that is the packet's re-derive rule, and the whole point of the item is that the original author's
reasoning was also plausible-looking.

**Secondary, and fix it in the same pass:** the bass term is *inside* the wrap.

```hlsl
float zoom = Time * 0.16 + max(sa.bass, 0.0) * 0.35;
float layerBlend = frac(zoom);
```

The header calls this "a zoom OFFSET, not a zoom RATE," which is true of the pure-`Time` part and
false once bass moves the phase: a bass swell advances `zoom` and the following decay **reverses**
it, so the flake zooms back out, and any wrap crossed during that wobble is another discontinuity.
Either bind bass to something that isn't the loop phase (nucleus size, edge brightness, branch
thickness), or make its contribution monotonic so it can only ever add.

**Done when:** the zoom is continuous across the wrap by construction — state the argument in the
header comment — and bass can no longer move the phase backwards.

---

### 3 & 4. `lunar-torus` and `rainbow-fan` — the right-hand bias

> *"lunar-torus too much bias to the right probably because bass is weighted higher"*
> *"rainbow-fan same right bias issue"*

**Noah's guess is half right, and the half that's wrong is the half that matters.** Bass *is*
hotter than treble even after the pipeline's spectral tilt — but that alone would not produce a
*directional* bias. The direction comes from the geometry. Both scenes contain:

```hlsl
float r = length(p), a = atan2(p.y, p.x);
float band = SpectrumAt(abs(a) / 3.14159265);
```

`a = 0` is the **screen-right horizontal ray**, so `t = 0` — the lowest, loudest bands — lands on
the right. `a = ±π` is screen-left, so `t = 1` — the highest, quietest bands — lands on the left.
The `abs()` mirrors top against bottom, which is what fixed the old branch-cut seam (§3.2), but it
leaves the left/right axis as a straight bass→treble ramp. The composition is asymmetric by
construction, and no amount of gain tuning removes it.

Three fixes; **the first is recommended** because it removes the bias rather than relocating it:

1. **Fold the spectrum twice around the circle** so it runs bass → treble → bass and both sides
   get the loud end:
   ```hlsl
   float t = abs(frac(a / 3.14159265) * 2.0 - 1.0);
   ```
   Symmetric about both axes, continuous everywhere (the turn points are kinks, not jumps — the
   branch-cut rule bans *discontinuities*, and a C0 kink is fine).
2. **Map the band radially instead of angularly** — `SpectrumAt(saturate(r * k))`. Legitimate, but
   it changes what the scene *is*, so only if the angular read isn't carrying the design.
3. **Rotate the ramp to vertical** (`atan2(p.x, -p.y)`). Cheapest, and merely moves the bias from
   left/right to top/bottom. Use only if Noah says a vertical gradient reads better.

Apply the same fix to both scenes — they are the same bug — but **check the rest of each file for
other raw-`a` uses** before assuming one line is the whole story. `rainbow-fan` in particular also
feeds the angle into its palette (`RainbowFanColor(0.04 + abs(a)/6.2831853 + …)`) and into `fan`,
and those are separate decisions about whether the *colour* should also be symmetric.

⚠ These are both `TEMPLATE-POLAR` scenes (see the manifest). **You are fixing them, not rewriting
them** — do not take the bias note as licence to redesign, and do not "improve" them into a new
scene. Minimal, targeted edits.

---

### 5. `nebula-storm` — the circular viewport

> *"make the storm clouds take up the whole screen not just a circular viewport in the middle of
> a black screen"*

Already in the taste ledger as a standing complaint ("fill the screen"). **Two independent causes,
and you must fix both or the note comes back:**

**Cause A — an explicit radial vignette.** The last line of composition is
`col *= smoothstep(1.9, 0.2, length(uv));` — a hard darkening toward the screen corners. That is
literally painting a circular viewport. Remove it, or replace it with something that doesn't key
on radius.

**Cause B — the bounding sphere is smaller than the frame.** The volume is `Radius = 2.3` viewed
from `camDist = 4.4`, so it subtends roughly ±31° while the vertical half-angle of the projection
(focal `1.3`) is about ±21° — the sphere covers the middle of the frame vertically and falls short
horizontally on a 16:9 target, and outside it the ray contributes nothing but background. Options,
best first:

1. **Stop using a hard sphere.** Fade density with distance from the origin instead of gating on a
   ray/sphere intersection, and march a fixed span in front of the camera. Then there is no
   boundary to see at any aspect ratio. Keep the transmittance term multiplying down so it still
   can't blow up.
2. Grow `Radius` and/or pull `camDist` in until the volume over-covers the frame with margin. Note
   this changes the density integral along the ray, so the cloud will read thicker — retune the
   density scale, don't just enlarge.

⚠ **Whatever you do, check it against a non-16:9 frame in your head.** The letterbox bars are this
project's standard bug detector for exactly this class (packet §1 / `dev-box-render-check.md`), and
a fix that fills a 16:9 window can still fall short on a wider one.

Keep the scheduled-lightning cadence as-is — that mechanism is fine and Noah didn't complain about
it.

---

### 6. `kinetic-facade` — elements approach, block everything, reset

> *"just dont like how the elements come close to the screen slowly to the point they block
> everything then reset but the shapes are cool when they are visible"*

**Diagnosed: the boxes are taller than the lattice spacing, so at volume they merge into a solid
wall the camera flies into.** The lattice period is 1.0 (`frac(posVal + 0.5) - 0.5`), but the box
half-extent in Y is

```hlsl
float h = 0.2 + specA * 1.5 + Bass * 0.5;   // up to ~2.2
```

so a single element can be more than four times the cell spacing and adjacent cells interpenetrate.
The `Bass * 0.5` term is the aggravator because it is **global** — it inflates *every* cell at once,
so a loud passage closes the entire lattice into a wall simultaneously. That is the "block
everything," and the "reset" is the camera passing through the wall into the next clear stretch.

Fix directions, in order:

1. **Bound `h` well under the lattice period** so cells can never merge. If you want tall elements,
   increase the lattice period instead of the box.
2. **Make the drive per-cell, not global.** `specA` is already per-cell and hashed; let that carry
   the variation and reduce or remove the global `Bass` term. Different cells reacting differently
   is also what the taste ledger asks for ("bind different visual elements to different signals").
3. **Give the camera a corridor.** The camera flies straight down the lattice axis through solid
   cells. Suppress or shrink cells near the camera's path so there is always somewhere to go —
   this is what makes `hypercube-grid` and `wormhole-portal` readable.

**Two unrelated defects in the same file, fix them while you're in there:**

- **Unbounded camera coordinate.** `ro = float3(0, 1, -3.0 + Time * 0.3)` grows forever; float
  precision degrades over a long listening session. Every other flythrough scene in this repo
  (`dna-helix`, `serpent-tunnel`, `hypercube-grid`, `wormhole-portal`) uses a bounded material
  coordinate for exactly this reason. Follow that pattern.
- **Wash risk.** `bgGlow = 0.05 / max(length(p), 1e-4)` reaches ~500 at the centre, and it feeds a
  `col += prev * 0.84` feedback trail. The gain is legally < 1, but a large enough source term
  still saturates. Check the centre pixel by hand (packet §3.3, recipe 3).

---

### 7. `haiku-ribbon-storm` — more ribbons

> *"just add more ribbons horizontally so more of the visual field is taken up, some will be cut
> off that's fine"*

The simplest item. `static const int RibbonCount = 6;` with
`laneOffset = (fi - (RibbonCount-1)*0.5) * 0.55`. Raise the count and the lanes spread
automatically, symmetric about centre.

Two constraints:

- **`RibbonCount` is a compile-time constant and must stay one** (hard rule 2 — loop bounds may
  never depend on audio). Raising a `static const` is fine; deriving it from anything is not.
- **Cost scales linearly with it.** This is a per-ribbon height-field evaluation inside a march.
  Noah accepts clipping at the edges, so prefer widening the *lane spacing* alongside a modest
  count increase rather than brute-forcing the count — going 6 → 10 and nudging `0.55` upward will
  cover the frame for a fraction of the cost of 6 → 20. Report what you chose and why; the frame
  budget is unmeasured and you cannot check it.

Also confirm the palette still separates the lanes at the new count —
`Palette(fi / (float)RibbonCount + …)` divides by the count, so more ribbons means hues get closer
together and the storm can turn into one flat colour field.

---

### 8. `echo-garden` — make it actually grow

> *"cool but make it grow additional lines like a plant its a little simple"*

**The largest job here, and the one where the note understates the work.** The current scene is not
a plant that needs more branches — it is two `exp()` falloff curves (`stem`, `bloom`) drawn over a
`TEMPLATE-CARTESIAN` base. There is no branching structure to extend, no growth over time, and no
persistent state. Adding a third curve would satisfy the letter of the note and not the intent.

What "grows like a plant" needs, in rough order of payoff:

- **Real branching geometry.** The reference already in this repo is `crystalline-accretion`'s
  `Dendrite()`: one authored arm as a spine with side-branches, each branch gated in by a
  `complexity` parameter (`grow = saturate((complexity - fi/7.0) * 4.0)`) so branches *appear*
  as the parameter rises rather than popping in. Same technique, different silhouette —
  read that function before writing anything. `lightning-propagation`'s closed-form fork
  structure is the other worked example.
- **Growth that persists.** A plant that resets every few seconds is a loop, not growth. Two legal
  routes: drive the growth parameter from `ShelfAge` (seconds since the section changed, unbounded
  — it builds across a section and resets at the boundary, which is musically meaningful), or
  accumulate real state in `PreviousFrame` **RGB** (never alpha — packet §3.4). `ShelfAge` is much
  cheaper and is probably the right answer; reach for feedback only if you want the plant to
  persist across sections.
- **A designed rest state.** Silence should be a small, still, alive plant — not a black screen and
  not a frozen frame.

Since this is effectively a rewrite, the structure-family question does apply here even though it
normally wouldn't for an edit: **it must not come out as `TEMPLATE-CARTESIAN` again.** Target
`EXACT-2D-SDF` or `CLOSED-FORM-SIM`, both of which the manifest's census marks underused and
both of which have a high hit rate with Noah.

Keep the id `echo-garden` (permanence rule) and keep the note's spirit — a garden — even though
almost none of the current code will survive.

---

## Global rules for this pass

- **One scene per session.** Do not batch these eight into one context; later items will drift
  toward earlier ones. This is the same self-conditioning risk the packet warns about.
- **Do not "improve" anything not named in the note.** These are scenes Noah has explicitly
  decided to keep. The two exceptions are stated inline (item 6's precision and wash defects),
  and only because they are latent bugs rather than taste calls.
- **Do not touch anything in `keep over reactive\` or `keep under reactive\`.** Those are separate
  holding pens for a different pass and none of the eight notes refers to them.
- Contract rules apply unchanged: compile-time loop bounds, raymarch ≤ 64 steps, feedback
  multiplier < 1, guarded divisions, no strobing, no GLSL leftovers (`ModPositive`, not `fmod`,
  for domain repetition), `WriteAudioMemAlpha` at the end of `main` **iff** `SmoothAudio` was
  called anywhere in it.
- Prefer `Punch` (cbuffer) over any hand-rolled onset. `Beat`/`BeatTime` are permanently 0.

## Definition of done, per item

- [ ] The edit addresses the note's *intent*, and the header comment says what changed and why —
      including any place you re-derived this brief's diagnosis and found it wrong. Say that
      plainly; the brief is reasoned from source, not from a render.
- [ ] File moved from `keep pending special changes\` to the Scenes root.
- [ ] `scenes.json` row added: `id`, `file`, `displayName`, `tier: "both"`,
      `notes: "unmeasured"`.
- [ ] Contract re-checked against the list above.
- [ ] Report closes with **"unbuilt — not compiled, not rendered, not measured"** unless you
      actually built it. If you did build: `fxc` must show your scene's line with no warning and
      the `.cso` must exist and be newer than the `.hlsl` — a failed scene compile is a *warning*
      and the build will otherwise "succeed" with your scene silently missing.

## What stays unverified for Noah

Every item above is a reasoned diagnosis from source. None has been confirmed against a render.
Nothing here has run on hardware, and no scene in this pass has a measured frame cost.

⚠ **The `VisualizerDesktop` preview cannot close items 2 or 6 while it presents uncapped** — see
the caveat at the top. Capping it to vsync (`Present(1, …)`) would turn it into a real instrument
for this pass; that is a one-line change in `VisualizerHost.cs` and Noah's call, not this brief's.

The ones most worth eyeballing first, because the fix is structural rather than cosmetic:

1. `crystalline-accretion` — does the wrap actually go continuous, or was the inversion only half
   the story?
2. `nebula-storm` — does it fill a **non-16:9** frame, not just a 16:9 one?
3. `kinetic-facade` — do the cells stay separated at full volume, and does the corridor read?
4. `echo-garden` — this is a new scene wearing an old id; it needs a fresh look, not a diff.
