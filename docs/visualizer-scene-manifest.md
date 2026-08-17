# Visualizer scene manifest — what already exists

> **Purpose:** the novelty gate in [`shader-authoring-packet.md`](shader-authoring-packet.md) §5
> step 4 asks an author to name the closest existing scenes and state the structural difference.
> That question is unanswerable from four sample files, so this is the answer key: every shipped
> scene, its **structure family**, and its motif in one line.
>
> **Generated 2026-08-16** by reading all 74 `.hlsl` files. Regenerate it when the folder changes
> materially — a stale manifest is worse than none, because it certifies novelty that isn't there.
>
> **Also the prune tool.** When a batch comes back, sort candidates against this file before
> looking at any of them render. A scene whose family + motif line duplicates a row below is a
> discard regardless of how it looks.

## The retired template — recognize it, never write it

This is the single most important section of this file. §3.7 of the packet records that half the
original library was one template. It still is. Measured across the current 74 files:

- **35** scenes open with the byte-identical aspect line.
- **15** scenes declare the byte-identical cosine-palette one-liner (only the three phase
  constants differ).
- **41** scenes end with the same vignette-plus-`smoothstep` closing pair.

Concretely, the banned shape is this — if a draft contains four or more of these five moves, it is
a reskin, not a scene, and it must be redrawn from a different structure family:

```hlsl
// 1. the aspect line
float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
// 2. polar decomposition
float r = length(p), a = atan2(p.y, p.x);
// 3. one band, read off the mirrored angle (or off p.x)
float band = SpectrumAt(abs(a) / 3.14159265);
// 4. the cosine palette one-liner
float3 SceneColor(float t) { return 0.5 + 0.5 * cos(6.2831853 * (t + float3(A, B, C))); }
// 5. an exp() falloff around a radius, a purple vignette, and the same closing line
col += float3(.., .., ..) * exp(-1.3 * r);
return float4(saturate(col * smoothstep(1.8, 0.2, r)), 1.0);
```

Every scene tagged `TEMPLATE-POLAR` or `TEMPLATE-CARTESIAN` below is an instance. They are kept
because they ship and they work; they are **not** examples to follow.

## Structure families

| tag | what it means |
|---|---|
| `TEMPLATE-POLAR` | the shape above, angular band mapping — **the attractor, do not add to it** |
| `TEMPLATE-CARTESIAN` | the same shape with an x/y band mapping instead of angular |
| `RAYMARCH-SDF` | a ray actually finds a surface; bounded step loop |
| `RAYMARCH-VOLUMETRIC` | density accumulated along the ray, front-to-back, no hard surface |
| `EXACT-2D-SDF` | analytic 2D distance fields, `fwidth` antialiasing, crisp at any zoom |
| `IFS-FOLD` | iterated space folding (Mandelbox, Sierpinski, abs-folds) |
| `TUNNEL-FOLD` | closed-form polygonal/modulated tunnel cross-section, no loop |
| `FEEDBACK` | reads `PreviousFrame` RGB as real state or trail |
| `TILED-GRID` | domain-repeated cells with per-cell hashed identity |
| `CONFORMAL` | complex-plane transforms (Möbius, log, Droste) |
| `CLOSED-FORM-SIM` | physics or growth expressed analytically, not iterated |
| `DIAGNOSTIC` | `debug-*`, never release-eligible |

## The scenes

