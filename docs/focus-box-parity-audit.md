# Focus-box parity audit — method + findings ledger

Created 2026-08-16, after fixing `NowPlayingPage`'s "Go Back" button (its system focus box was
visibly wider than its content — see CHANGELOG's 2026-08-16 "Two small render-caught fixes"
entry). This doc is the **repeatable procedure**, not a one-off fix log: run it whenever a chunk
of XAML gets touched, or as its own pass, and extend the ledger at the bottom rather than
re-deriving the method from scratch each time.

> ⚠ **This is a reference/procedure doc, not live status.** Per `CLAUDE.md`'s doc map, it does
> not carry scope or ordering — `ROADMAP.md`'s LATER table's "Focus-box parity audit" row is the
> pointer into this file, and owns the scheduling question. If this file and ROADMAP disagree on
> whether the audit is done, ROADMAP is right and this file is stale.

---

## 1. The bug class, precisely

**Symptom:** a control's `UseSystemFocusVisuals="True"` selection box does not hug its visible
content — it's offset, oversized, or the content sits flush to one edge inside it.

**Root cause, always the same shape:** the control's *declared* content size (a hardcoded pixel
`Width`/`Height` on a `Grid`/`Border`/`StackPanel` wrapping the real content) has drifted from
that content's *actual* rendered size. `UseSystemFocusVisuals` draws its box around the control's
own rendered bounds — if an inner panel one layer down claims a size larger than what it actually
contains, the box faithfully traces that stale, too-large shape, and the real content (rendered at
its true, smaller size) sits inside it wherever the panel's own child-alignment happens to place
it — which, for a `StackPanel`'s default behavior, is flush at its origin, not centered.

**Why it's easy to introduce and easy to miss:** the hardcoded number is usually right *when it
was written* (eyeballed against whatever the content looked like in one input mode, one language,
one label length at the time). It silently goes wrong the moment the content's real size can vary
independently — most commonly in this app:
- `GamepadGlyph` sizes **itself** dynamically per `InputGlyphSettings.Mode` (a fixed circle in
  gamepad mode, a variable-width keycap in keyboard mode — see `GamepadGlyph.xaml.cs`'s
  `UpdateVisual`). A number tuned against one mode is a guess for the other.
- Any label text that can be a different length (localization, a longer/shorter hint word, a
  dynamic count).

This is the same family of bug as CLAUDE.md's "grid tile math" and "right-anchored/variable-width
text" entries — a hand-tuned pixel number standing in for something that is actually dynamic — just
surfacing through `UseSystemFocusVisuals` instead of through clipping or column math.

## 2. Why it does NOT apply to every fixed-size control — the safe list

A control with an explicit fixed `Width`/`Height` is not automatically suspect. It's safe from
this bug class if it satisfies **either** of these, both already true of every ribbon/hero button
in `NowPlayingPage.xaml`:

- **`UseSystemFocusVisuals="False"`, with its own hand-drawn focus visual sized to the control's
  own fixed geometry** (not to its content). `RibbonButtonStyle`, `HeroButtonStyle`,
  `BumperButtonStyle`, and `IdentityButtonStyle` all do this — a `Border`/`Path` inside the
  `ControlTemplate` shares the *exact* bounds/`CornerRadius`/`Data` the button's own plate uses,
  so a mismatched inner content size can never misalign the selection ring; the ring isn't derived
  from content size at all.
- **An explicit `HorizontalContentAlignment="Center"` (and `Vertical...`) on the control itself**,
  with the fixed size declared on the *control*, not on an inner panel one layer deeper. Centering
  happens at the `ContentPresenter`, which correctly re-centers undersized content within extra
  space. The bug in `NowPlayingPage`'s old "Go Back" button specifically happened because the
  mismatch was **one layer below** the `Button` — inside a plain `Grid` whose own default child
  alignment (`StackPanel`, `HorizontalAlignment="Stretch"` by default) does not self-center; it
  just leaves the extra space unused at one end.

If a control has neither property, don't guess — it's a real candidate, see §4.

## 3. Detection — the grep

Run from the repo root (PowerShell):

