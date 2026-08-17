# Lanternfish

A background music player for Xbox Series S/X (UWP, Microsoft Store, open source, MIT —
`LICENSE` is at repo root). Plays USB/local files and streams from self-hosted servers
(Jellyfin, Emby, Subsonic/OpenSubsonic) while a game runs in the foreground. Visualizers
are a product goal (marketing hook), not decoration. Code namespaces and assembly outputs are
`Lanternfish.*` / `Lanternfish`. The main UWP project currently lives at
`XboxMusicPlayer/XboxMusicPlayer.csproj`; that historical source-container name has no app-identity
or architectural significance. The portable projects remain `Lanternfish.Personal.*`. The
`TrivialiVisualizerEffect` activation name and package Identity remain stable; the app was
"Triviali's Xbox Music Player" through Phase I.

**Release posture, updated 2026-08-15:** Noah confirms Lanternfish is already distributed through
the Microsoft Store as an alpha. Retire every current-status claim that the project is "one gate
from first submission" or still sprinting toward an initial alpha. Store updates now follow
deliberate feature checkpoints; real-Xbox/controller, background-memory, and GPU checks remain
ongoing quality gates, not a single pre-submission finish line.

**There is no reduced near-term beta cutoff.** Noah explicitly rejected calling the current
feature-complete-enough shape a beta: *"Your 1.0 is my Beta"* because his quality bar still needs
substantial hands-on input even after the committed plans land. Complete and verify the committed
G/A/N/Player work toward a **beta candidate**; do not defer EQ, Home, or the decided Player
refinements merely to change the Store channel label sooner. Full GPU scenes remain a
**Player-only** experience; Home and Browse keep their lightweight spectrum preview (re-decided
2026-08-15 to keep the product finishable). This does not
pull parked/speculative work into scope, and it does not rename the existing Store alpha.

**Verification cadence, set 2026-08-15 (Noah's call) — the three labels stay, the frequency drops.**
`build-clean`, `render-verified`, and `hardware-verified` remain three different claims and must
never be conflated; that discipline is not relaxed. What changed is *how often* the last two are
spent. **Always required, every checkpoint:** the portable test suites, Debug x64, and Release x64
`SideloadOnly` with both .NET Native stages in the log. **Scheduled deliberately, not routinely:**
dev-box renders and real-Xbox/controller passes now happen at meaningful risk or integration
milestones rather than after every change. The cost of that is paid in writing: when you stop at
build-clean, say so explicitly and enumerate *exactly* what is unverified, in enough detail that
the next hands-on pass is a checklist rather than a re-derivation. **Never claim a render or
hardware pass that did not happen** — that rule is stricter than ever precisely because passes are
now rarer.

⚠️ **Scope was raised 2026-08-08 and "it works" is no longer the bar.** Noah: *"I'm not
satisfied with just a simple albums view, we need a nice onboarding process and a beautiful
stunning UI."* Four expectations now rank alongside correctness: **guided onboarding** (the
app must not be able to sit in a browsable-but-sourceless state), **a Home screen** worth
landing on instead of a cold-launch album grid, **the ability to find a song by name** (today
`IMusicSource` can only search *albums* — there is no track search anywhere in the app), and
**visual quality as a deliverable**. That product promise still governs quality, but
`COMBINED-PLAN.md`'s old E1 → G → H → I → E2 → F delivery order is historical. Hardware
verification remains unresolved wherever current docs say so and must be repeated throughout
feature development; it is no longer framed as a reason to rush or hold all other work.

**UX follow-up from the 2026-08-16 XAML review:** Settings is currently harder to scan than it
needs to be because several sections rely on verbose explanatory copy. Keep settings labels and
supporting text concise, make the primary choice/action legible at a glance, and use progressive
disclosure where detail is useful but not needed for the first decision. Search empty states must
also be actionable rather than passive: distinguish first-use, no-results, and cleared-query
states, and offer an obvious recovery path such as focusing/clearing the query or suggesting an
example/searchable scope.

The old Phase 0–F ordering remains useful history and risk context, but it is no longer the active
delivery sequence. Player work is governed by [`design/player-vnext-spec.md`](design/player-vnext-spec.md)
and the current top banner of [`HANDOFF.md`](HANDOFF.md). The Visualizer-wand/RT-badge follow-up and
P2 implementation are now built and dev-box render/input-verified; use the handoff banner for the
remaining Dynamic trace-calibration and real-Xbox verification boundary before advancing phases.

