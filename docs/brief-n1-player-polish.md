# Brief — N1: Player spacing and the Lyrics hero plate

**Status: ready to build. Written 2026-08-14 for a fresh session.**
Read `CLAUDE.md` first (every session does). This brief is self-contained for the task itself.
You should **not** need to read `HANDOFF.md` or the full `design/player-vnext-spec.md` — the
relevant spec text is quoted inline below.

⚠ **Do not implement N3–N6 from `ROADMAP.md`** (lyrics overlay, docked queue, fullscreen
replacement, Home/Recents). Those are decided but out of scope here, and several of them will
move the very elements you are adjusting. **N1 only.** If you finish early, stop.

---

## The ask

Three notes from Noah, 2026-08-14, after looking at the real Player:

> *"missing white circle for lyrics view button"*
>
> *"The album art seems higher than it should be. In my mind the center point should be between
> the bottom of the B button glyph near 'To back' and the magic wand. Currently the art sits
> nearer to 'go back' than it should to me."*
>
> *"The track info same thing seems a little higher than it needs to be."*

All three live in `XboxMusicPlayer/NowPlayingPage.xaml` (+ its `.xaml.cs`). One is a real bug with
a located root cause; two are geometry.

---

## Task 1 — the Lyrics hero has lost its white circle. Root cause is known.

**Do not go hunting; this is already diagnosed.**

