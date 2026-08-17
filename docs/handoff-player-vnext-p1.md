# Player vNext P1 — completed historical implementation handoff

> **COMPLETED 2026-08-12 — do not use this as a next-task brief.** P1 and its two visual-feedback
> passes are implemented. Current work starts from `HANDOFF.md`'s top banner and
> `design/player-vnext-spec.md`; this file remains only as the original P1 scope record.

**Prepared:** 2026-08-11  
**Repository:** `C:\Users\noahd\source\repos\xboxmusicplayer`  
**Next checkpoint:** Player vNext **P1 only**

Copy the request below into a new chat. The repository's `AGENTS.md` and `CLAUDE.md` remain the
authority if this brief ever drifts.

---

## Request for the new chat

Continue implementing Lanternfish Player vNext in:

`C:\Users\noahd\source\repos\xboxmusicplayer`

The user explicitly authorizes beginning **Player vNext phase P1 only**. P0 is complete. Do not
start P2 visualizer selection/crossfade, P3 queue utilities, P4 lyric providers/cache, P5 Karaoke,
P6 EQ, P7 microphone, or P8 refinements unless separately requested.

Do not publish, push, open a PR, deploy to Xbox, change package identity, or make external changes.

### Before editing

1. Read `AGENTS.md` completely.
2. Read `CLAUDE.md` completely.
3. Read only `HANDOFF.md`'s current top banner, stopping at the historical marker.
4. Read the Player-relevant sections of `PHILOSOPHY.md`.
5. Read completely:
   - `design/player-vnext-spec.md`
   - `docs/player-vnext-technical-research.md`
   - `design/visualizer-scene-contract.md`
6. Inspect git status and all relevant diffs before editing.

### Dirty-worktree warning

The worktree intentionally contains uncommitted Player documentation, the isolated
`Mockups/PlayerConcept/` scaffold, and the completed P0 implementation in
`Lanternfish.Player.Logic/` plus tests. Preserve all of it. Do not reset, revert, overwrite,
delete, or clean pre-existing work.

P0 was deliberately left uncommitted because its required `HANDOFF.md` and `CHANGELOG.md` edits
overlap the pre-existing dirty documentation checkpoint. Do not mix ownership casually. Commit
only if a safely isolated checkpoint can be made; never push unless asked.

### Current verified P0 baseline

- `Lanternfish.Player.Logic` is a WinRT-free `netstandard2.0` assembly with explicit source items.
- `Lanternfish.Player.Logic.Tests` passes **63/63**.
- `Lanternfish.Personal.Tests` passes **75/75**.
- Direct UWP Debug x64 build succeeds.
- Direct UWP Release x64 `SideloadOnly` build succeeds and logs both:
  - `Processing application code`
  - `Generating native code`
- The UWP csproj explicitly references `Lanternfish.Player.Logic`.
- Render verification was not applicable to P0; nothing from P0 is hardware-verified.

### P1 goal

Complete P1 from `design/player-vnext-spec.md` as a production-quality, independently verifiable
checkpoint:

- Build the single-renderer Player shell using the existing `NowPlayingPage` production entry.
- Implement the exact three-group ribbon and existing playback controls.
- Adapt the P0 `PlayerSurfaceState`/`PlayerSurfaceReducer` into production presentation state.
- Implement `IBackHandler` integration and deterministic one-layer B behavior.
- Add explicit XY focus relationships, page-level initial focus sink, first-direction-to-Play
  behavior, seek-bar Down/Up memory, and trigger focus restoration.
- Wire X/Y tap-versus-500 ms hold through the P0 hold core, scoped only to plain Player Main:
  X tap focuses Visualizer; X hold opens the P1 Visualizer Config placeholder/shell; Y tap focuses
  Karaoke; Y hold enters the P1 Karaoke destination shell.
- Make A select the focused control rather than globally toggling play/pause.
- Implement primary seek, existing transport, status label, compact Queue/Lyrics placeholders,
  destination shells, and fullscreen compact chrome required by P1.
- Preserve exactly one live `SwapChainPanel`, `ScenePresenter`, renderer, audio-analysis path, and
  frame loop. Queue/Lyrics placeholders and destinations must never create another renderer.
- Dispose singleton subscriptions and cancel page-owned work on unload.

Use real production services and the canonical spec. The isolated mockup is only a visual/form
reference and may not be copied wholesale.

### P1 scope boundaries