```powershell
Select-String -Path "XboxMusicPlayer\**\*.xaml" -Pattern '<(Button|.*ButtonBase)[^>]*>' |
    Where-Object { $_.Line -notmatch 'UseSystemFocusVisuals="False"' }
```

That first pass is deliberately broad (every `Button`-ish element not *inline*-marked
`UseSystemFocusVisuals="False"`) — it will not catch a style-level `UseSystemFocusVisuals="False"`
setter, which is why step (b) below is a manual/semantic pass, not a second regex. Narrow
candidates from that list by looking for the actual risk shape — a hardcoded `Width` on the
element's **direct XAML content**:

```powershell
Select-String -Path "XboxMusicPlayer\**\*.xaml" -Pattern '<(Grid|Border|StackPanel) Width="\d'
```

Cross-reference: a hit from the second grep is only a real candidate if its *immediately
enclosing* element is a `Button` (or similar) from the first list.

**Steps, in order:**

1. Run both greps above.
2. For each `Button`-ish element whose direct content is a sized `Grid`/`Border`/`StackPanel`:
   resolve its **effective style** — follow `Style="{StaticResource ...}"` through any
   `BasedOn` chain — and check whether that resolved style sets `UseSystemFocusVisuals="False"`
   with its own focus-visual template, or `HorizontalContentAlignment="Center"` **on the control
   itself** (not on the inner panel). If either is true and the fixed size is declared at the
   *control* level (not the inner panel), it's on the safe list (§2) — skip it.
