# AGENTS.md — start here

**This is the entry point for coding agents. `CLAUDE.md` is the real orientation document —
read it in full before touching anything.** This file exists because different agent harnesses
look for different filenames; it is deliberately a *pointer plus the traps*, not a second copy
of the rules. If this file and `CLAUDE.md` ever disagree, **`CLAUDE.md` wins** — fix this file.

## What this project is

**Lanternfish** — a background music player for Xbox Series S/X. UWP, C#, .NET Native, targeting
the Microsoft Store. Plays local/USB files and streams from self-hosted Jellyfin, Emby, and
Subsonic/OpenSubsonic servers while a game runs in the foreground. GPU visualizers (HLSL scenes)
are a headline feature, not decoration.

The app is already distributed through the Microsoft Store as an **alpha**. The former rush to a
first Store submission is complete and is no longer the planning frame; current work is deliberate
feature completion, polish, and repeated hardware validation toward a stable product.

## Read order (do this before writing code)

1. **`CLAUDE.md`** — orientation, environment, locked architecture decisions, coding
   conventions. Non-negotiable. Most of it is scar tissue from real bugs; the ⚠ markers are
   things that already cost someone a debugging session.
2. **`HANDOFF.md`** — current state and next actions. **Read only the top banner**; stop at the
   first `HISTORICAL`/`LEGACY DETAIL` marker. Everything below it is kept for reasoning, not
   status, and anything there naming a "next action" is dead.
3. **`PHILOSOPHY.md`** — why architectural choices are what they are (read when a decision
   seems arbitrary).
4. **`CHANGELOG.md`** — what shipped and when. Append-only.

`design/` holds approved UI proposals, `docs/` holds reference and closed investigations.

## Build and test

There is **no `.sln`** — build the csproj directly. Solution platform is **x64 only**.

```bash
"C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" "XboxMusicPlayer\XboxMusicPlayer.csproj" /p:Configuration=Debug /p:Platform=x64 /v:m /nologo
```

For Release, also pass `/p:UapAppxPackageBuildMode=SideloadOnly`. **Always build both.** Release
runs the full .NET Native (`ilc`) AOT pass and catches real bugs Debug's CoreCLR JIT cannot.
`StoreOnly` deliberately emits IL for Store ingestion and skips local AOT; deploying that payload
to Xbox fails before app code with `0x8027025B`. Never call anything done off a Debug-only build,
and confirm the Release log contains `Processing application code` and `Generating native code`.

Tests currently comprise **75 Personal tests and 140 Player Logic tests**, all green. The UWP
project has **no test host at all** — that is a standing architectural fact, not an oversight, and
it means anything you want covered by a test has to live in a portable assembly. Do not write a
plan step that promises "adapter/input tests" for UWP code; there is nowhere to run them. Push the
pure decision into `Lanternfish.Player.Logic` / `Lanternfish.Personal` and test it there:

```bash
cd Lanternfish.Personal.Tests && dotnet test
cd ../Lanternfish.Player.Logic.Tests && dotnet test
```

## ⚠ Four ways this repo hands you a green light from something that never looked at your work

This is the highest-value section in this file. Every one of these has actually happened here.

1. **The csproj lists `<Compile Include>` items EXPLICITLY — there is no globbing.** A new `.cs`
   file you forget to add to `XboxMusicPlayer.csproj` **is not compiled, and MSBuild reports
   success anyway.** Two view-models once sat on disk through a clean Debug *and* Release build.
   **After adding any file, confirm it is in the csproj before believing a build.**

2. **Release ≠ Debug.** Debug is CoreCLR JIT; Release is .NET Native AOT. Code can pass Debug
   and crash only in Release, only on console. Concretely: **never use `JsonSerializer` or any
   reflection-based serialization** (every persisted format here is hand-written with
   `Utf8JsonWriter`/`JsonDocument` for exactly this reason), and stick to the
   **netstandard2.0 API surface**. C# 9 syntax is fine — `LangVersion` is independent of the
   runtime. Also check the local `.csproj.user`: `UapAppxPackageBuildMode=StoreOnly` suppresses
   ILC even in Release, so use `SideloadOnly` for Xbox/F5 and local Release verification.