**Doc map** — this file is orientation (read every session). For **what is outstanding and in what
order**, see [`ROADMAP.md`](ROADMAP.md) — added 2026-08-14 as the single ordering authority,
because the planning docs had grown to the point where each session derived its own priorities
from whichever one it opened first. ⚠ **Do not create a fourth planning doc**; add to an existing
one. ROADMAP wins on *scope and order*, the relevant design spec wins on *behavior*, and this file
wins on everything. For the reasoning behind an
architectural choice, see [`PHILOSOPHY.md`](PHILOSOPHY.md). For what's shipped and when,
see [`CHANGELOG.md`](CHANGELOG.md). For **current state and what is verified vs. merely built**,
see [`HANDOFF.md`](HANDOFF.md) — still the one to check first in a new session, but it no longer
sequences work. For the
historical Phase 0–F roadmap and the library/browse design reasoning see
[`COMBINED-PLAN.md`](COMBINED-PLAN.md). Reference/
historical material that isn't live status lives in [`docs/`](docs/): external audit
findings ([`docs/outsider-insights.md`](docs/outsider-insights.md), a static record), the
2026-08-07 reconciliation brief, and two closed investigation logs (large-library
scalability, the visualizer harness/scene thread) that used to bloat HANDOFF inline —
HANDOFF carries a short summary and a link to each instead (reorganized 2026-08-08, since
this project accumulates exactly this kind of doc sprawl — keep new investigation logs
that aren't live status in `docs/` from the start rather than growing HANDOFF again).

## Who you're working with

Noah — technical developer (C#, Python, C++), runs a console repair/resale business
(UsedConsolePlus) and a homelab (the Subsonic/Jellyfin servers used for real-world testing
are his). Assume competence; skip hand-holding on general programming, but walk carefully
through Xbox-specific setup (Dev Mode, deployment, packaging) since that tooling is genuinely
obscure. He wants this app to be *great*, not merely functional — weigh polish heavily, and
don't skip the parts of a feature that make it feel finished (error states, focus behavior,
loading feedback) just because the happy path works.

**Working pattern for a new UI surface — CHANGED 2026-08-09, Noah's call. Design gates are
OFF by default for frontend work.** Build it and show him; he gives notes on the result.
*"We can actually cut back on most planning going forward, you can go straight to
simultaneous design and implementation for frontend rather than planning and I can give you
notes."*

This is not a quality compromise, and the reasoning matters so it doesn't get "restored" by a
future session reading the older rule: **the gates were not what caught bugs on this project.**
Noah approved every one "with little changes," and the two most expensive UI bugs in the repo's
history — the jump-bar `#` collation and Phase G's tile-slot math — were *introduced by* an
approved mockup and caught by a **real render**. The render is the load-bearing step; the gate
was ceremony that also cost turns. So the discipline moves rather than disappears: **verify
against a real render instead of gating on a document** (see "Running it on the dev box"), and
keep every other convention in this file exactly as strict.

Three carve-outs, and they are narrow:
- **The Home screen second pass** — superseded 2026-08-15 by Noah's supplied Figma sketch and
  follow-up direction. That sketch—not generated image concepts—is the visual/interaction source
  of truth. Retain three top-level tabs and do not revive the separate Recents proposal unless
  Noah re-decides it. The generated concepts contribute only the parked idea of reusable neon
  focus outlines; do not import their layout or controls.
- **Anything that changes a persisted format or an `IMusicSource`-level contract** is
  architecture, not design, and still gets decided up front. E2 (All Songs) is the live example:
  its difficulty is Subsonic's missing sorted enumeration, not its screen. "No design gate"
  never meant "no thinking about the data contract."
- **A locked decision in the table below** still has to be re-decided explicitly and the table
  updated — never silently contradicted by a build.

⚠ Still true and unchanged: an approved design is a proposal with illustrative art, and the
implementer owns re-deriving anything load-bearing. That rule now applies to Claude's *own*
design choices, with no approval step in between to catch them — so it matters more, not less.

⚠️ **An approved mockup is a proposal with illustrative art, NOT a spec to implement
literally — and Noah says he "usually accepts design phases with little changes," which
makes this the implementer's job to catch, not his.** Two concrete cases from Phase C/D, both
found only after the fact:
- The jump-bar mockup drew `#` at the *bottom* of the letter rail. Copying that art produced a
  real bug: both displayed collections sort `OrdinalIgnoreCase`, where digits and punctuation
  sort *before* `A` and non-Latin scripts sort after `Z`, so the rail's order contradicted the
  list's and LB/RB stepping jumped backwards. The art was decorative; the collation was
  load-bearing.
- The same mockup showed a jump bar over Liked Songs *and* a "Recently Liked" sort — an
  internal contradiction, since a letter rail over a recency-ordered list is a false promise.
  Resolved by gating the rail on an added Title sort rather than shipping the contradiction.

So: when implementing an approved design, re-derive anything that encodes an invariant
(ordering, geometry, focus order) from the code's actual behaviour, and treat a mockup that
contradicts itself as a question to answer rather than a shape to copy. Deviations are fine —
document them in HANDOFF/CHANGELOG so the doc and the build don't silently disagree.

## Environment

Machine: Windows 11, VS Community 2026 (18.x) with the UWP workload added (it's not in
the default install — `Microsoft.VisualStudio.Workload.Universal` +
`Microsoft.VisualStudio.ComponentGroup.UWP.Support` +
`Microsoft.VisualStudio.ComponentGroup.UWP.NetCoreAndStandard` +
`Microsoft.VisualStudio.ComponentGroup.UWP.VC.v143` +
`Microsoft.VisualStudio.Component.Windows11SDK.26100`). Target SDK 10.0.26100, minimum
10.0.17763. Windows Developer Mode must be ON (Settings → System → For developers).
Solution platform is **x64 only**.

**Build** (no `.sln` — build the csproj directly):

```
"C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" "XboxMusicPlayer\XboxMusicPlayer.csproj" /p:Configuration=Debug /p:Platform=x64 /v:m /nologo
```

For the second build use `Configuration=Release` and add
`/p:UapAppxPackageBuildMode=SideloadOnly` — **always check both**. Release runs the full .NET
Native (ilc) AOT pass and catches real bugs Debug's CoreCLR JIT can't (see next section). A local
`.csproj.user` can remember `StoreOnly`; that mode intentionally emits IL for Store ingestion and
skips local AOT, so deploying it directly to Xbox fails before app code with `0x8027025B`.
Confirm the Release log contains `Processing application code` and `Generating native code`.
Don't call anything done off a Debug-only build.

Two projects build together: `Lanternfish` (the app) and `TrivialiVisualizerEffect`
(a hand-authored classic `winmdobj` Windows Runtime Component — VS 2026 has no template
for this shape; the modern CsWinRT template's output is incompatible with `ilc.exe`).

Xbox deployment — ✅ **FIRST DEPLOY SUCCEEDED 2026-08-08**, no longer theoretical. Dev Mode
via the **"Xbox Dev Mode"** Store app (green icon — the black "Dev Mode Activation" app is
Xbox One-only and is a dead end here), then VS deploy as x64 / Remote Machine / console IP /
Universal (Unencrypted); first F5 needs a PIN from Dev Home → Quick actions → Show Visual
Studio PIN. Xbox Device Portal is `https://<console-ip>:11443` for memory graphs. There is
no `.sln`, so open `XboxMusicPlayer\XboxMusicPlayer.csproj` directly. Wi-Fi is fine — Dev
Mode has no Ethernet-only restriction; same subnet is what actually matters.

⚠ **For Release/F5, Packaging mode must be `SideloadOnly`, not `StoreOnly`.** Visual Studio
persists this in the ignored `XboxMusicPlayer.csproj.user`. `StoreOnly` is valid for producing
the Partner Center upload, but it suppresses the local ILC output; the resulting loose Release
layout cannot activate on Xbox. Switch back to `SideloadOnly`, rebuild until the native-code
messages appear, then deploy. Do not uninstall the existing app to change modes.

⚠ **Use `Build → Deploy Solution` as the deterministic Xbox registration step.** F5 is not proof
of deployment when Visual Studio's active launch target is `Build`; it can finish a correct AOT
build while leaving the console on the previous package. After deployment, query Device Portal
and require all three facts before testing behavior: the expected version appears in
`PackageFullName`, `RegisteredUsers` contains both `XBOX\DefaultAccount` and `XBOX\UserMgr0`, and
there is no pre-existing Lanternfish process. Terminate first, activate, then require a new PID to
remain alive. This session incorrectly called launch hardware-verified because an old process was
already running.

⚠ **Xbox activation `0x80070002` can mean a stale loose-package install path, not a missing file in
the visible deployment folder.** If the executable and its imported dependencies are present but
the error survives, stop copying runtime DLLs: bump `Identity/@Version` and deploy explicitly.
Version `0.5.1.1` fixed this by forcing a new registration for both Xbox accounts. Never uninstall
as a shortcut; that still wipes `LocalState`.

⚠ **You must be signed into an MSA *inside Dev Mode* before the console will activate a
deployed app.** Without it, deployment succeeds and activation fails with
`0x8004090A — "Operation not supported"`, whose text says nothing about accounts. This cost
a debugging round on the first deploy. If activation still fails, launching manually from
Dev Home → Games & apps splits "bad package" from "bad activation handshake" — and if it
launches that way, `Debug → Attach to Process` gets the debugger without fighting F5.

⚠ **Dev Mode's memory limits are not retail's**, so a clean Device Portal graph in Dev Mode
does **not** prove the app is under the 128MB background ceiling a retail console enforces.
Treat Dev Mode numbers as directional only.

⚠ **`FolderPicker` is blocked on Xbox — only `FileOpenPicker` works**, and on real hardware
that picker opens on an empty **Recent** with a collapsed device rail, with no way to aim it
at a drive (`PickerLocationId` has no removable-devices value). This is why `LocalFileSource`
gained a direct `KnownFolders.RemovableDevices` walk in 2026-08-08 and why the picker is now
the *fallback*, not the primary path — see the storage-capability row below. USB drives
should be exFAT, and Xbox's offer to format a new drive *for games and apps* must be declined
or the files are wiped.

**Running it on the dev box without VS** (for verifying a layout change against a real
render instead of re-deriving arithmetic — worth doing for anything pixel-exact; see the
grid-tile bullet under Coding conventions for why):

- `msbuild` alone does **not** refresh `bin\x64\Debug\AppX`. That loose layout is created
  by VS's *Deploy*, and this csproj has no `Deploy` target (`/t:Deploy` errors). The
  built `.msix` **is** current, though — it's a zip: expand it somewhere, delete
  `AppxSignature.p7x`, and register that folder.
- `Add-AppxPackage -Register <folder>\AppxManifest.xml`, then launch via
  `shell:AppsFolder\<PackageFamilyName>!App`. Re-registering over an existing install is
  fine and keeps app data.
- ⚠ **Registering a different folder at the SAME version silently does nothing** — no error,
  exit code 0, and the app keeps launching from the old location. If a previous VS *Deploy*
  registered `bin\x64\Debug\AppX`, pointing `-Register` at a fresh layout elsewhere leaves that
  stale one serving, and you will screenshot the previous build and believe it. This is the
  same underlying rule as the `0x80073CFB` note below, except it fails *quietly* instead of
  erroring. Bump `Identity/@Version` **in the expanded layout's own `AppxManifest.xml`** (not
  in the repo's `Package.appxmanifest`, so there's nothing to revert), then register. Confirm
  with `(Get-AppxPackage -Name <id>).InstallLocation` before trusting any capture.
- The window is owned by `ApplicationFrameHost`, so `FindWindow` against the app's literal
  title is brittle (the name contains a typographic apostrophe). Match on
  `Get-Process ApplicationFrameHost | Where-Object MainWindowTitle -like '*Music Player*'`
  and use that process's `MainWindowHandle`.
- **Never `Remove-AppxPackage` to force a refresh — it wipes `LocalState`**, i.e. every
  configured source and saved credential. Learned the hard way (2026-08-05); just
  re-register over the top.
- The window is `ApplicationFrameHost`-owned, so find it by title, not by the
  `Lanternfish` process (whose `MainWindowHandle` is 0). Call `SetProcessDPIAware()`
  in any capture script or the window rect and the screen coords won't agree.
- **Capture with `PrintWindow(hwnd, hdc, 2)`, never `Graphics.CopyFromScreen`.**
  `CopyFromScreen` copies the *screen*, and `SetForegroundWindow` is ignored unless the caller
  already owns the foreground — so if anything is on top you get a flawless screenshot of the
  wrong application, with no error. That is the "returned unrelated content" failure this file
  used to record as mysterious; it's reproducible and it has a fix. The `2` is
  `PW_RENDERFULLCONTENT` and is **required** — a UWP window renders through DirectComposition
  and comes back blank without it. Works while occluded, so it doesn't steal Noah's focus.
- Because everything sits in a `Viewbox` over a 960×540 canvas, measured pixels convert
  straight back to layout units — that's what makes a screenshot an actual measurement rather
  than a vibe check. ⚠ But **do not assume the window is the canvas**: the dev-box window is
  usually not 16:9, so the canvas is *letterboxed* inside it and `px ÷ (window_width ÷ 960)`
  silently mismeasures. Calibrate off a known object instead — the bottom chrome panel is
  exactly 74 epx tall at canvas y 442..516 on every browsing page, so
  `scale = panelPx/74` and `canvasY0 = panelTopPx − 442·scale`.
- ⚠ **Check a non-16:9 window on purpose.** The letterbox bars are a bug detector: a UWP `Grid`
  does not clip its children (nor does a `Border` without a `CornerRadius`), so an overscaled
  child paints out through the Viewbox — which is exactly how Phase I's ambient bed was caught
  washing the bars with blurred album art. On a 16:9 window that bug is invisible.
- ⚠ **NARROWED 2026-08-14 (Noah's call): capture static layout, do NOT drive multi-step
  interaction flows.** Every bug the render check has actually caught on this project — the
  grid-tile slot math, the ambient-bed overflow, the clipped captions, the duplicate right-side
  visualizer — was *static layout visible in one screenshot of a page at rest*. That part is
  three tool calls and it pays. Walking the app with injected key sequences is a different
  activity wearing the same name: it has never caught a bug here, it burns a lot of session
  budget guessing where focus landed, and it needs real music and a real controller, which is
  Noah's setup. **Ask Noah to put the app in the state you need** ("get a song playing on
  Player") rather than driving it there. Behaviour that can only be confirmed by pressing
  buttons is reported as **unverified** until his hands-on pass — reasoned code review still
  finds real bugs, but it gets labelled as reasoning, not as a render result.
- ⚠ **The package Identity is `Triviali.Lanternfish`**, not the old `91865b41-…` GUID (renamed at
  Store association). A pre-rename registration under the GUID name can still be installed, so
  querying the old name shows an old version at an old path and looks exactly like a failed
  registration — when in fact a *different package* registered fine. Query the name that is
  actually in the layout's `AppxManifest.xml`.
- Full procedure and the do/don't scope list:
  [`docs/dev-box-render-check.md`](docs/dev-box-render-check.md) (§0 is the scope).

## .NET Native traps — why Release ≠ Debug

Debug UWP runs on the CoreCLR JIT; Release compiles through .NET Native AOT. Code can
pass Debug and crash *only* in Release, only on console. This has already bitten this
project more than once — keep the pattern:

- **No reflection-based serialization.** Never `JsonSerializer` with anonymous or
  unattributed types — it compiles fine in Debug and dies under .NET Native. Every
  persisted format in this app (`LibraryIndex`, `TrackListCache`, `SourceRegistry`,
  `MediaBrowserAuth`'s payloads) is hand-written with `Utf8JsonWriter` / parsed with
  `JsonDocument`/`Utf8JsonReader` for exactly this reason. Follow that pattern for any
  new persisted JSON, don't reach for `JsonSerializer` as a shortcut.
- **netstandard2.0 API surface only.** No `ReadAsStringAsync(ct)`, no
  `string.Split(char, StringSplitOptions)`, etc. — check the .NET Standard 2.0 docs when
  unsure, not current .NET's.
- **C# 9 syntax is fine** (`LangVersion` is a compiler knob, independent of the runtime) —
  `init`, target-typed `new`, `or` patterns all work. `Core/IsExternalInit.cs` is a shim
  that makes `init` compile on this old a target.
- **`effectOptional: true` on `MediaPlayer.AddAudioEffect` fails *silently*** if no
  declared encoding property matches — audio plays fine, the effect just never activates,
  no exception, no log. Bit the visualizer tap once already (a narrow
  `SupportedEncodingProperties` list missed a 24-bit/88.2kHz file). Err wide on any
  similar declared-capability list.
- **Smoke-test Release regularly**, not just before a console deploy.

## Visualizer scene source, and the two PC preview tools — don't confuse them

The HLSL source lives in `XboxMusicPlayer/Visualizer/Scenes/` and is compiled by
`XboxMusicPlayer.csproj` with `fxc`; the compiled `.cso` files are packaged dynamically. Do not add a
second scene catalogue—the Player discovers the packaged files at runtime.

⚠ **Two different PC tools have existed and only one is live. Keep them straight:**

- **`VisualizerHarness` — retired 2026-08-10, stays retired.** Its run instructions (the numbered
  audio-device prompt, the R/P/F keys, the hot-reload folder scan) are **dead** and must never be
  followed; the quarantined section at the bottom of
  [`Visualizer/Scenes/CLAUDE.md`](XboxMusicPlayer/Visualizer/Scenes/CLAUDE.md) preserves them only
  as evidence for old audit findings. Its *lessons* — the GLSL traps, the contract, the hard
  rules, the bug catalogue — are live law and are not affected by anything below.
- **`VisualizerDesktop/` — added 2026-08-16, and Noah confirmed 2026-08-17 that it is
  PERMANENT.** A standalone WinForms/D3D11 scene preview: hot-reloads one `.hlsl`, compiles it at
  `ps_5_0` with `D3DCompile`, and drives it from WASAPI loopback so music from any app feeds it.
  **It is planned to ship bundled with a PC debug build of Lanternfish on GitHub** (the stated
  difference being keyboard glyphs on by default) — that distribution is not built yet and is
  next-session work; do not start it off this paragraph.

  It earns its permanence where the old harness didn't: it `<Compile Include>`s the UWP project's
  **own** `AudioPipeline`/`FftProcessor`/`LoudnessMeter`/`ShelfAnalyzer` rather than
  reimplementing them, so the signals a scene sees in the preview are the signals it sees in the
  app. It also adds no scene catalogue — it opens a file or folder from argv — so the rule above
  is intact.

  ⚠ **Two things it cannot tell you, and both have burned this project before:**
  - **It presents uncapped (`Present(0, …)`); the app is vsync-locked (`Present(1, 0)`).** This is
    the exact configuration that corrupted a whole scene audit once — anything expressed *per
    frame* rather than per second changes character at 1500–2000 fps, feedback trail decay above
    all. **Any pacing, trail, or "too fast" verdict from it is unsound until it is capped.**
    Time-driven motion is unaffected.
  - **Runtime `D3DCompile` is legal on PC and forbidden on Xbox.** A scene rendering in the
    preview is *not* evidence that it builds in the app; the `fxc` line in the build log is.

  A preview render is **not** `render-verified` in this repo's sense — that label still means a
  capture from the real app per [`docs/dev-box-render-check.md`](docs/dev-box-render-check.md).

- **The scene cbuffer is byte-matched BY HAND across FOUR places now, and a mismatch fails
  silently.** `Visualizer/SceneConstants.cs`, `Visualizer/Scenes/_common.hlsli`, the native
  renderer's buffer allocation, **and `VisualizerDesktop/SceneConstants.cs`**. Keep the total a
  multiple of 16 and verify field offsets whenever a field changes; update every one of the four
  in the same change. The preview's copy is the one that will be forgotten, and because it is a
  separate host it does **not** get the app's exact-byte-count check — it will simply render with
  scrambled values.
- **GPU timing must be measured on real hardware.** Neither PC tool is authoritative: the retired
  harness's VMware-adapter readings weren't representative, and `VisualizerDesktop` is both
  uncapped and running on a dev-box GPU. The outstanding Xbox hardware pass is the authority for
  scene scale, reactivity, GPU cost, and background memory.
- **For `AudioFrame.LockBuffer`, `IMemoryBufferByteAccess.GetBuffer` returns allocation capacity;
  valid audio ends at `AudioBuffer.Length`.** Never iterate to capacity. Padding/stale bytes can
  decode as NaN float PCM, and one NaN permanently poisons the visualizer's stateful K-weighting
  biquads/FFT: the scene reacts briefly, then every live-audio frame renders black while a paused
  baseline still works (observed 2026-08-15). Bound by `Length` and reject non-finite/impossible
  samples before they enter persistent DSP.

## Locked architecture decisions — don't re-litigate silently

| Area | Decision | Why |
|---|---|---|
| Runtime | Classic **.NET Native UWP**, not the modern .NET/Native AOT template | Native AOT UWP isn't officially supported on Xbox |
| Visualizer capture | `MediaPlayer.AddAudioEffect` + custom `IBasicAudioEffect` (`TrivialiVisualizerEffect`/`AudioTapEffect.cs`), lock-free SPSC ring (`SampleBus.cs`) to the UI thread | Live tap on real output, keeps gapless playback and SMTC for free |
| Visualizer rendering | GPU scenes run in **`native/XmpVisualizer/`** — a hand-authored native UWP DLL with **flat C exports, P/Invoked** from C#. Not C++/WinRT, not a Windows Runtime Component. Exactly one pointer crosses the boundary: the `SwapChainPanel`'s `IUnknown`. Shaders are **precompiled to `.cso` by `fxc` at build time**; there is deliberately no shader compiler in the app (added 2026-08-09) | UWP under .NET Native has no way to drive D3D11 — no supported C# binding exists, and hand-rolling `ID3D11*` as `[ComImport]` vtables fails silently on a wrong slot. A WinRT component would need `midlrt` + cppwinrt projection + NuGet targets this repo doesn't have, to buy nothing a flat DLL doesn't already give. ⚠ **Xbox blocks runtime shader compilation outright**, so the harness's `D3DCompile` path could never ship. ⚠ UWP also forbids the **static CRT** (`MSB8024`), so the package carries a `Microsoft.VCLibs.140.00` dependency — the packaging step adds it automatically |
| Audio effect chain | **`PlaybackEngine.ApplyAudioEffects()` is the only code that may touch `AddAudioEffect`/`RemoveAllEffects`.** It installs **EQ first, tap second** (so the visualizer analyses post-EQ audio) and adds **both unconditionally**, even with EQ switched off. The EQ's DSP lives in `Lanternfish.Player.Logic/Audio/` (portable, tested); `TrivialiVisualizerEffect/EqualizerAudioEffect.cs` is frame plumbing only; parameters cross to the audio thread through the static `EqState` seqlock, never an `IPropertySet` (added 2026-08-16) | Spec §10.1's "changing EQ must not remove the tap, enabling the tap must not reset EQ" is only guaranteed by one path installing both. ⚠ The unconditional add is load-bearing, not laziness: **`MediaPlayer`'s chain is fixed once a source opens**, so gating the EQ add on the user's on/off setting would make the toggle silently do nothing until the next track. `Enabled` therefore travels through `EqState`, which the audio thread re-reads per frame — and a bypassed EQ effect is a raw buffer copy with no gain stage, which is what makes bypass bit-transparent (§15.6) rather than merely quiet. The effect is activated by class-id string and instantiated **per playback item**, so there is no live object to push parameters into; that is also why `EqState`, like `SampleBus`, needs owner-id compare-and-clear |
| Library index | Album index eagerly snapshotted per source; track lists cached lazily per opened album. Plain JSON via `Utf8JsonWriter`/`Reader`, **no SQLite** | Albums are 1-2 orders of magnitude smaller than tracks; `SQLitePCLRaw` is rejected on .NET Native fragility (real ICEs/Release-only failures seen elsewhere), not on driver availability |
| Browse layer | `MusicLibrary` aggregate sits **above** `IMusicSource`, owns the index/merge/refresh-state machine. `IMusicSource` itself never changes | A decorator around each source can't do cross-source dedup or push stale-while-revalidate through a `Task<IReadOnlyList<>>` return |
| Multi-source UX | Merged "All Music" is the **only** Library/Artists/My Music view — **no live source-filter chip row** (superseded 2026-08-07, was "source is a filter chip, not a mode"). Per-source enable/disable and priority order are **Settings-only**. Merge toggle defaults on. Source priority defaults local-first. **Add Source lives in exactly ONE place outside Settings: Home's empty state.** Browse's header button was deleted at Phase H | The chip row didn't earn its header-width cost and was the direct cause of two real header-overflow bugs (see the grid-tile-math/header-collision entries in "Coding conventions" below); moving it to Settings retires that whole bug class. Phase H then deleted the last header copy — Noah's reason is that the button must not **move** depending on how many sources exist. See [`design/ui-plan-onboarding-h.md`](design/ui-plan-onboarding-h.md) §5. Cross-library duplicate culling still requires a merged view either way; see [`PHILOSOPHY.md`](PHILOSOPHY.md) §4 for the dedup algorithm |
| Split panes | **A right-hand rail that is a real destination is ALLOWED** (decided 2026-08-09, narrowing an earlier blanket rejection). What stays rejected: website-style *navigation* split panes, and "more per screen" as a goal in itself | The original rejection conflated two things. Density for its own sake at ten feet does fight focus management and text size — that part stands. But a rail with a deliberate D-pad entry/exit, which the user navigates *into* as a destination, is not that; it's a second content region with an explicit focus contract. Noah's G2 ask (a persistent rail of dense track rows beside the feature area) is the live case. ⚠ Narrowed rather than deleted specifically so a future session can't read a blanket "no split panes" and delete the rail |
| Auth | A saved `PasswordVault` token is tried silently every launch. First connect uses a capability-probed picker (never offer Quick Connect if `/QuickConnect/Enabled` says no) | Quick Connect can't be attempted silently (prints a code for another device); API keys need a userId the app doesn't have on first contact |
| Streaming | `static=true` (direct stream) in v1 **except MediaBrowser-family Opus**. Emby/Jellyfin Opus uses `/Audio/{id}/universal` to produce HLS/AAC; Subsonic and every supported codec remain raw/direct | Real Xbox hardware rejected direct Opus through `MediaSource` on 2026-08-10. Server-side HLS/AAC preserves the app's `MediaPlayer`/SMTC/audio-tap architecture and avoids embedding a second decoder. Keep the exception codec-specific; this is not a general adaptive-streaming policy |
| Art cache | Two-tier: memory LRU + disk in `LocalCacheFolder`. Decode caps 300px grid / 1080px now-playing. **Disk tier keyed on `(SourceId, itemId, cap)`, never the resolved URI** | Subsonic/MediaBrowser URIs embed per-session tokens — keying on the URI meant the disk cache never hit across launches (fixed 2026-08-04) |
| MVVM | `CommunityToolkit.Mvvm` 8.x, source-generated (`[ObservableProperty]`) | Reflection-free, confirmed AOT-safe by a clean Release build |
| Language | C# `LangVersion 9.0` + `Nullable enable` | Raising `LangVersion` beats downgrading the codebase |
| Storage capability | Ship **without** `broadFileSystemAccess`. **With** `removableStorage` + file-type associations (added 2026-08-08) | Store Policy 10.13.4 forbids general file-system browsing — but `removableStorage` is scoped to the declared FTA extensions, which is a different thing and is how every media app does USB. The capability does **nothing** without at least one FTA: `KnownFolders.RemovableDevices` throws access-denied. This retires PHILOSOPHY.md §4.6's "no new manifest capability" note — the picker alone genuinely cannot reach a plugged-in drive (`PickerLocationId` has no removable-devices value), which the first Xbox run proved |
| Local file identity | Two forms behind `Core/LocalFileRef.cs`: a `FutureAccessList` **token** for picked files, an absolute **path** for auto-discovered ones | The token list caps near 1000 entries (~70 albums); a real USB music library exceeds that immediately. Encoding is **append-only** — a bare string is a token — so every track id persisted before 2026-08-08 still resolves |
| App vs Game (Store listing) | Submit as an **App** | Xbox suspends/terminates backgrounded Games, which would kill background audio |
| Multi-user | **Cosmetic only** (signed-in gamertag shown, `Core/UserProfileInfo.cs`). Real per-profile source/credential isolation is **not built as a feature** — true concurrent multi-user (`SupportsMultipleUsers`) is **rejected outright** | `ApplicationData`/`PasswordVault` already scope per signed-in Windows/Xbox account at the OS level, automatically — a shared-console family already gets separate sources/credentials per profile today with zero app code, as long as they're not using the app *simultaneously*. Concurrent multi-user has no coherent answer for a single-audio-stream player (whose "play" wins?) (2026-08-05) |
| Version numbering | **`Major.Minor.Build.Revision`, meaning release-level · maturity · iteration · always-0** (Noah, 2026-08-17). Major: `0` pre-release, `1` released, `2` only for a genuine overhaul. Minor is the **maturity gate**: `7` alpha, `8` beta, `9` release candidate, then `1.0.0`. Build increments for every update within a maturity (`0.7.1`, `0.7.2`, …). Revision is **always 0**. The manifest's `Identity/@Version` is the **single source of truth** — `Core/AppInfo.cs` derives the displayed version *and* the maturity word from it at runtime | Noah picked `7` because alpha is "about 70% of the way to 1.0." ⚠ The Store **reserves the revision field** (it must be 0 at submission), which is why the scheme is three meaningful parts, not four. ⚠ **Advancing the minor is a quality judgement, not a schedule** — `0.8.0` is earned when the bar is met, and per this file's release-posture section there is no reduced near-term beta cutoff. ⚠ Never hardcode the version anywhere else: a second copy is a second thing to forget, and it would silently disagree with the Store listing the moment one moved. `0.7.x` cannot be renumbered later, so a long alpha simply reaches `0.7.14` rather than borrowing from the minor |

**Correction, 2026-08-10:** do **not** rely on packaging to infer the C++ framework
dependency. `Package.appxmanifest` explicitly declares retail `Microsoft.VCLibs.140.00`;
verify it in the Release `ForBundle\\AppxManifest.xml` (the loose `bin\\x64\\Release\\AppX`
layout is stale after direct MSBuild). Without it, Xbox refuses app activation before
`App.OnLaunched` or the debugger can run.

Also standing: everything goes through `IMusicSource`; Emby+Jellyfin share
`MediaBrowserSourceBase`; never reintroduce an EmbySonic bridge.

⚠ **`IMusicSource` is no longer frozen — Phase 6.5 item 13's "locked unchanged" rule was
retired 2026-08-08 (E1), with Noah's approval, not worked around.** E1 added
`SearchTracksAsync`. The alternative was a second optional capability interface alongside
`IVolumeAwareSource`; it was rejected because all three sources *can* search tracks, so an
optional capability every implementer implements is ceremony with no payoff.
`IVolumeAwareSource` earns its separateness because only `LocalFileSource` has any notion of
a volume — that reasoning does not generalize. **The bar for the next member is unchanged in
spirit: add to `IMusicSource` when every source can honour it, use a capability interface
when they genuinely can't, and update this table either way rather than letting the doc and
the code disagree.** E2's All Songs is the live test of that bar — Subsonic has no sorted
all-songs enumeration, so it is the case that probably *does* want a capability interface.

⚠ **R2/R3, decided 2026-08-16 — both answered with CAPABILITY INTERFACES, for two different
reasons, and `IMusicSource` did NOT change.** They were deliberately decided together because they
look like one question. They are not, and conflating them produces a bad build either way:

- **`IArtistInfoSource`** (R3) — a genuine **absence**. Jellyfin/Emby have `MusicArtist` items;
  Subsonic has `getArtistInfo2`. `LocalFileSource` has no artist entity at all and never will — tags
  carry artist *names*, not an object with a portrait and a biography. That is exactly
  `IVolumeAwareSource`'s shape, so it gets the same treatment, and the Artist page keeps its
  monogram/first-album-cover fallback when nobody answers. ⚠ Keyed on the artist's **name**, not an
  id, because this app has no artist id anywhere — `ArtistSummary` groups the album index on
  `Album.Artist`. Taking an id would force artist ids into the persisted `LibraryIndex` to serve a
  decorative panel; each source resolves the name to its own identity internally instead.
- **`ISongEnumerationSource`** (R2, All Songs) — a genuine **performance** difference, *not* an
  absence, and this is the trap: every source *has* songs, Subsonic just has no server-side sorted
  all-songs endpoint. Capability-gating the **feature** would leave a Subsonic user's All Songs tab
  **empty** — a headline browse feature silently absent because of their server's API. So **All Songs
  is a browse-layer projection owned by `MusicLibrary`** (exactly what the Browse-layer row below
  already says), buildable for any source from the album index plus `TrackListCache`; the interface
  is *only* the fast path where a backend can do it in one paged sorted query. **The fallback is the
  correctness path and the interface is the optimisation** — if the interface ever becomes the only
  implementation, the feature is broken for Subsonic and nobody will notice on a Jellyfin dev box.

A second member landed 2026-08-16: `DescribeStreamFormat(Track) → StreamFormatInfo`, added so
Track Info could show what a source will *actually* stream (a MediaBrowser-family Opus track
transcodes to AAC/HLS server-side regardless of its declared `Track.Format` — see the Streaming
row below) without a network call. Same bar, same result: all three sources can answer it
synchronously from data they already have (it's the same branch each source's own
`ResolveStreamUriAsync` already takes, read instead of acted on), so it's an interface member,
not a capability interface.

⚠ **RE-DECIDED 2026-08-15, Noah's supplied Figma Home sketch:** the separate Recents proposal is
retired before implementation. There remain exactly three top-level tabs — `Home · Browse ·
Search` — and Home keeps its mixed discovery/resume data while gaining the richer player dock
described in the supplied sketch. Home's LB/RB remain fixed Browse/Search destinations, never a
cycle.

⚠ **RE-DECIDED 2026-08-15, same session, first hardware/render feedback on the dock:** the "mode
changing stuff" — up to five shelf kinds live on Home's launch screen at once, reorderable via a
Menu — was never a goal Noah wanted kept ("hopefully not a goal anymore"). Only **Recently played**
and **From your library** ship enabled by default now
(`Lanternfish.Personal/PersonalLibraryEdits.cs`'s `DefaultEnabled`); Recently added, Playlists,
Liked songs and Recently played artists default off, same as RecentArtists always has. The
reorder/hide Menu itself was **not** lost in the Phase G rework — it's still reachable via the
gamepad Menu button while a shelf or tile is focused (`HomePage.OpenShelfMenu`) — so nothing moved
to Settings. `HomeViewModel.Rebuild` (this logic lived in an `ApplyShelfVisibility` helper until later the same
day; it was folded in so the live set is decided *before* anything is reconciled — deciding it
afterwards emptied and refilled a promoted filler shelf on every publish, a `Reset` on a bound
`ListView` roughly once a second — see below for why "filler shelf" is now historical) also hides
Recently played below 3 tiles (a 1–2-tile shelf read as an unfinished stub).

⚠ **RE-DECIDED 2026-08-16, first real render against Noah's own library.** The filler-promotion
half of the 2026-08-15 decision above — when Recently played was too thin, borrow up to two of
the now-default-off kinds to fill the gap (`IsFiller`, `HomeViewModel._fillerSuppressed`,
`FillerPriority`, `MaxFillerShelves`) — is **retired and deleted**, not merely disabled: Noah,
after seeing it render for real, *"kinda just wanted From your library to extend across the whole
field horizontally until Recently Played enters the picture."* That's a layout answer, not a
data-borrowing one, and `Controls/ShelfWrapPanel.cs` now gives it directly — a row with exactly
one visible shelf spans the panel's full width instead of sitting in a fixed half-column with an
empty gap beside it. `HomeViewModel.Rebuild` shows exactly the shelves whose `ShelfPreference` is
`Enabled`, nothing borrowed; `ShelfViewModel.IsFiller` and `HomePage.HideShelfAsync`'s
filler-vs-persist branch are gone with it. **What remains genuinely unaddressed** (Noah's own
follow-up, same session): a library with truly nothing to show at all — no plays, no likes, no
playlists — still looks sparse, and there is no further mechanism for that case now. That is an
open product question, not a bug.

**Navigation IA — BUILT 2026-08-08 (Phase G).** Three top-level tabs
**`Home · Browse · Search`** as three pages (`HomePage`, `BrowsePage`, `SearchPage`), with
Browse owning **`Albums · Artists · Liked Songs · Playlists`** as subcategories and Songs
inserted at E2. `MainPage` is gone — it was renamed `BrowsePage`, and its Albums/Artists/My
Music mode switch plus My Music's sub-tab strip were both **deleted**, not relocated. The
shared chrome lives in `Controls/TopNavControl.xaml` (tabs, gear, profile) and
`Controls/StatusRowControl.xaml` (subcategory zone + crawl progress, same y on every tab).
Spec of record: [`design/ui-plan-home.html`](design/ui-plan-home.html) — but read it as an
approved *proposal*; the build deviates from it in four documented places (see CHANGELOG).

⚠️ **RE-DECIDED 2026-08-15, Noah's call: Player is a fourth top-level tab.** He judged Player
under-discoverable when its only routes in were the Home dock widgets and the ungrantable-until-you-
already-know-it View-button shortcut, and explicitly accepted "even if the other tabs disappear
when it's open" as the compromise. That compromise cost nothing to build: `NowPlayingPage` has
never hosted a `TopNavControl`, so activating the Player tab already removes the whole row,
Player tab included — the structural rule stays intact (level 1 is still the navigation `Frame`,
now four pages instead of three; `TopNavTab` gained one enum member and Player routes through the
same pop-don't-push `Activate()` as the other three, so mashing it can't grow the back stack). The
Home dock's two Player entry points (`HomePlayerDockControl`'s lyrics/visualizer routes) also
picked up a hover/focus wash and a chevron glyph the same session, since their accent-colored
caption text alone wasn't read as a link. **Unverified**: the fourth tab's width against a real
render (reasoned arithmetic only, ~582/864 epx — see `TopNavControl.xaml`'s header) and its focus
order/visuals on hardware.

⚠️ This **supersedes an interim agreement from earlier the same day** for a flat
`Home | Albums | Artists | Songs | Playlists` with Liked Songs pinned inside Playlists — Liked
Songs is a peer subcategory again. If you find that flat shape asserted anywhere, it's stale.
The structural rule that keeps two nav levels safe, and which is the reason this shape was
accepted over the flat one: **each level is owned by a different mechanism** — level 1 is the
navigation `Frame` (the platform guarantees one live page), level 2 is a single
`BrowseCategory` enum on `LibraryViewModel` alone. The 2026-08-08 "No liked songs yet across
the Albums grid" bug happened because `LibraryMode` and `MyMusicSection` were two peer fields
in *one* view-model; two levels are not the hazard, two peer fields are. **Never add a second
field that also decides what Browse is showing** — a new browse cut is a case on that enum.
`MyMusicViewModel` deliberately no longer has a `Section`: it owns collections and their
ordering, never navigation state. Two reasons
worth keeping: it matches how self-hosted music servers (Jellyfin) actually present a music
library, and flattening makes the mode-vs-sub-tab bug class *unrepresentable* — the 2026-08-08
"No liked songs yet painted across the Albums grid" bug existed precisely because a `Mode` and
an independent `MyMusicSection` could disagree. ⚠ The "website-style split panes / more per screen" rejection from that discussion was
**narrowed 2026-08-09** — see the Split panes row in the locked-decisions table. Navigation
split panes and density-as-a-goal stay rejected; a right-hand rail that is a real destination
with a deliberate D-pad entry/exit is allowed. Horizontal **shelves** remain how Home gets
density.

**App name risk — RESOLVED by the rename, not just mitigated.** The old `DisplayName`,
"Triviali's Xbox Music Player," was the actual policy risk (Store policy restricts "Xbox" in
an app name implying Microsoft affiliation) and it no longer exists: the shipped
`DisplayName` is now **"Lanternfish"** (`Package.appxmanifest`, both `Properties/DisplayName`
and the `uap:VisualElements` one), which contains no Microsoft trademark at all. The listing
**description** text still says "for Xbox" — that's normal, accurate app-store copy, not a
name, and isn't what the policy targets. The code namespace (`Lanternfish.*`) is
unaffected either way, per this file's opening paragraph.

## Coding conventions (established, follow rather than reinvent)

- **960×540 canvas inside a `Viewbox Stretch="Uniform"`** on every page — Xbox's
  compositor presents a 960×540 effective-pixel canvas regardless of the real TV
  resolution (it upscales/downscales itself); this is the one canvas every layout number
  in the app is measured against. See any existing `.xaml` file for the pattern.
- **Dark theme always**, via `Styles/Palette.xaml`'s brushes (`TvBackgroundBrush`/
  `TvInkBrush`/`TvInkMutedBrush`/`TvInkDimBrush`/etc.) — never
  `ThemeResource ApplicationPageBackgroundThemeBrush`. `App.xaml` also sets
  `RequestedTheme="Dark"` as a backstop for default-chrome controls (`Button`/`TextBox`/
  `PasswordBox`) that would otherwise follow the ambient system theme.
- **Resolve app-wide resources via `Application.Current.Resources[...]`, not the bare
  `Resources[...]` indexer, from code-behind.** In a `Page`'s code-behind, unqualified
  `Resources` means the page's *own* (usually empty) resource dictionary — XAML's
  `{StaticResource}` markup extension walks the full element→page→app scope, but a plain
  C# indexer does not. This caused a real crash once (`NowPlayingPage`, fixed 2026-08-05).
- **`{Binding}`, not `x:Bind`, for data-bound properties.** `x:Bind` is fine for plain
  named-element references (e.g. `XYFocusUp="{x:Bind SomeList}"`).
- **No `x:DataType` on a `DataTemplate` living in a standalone `ResourceDictionary` file**
  (e.g. `Styles/SharedTemplates.xaml`) — breaks XBF generation with a cryptic `WMC0612`
  error. Fine inline in a `Page` that has its own `x:Class`.
- **Every page/control that subscribes to an app-lifetime singleton's events must
  unsubscribe.** `NavigationCacheMode` is the default `Disabled` everywhere except
  `ConnectSourcePage` (a deliberate, documented exception — see its own XAML header), so
  every page is rebuilt fresh on each navigation. A view-model that subscribes to
  `MusicLibrary`'s events (or any other `App`-owned singleton) and is never disposed
  leaks forever — this caused a real 4GB+ memory-growth bug once (fixed 2026-08-05). The
  pattern: view-model implements `IDisposable`, page wires
  `this.Unloaded += (_, __) => ViewModel.Dispose();` in its constructor. Do this even for
  a view-model with nothing to unsubscribe *yet* — `AlbumViewModel`'s `Dispose()` was written
  empty for exactly that reason and collected its first real subscription at R2, which is the
  point.
- ⚠ **…and that singleton's event probably does NOT arrive on the UI thread. Marshal before
  touching anything bound.** `PlaybackEngine.CurrentTrackChanged` is raised from
  `MediaPlaybackList.CurrentItemChanged` — a WinRT callback delivered on a media-pipeline
  thread. Setting an `[ObservableProperty]` from there raises `PropertyChanged`, and under
  .NET Native `PropertyChangedEventArgs` is a **projected WinRT type whose factory is
  thread-affine**, so merely *constructing the event args* throws
  `System.Exception: The application called an interface that was marshalled for a different
  thread` (`RPC_E_WRONG_THREAD`, `0x8001010E`) — out of an event handler, with nothing above it
  to catch, so the process dies. Note the failure is in the **notification**, not in the
  property: the same assignment is fine on a non-observable field, which is why "it's just a
  bool" is no defence. Hop with
  `_dispatcher.RunAsync(CoreDispatcherPriority.Normal, …)` and re-check a `_disposed` flag
  inside the callback (the page can navigate away between the event and the hop).
  ⚠ **The reason this is easy to ship: the same method is usually ALSO called from a UI-thread
  path**, so a direct call looks obviously correct at one call site and is fatal at the other.
  R2's now-playing highlight (2026-08-16) shipped it in `LibraryViewModel` *and*
  `AlbumViewModel` at once, build-clean and reviewed, while `HomePlayerDockControl`,
  `PlayerViewModel` and `HomeViewModel` had all marshalled correctly for months — the omission
  is invisible in a diff precisely because the correct neighbours are in other files. When
  subscribing to any engine/singleton event, go look at how the *existing* subscribers to that
  same event handle threading before writing a new handler.
- **Reconcile bound collections in place (`Move`/`Insert`/`Remove`), never `Clear()`.**
  `Clear()` raises a `Reset`, which drops every `GridView`/`ListView` container, which
  destroys gamepad focus — invisible on a mouse-driven test, reads as broken hardware on
  a controller. `MusicLibrary.ApplyMerged` and `LibraryViewModel.ReconcileAlbums` are the
  reference implementations. Any ordering also needs a total-order tiebreak (usually
  `Id`) so equal-comparing rows can't swap between rebuilds and turn into a focus-moving
  `Move` for no reason.
  ⚠ **And when a rebuild REUSES existing row view-models, each one may be claimed at most
  once.** The same underlying object can legitimately appear twice in a bound list — the
  queue accepts the same song twice and hands back the same cached `Track` instance,
  duplicate playlist entries are legal — so a lookup that just scans for
  `ReferenceEquals(row.Model, item)` returns the *same* row for both positions. The
  reconciler then sees a duplicate reference and resolves the second one as a `Move` of the
  first rather than an `Insert`, so the list silently renders short and every
  `IndexOf`-based row action points at the wrong item (real bug, `PlayerViewModel`,
  2026-08-14). Pass the rows built so far into the lookup and skip anything already taken.
- **Independent async work should run independently.** Don't sequence two unrelated
  `await`s just because they happen to both belong to one "load this screen" method — a
  slow one (typically art, which is close to guaranteed-uncached on first view — see
  `AlbumViewModel`'s two-cap art-cache-key note above) will hold up a fast one
  (typically anything already disk-cached) for no reason. This caused a real
  perceived-caching-doesn't-work bug once (`AlbumViewModel`, fixed 2026-08-05).
- ⚠ **Never set `IsEnabled=false` on a control that is another control's explicit `XYFocus*`
  target.** UWP will not move focus to a disabled element, and it does **not** helpfully skip
  to the next one — an explicit `XYFocusRight`/`XYFocusDown` pointing at a disabled control
  is a *dead end*, so the whole traversal contract past that point silently stops working.
  This has now bitten twice in two days: P3's Like button (`IsEnabled = CanLike` would have
  dead-ended Right from Next), and `SeekSlider`'s `IsEnabled="{Binding CanSeek}"`, which every
  one of the ribbon's 17 controls points `XYFocusDown` at, so Down went nowhere whenever the
  duration was unknown. **Unavailability is presented, not enforced through focus**: dim the
  control (opacity), say so in the status label and `AutomationProperties.Name`, and make each
  action path *refuse* — a refusal must still mark the key handled, or it falls through to
  spatial navigation and moves focus somewhere unrelated. `IsEnabled` remains correct for a
  control nothing aims at, and for a `ListViewItem` inside a list that manages its own focus
  order (`ContextMenuControl`'s disabled rows, `JumpBarControl`'s empty letters).
- ⚠ **`IsHitTestVisible = false` on a page is the same bug wearing a different name.** It does not
  merely block clicks — it makes every descendant unfocusable, so the focused control loses focus
  the instant a busy state begins, and **UWP does not give it back when the flag is restored**.
  With a mouse that is invisible, which is why `ConnectSourcePage`'s busy overlay survived every
  dev-box test; on a controller it leaves the page with no focus at all, so the D-pad and A do
  nothing and it reads as a hung screen. If a surface goes busy this way, **capture
  `FocusManager.GetFocusedElement()` on the way in and restore it on the way out** — and if the
  operation swaps panels afterwards, focus the new panel's first control explicitly rather than
  restoring into something you are about to collapse.
- ⚠ **A page with nothing focused has no gamepad accelerators at all** — and the symptom is not
  "the button is broken," it is *"my controller takes several tries, or works after I press one
  random thing first."* Every page's accelerators live in a `KeyDown` handler, which is a **routed**
  event: it fires only while something inside that page has focus. With focus at zero, every
  binding is inert until a D-pad press triggers UWP's own separate "focus the nearest focusable
  element" fallback — which is exactly what "works after hitting one random control first" is.
  Three real causes, all shipped at least once here: a **list still empty when `Loaded` fires**
  (bound collections populate asynchronously — a crawl publishing pages, an async track fetch — so
  there is nothing to focus at `Loaded` and nothing rechecks when items arrive); a **stale
  context-menu origin container**, since a virtualizing panel can recycle the `ListViewItem` you
  captured while the menu was open, and **`Control.Focus()` returns `false` rather than throwing**,
  so an unchecked return silently leaves focus nowhere; and a page that simply has **no focusable
  element** (`NowPlayingPage`'s original Pause bug). `Core/FocusHelpers.cs` (`PageHasFocus` /
  `EnsureListFocus`) is the fix: call it on `Loaded`, again when the bound collection changes, and
  as the fallback whenever a post-menu refocus returns `false`. **Always check what `Focus()`
  returned.**
- **A panel swap owes its new panel an explicit focus call.** Making one `StackPanel` visible and
  another collapsed does not move focus; it destroys it, because focus was on the thing that just
  collapsed. Every swap site needs its own `Focus(FocusState.Programmatic)` — the method picker on
  `ConnectSourcePage` was the one that lacked it and was a dead screen on a controller.
- **Transient feedback about a control belongs next to that control, not in page chrome.** A 12px
  error line anchored to the bottom-left corner of a 960×540 canvas is, at ten feet, invisible to
  someone looking at the centered button they just pressed — reported as "it doesn't say anything."
  `ConnectSourcePage`'s `ErrorText` was page-anchored on the reasoning that it was "transient
  feedback, not the form"; that reasoning is backwards. Put it in the form column.
- **A closure captured when a menu is BUILT can be stale by the time it is invoked.** A
  context menu sits open for seconds while playback keeps advancing, so anything derived from
  live playback state — `CurrentIndex` above all — has to be re-read inside the action, not
  baked into the lambda (real bug: Expanded Queue's "Play next" targeted whichever track was
  current when the menu opened). Availability/greying is the opposite case and *should* use
  the open-time snapshot, because that is what the user is looking at when they choose.
- ⚠ **Never handle B in a page's `KeyDown`. Implement `Core/IBackHandler.cs` instead.** A
  handled `KeyDown` does **not** suppress the shell's back: it doesn't mark the matching
  `KeyUp` handled, and `KeyUp` is what raises `BackRequested`. So a page that closed its own
  overlay on B *also* got popped — one press, two actions. Found on hardware 2026-08-08 (the
  Now Playing queue), and `ModalOverlayState`'s header had asserted the opposite for months.
  All back decisions now run through `App.HandleBack`, which asks the current page first and
  pops the `Frame` only if it declines. Order an implementation by what's visually on top.
- **Gamepad map outside Player vNext**: A = open/play (free via `IsItemClickEnabled`), B = back (never
  rebind — wired once in `App.xaml.cs` via `SystemNavigationManager`, don't re-handle it
  per page; see the rule directly above for the mechanism), X = play now / primary action **except
  Search, where X clears a nonempty query and returns focus to the query field** (Search's primary
  object is its query, not a result row), Y = search (platform convention — don't
  reuse it for anything else outside the approved Player exception below), LB/RB = cycle/reorder (on Library/Artists/My Music
  specifically, this is planned to mean jump-bar previous/next-letter once Phase C ships —
  see `design/ui-plan-artists-songs-jumpbar.html` §03/06 — this shipped in Phase C; LB/RB
  also mean reorder on the queue panel and on playlist detail), View = jump to Now Playing,
  **Menu = contextual overflow menu everywhere** (`Controls/ContextMenuControl.xaml` — Play
  now/Play next/Add to queue/Like/Add to playlist on Library/Search/Album, playlist actions
  on My Music, and **shuffle/repeat/save-queue on the current Now Playing page** since Phase D; resolved
  2026-08-05, no longer a Settings shortcut). Settings itself lives on a focusable gear icon,
  top-right of the Library header, not on any gamepad button.
  ⚠ **Home overrides X and Y as of 2026-08-15 (Noah's call) — this is scoped to Home only.**
  Play-now and Search gave up X/Y there for three Player-style jump-or-activate shortcuts onto
  `HomePlayerDockControl` (`HomePage.ApplyShortcut`, the same stateless decider Player uses —
  `Lanternfish.Player.Logic.Player.ShortcutActivationDecider`): RT → Play/Pause, X → the Now
  Playing identity block, Y → the Visualizer preview. LT is a new straight one-hit jump to
  Settings, the one gamepad button Settings never had before. Search is still one press away on
  Home via RB (the Search tab) or the new Player tab row; "Play now" on a focused shelf tile still
  lives in that tile's Menu actions. **Y still means Search everywhere else in the app** — this
  override does not touch the platform-convention rule above, it only applies while on Home.
- ⚠ **Player is PENDING A STRUCTURAL REVISION as of 2026-08-14 — read the spec's §1 banner before
  building on §3, §7, or §8.** Noah asked for three simplifications: **Lyrics becomes an overlay
  toggle** rather than a panel-plus-destination, **Queue collapses into one docked right-side
  window** rather than compact-plus-expanded, and **Fullscreen Visualizer may be replaced** by an
  art/metadata hide toggle. Net effect is that two of five `PlayerMode` values and one of four
  `RightPanel` values are deleted and the back order loses two rungs — a reduction in state, which
  is why it was accepted. Same deletion rule as Karaoke: **remove the enum members, don't leave
  them unreachable.** The load-bearing new invariant: **the lyrics overlay must never take focus or
  consume B** — the moment it does, it is a layer again and the simplification silently reverses.
  Four open questions gate implementation; see [`ROADMAP.md`](ROADMAP.md).
- **Player vNext is the production Player, with P0/P1/P2 built and P3 implemented (2026-08-14).**
  P3 added Like (local personal library, **not** source-delegated — no `IMusicSource` has rating
  mutation), a Volume transient, a Fine Seek transient whose preview commits exactly one seek, a
  quick-add tap/hold-A gesture on Add, and a real Expanded Queue with row context menus.
  `ContextMenuControl` gained a disabled-item state for it. **P3's interaction behavior is
  unverified** — see HANDOFF.
  ⚠ **RS (right stick CLICK) = Hide UI, LS = the visualizer diagnostics panel** (2026-08-17, Noah's
  call, decided together because they are the same physical pair). Hide UI's on-screen hint used to
  read **A**, which was never a binding at all — A is the generic "activate the focused element",
  so the hint advertised a dedicated shortcut that only worked once you had already walked focus
  onto that one button. RS is a real shortcut, works from anywhere on the Player, and keeps the
  right-hand-reachable grouping the other Player shortcuts use (RT/X/Y); A still activates the
  button when focused, exactly like every other control. ⚠ **The RS case must stay ABOVE the
  `UiHidden` branch** in `NowPlayingPage_KeyDown` — that branch deliberately swallows everything
  except B and A so invisible controls can't be activated, so RS has to be let through before it
  or the same press that hides the chrome cannot bring it back. The diagnostics panel was a
  four-press LS/RS sequence and is now a **single LS click**: the sequence's stated justification
  was that "stick clicks are otherwise unbound", which died the moment RS was bound, and
  `HandleDebugPanelShortcut` swallows every stick click it is offered — so leaving RS in it would
  have made Hide UI *unreachable*, not merely conflicted. Accidental discovery is handled by the
  panel **saying how to dismiss itself** ("Hidden feature — LS to hide") rather than by a secret
  handshake. `Lanternfish.Player.Logic/Player/PressSequenceRecognizer.cs` lost its only consumer
  in this change; it is still portable and unit-tested, and was left in place rather than deleted.
  ⚠ **Right stick scrolls the lyric overlay** (added 2026-08-15, Noah's ask — an unsynced sheet
  longer than the panel was otherwise unreachable). It is live only while the overlay is on, it is
  the only right-stick binding on the Player, and it does **not** give the overlay focus: the
  column is a non-tab-stop `ScrollViewer` inside the non-hit-testable overlay and every scroll is
  programmatic. The §8.5 invariant — the overlay takes no focus and consumes no B — is unchanged
  and is what makes a scrollable overlay legal.
  ⚠ **Karaoke was RETIRED 2026-08-14 (Noah's call) and Lyrics absorbed it.** His reasoning: a
  microphone experience needs the mic, the audio routing, *and* correctly-fetched timed lyric
  data all to line up, which is too many things to get right for the payoff — "too complex for
  us," interesting in a commercial setting, out of scope here. The right hero is now **Lyrics**
  (the Aa glyph; the mic glyph is gone). The built runtime still has Y focus Lyrics and requires A
  to toggle it, and the ribbon slot the compact-lyrics toggle vacated became **Go to album**, which
  closed a real gap — the Player had no route back into the library for what was playing.
  **P3.6 is BUILT (2026-08-15, build-clean only):** X/Y/RT are state-based shortcuts—**“Press a
  shortcut once to jump, AND again to activate”**—album art itself is Go to album, the whole
  metadata block opens a reusable Track Info destination, and the redundant ribbon slot is now
  Go to artist. The decision itself lives in `Lanternfish.Player.Logic/Player/ShortcutActivation.cs`
  and is **deliberately stateless**: there is no armed flag and no double-click window, which is
  what makes directional arrival activate on the *first* shortcut press and makes focus wandering
  between presses re-jump instead of activating a hero the user has left. Do not "fix" that by
  adding memory. `PlayerMode.Karaoke` and
  `PlayerFocusTarget.Karaoke` were **deleted, not left dead**: a mode nothing can enter is still
  a state the reducer has to reason about. Do not reintroduce a mic path without re-deciding this.
  [`design/player-vnext-spec.md`](design/player-vnext-spec.md) is the canonical implementation
  target: the dedicated Player has real focusable controls, A selects the focused element, B follows
  its explicit one-layer state model, LB/RB step scenes, and X/Y/RT follow §4.3's P3.6
  focus-or-activate rule while X retains its 500 ms hold route. P2 adds app-session-owned visualizer selection,
  persisted eligibility/mode settings, a no-repeat shuffle bag, Timed/Dynamic/Off automation, and
  a native direct A→B crossfade without adding another renderer. Y remains Search everywhere else. The
  non-focusable browsing mini-player in
  `PHILOSOPHY.md` §7 is unchanged. Do not partially apply the vNext shortcuts to the legacy page;
  they live only in the production vNext focus/state shell and its tests.
- **Retired legacy Now Playing gamepad map, last updated 2026-08-09.** Before Player vNext replaced it,
  A=play/pause, B=back/exit-full-screen,
  X=full-screen, View=queue, LB/RB=prev/next track, D-pad L/R=±10s seek, **D-pad U/D=cycle
  visualizer scene (works on Player AND full-screen, silently — no on-screen name toast)**,
  Menu=overflow. In this legacy map, Y remains Search and must not be reused; the complete vNext
  shell replaces that rule on Player only. **This narrows the
  older "no free gamepad button left" rule** — D-pad Up/Down turned out to be the one pair that
  line never actually enumerated as bound, and Noah asked for direct visualizer cycling on both
  view states rather than routing it through the Menu overflow picker (Menu still has the full
  scene list with names, for when D-pad cycling lands on something you want to identify).
  On this legacy page, anything new beyond visualizer cycling still goes in the Menu overflow with
  a visible state indicator. That constraint describes the current implementation only; it does not
  prohibit the dedicated vNext Player controls. `PHILOSOPHY.md` §7 prohibits focusable controls on
  the persistent **browsing strip**, not on the full Player page.
- **The keyboard back shortcut must stand down for text fields and modals.** `App.xaml.cs`
  maps Escape and the literal `B` key to back-navigation via `CoreWindow.KeyDown`, which
  fires *before* XAML's routed chain — so no page or control can suppress it by setting
  `e.Handled`. Left unguarded this made typing "b" in a `TextBox` navigate away (a real
  shipped bug, fixed 2026-08-08). `Core/ModalOverlayState.cs` plus a focused-element check is
  the guard; any new modal overlay or text input must push/pop that state.
- **Check right-anchored/variable-width text against real-world data widths, not just
  short test strings.** A right-aligned element sized against a placeholder string
  ("Adding X — 0 albums so far…") can look fine and still collide with a sibling once
  real data is longer (a long IP/hostname source name, a big album count) — this has
  happened for real (`RefreshProgressText` vs. `SortModeCombo` on `MainPage`). Check
  the actual worst-case string, not the first one that happened to fit in a screenshot.
- **Hint bars / bottom chrome should use real left/center/right zones (e.g. a 3-column
  `Grid`), not a single growing `StackPanel` with a hand-tuned margin pretending to be
  right-aligned.** The `HorizontalAlignment="Right"` trick on a `StackPanel` child only
  works because a `StackPanel` doesn't stretch to fill available width by default, so
  it's really a margin-as-spacer hack that breaks the moment an item is added/removed
  (has happened more than once already). Prefer one shared bottom-chrome layout reused
  across screens over each screen re-deriving its own margin numbers.
- **Grid tile math**: `ItemsWrapGrid.ItemWidth` is the **slot** width — tile *plus*
  gutter — not the tile's width. Getting this wrong broke the album grid twice in one
  day (2026-08-05): first `147` with a 16 epx item `Margin` (gutter double-counted → 5
  columns instead of 6, read as "art is left-aligned"), then `131` with a 13 epx margin
  (slot content 118 < the tile's hard `Width="131"` → every tile **clipped** on its right
  edge, art non-square, corner badge cut in half). Correct was `131 + 13 = 144`, no item
  margin, tile centred in its slot so the leftover splits evenly at both ends of the row.
  **Verify against a real render, not the arithmetic** — see "Running it on the dev box"
  above; both bugs survived paper review and died in thirty seconds of measuring pixels.
  Note "centre the tile in its slot" is a *consequence* of that grid exactly filling the 864
  box, not a rule: Phase G's shelves deliberately overflow to create a scroll peek, so their
  tiles are left-aligned — re-derived rather than copied (`Controls/ShelfControl.xaml`).
  ⚠ **Phase I changed the VERTICAL numbers and only the vertical numbers**: the content band
  shrank 358 → 340 (see the bottom-chrome row below), which cut the second tile row's captions
  mid-glyph on a real render. The tile is now `124 × 161` (art 131 → 124 square) in a
  `144 × 171` slot, with the grid's top padding 12 → 6. **`ItemWidth` is still 144, still six
  columns, still an 864 box** — a future change looking for vertical room takes it from art or
  gutters, never from the three text rows (that's the bug directly below) and never from the
  horizontal math.
- **The bottom chrome is ONE control, `Controls/BottomChromeControl.xaml`, and the content band
  is 340 epx (y 92..432)** — every content margin is `48,92,48,108`, not the pre-Phase-I
  `48,92,48,90`. Now Playing and the hint bar live inside one rounded panel at x 48..912 /
  y 442..516 with a 24 epx margin under it (matching the top); the 1 epx `#22EAF2ED` rule that
  used to divide them is **deleted**, and the separation is a 10 epx gap plus a ~5% lighter
  surface. Don't reintroduce the line, and don't hand-anchor a new bottom row next to the panel —
  put it in the panel's `Hints` slot. The six wizard-shaped pages (Add Source, Connect,
  Onboarding ×2, Quick Connect, Now Playing) carry a bare hint bar at `48,0,48,24` instead, since
  a Now Playing strip would be wrong on them.
- **A mockup's `line-height` does not survive a clipping items panel.** Phase G's approved
  design specified tile text rows shorter than their own font size — fine in the browser the
  mockup was drawn in, where glyphs simply paint outside a short line box. Inside an
  `ItemsWrapGrid` slot, which *does* clip, every tile lost its subtitle's descenders on the
  first real render. (`AlbumTileTemplate`'s row 3 hit the identical thing: `12` for an 11px
  font, fixed to `16`.) Treat a design's text-row height as a claim to check against a render,
  and set explicit `LineHeight` + `LineStackingStrategy="BlockLineHeight"` so the next
  font-size change can't silently reintroduce it.
- **A persisted schema version is read as a RANGE, never as one exact value.** Every store here
  self-invalidates on a `CurrentSchemaVersion` mismatch, and for `SourceRegistry`/`LibraryIndex`
  that's fine — they're rebuildable. For `PersonalLibrary.json` it is not: an exact-match check
  plus a version bump would have wiped every user's playlists and likes on the first launch
  after the update, reported as "your file is corrupt." It now checks
  `MinimumReadableSchemaVersion..CurrentSchemaVersion`, with a test pinning "a v1 file still
  reads." An *additive* change raises only the ceiling; a *breaking* one needs a real migration,
  not a raised floor. Ask which kind you're making before touching either constant.
- **User-visible failures carry an error code from `Core/ErrorCodes.cs`** (`XMP-<AREA><nn>`,
  Phase G). **Append-only: never renumber, never reuse, never derive** a code from an exception
  type, file path, hash, or `[CallerMemberName]` — anything derived changes under refactoring,
  which is exactly when a year-old bug report is being read. A retired code stays in the file
  marked retired; codes are assigned by a person, once. Pre-Phase-G error sites aren't
  retrofitted yet, so "no code" means "not swept yet", never "cannot fail".
- **UWP `Setter.Value` does not accept a `{Binding}`** (unlike WPF), so per-item container
  state can't be bound from an `ItemContainerStyle` — and **`ContainerContentChanging` does
  not re-fire when a property on an already-bound item changes**; it only fires on realize,
  recycle, or rebind to a *different* item. Those two limitations compound into a real trap:
  "container state that depends on item state and changes over time" (e.g. the jump bar's
  `IsEnabled` per letter, which flips as letters gain entries mid-crawl) needs a **per-item
  `PropertyChanged` subscription** made at realize time and torn down on recycle/unload.
  `Controls/JumpBarControl.xaml.cs` is the reference implementation. Setting it once in
  `ContainerContentChanging` and assuming it stays correct is the bug — it looks right in
  every static test and only diverges once the data changes under a realized container.
- ⚠ **`Controls/ShadowHost.cs` masks its shadow ONLY for `TextBlock`/`Shape`/`Image`.** Anything
  else — a `Border`, a `Grid`, a panel — gets an **unmasked rectangular** shadow, and behind a
  *translucent* surface that is an opaque plate. This shipped: the lyrics overlay's `#99`-alpha
  panel was wrapped in a `ShadowHost` at 0.92 opacity and the running visualizer was invisible
  through it (Noah, 2026-08-15). The control's own header describes it as being *for* surfaces
  over the visualizer "where a translucent panel is the point and a solid plate would defeat it" —
  which is true of its masked branch and the exact opposite of its unmasked one. **Over live
  content, shadow the text runs individually, never the container.** Unmasked is still correct for
  an opaque panel that wants a drop shadow.
- ⚠ **A `Track` that came out of `TrackListCache` has `ArtUri`, `StreamUri`, and `Path` NULL** —
  deliberately, because a remote art URI carries a per-session token that expires. Any view that
  displays art must call `source.ResolveArtUriAsync(track, cap)` rather than reading `track.ArtUri`.
  That class's header has flagged this for "whoever wires a cache-hit Track into an art-displaying
  view" since it was written, and Now Playing turned out to be that view: album art appeared in the
  library and not on the Player, for months, on every source (2026-08-15). Persist an **id**
  (`Track.ArtItemId`) when a source needs one, never a resolved URI.
- ⚠ **On Jellyfin/Emby a song usually has no artwork of its own** — the image belongs to the
  album, and `/Items/{songId}/Images/Primary` answers **404** rather than walking up to the parent.
  Build track art from `AlbumId` unless `ImageTags.Primary` says the song really has its own.
  Anything built from album ids (the grid) hides this bug completely.
- **A `Setter` can't override a value hardcoded inside a control's `ControlTemplate`.**
  Same day, same lesson: `ToggleSwitch` looked un-right-alignable because
  `MinWidth="154"` lives on a left-aligned `Grid` *inside* the SDK template, so
  `MinWidth="0"` on the control did nothing. The fix is to redefine the theme resource
  the template reads (`ToggleSwitchThemeMinWidth`, in `App.xaml`). When a control ignores
  a property that should obviously work, read the real template in
  `C:\Program Files (x86)\Windows Kits\10\DesignTime\...\Generic\generic.xaml` before
  inventing margin hacks.
- **Distrust a comment that asserts a rule doesn't apply here.** The most expensive bug of the
  Phase C review was a `Clear()` on a bound `ListView`, running ~once a second for the length
  of a crawl, destroying gamepad focus — and it survived writing *because* it carried a comment
  explaining that this particular collection was "a plain non-virtualizing `ItemsControl`, not
  a GridView/ListView, so `Clear()` is fine here." The XAML said `ListView`. Three of the five
  bugs that review found were new code breaking a rule this file already documents, and the
  pattern was the same each time: prose asserting compliance, never checked against the code.
  When reviewing (especially your own fresh work), grep the claim — if a comment says a
  convention is inapplicable, confirm that from the other file before believing it.
- **Reconcile-in-place is only load-bearing for background-driven rebuilds.** The rule exists
  to protect gamepad focus when something *other than the user* triggers a rebuild (a crawl
  publishing pages). Where every rebuild is the direct result of a user edit on that same
  screen and the code explicitly re-focuses afterwards, a wholesale rebuild is the simpler
  correct choice — see `PlaylistDetailViewModel.Rebuild`'s own comment, where duplicate
  playlist entries are legal so rows aren't even identifiable by content. Apply the rule for
  its reason, not as a reflex.
- **The UWP csproj lists `<Compile Include>` items EXPLICITLY — there is no globbing.** A new
  `.cs` file that isn't added to `XboxMusicPlayer.csproj` is not compiled, and **MSBuild reports
  success anyway**. This bit E1 for real: two new view-models sat on disk through a "clean"
  Debug *and* Release build, and the build only began telling the truth once the entries were
  added — at which point it immediately failed on a genuine error. This is the second way this
  project can hand you a green light from something that never looked at your code (the first is
  the silent stale-registration trap under "Running it on the dev box"). After adding any file,
  confirm it's in the csproj before believing a build.
- **`e.ClickedItem` is NOT reliably the `ListViewItem` when a list's items are literal
  `ListViewItem`s declared in XAML** (rather than a bound collection) — it can be the item's
  `Content`. Two consecutive shipped bugs came from assuming otherwise, in the same handler:
  `Items.IndexOf(e.ClickedItem)` never resolved, so **every** Browse subcategory click fell
  through to the switch default — invisible for as long as that default was the tab most people
  press, and surfacing as "Albums won't open" only when the tab order changed. Replacing it with
  `ReferenceEquals` against the containers failed identically, presenting as "stuck on one tab."
  Resolve via the container, its `Content`, *or* an ancestor walk — or better, bind a real
  collection so the clicked item is unambiguously a data object. See
  `BrowsePage.Subcategory_ItemClick`.
- **A `SwapChainPanel` is NOT on the 960×540 canvas, and anything layered over it must not be
  either.** Every other surface in this app lives inside the `Viewbox`; a swap chain must sit
  *outside* it, or the console renders the app's showcase screen at 960×540 and upscales. The
  trap is the second half: a scrim/overlay placed inside the Viewbox with the chrome it protects
  covers only the letterboxed canvas, leaving **bright unscrimmed bands with hard seams** above
  and below the scene. Found on a real render 2026-08-09, and **invisible on a 16:9 window** —
  the same class as Phase I's ambient-bed overflow, which is why the render-check doc says to
  check a non-16:9 window on purpose. Overlays belong next to the panel they darken.
- **`%(Filename)` inside a `<Content>` element in a TARGET does not mean what it looks like.**
  It batches over the *entire existing* Content list, not the files being added, so every
  generated file lands at one wrong destination path (observed: 74 shaders all packaged as
  `Scenes\Default.rd.cso`). Moving the metadata onto a fresh wildcard item instead made it
  evaluate to empty (`Scenes\.cso`). The reliable fix is to emit generated files into a
  **project-relative folder** and use a plain relative `Content Include` — the package path then
  derives from the path itself and no `%()` is involved. See `CompileVisualizerScenes`.
- **A generated-asset build step must fail LOUDLY when its tool is missing.** `$(WindowsSdkDir)`
  is not set in this csproj's evaluation; it expanded to empty, every `fxc` call ran against a
  relative path that didn't exist, and `ContinueOnError` turned all 74 into warnings — a
  "successful" build with zero scenes packaged. That is the *third* way this project can hand you
  a green light from something that never looked at your work (the others: the csproj's lack of
  globbing, and the silent stale-registration trap). `CompileVisualizerScenes` now `<Error>`s if
  the compiler isn't found.
- **A WinRT media call that "can't fail" throws a bare `System.Exception` with an HRESULT, and a
  gamepad handler is where it lands.** `MediaPlaybackList.MoveNext()`/`MovePrevious()` throw
  `0xC00D36BF` (`MF_E_INVALIDINDEX`) whenever there's no valid current item — and the platform
  **nulls `CurrentItem` on its own** when the last item finishes with AutoRepeat off, so that
  state arrives without anyone calling anything. `PlaybackEngine.Next()` wrapped it as a
  one-line expression body, so one RB press at end-of-queue was an unhandled exception out of
  `NowPlayingPage_KeyDown` (found on hardware 2026-08-09). Two general rules: **an
  `=> _platform.Something()` one-liner is still a call that can throw** — expression-body
  brevity is not a claim about safety; and **the platform mutates playback state behind your
  back**, so "we only get here after a successful Play()" is not an invariant. Check the real
  precondition (`Items.Count`, `CurrentItem != null`) before every list-position call. Related:
  a UI that renders off `PlaybackSession` must gate on `CurrentTrack != null` too, or it paints
  the dead track's clock under a "Nothing playing" title.
- **A clamp to a boundary value can be an action, not a limit.** `Seek` clamped forward seeks to
  exactly `NaturalDuration`, which doesn't "stop at the end" — it *ends the track*, and on the
  last queue item ends the whole list. One D-pad Right near the end of a song was the entire
  repro for the crash above. When clamping to the end of a timeline, ask what the platform does
  *at* that value, and park short of it if the gesture wasn't meant to be destructive.
- **A guard written `if (known && outOfRange) clamp;` fails OPEN.** Same seek bug, second round:
  the clamp only ran when `NaturalDuration > Zero`, and `NaturalDuration` reads **Zero
  transiently** while the engine is seeking or rebuffering — so precisely when the app was least
  sure where the end was, it applied no limit at all. "Do I know enough to clamp?" must decide
  between *clamp* and *refuse*, never between *clamp* and *proceed unbounded*.
- **Test held buttons, not just presses.** A D-pad autorepeats far faster than a media engine
  completes an async operation, which breaks two assumptions at once: a getter you just wrote to
  (`PlaybackSession.Position`) still returns the OLD value on the next repeat, so per-repeat
  arithmetic compounds off stale reads; and the repeats themselves stack work onto a subsystem
  that hasn't finished the last one. The fix pattern is the same both times — **accumulate the
  intended target locally within a short window instead of re-reading the lagging property, and
  rate-limit at the input site.** Single-press testing cannot find either. Don't reach for
  `KeyStatus.WasKeyDown` to fix it: that kills repeat entirely, which is wrong for a scrub.
- ⚠ **An `async void` event handler that throws does not fail the operation — it kills the app**,
  and in this codebase the likeliest thing to throw is a **null string crossing the WinRT
  boundary**. Two halves, both load-bearing:
  - `TextBlock.Text = null` (and any other WinRT string property or method argument —
    `PasswordCredential`'s constructor is the other one this app touches) throws
    `ArgumentNullException: "Null strings may not be marshalled in Windows Runtime arguments."`
    A plain C# null assignment that is harmless in any non-WinRT codebase is a hard fault here, so
    every assignment from a `string?` needs `?? string.Empty`.
  - Because the handler is `async void`, that exception is rethrown on the dispatcher with no
    catch above it. There is no error state, no log, no message — the process exits. **Keep the
    `async void` surface to exactly one guarded method per page** (`ConnectSourcePage.Guarded` is
    the reference shape: plain-`void` handlers delegating to `Func<Task>` bodies through a single
    `try`/`catch` that shows a coded error). The same applies to fire-and-forget
    `_ = SomethingAsync()`, which fails the other way — silently, leaving the surface stuck on a
    spinner forever (`QuickConnectPage`).
  ⚠ **The debugger will lie to you about where it threw.** C1 (2026-08-15) was reported as
  stopping on `ErrorText.Text = error;`, and reading every path into that line proved it could not
  be the throw site. In an `async void` resuming after an `await`, VS names the nearest user-code
  frame, not the frame that threw. Treat the reported line as a hint about *which handler*, and
  guard the whole handler rather than null-checking the line it pointed at.
- **Commit when a checkpoint is real; don't push unless asked.**
