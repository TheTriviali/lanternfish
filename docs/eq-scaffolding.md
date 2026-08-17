# EQ scaffolding — SUPERSEDED BY THE BUILD (2026-08-16)

> **This file was C# code scaffolding saved as `.md`, written to hand one implementation session
> every decision pre-distilled. That session happened: A8 is built.** The scaffolding itself is
> gone — keeping a second, non-compiled copy of `EqSettings`/`EqProcessor`/`EqualizerAudioEffect`
> alongside the real ones is exactly the doc/build divergence CLAUDE.md warns about.
>
> **Where things are now:**
> - *What was built and why* → [`CHANGELOG.md`](../CHANGELOG.md), 2026-08-16.
> - *What is unverified* → [`HANDOFF.md`](../HANDOFF.md)'s top banner, itemised as a checklist.
> - *What is left and in what order* → [`ROADMAP.md`](../ROADMAP.md) §A8.
> - *The behavior contract* → [`design/player-vnext-spec.md`](../design/player-vnext-spec.md)
>   §10, §15.6. Unchanged; the build implements it.
> - *The code* → `Lanternfish.Player.Logic/Audio/` (all the DSP, all the tests),
>   `TrivialiVisualizerEffect/EqState.cs` + `EqualizerAudioEffect.cs` (WinRT plumbing only),
>   `XboxMusicPlayer/Audio/` (store + service), `XboxMusicPlayer/Controls/EqualizerControl.xaml`.
>
> This stub is kept, rather than deleted, only because the two sections below are the parts that
> were *not* answered by building it.

---

## Where the build deviated from the scaffolding

Recorded so a future reader who finds this file in git history does not "restore" a shape that was
rejected for a reason. Full reasoning is in the CHANGELOG entry.

1. **Both effects are installed unconditionally**, rather than gating the EQ add on `Enabled`.
   `MediaPlayer`'s chain is fixed once a source opens, so the conditional shape would have made an
   EQ toggle inaudible until the next track.
2. **Coefficients are shared across channels; only state is per channel.** `BiquadCoefficients` +
   `BiquadState`, not `PeakingBiquad[channel][band]`.
3. **The entire signal path is portable** (`EqProcessor` in `Lanternfish.Player.Logic`), not split
   between the portable filter math and a WinRT-side processing loop. The effect project holds
   frame plumbing and nothing else, which is what made 44 tests possible.
4. **The band strip is fifteen vertical `Slider`s** using ordinary spatial navigation, not a
   strip-focus-plus-custom-key model.
5. **Saves are debounced 500 ms** with a suspend flush, because a held D-pad autorepeats faster
   than a `LocalFolder` write completes.

## Open decisions the build did NOT settle

| # | Question | State |
|---|---|---|
| **Q-EQTAP** | Tap before or after EQ? | **Built as post**, per spec §10.1. Owed a listen; reversing it swaps two lines in `ApplyAudioEffects`. |
| **Q-EQVOL** | Where master volume lives if EQ takes the Player ribbon's Volume slot | **Open, and it blocks the Player host.** Master volume exists nowhere else in the app. Now tracked in ROADMAP's open-decisions table. |
| Presets | Which curves, named what | Five shipped as a starting point (`EqPresets.All`). Noah's ears. |
| Filter Q | `EqBand.DefaultQ = 1.0` | One constant, one place. Untuned. |
| Night mode | Threshold / ratio / attack / release | Four `Night*` constants at the top of `EqProcessor`. Untuned; no makeup gain. |
| Mono semantics | Flat average of every channel, or a real 5.1/7.1 downmix matrix? | **Flat average shipped.** A downmix is a matrix, not a tweak. |
| Band count | `EqBand.Count` | ⚠ Changing it is a **schema break** — a stored custom curve is a positional array, and `Normalize` pads/truncates silently. |