3. **Sideload registration fails SILENTLY when the version matches.** Registering a different
   folder at the same `Identity/@Version` does nothing — no error, exit code 0 — and the app
   keeps launching from the old location. You will screenshot the previous build and believe it.
   Bump the version *in the expanded layout's own `AppxManifest.xml`* and confirm with
   `(Get-AppxPackage -Name <id>).InstallLocation`. Full procedure:
   [`docs/dev-box-render-check.md`](docs/dev-box-render-check.md).
   ⚠ **Never `Remove-AppxPackage` to force a refresh — it wipes `LocalState`**, i.e. every
   configured source and saved credential.

   Xbox adds three verification traps to the same failure mode. Use Visual Studio's explicit
   **Build → Deploy Solution** command; F5 can only build when the active launch target says
   `Build`. After deployment, Device Portal must report the new `PackageFullName` **and both**
   `XBOX\DefaultAccount` and `XBOX\UserMgr0` under `RegisteredUsers`. Finally, terminate any old
   Lanternfish process before testing activation—a 200 response while an old process is already
   alive proves nothing. `0x80070002` with the expected files visibly present is a stale package
   registration/install path; bump the manifest version and deploy again, do not chase DLLs.

4. **A generated-asset build step must fail loudly when its tool is missing.** The shader
   compile step once ran against an empty path with `ContinueOnError`, turning 74 failures into
   warnings and producing a "successful" build with **zero scenes packaged**. It now `<Error>`s.
   Keep that pattern for any new codegen step.

## Stable identifiers

The app namespaces and assembly outputs were renamed to **Lanternfish** on 2026-08-10. The main
UWP project currently lives at `XboxMusicPlayer/XboxMusicPlayer.csproj`; that historical container
name is not an app identity or an architectural decision. The `Lanternfish.Personal` projects keep
their names.

- The **`TrivialiVisualizerEffect`** project and activation name. This is a WinRT component name,
  not an unfinished branding rename.
- The **package `Identity`** (`Name="Triviali.Lanternfish"`, `Publisher="CN=41F9992B-…"`) —
  this is now **associated with a real Partner Center account**. Changing it breaks Store
  association and the app's identity for anyone who already installed it.