3. Everything left is a real candidate. For each: compare the declared pixel size against what the
   actual content would render to (glyph natural size + spacing + text natural width, in **both**
   `InputGlyphMode.Gamepad` and `InputGlyphMode.Keyboard` if a `GamepadGlyph` is involved — the
   drift is often invisible in one mode and wrong in the other). If they can't possibly match
   (same reasoning that caught "Go Back" — a `GamepadGlyph`'s width is mode-dependent and the
   wrapping panel's number is a single static guess), it's a confirmed bug: fix per §5. If it's
   ambiguous from reading the XAML alone, log it as **flagged, unverified** rather than guessing —
   see the ledger's `HideUiButton` entry for the pattern.

## 4. What "confirmed" vs. "flagged" means here

- **Confirmed:** the static reasoning is airtight without needing a render — e.g. the wrapped
  content includes a `GamepadGlyph` (mode-dependent width) or text whose length genuinely varies,
  and the fixed number can only be correct for one specific case. This was true of "Go Back."
- **Flagged, unverified:** the control has the same *shape* (fixed size one layer below a
  `UseSystemFocusVisuals="True"` control, no `HorizontalContentAlignment="Center"` visible) but
  nothing about the content's natural size is obviously variable, so it's plausible the numbers
  already happen to line up, or that an inherited default (Button's own `HorizontalContentAlignment`)
  saves it. **Do not fix a flagged item on reasoning alone — get a render first**, same
  build-clean/render-verified distinction CLAUDE.md enforces everywhere else. Fixing something
  that already worked, on a guess, is worse than leaving it flagged.

## 5. The fix, when confirmed

Drop the hardcoded size from the inner panel and let it auto-size to its content. Do **not**
"correct" the number to a new guess — a new hardcoded number just relocates the next drift instead
of removing the class. If a fixed size is genuinely required (a real hit-target/circle), move it
to the *control* itself and either add `HorizontalContentAlignment="Center"` or switch to
`UseSystemFocusVisuals="False"` with a hand-drawn focus visual matched to that same fixed geometry
(copy the `RibbonButtonStyle`/`BumperButtonStyle` pattern rather than inventing a new one).

---

## Findings ledger

**Project-wide pass run 2026-08-16.** Both §3 greps run across every `XboxMusicPlayer/**/*.xaml`
(source only — `obj/` build-output copies excluded, they mirror source exactly). Every hit from
the second grep (`<Grid|Border|StackPanel Width="\d`) was cross-referenced by hand against its
enclosing element, since the doc's first grep is line-based and can't see multi-line `Button`
tags — most real buttons in this app declare their attributes one per line, so the cross-reference
was done by reading each hit's actual surrounding XAML rather than trusting the first grep's hit
list. No new confirmed bugs beyond the pre-existing `BackButton` fix.

| Control | File | Status | Note |
|---|---|---|---|
| `BackButton` ("Go Back") | `NowPlayingPage.xaml` | ✅ **Fixed 2026-08-16** | Confirmed via `GamepadGlyph`'s mode-dependent width vs. a static `Width="102"` one layer up. See CHANGELOG. |
| `HideUiButton` | `NowPlayingPage.xaml` | ✅ **Render-verified safe, Noah 2026-08-16** | Same risk shape as the old "Go Back" bug (`Width="80"` on the *control itself*, `UseSystemFocusVisuals="True"`, no explicit `HorizontalContentAlignment`), but confirmed fine on Noah's own check — Button's default content-centering was enough to save it since the fixed size sits on the Button, not an inner panel. No code change. |
| `FavoritesOnlyButton`, `VisualizerModeButton`, `RandomButton`, `ArtInfoButton`, `RepeatButton`, `AddButton`, `FineSeekButton`, `PreviousSceneButton`, `NextSceneButton` | `NowPlayingPage.xaml` | ✅ **Confirmed safe by construction** | `RibbonButtonStyle`/`BumperButtonStyle`, both `UseSystemFocusVisuals="False"` with a hand-drawn focus visual sized to the *control's* own fixed geometry (§2, first bullet) — verified by reading the style definitions (`NowPlayingPage.xaml`'s `Page.Resources`), not assumed. |
| `VisualizerButton`, `PlayButton`, `LyricsButton` | `NowPlayingPage.xaml` | ✅ **Confirmed safe by construction** | `HeroButtonStyle`, `BasedOn="{StaticResource RibbonButtonStyle}"` — inherits `UseSystemFocusVisuals="False"`. |
| `AlbumArtButton`, `TrackInfoRight`, `TrackInfoCompact` | `NowPlayingPage.xaml` | ✅ **Confirmed safe by construction** | `IdentityButtonStyle`, its own `UseSystemFocusVisuals="False"` with a focus ring matched to the control's own bounds; none of the three wraps an inner fixed-size panel that could drift from it (`AlbumArtButton`'s inner `<Grid>` and both `TrackInfo*`'s `StackPanel`s are unsized, auto-fitting content). |
| `DynamicModeButton`, `TimedModeButton`, `OffModeButton`, `ConfigFavoritesOnlyButton`, `TimedIntervalButton`, `AdvancedButton`, `MinimumDwellButton`, `SensitivityButton`, `VisualizerModalCloseButton`, `FineSeekCommitButton` | `NowPlayingPage.xaml` | ✅ **Confirmed safe — not this bug's shape** | `ConfigModeButtonStyle`/`ConfigInspectorButtonStyle`/`ConfigSegmentButtonStyle` (chain rooted at `PanelButtonStyle`, `UseSystemFocusVisuals="True"`) — but every one of these has plain string `Content`, no inner `Grid`/`Border`/`StackPanel` wrapping it with an independent fixed size, so there is nothing that can drift from the content's real size. Not on the safe list by §2's two properties, but not a candidate either — the bug needs a sized inner panel to exist at all. |
| `PlayPauseButton` | `Controls/HomePlayerDockControl.xaml` | ✅ **Confirmed safe** | `UseSystemFocusVisuals="True"`, inner `Grid Width="50" Height="50"` — but the Button's own declared `Width="50" Height="50"` is *identical* to the inner Grid's, both hardcoded to the same value, so there is no independent "declared vs. actual" pair that can drift apart (unlike `BackButton`, where the outer number was a guess against dynamically-sized content). |
| `LyricsButton` | `Controls/HomePlayerDockControl.xaml` | ✅ **Confirmed safe — not this bug's shape** | `UseSystemFocusVisuals="True"`, `HorizontalContentAlignment="Stretch"` (not `"Center"`, so not on the §2 safe list) — but the Button has no explicit `Width`/`Height` of its own; it auto-sizes to its content's declared `Height="64"` (its `Width` fills the parent Grid's `242`-wide column via Stretch). Since the Button's own bounds are *derived from* the content rather than independently fixed, there is no drift pair — this is the same reasoning that clears `PlayPauseButton`, from the other direction. |
| `SettingsButton` | `Controls/TopNavControl.xaml` | ✅ **Confirmed safe — not this bug's shape** | `Width="30" Height="30"` on the control itself; content is a single centered `TextBlock`, no wrapping fixed-size panel. |
| Profile monogram (`Grid Width="30" Height="30"`) | `Controls/TopNavControl.xaml` | ✅ **Confirmed safe — not applicable** | Not a `Button`/focusable control at all — comment in the file states it explicitly ("Not focusable: nothing to invoke"). |
| `SubsonicConnectButton`, `ContinueButton`, `SchemeRetryButton`, `QuickConnectCard`, `PasswordCard`, `ApiKeyCard`, `PasswordConnectButton`, `ApiKeyConnectButton` | `ConnectSourcePage.xaml` | ✅ **Confirmed safe — not this bug's shape** | Default SDK `Button` style (no local style, `UseSystemFocusVisuals` unset → SDK default `True`). The three card buttons wrap a `StackPanel` with no fixed `Width`/`Height`; the rest use plain string `Content`. No sized inner panel exists to drift. |
| `ResetButton`, `CollapseButton` | `Controls/EqualizerControl.xaml` | ✅ **Confirmed safe — not this bug's shape** | Default SDK `Button` style, plain string `Content`, no wrapped fixed-size panel. |
| All `HyperlinkButton`/`RadioButton` instances (`ConnectSourcePage.xaml`, `QuickConnectPage.xaml`, `SettingsPage.xaml`) | — | ✅ **Confirmed safe — not applicable** | Not literal `Button`/`*ButtonBase` elements (outside this doc's §3 grep scope), and every instance uses plain string `Content` regardless — same "no sized inner panel" reasoning applies. |
| Popup/modal panel backgrounds with a hardcoded `Width`/`Height` (`ContextMenuControl.xaml`, `TextPromptControl.xaml`, `VisualizerDebugControl.xaml`, and `NowPlayingPage.xaml`'s `VisualizerConfigLayer`/`EqualizerModalLayer`/`FineSeekTransientLayer`/`LyricsOverlayLayer`/`QueueDockLayer` panel `Border`s) | multiple | ✅ **Confirmed safe — not applicable** | These are the panel's own backing plate, not a `Button`'s content — the fixed size is deliberate card geometry, not a stand-in for button content that could drift. Cross-reference rule in §3 (immediately enclosing element must be a `Button`) excludes them. |
| `AlbumTileTemplate`, `ArtistTileTemplate`, `PlaylistTileTemplate`, `ShelfTileTemplate` (`Styles/SharedTemplates.xaml`), `SettingsAddTileTemplate`/source-row templates (`SettingsPage.xaml`), jump-bar letter template (`Controls/JumpBarControl.xaml`), visualizer scene row template, queue row template (`NowPlayingPage.xaml`) | multiple | ✅ **Confirmed safe — not applicable** | `DataTemplate`s for `GridView`/`ListView` items. `GridViewItem`/`ListViewItem` derive from `SelectorItem`, not `ButtonBase` — outside this bug's scope entirely; their own focus visuals are governed by `ItemContainerStyle`, a separate concern this doc doesn't cover. |
| Every page's `960×540` root `Grid` and other non-interactive fixed-size containers (`AddSourcePage`, `AlbumPage`, `ArtistInfoPage`, `ArtistPage`, `BrowsePage`, `ConnectSourcePage`, `HomePage`, `OnboardingPage`/`OnboardingDonePage`, `PlaylistPage`, `QuickConnectPage`, `SearchPage`, `SettingsPage`, `TrackInfoPage`, plus `ArtistInfoPage`/`TrackInfoPage`'s `188×188` art `Border`s) | multiple | ✅ **Confirmed safe — not applicable** | Page-level layout scaffolding or plain display art, never a `Button`'s direct content. |

Ribbon/hero/identity controls (`RibbonButtonStyle`, `HeroButtonStyle`, `BumperButtonStyle`,
`IdentityButtonStyle`) are confirmed **safe by construction** (§2) — do not re-flag them; re-check
only if one of those shared styles itself changes. The scan is now considered **complete** for
every `.xaml` file under `XboxMusicPlayer/` (source, not `obj/`) — re-run it when new button
markup is added rather than treating this as a one-time sweep.

**Audit fully closed 2026-08-16** — every row above is either fixed, confirmed-safe-by-construction,
confirmed-safe-not-applicable, or render-verified. Zero remaining flagged/unverified items.

---

## Delegation prompt

Paste the block below verbatim into a new chat to run the project-wide pass. It's self-contained —
no other context from this session is assumed.

```
Run the focus-box parity audit (docs/focus-box-parity-audit.md) across the whole app.

0. Read in this order, don't skip: AGENTS.md -> CLAUDE.md in full -> HANDOFF.md's top banner
   only -> docs/focus-box-parity-audit.md in full (the method, the safe list, the findings
   ledger). CLAUDE.md is not background reading - almost every warning in it is a bug that
   already shipped on this project.

1. Run both greps in the doc's "Detection" section (§3) across every XboxMusicPlayer/**/*.xaml
   file, not just NowPlayingPage. Cross-reference the two result sets per the doc's instructions
   to build the real candidate list.

2. For each candidate, resolve its effective Style (follow Style="{StaticResource ...}" through
   any BasedOn chain - check Styles/*.xaml and the page's own <Page.Resources> for where each
   style is actually defined) and classify it using §2 (safe list) and §4 (confirmed vs.
   flagged) of the doc. Do not skip the BasedOn resolution - a style that LOOKS unguarded at
   first glance may inherit UseSystemFocusVisuals="False" from a base style.

3. Only FIX a candidate you can classify as "confirmed" per §4's bar - the reasoning has to be
   airtight without a render (e.g. it wraps a GamepadGlyph, whose width is provably mode-
   dependent, or text whose length provably varies). Apply the fix per §5: drop the hardcoded
   inner size and let it auto-size; never replace one guessed number with another. If a
   candidate is NOT confirmable from the XAML alone, leave the code untouched and record it as
   "flagged, unverified" in the ledger table at the bottom of the doc, with a one-line reason -
   do NOT fix on a guess, and do NOT claim a render happened. This project draws a hard line
   between build-clean, render-verified, and hardware-verified - never blur it.

4. After all confirmed fixes: build both configurations and don't stop at Debug.
   "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe"
   "XboxMusicPlayer\XboxMusicPlayer.csproj" /p:Configuration=Debug /p:Platform=x64 /v:m /nologo
   then Configuration=Release plus /p:UapAppxPackageBuildMode=SideloadOnly - confirm the log
   contains "Processing application code" and "Generating native code", or the AOT pass didn't
   run and the build proves nothing. Also run the portable suites (dotnet test on
   Lanternfish.Personal.Tests and Lanternfish.Player.Logic.Tests) even though this work is
   UWP/XAML-only, per house rule.

5. Update, in this order:
   - docs/focus-box-parity-audit.md's findings ledger: every control you scanned gets a row
     (fixed / flagged-unverified / confirmed-safe-by-construction), not just the ones you
     changed - the "not yet scanned" row should be gone or narrowed to whatever you genuinely
     didn't reach.
   - CHANGELOG.md: one entry, in the existing style (see the 2026-08-16 "Go Back" entry for the
     shape), listing every control actually changed and why, plus the flagged-unverified list.
   - HANDOFF.md's banner, edited IN PLACE (never stacked on top of the existing banner - merge,
     don't append a second "Latest checkpoint").
   - ROADMAP.md's "Focus-box parity audit" LATER row: shrink to a one-line pointer at the doc
     if the scan is complete; leave it open with a note of what's left if it isn't.

6. Commit when this is a real checkpoint. Do not push.

Rules that apply throughout (restated because each is a SILENT failure - green build, wrong
result):
- A new .cs file needs an explicit <Compile Include> in XboxMusicPlayer.csproj - there is no
  globbing, and MSBuild reports success anyway. (Unlikely to apply here since this is XAML-only,
  but if any C# helper gets extracted, check it.)
- Never claim a render or hardware pass that did not happen. State "build-clean" and stop there
  if that's genuinely as far as you got.
- Stop and ask (don't decide solo) if you hit: a change to a persisted format or IMusicSource: a
  locked decision in CLAUDE.md's table appearing wrong; a design doc contradicting itself; or
  anything that actually needs a render/controller/TV to resolve rather than reasoning.
```