| id | family | motif |
|---|---|---|
| `audio-prism` | `TUNNEL-FOLD` | ⭐ hexagonal prism tunnel with chromatic dispersion. **Noah's benchmark — "golden, simple and amazing."** |
| `audio-prism-octagon` | `TUNNEL-FOLD` | same tunnel, 8 sides, cyan/blue dispersion |
| `audio-prism-triangle` | `TUNNEL-FOLD` | same tunnel, 3 sides, amber/gold |
| `audio-prism-starburst` | `TUNNEL-FOLD` | same tunnel, walls modulated by `cos(angle*points)` — gear/starburst |
| `audio-prism-roulette` | `TUNNEL-FOLD` | same tunnel, side count is continuous and morphs; bass advances the wheel |
| `aurora-compass` | `TEMPLATE-CARTESIAN` | four auroral curtains over a polar glow |
| `biomimetic-facade` | `TILED-GRID` | Voronoi panel wall; each panel tilts to its own FFT band, lit by a moving key light |
| `Calamari` | `IFS-FOLD` | Mandelbox blob filling the frame. ⚠ Noah: swallows the whole screen. Also the filename-casing counterexample |
| `calamari-crystal` | `IFS-FOLD` | Sierpinski-tetra variant of the above — angular shards instead of eggs |
| `celestial-sound-rings` | `FEEDBACK` | ⭐ **default scene**, curated rank 1. Six concentric spectrum rings |
| `chladni-cymatics` | `CLOSED-FORM-SIM` | curated rank 2. Real Chladni nodal lines from quantized (n,m) plate modes |
| `chromatic-pulse` | `TEMPLATE-POLAR` | expanding pulse ring keyed to radius-mapped band |
| `color-centrifuge` | `TEMPLATE-POLAR` | spinning spokes over a bass-swelled disk |
| `crystalline-accretion` | `EXACT-2D-SDF` | one authored snowflake dendrite arm, mirror-folded six ways |
| `cymatic-fold-nebula` | `IFS-FOLD`+`FEEDBACK` | accelerating fold spirals dots into arms; comet trails. ⚠ Noah: flashing wash |
| `cymatic-fold-radiant` | `IFS-FOLD` | 8-fold kaleidoscope before the fold — amber radial mandala |
| `data-center` | `TILED-GRID`+`FEEDBACK` | server-rack cell grid with polar data pathways |
| `dna-helix` | `RAYMARCH-SDF` | double helix of glossy tubing; base-pair rungs are a vertical analyzer |
| `echo-garden` | `TEMPLATE-CARTESIAN` | stems and blooms along a horizontal band map |
| `electric-bloom` | `TEMPLATE-POLAR` | ⚠ petals — literally "another flower." The thing to not build |
| `electric-dunes` | `TEMPLATE-CARTESIAN` | glowing dune ridgeline. ⚠ Noah: bind *motion* to music, not just color |
| `firework-bloom` | `TEMPLATE-POLAR` | three asynchronous shells, spectrum-shaped spokes |
| `gameoflife` | `FEEDBACK` | ⭐ Conway's Life over a day/night cycle. **Noah: "epic."** Cautionary tale — see packet §3.4 |
| `gems-journey-1` | `RAYMARCH-SDF` | shadow swarm: rim-lit dart creatures banking through a void |
| `gems-journey-2` | `RAYMARCH-SDF` | the same swarm inside a vaulted cathedral, where the creatures are the only lights |
| `glass-radiance` | `TEMPLATE-POLAR` | glass ring with refraction spokes |
| `glitter-scales` | `TILED-GRID` | hashed micro-facet glitter over a swaying field |
| `haiku-iris-entity` | `EXACT-2D-SDF` | one enormous unblinking eye filling the frame |
| `haiku-ribbon-storm` | `RAYMARCH-SDF` | domain-repeated slab ribbons twisting like silk |
| `haiku-the-object` | `RAYMARCH-SDF` | ⭐ power-8 Mandelbulb bloom. **Noah loved the "strange" hyper-detailed object** |
| `helix-cascade` | `TEMPLATE-POLAR` | two offset strand arcs |
| `holographic-koi` | `TEMPLATE-CARTESIAN` | two ribbon fish crossing on sine paths |
| `hypercube-grid` | `RAYMARCH-SDF` | ⭐ infinite lattice of tumbling wireframe cubes, each nesting a counter-rotating cube. **Noah: "epic."** |
| `icosahedron` | `RAYMARCH-SDF` | rotating grid of polyhedra |
| `kinetic-facade` | `RAYMARCH-SDF`+`FEEDBACK` | modular 3D grid facade |
| `lightning-propagation` | `CLOSED-FORM-SIM` | radial discharge; ridged-noise bolt paths, closed-form branching |
| `liquid-neon` | `TEMPLATE-POLAR` | concentric sine filaments warped by angle |
| `lunar-torus` | `TEMPLATE-POLAR` | torus ring with a small inner moon |
| `mandala-blueprint` | `EXACT-2D-SDF` | ⭐ drafting-table mandala; layers rotate at integer ratios so they periodically snap into alignment. **Noah: "perfect."** |
| `maxwells` | `TILED-GRID` | Maxwell's-demon particle sort across a center barrier. ⚠ runaway brightness |
| `metaloil` | `TILED-GRID` | spinning card suits with an intermittent joker entity |
| `mobius-droste-singularity` | `CONFORMAL` | Möbius transform + complex log into an infinite Droste spiral grid |
| `nautilus-echo` | `TEMPLATE-POLAR` | spiral shell. ⚠ Noah: "kinda small… take up most of the screen" |
| `nautilus-resonance` | `CLOSED-FORM-SIM` | true golden spiral (r = e^(bθ)) plus 137.5° phyllotaxis seed packing |
| `nebula-storm` | `RAYMARCH-VOLUMETRIC` | fbm cloud with scheduled lightning. ⚠ Noah: circular crop — "fill the screen" |
| `neon-maelstrom` | `TEMPLATE-POLAR` | 1/r swirl filaments |
| `neon-ripple` | `FEEDBACK` | endless outward ring train with angular spokes and afterglow |
| `opal-current` | `TEMPLATE-CARTESIAN` | a single flowing current line with shimmer |
| `orbital-bloom` | `TEMPLATE-POLAR` | ⚠ offset orbital petals — the flower attractor again |
| `plasma-vortex` | `CONFORMAL` | domain-warped fluid plasma on a red-free palette band |
| `prism-storm` | `TEMPLATE-POLAR` | shard storm over a transparency-ramped disc |
| `prism-velocity` | `TEMPLATE-POLAR` | spokes plus 1/r speed rings |
| `prismatic-worm` | `TEMPLATE-POLAR` | ring train plus a bent body arc |
| `psychedelic-magma` | `RAYMARCH-SDF` | lava lamp — smooth-min wax blobs in a chrome-capped glass tube. ⚠ Noah: antialias the shimmer |
| `pulse-mirror` | `TEMPLATE-CARTESIAN` | quadrant-mirrored bands and a cross glow |
| `radiant-circuit` | `TEMPLATE-CARTESIAN` | horizontal/vertical circuit traces meeting at junctions |
| `rainbow-archway` | `TEMPLATE-POLAR` | four-lobed arch with a passing ring |
| `rainbow-fan` | `TEMPLATE-POLAR` | angular fan spokes with a sweep ring |
| `sacred-yantra` | `EXACT-2D-SDF` | five-deep neon yantra: counter-rotating hexagrams, Flower of Life, bindu |
| `schrodinger` | `TEMPLATE-POLAR` | log-spiral wave with a hot core. ⚠ runaway brightness |
| `serpent-lattice` | `TEMPLATE-POLAR` | serpent body ring under a lattice overlay |
| `serpent-tunnel` | `RAYMARCH-SDF` | ⭐ neon tube tunnel with a coiling light-serpent down the axis. **Noah: "A++++."** |
| `sonic-mosaic` | `TILED-GRID` | louvred tile mosaic with per-cell slat shear |
| `spectral-cathedral` | `TEMPLATE-POLAR` | vaulted ribs; spectrum around the nave, bands in the windows |
| `string-matrix` | `CLOSED-FORM-SIM` | 64 strings, one per band, as real standing waves with per-string harmonics |
| `string-matrix-aurora` | `TEMPLATE-CARTESIAN` | two string curves with node sparkle — a template reskin of the above |
| `velvet-singularity` | `TEMPLATE-POLAR` | black-hole disk with orbit threads |
| `void-core` | `TEMPLATE-POLAR` | black hole done properly: graded accretion disk, photon ring, Doppler beaming, lensed starfield |
| `wormhole-halo` | `TEMPLATE-POLAR` | halo ring over a 1/r tunnel |
| `wormhole-portal` | `RAYMARCH-SDF` | infinite chain of domain-repeated torus rings flown through |
| `debug-intensity-lab` | `DIAGNOSTIC` | 8 candidate intensity definitions side by side |
| `debug-shelves` | `DIAGNOSTIC` | scrolling verification of `ShelfAnalyzer` against live music |
| `debug-smoothing-lab` | `DIAGNOSTIC` | 8 smoothing filters on one shared signal |
| `debug-spectrum` | `DIAGNOSTIC` | 64-band readout; the ground truth for what reaches the GPU |