- Do not implement visualizer settings persistence/modal functionality beyond the P1 shell.
- Do not implement timed/dynamic selection, shuffle-bag production service, or crossfade; those are
  P2 even though their pure logic exists in P0.
- Do not implement lyric providers, disk cache, external lookup, or WebView ingestion; compact
  Lyrics is a P1 placeholder against real current-track state only.
- Do not implement expanded queue mutations, volume popover, fine seek, like capability changes,
  quick-add, EQ, microphone, or renderer/native changes except what is strictly necessary to
  preserve/transfer the one existing renderer safely.
- Preserve the current `VisualizerSceneId` persistence contract, scene ids, package identity,
  `TrivialiVisualizerEffect` activation name, and existing error codes.

### P0 behavior the P1 adapter must respect

- Execute the single action returned by `PlayerSurfaceReducer`; do not recreate another competing
  state/back priority chain in page key handlers.
- A release at exactly 500 ms resolves as a hold. Repeats must not restart or refire a hold, and
  page deactivation/unload cancels recognition.
- Modal/destination controls own input; X/Y accelerators must not fire underneath them.
- Hidden fullscreen B exits immediately, without reveal-first behavior.
- Expanded destinations replace each other and return directly to Main with their recorded trigger;
  they do not build an internal Player back stack.

### Repository traps

- `XboxMusicPlayer.csproj` enumerates UWP source/XAML/content explicitly. Confirm every new file is
  listed before trusting a green build.
- Release is .NET Native; Debug success is insufficient.
- Use only the netstandard2.0-compatible surface where portable code is touched.
- Never use reflection-based serialization.
- Bound collections reconcile in place; never `Clear()` a focused list.
- Singleton subscriptions must be disposed.
- B belongs in `IBackHandler`, not a page `KeyDown` implementation alone.
- `SwapChainPanel` and every overlay above it remain outside the 960×540 `Viewbox` and share the
  same letterboxed bounds.
- Do not handle a design/layout claim as verified until a real render proves it.

### Required verification

1. Run `Lanternfish.Personal.Tests`.
2. Run `Lanternfish.Player.Logic.Tests`.
3. Build `XboxMusicPlayer/XboxMusicPlayer.csproj` Debug x64.
4. Build Release x64 with `/p:UapAppxPackageBuildMode=SideloadOnly`.
5. Confirm Release logs `Processing application code` and `Generating native code`.
6. Confirm every new source/XAML/asset is explicitly included and present in the build/package.
7. Assert/inspect that opening Queue/Lyrics/destinations does not create a second renderer,
   presenter, swapchain, audio tap, FFT, or frame loop.
8. Register/render on the dev box using `docs/dev-box-render-check.md`; use
   `PrintWindow(hwnd, hdc, 2)` and inspect both 16:9 and non-16:9 letterboxed hosts.
9. Exercise focus/input/back with UI Automation or keyboard, including the P1 matrix in spec §15.3
   that is applicable to the landed controls.
10. Run `git diff --check` and audit status/diffs for unrelated changes.

Do not claim hardware verification without an actual Xbox/controller pass. If no hardware pass is
performed, say so explicitly.

### Completion documentation

- Replace/edit `HANDOFF.md`'s current top banner in place; do not stack a new banner.
- Append `CHANGELOG.md` with exact P1 behavior and deviations.
- Clearly distinguish tests, Debug build, Release/.NET Native build, render verification, UI
  automation, and hardware verification.
- Report exact test counts, build results, warnings, render host sizes, and any spec deviation.
- Do not push.

---

## Durable insights from P0

- Enhanced LRC timestamps are absolute track timestamps. Treating them as line-relative would
  double-offset normal ELRC files.
- Untimed lines in mixed files stay untimed; the parser never guesses alignment.
- Duplicate timestamps retain source order; malformed enhanced tags remain literal text.
- Favorite/disabled normalization favors favorite, because favoriting is defined to enable.
- Unknown scene ids remain persisted even though only packaged release scenes are eligible.
- The no-repeat bag excludes the current scene on initial draw and cycle refill when possible.
- Cache-key input is normalized and length-prefixed; SHA-256 belongs in the later platform adapter.
- OpenSubsonic UTF-8 byte offsets need original response bytes and stay in P4's provider adapter.
- Release .NET Native folds the portable assembly into the app payload. Verify it through ILC input
  and transformed-module metadata, not by demanding a standalone DLL in the final Release MSIX.
