# Visualizer scene audit — numbered reference

> Generated 2026-08-16 for Noah's scene audit. **This is a reference list, not a renamed set of
> files.** The actual `.hlsl`/scene-id filenames are unchanged — see "Why not just rename the
> files" below for why that would have been a real regression, not a cosmetic one.
>
> **How to use it:** play/preview scenes and note the numbers you want gone, then hand me the
> list (e.g. "delete 3, 17, 42") — I'll map them back to real ids from this table. Numbering is
> stable across regens as long as no scene is added/removed/renamed; if the scene set changes,
> regenerate before trusting a number list against it (see the script at the bottom).

## Why not just rename the files

Asked for literally: numeric prefixes on the `.hlsl` filenames. Didn't do that, because the
scene id **is** the filename stem (`VisualizerSceneCatalog.LoadAsync` derives it directly from
each packaged `.cso`'s name), and this folder's own `CLAUDE.md` is explicit: *"`id` is permanent
(it becomes a saved registry key) — pick it deliberately, never rename it later."* Three concrete
things break, not just metadata:

1. **`VisualizerPreference.DefaultSceneId = "celestial-sound-rings"`** — a hardcoded default in
   C#. Renaming that file orphans the app's own first-launch default.
2. **`scenes.json`'s `curatedFallbackRank`** (1/2/3 = `celestial-sound-rings`, `chladni-cymatics`,
   `audio-prism` today) is keyed by these exact ids.
3. **The debug-scene safety gate is a string-prefix check** —
   `sceneId.StartsWith("debug-", ...)` is what keeps `debug-intensity-lab`/`debug-shelves`/
   `debug-smoothing-lab`/`debug-spectrum` out of the release-eligible set. A prefix like
   `18-debug-intensity-lab` stops matching that check, which would make internal diagnostic
   scenes **visible to real users** — a correctness bug, not lost polish.

This list gets you the same "point at a number" workflow without any of that risk. If a scene
survives the audit and later gets a *curated display name* (ROADMAP's separate "Scene display
names" item), that's the right place to add a name — never the id.

## The list

Order matches `VisualizerSceneCatalog.LoadAsync`'s own sort (ordinal by filename) — same order
the app itself enumerates scenes in, so "number 10" here is scene index 10 in-app too.

| # | Scene id | Notes |
|---|---|---|
| 1 | `Calamari` | |
| 2 | `audio-prism-octagon` | |
| 3 | `audio-prism-roulette` | |
| 4 | `audio-prism-starburst` | |
| 5 | `audio-prism-triangle` | |
| 6 | `audio-prism` | curated fallback #3 |
| 7 | `aurora-compass` | |
| 8 | `biomimetic-facade` | |
| 9 | `calamari-crystal` | |
| 10 | `celestial-sound-rings` | curated fallback #1, **app default scene** |
| 11 | `chladni-cymatics` | curated fallback #2 |
| 12 | `chromatic-pulse` | |
| 13 | `color-centrifuge` | |
| 14 | `crystalline-accretion` | |
| 15 | `cymatic-fold-nebula` | |
| 16 | `cymatic-fold-radiant` | |
| 17 | `data-center` | |
| 18 | `debug-intensity-lab` | **debug-only, hidden from release** |
| 19 | `debug-shelves` | **debug-only, hidden from release** |
| 20 | `debug-smoothing-lab` | **debug-only, hidden from release** |
| 21 | `debug-spectrum` | **debug-only, hidden from release** |
| 22 | `dna-helix` | |
| 23 | `echo-garden` | |
| 24 | `electric-bloom` | |
| 25 | `electric-dunes` | |
| 26 | `firework-bloom` | no `scenes.json` entry yet |
| 27 | `gameoflife` | |
| 28 | `gems-journey-1` | |
| 29 | `gems-journey-2` | |
| 30 | `glass-radiance` | |
| 31 | `glitter-scales` | |
| 32 | `haiku-iris-entity` | |
| 33 | `haiku-ribbon-storm` | |
| 34 | `haiku-the-object` | |
| 35 | `helix-cascade` | |
| 36 | `holographic-koi` | |
| 37 | `hypercube-grid` | |
| 38 | `icosahedron` | |
| 39 | `kinetic-facade` | |
| 40 | `lightning-propagation` | |
| 41 | `liquid-neon` | |
| 42 | `lunar-torus` | |
| 43 | `mandala-blueprint` | |
| 44 | `maxwells` | |
| 45 | `metaloil` | |
| 46 | `mobius-droste-singularity` | |
| 47 | `nautilus-echo` | |
| 48 | `nautilus-resonance` | |
| 49 | `nebula-storm` | |
| 50 | `neon-maelstrom` | |
| 51 | `neon-ripple` | |
| 52 | `opal-current` | |
| 53 | `orbital-bloom` | |
| 54 | `plasma-vortex` | |
| 55 | `prism-storm` | |
| 56 | `prism-velocity` | |
| 57 | `prismatic-worm` | |
| 58 | `psychedelic-magma` | |
| 59 | `pulse-mirror` | |
| 60 | `radiant-circuit` | |
| 61 | `rainbow-archway` | |
| 62 | `rainbow-fan` | |
| 63 | `sacred-yantra` | |
| 64 | `schrodinger` | |
| 65 | `serpent-lattice` | |
| 66 | `serpent-tunnel` | |
| 67 | `sonic-mosaic` | |
| 68 | `spectral-cathedral` | |
| 69 | `string-matrix-aurora` | |
| 70 | `string-matrix` | |
| 71 | `velvet-singularity` | |
| 72 | `void-core` | seriesX tier only |
| 73 | `wormhole-halo` | |
| 74 | `wormhole-portal` | |

## Regenerating this list

```bash
cd XboxMusicPlayer/Visualizer/Scenes
python3 - <<'PY'
import json, os
with open('scenes.json', encoding='utf-8') as f:
    by_id = {s['id']: s for s in json.load(f)['scenes']}
files = sorted(f for f in os.listdir('.') if f.endswith('.hlsl'))
for i, fname in enumerate(files, start=1):
    print(i, fname[:-5])
PY
```