`HeroButtonStyle` (in `NowPlayingPage.xaml`'s `Page.Resources`) is what paints the white plate
behind the three oversized heroes:

```xml
<Style x:Key="HeroButtonStyle" TargetType="Button" BasedOn="{StaticResource RibbonButtonStyle}">
    <Setter Property="Background" Value="{StaticResource TvInkBrush}"/>   <!-- the white circle -->
    <Setter Property="Foreground" Value="{StaticResource TvBackgroundBrush}"/>  <!-- dark glyph -->
    ...
```

`ApplyState` in `NowPlayingPage.xaml.cs` then calls:

```csharp
SetSelected(QueueButton, queue);
SetSelected(LyricsButton, lyrics);   // ← LyricsButton is a HERO
```

and `SetSelected` does:

```csharp
button.Background = selected
    ? (Brush)Resources["PlayerRibbonHoverBrush"]
    : new SolidColorBrush(Windows.UI.Colors.Transparent);
```

**A local value beats a Style setter.** So the first time `ApplyState` runs with the Lyrics panel
closed — which is immediately — `LyricsButton.Background` becomes `Transparent` and the hero's
white plate never returns. Its glyph is still the dark `TvBackgroundBrush` from `HeroButtonStyle`,
so it ends up dark-on-visualizer and is close to invisible.

**Why the other callers are fine, and why this matters for your fix:** every other `SetSelected`
target (`QueueButton`, `VolumeButton`, `FineSeekButton`) uses `RibbonButtonStyle`, whose
unselected background genuinely *is* `Transparent`. For those, writing `Transparent` is correct.

⚠ **So do not "fix" `SetSelected` by changing what it writes for everyone** — that would put a
plate behind every ribbon button. Fix the hero case specifically. Reasonable approaches, pick one
and comment it:

- give `SetSelected` an explicit unselected brush parameter, and pass the hero's plate for
  `LyricsButton`; or
- have `SetSelected` restore the value from the control's Style rather than hardcoding
  `Transparent` (e.g. `ClearValue(Control.BackgroundProperty)`); or
- stop routing the hero through `SetSelected` at all and express Lyrics' selected state a
  different way that does not touch `Background`.

⚠ Whatever you choose, the **selected** appearance must still be visibly distinct from unselected,
and must not make the dark glyph illegible. Check both states.

⚠ Note the bare `Resources[...]` indexer is used here. That is legitimate **only** because these
brushes are declared in this page's own `Page.Resources` (lines ~12–16). If you introduce a brush
that lives in `App.xaml` instead, you must use `Application.Current.Resources[...]` — the bare
indexer does not walk to app scope from code-behind, and that has caused a real crash in this repo
before.

---

## Task 2 — move the album art down

### Current, measured from the shipped XAML

| Element | Position |
|---|---|
| Back button (`B  Go Back`) | `Margin="18,12,0,0"`, `Height="29"`; the B circle is 18 epx inside a 24-epx content grid → **bottom of the B glyph ≈ y 36** |
| Album art | `Width/Height="256"`, `Margin="38,76,0,0"` → **y 76..332, center y 204** |
| `TrackInfoCompact` | `Margin="38,337,0,0"`, runs ~62 epx → **y 337..~399** |
| `FocusLabelText` | `VerticalAlignment="Bottom"`, `Margin="0,0,0,116"` → bottom edge **y 424** |
| Ribbon `Canvas` | `Height="103"`, bottom-aligned → **starts y 437** |
| Visualizer hero (the wand) | `Canvas.Top="-8"`, `Height="80"` → **y 429..509, center y 469** |

### Target

Noah wants the art's center midway between the B glyph's bottom (y 36) and the wand. Depending on
whether "the wand" means its top edge or its center, that is **y 232–252**. Aim for the lower end
of that band — around **y 232–240** — because of the constraint below. The art must drop
**28–48 epx** from its current center of 204.

### ⚠ The constraint — this is NOT a margin change

`TrackInfoCompact` sits 5 epx below the art and is shown whenever the Queue or Lyrics panel is
open. With the ribbon starting at y 437 and the focus label at y 424, there are only **~15 epx of
free travel** before that stack collides. Pushing the art down by 28–48 without shrinking it will
run the compact metadata into the focus label and the ribbon.

**Therefore: shrink the album art to ~224–232 square and move it down.** The spec's wording is
"approximately 256×256", which deliberately permits this:

> Left field: approximately 256×256 current album art, with the standard source/fallback artwork
> when no image resolves.

Work the arithmetic yourself against the numbers above rather than copying a figure from this
brief — the whole point of the table is that you can re-derive it. Keep `TrackInfoCompact`
positioned relative to the art's new bottom edge so the two cannot drift apart again.

⚠ The art `Grid` also holds the `ArtMonogram` fallback `TextBlock` at `FontSize="48"`. If you
shrink the plate meaningfully, check the monogram still looks deliberate rather than cramped.

---

## Task 3 — align the track info to the art

`TrackInfoRight` is at `Margin="0,124,38,0"` and runs ~100 epx, so its **center is y 174** — about
30 epx above the art's current center, and it is not optically aligned to the art at all. That is
why Noah reads it as sitting high.

**Center it on the album art's final center**, whatever Task 2 settles that at. Do Tasks 2 and 3
as one change; they are the same visual relationship.

---

## Verification — what is and is not possible here

Follow `docs/dev-box-render-check.md`. Its **§0 scope rules are binding**: capture static layout,
**do not drive multi-step interaction flows** with injected input.

**Good news that HANDOFF's banner may make you doubt:** you do **not** need a playing track for
this task. The Player renders a nothing-playing state, and the album-art plate and `TrackInfoRight`
positions are pure layout — they do not depend on real metadata. A static render of Player at rest
is a genuine measurement of all three changes.

Required:

1. A `PrintWindow(hwnd, hdc, 2)` render at a **960×540-content window** — measure the art's center
   and the track info's center against the targets above.
2. A second render at a **deliberately non-16:9 window** (e.g. 1120×720 outer). This repo has
   caught two overflow bugs that were invisible at 16:9; the letterbox bars are a bug detector.
3. Confirm the Lyrics hero shows its white plate with a legible dark glyph, alongside the
   Visualizer and Play/Pause heroes for comparison.

⚠ **Calibrate, don't assume the window is the canvas.** The dev-box window is usually not 16:9, so
the canvas is letterboxed inside it. Calibrate off a known object — see the render-check doc.

⚠ **`TrackInfoCompact` cannot be verified statically** (it only appears with a panel open). Its
new position is therefore **reasoned, not observed**. Say so explicitly in CHANGELOG/HANDOFF and
add it to the list Noah's hands-on pass owes evidence for. Do not describe it as verified.

⚠ **Registering a different folder at the SAME version silently does nothing** and you will
screenshot the previous build and believe it. Bump `Identity/@Version` in the *expanded layout's*
`AppxManifest.xml`, then register, then confirm with
`(Get-AppxPackage -Name Triviali.Lanternfish).InstallLocation`. The package identity is
`Triviali.Lanternfish`, **not** the old `91865b41-…` GUID — a stale pre-rename registration can
still be installed and looks exactly like a failed deploy.

---

## Build gates — both configurations, every time

```bash
"C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" "XboxMusicPlayer\XboxMusicPlayer.csproj" /p:Configuration=Debug /p:Platform=x64 /v:m /nologo
```

Then Release, which runs the real .NET Native AOT pass and catches bugs Debug cannot:

```bash
"C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" "XboxMusicPlayer\XboxMusicPlayer.csproj" /p:Configuration=Release /p:Platform=x64 /p:UapAppxPackageBuildMode=SideloadOnly /v:m /nologo
```

Confirm the Release log contains **`Processing application code`** and **`Generating native
code`**. Do not call this done off a Debug-only build.

Also run the logic tests (`Lanternfish.Personal.Tests`, `Lanternfish.Player.Logic.Tests`) — they
should be unaffected, which is itself the useful signal.

⚠ If you add any new `.cs` file, it must be added to `XboxMusicPlayer.csproj` explicitly — **there
is no globbing, and MSBuild reports success for a file it never compiled.** (You almost certainly
do not need a new file for this task.)

---

## Acceptance

- [ ] Lyrics hero shows its white circular plate with a legible dark glyph, in both selected and
      unselected states, and the other `SetSelected` callers are visually unchanged.
- [ ] Album art center lands in the y 232–252 band, verified by measuring a real render.
- [ ] Track info is optically centered on the album art.
- [ ] `TrackInfoCompact` provably cannot collide with the focus label or the ribbon (arithmetic
      shown in a comment or the CHANGELOG entry).
- [ ] Debug **and** Release/.NET Native build clean; Release log shows both native-code messages.
- [ ] Two renders reviewed: one 960×540-content, one non-16:9.
- [ ] `CHANGELOG.md` records what shipped; `HANDOFF.md` distinguishes render-verified from
      reasoned, and adds the compact-metadata case to Noah's owed-evidence list.
- [ ] Committed. **Do not push** unless asked.

## Out of scope — do not do these

- The wand artwork (that is N2 — Noah wants concepts to choose from, not a unilateral redesign).
- The lyrics overlay, docked queue, fullscreen replacement, Home/Recents (N3–N6).
- Anything in `ROADMAP.md`'s "Standing debt" table — that is hardware work and needs Noah.