## Family census — where the gaps are

Counting release-eligible scenes only:

| family | count | read |
|---|---|---|
| `TEMPLATE-POLAR` | 22 | **saturated. Nothing new here.** |
| `TEMPLATE-CARTESIAN` | 8 | **saturated.** |
| `RAYMARCH-SDF` | 11 | healthy, and it is where most of Noah's ⭐ scenes live |
| `TUNNEL-FOLD` | 5 | one idea with four reskins |
| `EXACT-2D-SDF` | 4 | **underused, and two of the four are ⭐.** Strong bet |
| `TILED-GRID` | 6 | healthy |
| `IFS-FOLD` | 4 | healthy |
| `CLOSED-FORM-SIM` | 4 | **underused, high hit rate** — real physics/growth math reads as "designed" |
| `FEEDBACK` | 4 | **underused**, and `gameoflife` (⭐) shows the ceiling is high |
| `CONFORMAL` | 2 | **barely explored** |
| `RAYMARCH-VOLUMETRIC` | 1 | **barely explored** |

The two template families are 30 of 70. A new scene landing in either is a failure by definition.
The families to aim at: `EXACT-2D-SDF`, `CLOSED-FORM-SIM`, `FEEDBACK`, `CONFORMAL`,
`RAYMARCH-VOLUMETRIC`.