- **Scene ids** — the `.hlsl` filenames in `XboxMusicPlayer/Visualizer/Scenes/`. They are
  persisted registry keys (saved as the user's visualizer preference), permanent per the scene
  contract.
- **Error codes** in `Core/ErrorCodes.cs` — append-only, assigned by hand, **never derived** from
  a type name, path, or hash. A retired code stays in the file marked retired.

## Conventions that are easy to violate by accident

Full list is in `CLAUDE.md` — these are the ones a newcomer trips first:

- **Reconcile bound collections in place (`Move`/`Insert`/`Remove`), never `Clear()`.** `Clear()`
  raises a `Reset`, which drops every list container, which **destroys gamepad focus** — invisible
  on a mouse-driven test, reads as broken hardware on a controller.
- **Every page/view-model that subscribes to an app-lifetime singleton must unsubscribe.** Missing
  this once caused a 4 GB+ memory-growth bug. Pattern: view-model implements `IDisposable`, page
  wires `this.Unloaded += (_, __) => ViewModel.Dispose();`.
- **Never handle B in a page's `KeyDown` — implement `Core/IBackHandler.cs` instead.** A handled
  `KeyDown` does not suppress the shell's back, so one press does two things.
- **Every layout lives on a 960×540 canvas inside a `Viewbox`.** That is Xbox's effective-pixel
  canvas. Exception: a `SwapChainPanel` must sit *outside* the Viewbox, and anything layered over
  it must too.
- **Dark theme always**, via `Styles/Palette.xaml` brushes — never `ThemeResource
  ApplicationPageBackgroundThemeBrush`.
- **`{Binding}`, not `x:Bind`**, for data-bound properties.
- **The visualizer scene cbuffer is byte-matched BY HAND across three places** (`SceneConstants.cs`,
  `scenes/_common.hlsli`, and the native buffer allocation). A mismatch **scrambles values rather
  than erroring**. Keep the total a multiple of 16 and verify offsets rather than trusting
  arithmetic.

## Verify against a real render, not against arithmetic

This project's own history is unusually clear that paper review does not catch layout bugs — the
two most expensive UI bugs here were *introduced by* an approved mockup and caught by an actual
render. Design gates are **off** for frontend work by the owner's decision; the render is the
load-bearing verification step that replaced them.

[`docs/dev-box-render-check.md`](docs/dev-box-render-check.md) is the procedure. Two things that
matter and are not obvious:
- Capture with `PrintWindow(hwnd, hdc, 2)`, **never** `Graphics.CopyFromScreen` — the latter
  copies the *screen* and silently gives you a perfect screenshot of the wrong application.
- **Check a non-16:9 window on purpose.** The letterbox bars are a bug detector: a UWP `Grid` does
  not clip its children, so an overscaled child paints out through the Viewbox. Two real bugs were
  invisible on a 16:9 window.

## Where the project actually is

**Built and Store-distributed as alpha:** Phases 0, B, C, D, E1, G, H, I, plus the full GPU visualizer stack (native D3D11
renderer, audio pipeline, scene picker with persistence, D-pad Up/Down quick-cycle on Player and
full-screen). Renamed to Lanternfish, app icon shipped, privacy policy published, Store
association done, manifest at version `0.5.1.2`.

**Hardware verification remains the project's largest quality debt, not a pre-submission gate.**
The Store alpha does not make dev-box verification equivalent to console proof. Player vNext and
other recent work still require repeated real-Xbox/controller, background-audio, 128 MB background
memory, and GPU-frame-budget passes before they can be called hardware-verified.

**Player vNext:** P0/P1 and both Xbox-feedback polish passes are built. The contained visual
follow-up is also built and dev-box render-verified: the Visualizer hero is now a connected
star-tipped wand, and the RT corner badge is a trigger-shaped silhouette rather than a round
notification badge. P2's catalogue, settings, eligibility, manual/timed/dynamic selection,
shuffle-bag policy, and native direct crossfade are implemented and dev-box render/input-verified;
Dynamic threshold calibration from captured traces plus the real-Xbox/controller/memory/GPU pass
remain open. The remaining phased target is fully defined in
[`design/player-vnext-spec.md`](design/player-vnext-spec.md), with platform/provider evidence in
[`docs/player-vnext-technical-research.md`](docs/player-vnext-technical-research.md). The production
Player now uses the single-renderer shell, focus/back state model, RT-to-Play/Pause focus jump,
and LB/RB scene stepping; later P3-P8 behavior lands only at its own checkpoints. The isolated
`Mockups/PlayerConcept/` app is a form/interaction reference, not production code. In particular,
vNext uses exactly one full-background visualizer; the right Queue/Lyrics/Web container collapses
when unused and never owns a second renderer.

**Built 2026-08-15, build-clean, render/hardware evidence owed:** Player P3.6 (state-based X/Y/RT
focus-then-activate, focusable album art and metadata, Go to artist, the reusable Track Info
destination), the Home-only player dock from Noah's Figma, the switchable Xbox/Keyboard glyph
system, and the visualizer debug panel plus its `LS,RS,LS,RS` shortcut. See `HANDOFF.md` for
exactly which parts of each are unverified.

**Deferred:** E2 (All Songs) — its difficulty is that Subsonic has no sorted all-songs enumeration,
so design it around *that* asymmetry when it comes back rather than treating it as routine UI.

## House rules for working here

- **Report honestly what was and wasn't verified.** "Builds clean" is never "done." This repo
  distinguishes *build-clean*, *render-verified*, and *hardware-verified*, and conflating them is
  how the current verification debt accumulated. Say which one you achieved.
- **Render and hardware passes are scheduled, not routine (set 2026-08-15).** Portable tests,
  Debug x64, and native Release x64 are required every checkpoint. Dev-box renders and
  Xbox/controller passes are spent at real risk or integration milestones instead. The trade is
  that a build-clean stop must enumerate precisely what went unverified — vague "needs testing"
  is what this policy costs, not what it buys.
- **Distrust a comment that asserts a rule doesn't apply here.** The most expensive bug of one
  review survived *because* it carried a comment explaining why the convention was inapplicable.
  The comment was wrong. Grep the claim.
- **Document deviations.** An approved design is a proposal with illustrative art; re-derive
  anything load-bearing (ordering, geometry, focus order) from the code's actual behaviour, and
  record where you diverged in `HANDOFF.md`/`CHANGELOG.md` so the docs and the build don't
  silently disagree.
- **Commit at real checkpoints; don't push unless asked.**
- **Edit `HANDOFF.md`'s top banner IN PLACE** — replace it, don't stack a new one on it.
  `CHANGELOG.md` is the append-only history doc.
