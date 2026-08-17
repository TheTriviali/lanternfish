# Brief — real gamepad glyphs in place of text button prompts

**Status: built 2026-08-15. Home and Player render-verified in both modes; wizard/hardware evidence remains owed.**
**⚠ SCOPE EXTENDED 2026-08-15 — the glyph set is now SWITCHABLE (Xbox / Keyboard). See §2 at
the bottom, and read it before designing the shared control in §1, because it changes what that
control has to be.**
Read `CLAUDE.md` first (every session does). This brief is self-contained for the task
itself — you should not need `HANDOFF.md`, and ⚠ **do not trust HANDOFF's visualizer
claims**, which are being rewritten separately.

---

## §1 — Xbox glyphs (the original 2026-08-09 ask)

## The ask

Noah, 2026-08-09: *"i want actual glyphs for the xbox buttons instead of text and text
icons."*

Today every hint bar spells the buttons out as literal characters — `A Pause`,
`LB/RB Prev/Next`, `X Full screen`, and `▤ Queue` / `◄/► Seek 10s`, which are typographic
stand-ins rather than real glyphs. At ten feet the letters read as words in a sentence
instead of as buttons, which is the whole problem.

## Decisions already made — do not re-open these

Design gates are **off** for frontend work on this project (see `CLAUDE.md`'s working
pattern), so these were decided rather than proposed. Build them.

1. **Drawn XAML paths in a shared `ResourceDictionary`. NOT an icon font.** Do not rely on
   `Segoe MDL2 Assets`, `Segoe Fluent Icons`, or any system font having the right gamepad
   glyphs on the console. A font that is missing or differs on Xbox renders as boxes, and
   this repo's history is full of things that looked correct on the dev box and were not
   correct on hardware. Self-contained vector paths render identically everywhere.
2. **A/B/X/Y are COLOURED** — A green, B red, X blue, Y yellow — as a filled circle with the
   letter knocked out or drawn over it. This is the reason not to use a monochrome icon
   font: the colour is most of what makes them readable instantly at distance.
3. **LB / RB / D-pad / View / Menu are monochrome**, shaped like the physical buttons
   (rounded shoulder shapes, a d-pad cross, the two small centre buttons).
4. **Nothing about the key bindings changes.** This is a rendering change only. `CLAUDE.md`'s
   gamepad map is locked; if a hint's *text* disagrees with what the button does, report it,
   do not "fix" either side.

## Scope — 47 occurrences across 15 files

Found with:

```bash
rg 'Run Text="(A|B|X|Y|LB/RB|Menu|▤|◄/►) ' Lanternfish
```

| File | Count | Notes |
|---|---|---|
| `NowPlayingPage.xaml` | 11 | Two hint bars, `TransportHintsPanel` + `QueueHintsPanel`, one visible at a time |
| `AlbumPage.xaml` · `BrowsePage.xaml` · `HomePage.xaml` · `SettingsPage.xaml` | 4 each | |
| `ArtistPage.xaml` · `PlaylistPage.xaml` · `SearchPage.xaml` | 3 each | |
| `AddSourcePage.xaml` · `ConnectSourcePage.xaml` | 2 each | Wizard-shaped, bare hint bar at `48,0,48,24` |
| `Controls/ContextMenuControl.xaml` · `Controls/TextPromptControl.xaml` | 2 each | Own footers, deliberately self-contained |
| `OnboardingPage.xaml` · `OnboardingDonePage.xaml` · `QuickConnectPage.xaml` | 1 each | Wizard-shaped |

⚠ The count above is a starting point, not a spec — **re-run the grep yourself** and also
look for hint text that does not match that pattern. `SearchPage` deliberately omits
`Y Search`; leave that omission alone.

## Constraints from `CLAUDE.md` that this task will hit

These are the ones this particular job walks into. The file has more.

- **The csproj lists `<Compile Include>` items EXPLICITLY — there is no globbing.** A new
  `.cs` file that is not added to `XboxMusicPlayer.csproj` is not compiled, **and MSBuild
  reports success anyway.** Same for a new `ResourceDictionary` — it needs a `<Page Include>`
  entry and to be merged in `App.xaml`. After adding any file, confirm it is in the csproj
  before believing a build.
- **Build BOTH configurations**, every time. Release runs the full .NET Native `ilc` AOT pass
  and catches real bugs Debug cannot. The command is in `CLAUDE.md`; there is no `.sln`.
- **960×540 canvas inside a `Viewbox`.** Every size here is in those units. A glyph sitting on
  an 11 px text line wants to be about 14–15 units across, not 24.
- **Set explicit `LineHeight` + `LineStackingStrategy="BlockLineHeight"`** on any text row you
  touch. This repo has cut descenders off twice by letting a line box be shorter than its
  font size, both times only visible on a real render.
- **Use `Styles/Palette.xaml` brushes** (`TvInkBrush`, `TvInkDimBrush`, `TvInkMutedBrush`),
  never `ThemeResource ApplicationPageBackgroundThemeBrush`. The A/B/X/Y colours are new and
  belong in `Palette.xaml` as named brushes, not inline hex at 47 call sites.
- **Hint bars use real left/centre/right zones** (a 3-column `Grid`), never a `StackPanel`
  with a hand-tuned margin pretending to be right-aligned.

## Suggested shape

One `Styles/GamepadGlyphs.xaml` `ResourceDictionary` holding a reusable glyph — most likely a
small `UserControl` or a set of `DataTemplate`/`Path` resources keyed per button — plus a
`Palette.xaml` addition for the four face-button colours. Then the 15 files become mechanical
substitutions.

Prefer one shared control over 47 inline `Path` blocks: the next font-size or colour change
should be one edit, and `CLAUDE.md` explicitly prefers one shared bottom-chrome layout over
each screen re-deriving its own numbers.

## Definition of done

1. Debug **and** Release both build clean.
2. `dotnet test Lanternfish.Personal.Tests` still green (75/75 at time of writing — this
   task should not move that number).
3. **Verified against a real render**, not against arithmetic. Follow
   `docs/dev-box-render-check.md`. This is not optional and it is not ceremony: on this
   project the render, not the review, has caught the real bug in every one of the last four
   sessions. Capture at least Home, the Player, and one wizard page.
4. ⚠ **Check a non-16:9 window on purpose.** The letterbox bars are a bug detector here — see
   the render-check doc.
5. Note any deviation from this brief in `CHANGELOG.md`, per `CLAUDE.md`'s rule that the docs
   and the build must not silently disagree.

## Out of scope

Do not touch: the visualizer/scene work, the scene picker, `HANDOFF.md`'s open bugs, the
Lanternfish rename, or anything in `Core/ErrorCodes.cs`. If the glyph work seems to require
one of those, stop and say so rather than widening.

---

## §2 — Switchable glyph sets: Xbox and Keyboard (added 2026-08-15)

### The ask

Noah, 2026-08-15: *"soon i'd like you to implement switchable glyphs, the pc glyphs can be much
simpler, and can be enabled in settings or you can use Ctrl+Shift+P to enable PC glyphs then
Ctrl+Shift+X for Xbox... I want to make debug easier and also have that clear path for usage on
PC."*

And, a moment later, correcting his own naming: *"i guess the nomenclature for keyboard input
could be symbolized by the letter K and 'keyboard' since it would work just fine on xbox too and
its more literally correct too than PC."*

**Use his correction. The two sets are `Xbox` and `Keyboard`, never "PC".** He is right on the
substance and not just the wording: a USB keyboard works on an Xbox, so "PC" would name the
*device the app is running on* while the setting actually describes *the input the user is
holding*. Naming it for the input is what keeps the setting honest when someone plugs a keyboard
into a console.

### What this changes about §1

§1 says "one shared control over 47 inline `Path` blocks." That was already the right call; it is
now **mandatory**, because the substitution has to happen at runtime. Design the shared control so
the *call site names the button, not the artwork*: `<controls:GamepadGlyph Button="A"/>` renders a
green A circle or a `Enter` key cap depending on one app-wide setting, and no call site knows
which. If any of the 47 sites ends up naming a glyph rather than a button, this feature cannot
land without redoing them.

### Decisions

1. **Two sets, one app-wide setting.** No per-page override, no auto-detection from the last
   input device. Auto-detection is the obvious "smart" answer and it is rejected for the same
   reason the old `GamepadKeyboardMap` header gives: a hint bar that changes glyphs under you
   while you read it is worse than one that is simply wrong for your device. A person picks once.
2. **Keyboard glyphs are simple by design** — Noah: *"the pc glyphs can be much simpler."* A key
   cap outline with the key's name in it. Monochrome, no colour coding; the A/B/X/Y colour rule
   in §1 belongs to the Xbox set only, and the colours would be actively misleading against a
   keyboard's actual keys.
3. ⚠ **The keyboard labels come from `Core/GamepadKeyboardMap.cs`, not from a second hand-written
   table.** That file is already the single source of truth for which key stands in for which
   button (`Enter`/`Space`/`A` → A, `Escape`/`B` → B, `Tab` → View, `Q`/`E` → LB/RB, `R` → RT,
   arrows → D-pad). A parallel table in the glyph control would drift from it the first time
   either changes, and the drift would be invisible — the hint would confidently name a key that
   does nothing. Where a button has several keyboard equivalents, the glyph shows one preferred
   label; put that choice *in `GamepadKeyboardMap`* so both halves stay together.
4. **This is still a rendering change.** §1's rule 4 stands: no key binding changes, and a hint
   whose text disagrees with the behaviour gets reported, not "fixed" on either side.

### ⚠ Gap this will expose — expect it, do not paper over it

`GamepadKeyboardMap` does **not** map everything the app now binds. The clearest case:
**right-stick up/down scrolls the lyric overlay** (added 2026-08-15) and has no keyboard
equivalent at all, so in Keyboard mode that hint has nothing truthful to render. Also unmapped:
D-pad Up/Down (only Left/Right are), and `GamepadMenu` has no plain-letter alternate.

When you hit one, the fix is to **add the mapping to `GamepadKeyboardMap`** — which makes the app
genuinely more usable from a keyboard, which is half of what Noah is asking for — not to invent a
glyph for a key that does nothing. Report any binding you decide to leave unmapped.

### The shortcuts

- **`Ctrl+Shift+K` → Keyboard glyphs. `Ctrl+Shift+X` → Xbox glyphs.** Noah proposed
  `Ctrl+Shift+P`; `K` follows his own K-for-keyboard correction and pairs with `X` for Xbox.
  Confirm with him in one line if you like, but do not ship `P` and `K` naming that disagree.
- Deliberately **set**, not toggle — two explicit shortcuts, so you always know what you get
  without knowing what state you were in. That is what Noah described and it is right for a debug
  aid.
- ⚠ **Wire them where Escape and literal-`B` already live: `App.xaml.cs`'s `CoreWindow.KeyDown`.**
  That handler fires before XAML's routed chain, which is the only place a genuinely global
  shortcut can live in this app. Read the code there first — it carries a hard-won guard
  (`Core/ModalOverlayState` plus a focused-element check) that exists because the literal `B`
  shortcut once navigated the page away while a user was typing "b" into a `TextBox`.
  `Ctrl+Shift+*` is far less likely to collide with typing than a bare letter, but the modifier
  state must actually be checked (`CoreWindow.GetKeyState`), not assumed.
- Show a brief confirmation when the set changes. Switching glyphs with no feedback on a screen
  that happens to have no hint bar visible looks like the shortcut did nothing.

### The Settings entry

`SettingsCategory` currently has exactly two values (`Sources`, `Visualizer`) and its own comment
says there is "room to grow (Playback/About) without restructuring anything" — so this is the
intended growth, not a workaround. A third rail category is the natural home.

⚠ **Naming that category is a real decision, not a detail** — it sets the shape for every
non-source, non-visualizer setting this app ever grows. Pick one and say why in `CHANGELOG.md`.
Do not bury an input setting inside `Visualizer` because it is the smaller change.

### Persistence

Follow the existing small-settings pattern (`Core/QualityBadgeSettings.cs`,
`Core/AmbientVisualizerSettings.cs`, `Visualizer/VisualizerPreference.cs`) — a tiny
`ApplicationData` local-settings value. ⚠ **No `JsonSerializer`, no reflection-based
serialization**: it dies under .NET Native, and this is a single enum that needs none of it.

### Definition of done — in addition to §1's

6. Both sets render correctly on the same screens §1 requires captures of, and **the switch is
   verified against a real render in both states** — capture Home, the Player, and one wizard page
   in Xbox mode and again in Keyboard mode.
7. Both keyboard shortcuts work, and neither fires while a `TextBox`/`PasswordBox` has focus or a
   modal overlay is up.
8. The Settings toggle and the shortcuts drive the same state and stay in sync with each other.
