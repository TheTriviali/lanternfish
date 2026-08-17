# Lanternfish Player vNext — canonical product and implementation specification

**Status:** P0/P1/P2 and P3.5 are built; P3.6 is decided and unbuilt. P2 is dev-box
render/input-verified; normal P3.5 Player
layout is dev-box render-verified, while **P3/P3.5 interaction behavior remains unverified** (no
playable track was reachable on the dev box). Dynamic trace calibration and real-Xbox hardware
verification remain open (updated 2026-08-15)
**Form reference:** [Noah's Figma Player concept](https://www.figma.com/design/sqaqURt1rJFG334yu7TZNb/Untitled?timeline=keyframe&node-id=0-1&p=f&t=gafUB19ndCNgklGw-0),
especially node `14:5706`, plus the locally rendered scaffold in `Mockups/PlayerConcept/`  
**Function reference:** Noah's “New features for Lanternfish” brief, answers to the 59-question
review, and the final single-renderer clarification  
**Technical companion:** [`../docs/player-vnext-technical-research.md`](../docs/player-vnext-technical-research.md)

This document is the source of truth for completing the production Lanternfish Player. P0/P1 have
already replaced the old Now Playing shell and key map, and the P2 selection/settings/crossfade
implementation is now runtime truth; later behavior becomes runtime truth only as each remaining
checkpoint lands. The browsing mini-player and the app-wide input rules outside
Player are unchanged. Lanternfish is already Store-distributed as an alpha, so these checkpoints
are product-quality milestones rather than gates to a first submission.

The isolated mockup is a form and interaction reference, not production code. Re-derive focus,
state, data, and renderer behavior from this specification and the real app architecture.

---

> ## ⚠ KARAOKE IS RETIRED — 2026-08-14, Noah's call
>
> Karaoke is **cut from the product**, not deferred. Noah's reasoning: a microphone experience
> needs the mic, the audio routing, *and* correctly-fetched timed lyric data to all line up —
> "too many things have to go right," interesting in a commercial setting, "too complex for us"
> here. **Lyrics absorbed it.** The right hero is now Lyrics (the Aa glyph; the mic glyph is
> gone), Y focuses its hero and A toggles the visual overlay, and the freed ribbon slot became **Go to album**.
> P3.6 keeps that history honest while replacing the current Go to album control with **Go to
> artist** after album art itself becomes the direct album route.
> `PlayerMode.Karaoke` and `PlayerFocusTarget.Karaoke` are **deleted, not left dead** — a mode
> nothing can enter is still a state the reducer has to reason about.
>
> Every "Karaoke" mention below this banner that is not itself marked retired is **historical**.
> §9 is retired in place. Do not reintroduce a microphone path without re-deciding this with Noah.

> ## ▶ P3.5 IMPLEMENTED — 2026-08-14. Read before modifying §3, §7, or §8.
>
> Noah asked for three structural simplifications to Player, and answered the four questions that
> gated them the same day. They are **implemented**; the resolutions are folded into
> §2.2, §2.3, §6.9, §7, and §8.5, and the record of what was asked is in
> [`../ROADMAP.md`](../ROADMAP.md). Do not implement the superseded shapes retained below as
> history. One assumption is still flagged for correction in §6.9.
>
> 1. **Lyrics stop being a view and become an overlay toggle** (§8.5/§8.6 revised below).
>    `PlayerMode.LyricsFocus` and `PlayerRightPanel.Lyrics` are both retired.
> 2. **Queue collapses into one docked right-side window** (§7 revised below).
>    `PlayerMode.ExpandedQueue` is retired; compact and expanded Queue become one surface.
> 3. **Fullscreen Visualizer is replaced** by an art/metadata toggle plus a Hide UI toggle, and
>    the top-right cluster shrinks (§6.9 revised below). `PlayerMode.FullscreenVisualizer` retired.
>
> Net effect on §3's state model: **three of the five `PlayerMode` values and one of the four
> `RightPanel` values disappear**, replaced by three independent booleans, and the §3.2 back order
> loses three rungs. This is a substantial **reduction** in state, which is why it was accepted —
> but it changes A/B semantics and the state/back rules, so per §16 it required this explicit
> product decision and this document update before any code diverges.
>
> **All four gating questions were answered on 2026-08-14** and are recorded in
> [`../ROADMAP.md`](../ROADMAP.md); the resolutions are folded into §2.2, §2.3, §6.9, §7, and §8.5
> below. One assumption remains flagged in §6.9.

> ## ▶ P3.6 DECIDED — 2026-08-15. Shortcut re-press, focusable identity, Track Info.
>
> This is a settled product decision and an **unbuilt** checkpoint. On plain Main, X, Y, and RT
> follow one rule: **Press a shortcut once to jump, AND again to activate.** This is state-based,
> not a timed double-click. Album art becomes a focusable Go to album route; the visible metadata
> becomes a focusable route to a reusable Track Info destination; and the ribbon's redundant Go
> to album control becomes Go to artist. Full behavior is folded into §2.2, §2.3, §4.3, §5.6,
> §14, and §15.

## 1. Product intent

Player is Lanternfish's listening room: track context, transport, visualizer control, queue, and
lyrics live in one coherent controller-first surface while playback remains owned by the
application-lifetime `PlaybackEngine`.

The design has four non-negotiable qualities:

1. **The visualizer is the room, not a card.** One GPU render fills the background and continues
   underneath the left metadata area and the optional right-side content.
2. **The main surface stays clean.** The bottom ribbon provides direct actions; richer work moves
   into one temporary panel, overlay, or destination at a time.
3. **Gamepad movement matches geometry.** Left/right traverses the three ribbon groups; down enters
   seek; A selects the focused control; B removes exactly one layer or leaves one destination.
4. **Playback never depends on an optional feature.** Lyrics, online lookup, previews, EQ UI, and
   visualizer automation must fail or cancel without delaying or interrupting audio.

### 1.1 In scope

- Player shell and focus model
- Full-background visualizer with manual, timed, and section-aware selection
- Direct scene-to-scene crossfade on the existing renderer/device
- Compact and expanded Queue
- Compact lyrics, Lyrics Focus, and explicit web lookup
- Volume, fine seek, like, repeat, shuffle, quick-add, and playlist picker entry points
- Local visualizer preferences, lyric cache, and provider fallbacks
- A 15-band EQ once its audio-effect phase lands

### 1.2 Explicitly deferred or optional

- ~~Hardware-gated live microphone monitoring~~ — **cut 2026-08-14, see the banner in §1.**
  Not deferred; there is no karaoke phase to unblock.
- Vocal isolation/stem separation; possible future Pro work
- Pitch scoring, grading, leaderboards, or recording; possible future Pro work
- Lyric editing and crowd-sourced alignment; possible future Pro work
- Generated visualizer thumbnails; later enhancement after text-list selection is stable
- Cloud sync of visualizer preferences, EQ presets, quick-add choice, or lyric cache
- Automatic timing inference for plain lyric text
- Arbitrary HTML crawling or scraping for lyrics

---

## 2. Visual and layout contract

### 2.1 Canvas and layering

Use the repo-standard 960×540 effective-pixel composition. The `SwapChainPanel` remains outside the
`Viewbox`; every XAML layer above it must also remain outside the `Viewbox` and use the same
letterboxed bounds. Verify clipping in a non-16:9 host.

Layer order, back to front:

1. one `SwapChainPanel` driven by one `ScenePresenter` and one native renderer;
2. subtle contrast treatment where required for legibility, never a second visualizer;
3. Player content canvas;
4. at most one right panel, transient popover, modal overlay, or destination surface;
5. focus visuals, controller glyphs, warnings, and short-lived scene-name toast.

**There must never be a separate visualizer render in the right-hand square.** When Queue, Lyrics,
or Web Lyrics is not open, the optional container is collapsed, the already-running background
visualizer is visible, and the main metadata block uses that open right column so common center-led
scenes remain unobstructed. When one is open, that content replaces/obscures the background only in
its own region and the metadata compresses beneath the album art.

Do not instantiate a second `SwapChainPanel`, `ScenePresenter`, D3D device, audio tap, FFT, or timer
for any panel, destination, preview, or transition.

### 2.2 Main information hierarchy

- Top-left: B glyph plus **Go Back**, floating without a filled pill or plate and separated from the
  scene only by a subtle glyph/text drop shadow. B remains visible in every Player destination; in
  hidden full-screen it may be dim but must still be discoverable.
- Top-right: current visualizer display name with small bumper-silhouette LB/RB scene buttons,
  mirrored by the physical bumpers. Do not draw these as circular text buttons. They cycle the
  eligible manual list without altering the lower ribbon design.
- Left field: approximately 256×256 current album art, with the standard source/fallback artwork
  when no image resolves. **The whole art surface is one focusable target; A opens the current
  album.** Do not subdivide the image or place another button over it.

  > ⚠ **Vertical placement revised 2026-08-14 (Noah, from a real render).** *"The album art seems
  > higher than it should be. In my mind the center point should be between the bottom of the B
  > button glyph near 'To back' and the magic wand. Currently the art sits nearer to 'go back'
  > than it should."*
  >
  > Measured against the shipped page: art occupies y 76..332, **center y 204**. The B glyph
  > bottom is ≈ y 36; the Visualizer hero spans y 429..509. The requested midpoint is therefore
  > **y 232–252** — the art must drop **28–48 epx**.
  >
  > **This is not a margin change.** With Queue or Lyrics open, `TrackInfoCompact` sits at y 337
  > directly beneath the art and runs ~62 epx; the focus label is at y 424 and the ribbon canvas
  > begins at y 437. Only ~15 epx of free travel exists before that stack collides. Achieving the
  > requested center requires **shrinking the art to ~224–232 square** or re-siting the compact
  > metadata. "Approximately 256×256" above is deliberately approximate and permits the shrink;
  > the art must not simply be pushed into the metadata.
  >
  > Do not solve this on paper. Both of this repo's grid-geometry bugs survived paper review and
  > died in thirty seconds of measuring a real render.
- Center field: reserved for the visualizer's focal content; do not place persistent metadata over
  it. This is load-bearing because many shipped scenes have a prominent center element.
- Open right field: the full title, artist, album, and source/quality hierarchy when no optional
  panel is selected. **The hierarchy is one focusable target; A opens the reusable Track Info
  destination (§5.6).** The individual title/artist/album/source lines are not separate focus
  stops at ten feet.

  > ⚠ **Also revised 2026-08-14**: *"The track info same thing seems a little higher than it needs
  > to be."* It currently starts at y 124 and runs ~100 epx, so its **center is y 174 — 30 epx
  > above the art's center**. It is not optically aligned to the art at all. Center it on the
  > art's final center once the bullet above is resolved, and move both in one change.
  >
  > ✅ **Contested space, resolved 2026-08-14**: the lyrics overlay (§8.5) takes this column, and
  > **track info shrinks to the compact composition beneath the album art** — the same
  > `TrackInfoCompact` block the Queue case already uses. Lyrics-on and queue-open therefore
  > produce an identical left side, and no new layout is required. ⚠ This makes the compact block
  > load-bearing in one more state, which tightens the vertical constraint on the album-art move
  > described above: the art cannot expand into space the compact metadata now needs more often.
  >
  > ✅ **N1 built and render-verified, 2026-08-14 (later the same day).** Both vertical moves above
  > landed: art is now 224×224 at y 120..344, **center y 232**; `TrackInfoRight` now starts at y
  > 182, **center y 232** — matching the art exactly, per the bullet above. See CHANGELOG's N1
  > entry for the render measurements. The y 76/y 124/y 204/y 174 numbers elsewhere in this section
  > describe the **pre-N1** state and are historical.
  >
  > ✅ **N1b built and render-verified the same day — horizontal centering on the ribbon groups
  > below.** Noah, looking at the built render: *"the track details and album art can be vertically
  > centered with the control group below them — specifically, the visualizer control group with
  > the visualizer options button for the album art horizontal center, and the large lyrics button
  > in the extended playback control group to be centered with the track info... the album art
  > might already be centered but I can tell that the track info isn't by eye."* ("Vertically
  > centered with" means their x-centers line up on the same vertical line — the three ribbon
  > groups are horizontal, so this is horizontal alignment.)
  >
  > The three ribbon groups (§ bottom bullet below) have fixed x-centers: left/Visualizer group
  > 146 (x 8..284), center/main-playback group 478 (x 294..662), right/extended group 810
  > (x 672..948). Measured against the shipped page:
  > - **Album art** (224w @ x 38) has x-center **150** — 4 epx right of the Visualizer group's 146.
  >   Noah's own read ("might already be centered") matches: this is close, possibly close enough,
  >   but not exact. Exact fix is left margin 38 → 34.
  > - **`TrackInfoRight`** (256w, right-aligned, right margin 38) has x-center **794** — 16 epx left
  >   of the extended group's 810. This is the real, visible offset. `LyricsButton` itself (80w @
  >   x 770) is already exactly centered in its own group (x-center 810), so the group's target
  >   center is not in question — only `TrackInfoRight`'s position is. Exact fix is right margin
  >   38 → 22 (shifts the block right by 16; its right edge lands at x 938, still 22 epx clear of
  >   the canvas edge, so no overflow from this move alone).
  > - Noah accepted that this may require narrowing `TrackInfoRight`'s width so the block doesn't
  >   visually overrun the 276-epx extended group it now centers on — flagged as acceptable, not
  >   specified further. **Verify against a real render, not this arithmetic**, per this file's own
  >   standing rule two bullets up — the exact width tradeoff needs eyes on it.
  > - The top-right visualizer-name cluster (already queued to shrink, §6.9/N5) should, once
  >   resized, **also** land its x-center on 810 — aligned with both `TrackInfoRight` and the
  >   extended group beneath it. It is currently right-aligned with a variable width, so it has no
  >   fixed center to target yet; record this as a requirement for whichever session builds N5,
  >   not a number to hard-code now.
  >
  > Full brief and build order live in [`ROADMAP.md`](../ROADMAP.md) N1b.

- Optional right field: a compact, approximately square Queue, Lyrics, or Web Lyrics surface in
  the Figma position. It is mutually exclusive and may use a muted/translucent treatment only when
  text contrast remains reliable. While it is visible, a smaller metadata composition fits beneath
  the album art.

  > ⚠ **Superseded 2026-08-14.** The right slot is no longer shared by three mutually exclusive
  > surfaces. **Queue** becomes a docked window that owns this region (§7); **Lyrics** becomes a
  > non-exclusive overlay (§8.5) that does not compete for the slot at all. Web Lyrics follows
  > Lyrics. Retained above because the compact-metadata-under-art behavior it describes is still
  > how the Queue case works.
- Bottom: three rounded ribbon groups in the lower part of the freed space, then a low-profile
  full-width seek bar and time labels.

Player has no persistent navigation bar or rail. X, Y, and RT share a consistent top-right corner
placement on Visualizer, Lyrics, and Play/Pause respectively. X/Y remain circular notification-style
badges; RT uses a simple, clearly readable neutral trigger/keycap silhouette rather than another circle.
All three are quick-navigation affordances with the shared instruction **“Press a shortcut once
to jump, AND again to activate.”** App destinations remain available through the normal shell/back flow. The
visible focus/status labels name the action or current state but do not permanently teach tap/hold
syntax—onboarding owns that explanation.

The Figma-selected custom glyphs are intentional design references. Production may use original,
code-native recreations that preserve the silhouette and optical alignment; do not promote the
mockup SVG files into the shipping project while their redistribution provenance is unresolved.
Fluent glyphs may be used for ordinary transport actions when they visually match, but must not
silently replace the distinctive Visualizer wand, Queue, Lyrics, Random, Fullscreen, or
favorites-only concepts.

Before public distribution, record the origin/license of every moved SVG or recreate it as an
original Lanternfish asset. Visual fidelity is not permission to publish an asset with unclear
rights.

### 2.3 Ribbon groups and order

The three rounded backgrounds are separate focus groups visually, but left/right navigation crosses
their boundary as one horizontal sequence.

| Group | Controls, left to right | Notes |
|---|---|---|
| Visualizer | Favorites only, change mode, **Visualizer hero**, random scene, ~~full screen~~ → **hide art + track info** | Hero carries a top-right X badge; final wand artwork is unresolved and the current line-and-sparkles render is not approved. ⚠ The fifth slot changed 2026-08-14: Fullscreen Visualizer is deleted (§6.9) and this slot becomes the art/metadata hide toggle. The fully-bare-scene control moved to the top-right cluster as **Hide UI** |
| Playback | Repeat, shuffle, previous track, **Play/Pause hero**, next track, like, add | Hero carries a top-right trigger-shaped RT badge and is the initial directional-entry target |
| Tools | Volume, fine seek, **Lyrics hero**, Queue, **go to artist** | Hero carries a top-right Y badge. Was a Karaoke hero + compact-lyrics toggle until 2026-08-14; Lyrics moved up to the hero and Go to album took the freed slot. P3.6 makes album art the Go to album route and spends this slot on the distinct Go to artist destination instead |

The three hero controls are visually oversized, but every control gets a real focus visual and
accessible name. A focus/status label appears close above the ribbon after focus or shortcut input,
explains the action/current state, then fades after a short readable interval. Examples include
`Visualizer change: Dynamic`, `Repeat: all`, or `Volume: 80%`.

### 2.4 Long text

Keep the static composition intact:

- render a single clipped line first;
- wait 1.5 seconds after the text is stable and the page is active;
- only marquee if measured width exceeds the available width;
- scroll at a steady, television-readable pace, pause at each end, then repeat;
- stop/reset on track change, page unload, app backgrounding, or when the field is no longer shown;
- respect reduced-motion settings by using a clipped/ellipsis presentation instead.

Apply this to title, artist, album, source, visualizer name, queue titles, and lyric lines where a
single-line slot is retained. Multi-line lyrics scroll vertically instead of using marquee.

---

## 3. State model and navigation

Use explicit state, not a collection of independent `Visibility` flags. The following is the
pre-P3.5 shape retained only to explain the reduction; do not reintroduce it.

```text
PlayerMode  = Main | FullscreenVisualizer | ExpandedQueue | LyricsFocus |
              ExpandedWebLyrics
RightPanel  = None | Queue | Lyrics | WebLyrics
Transient   = None | Volume | FineSeek | AddPlaylist
Modal       = None | VisualizerConfig | Equalizer
```

> ### ⚠ REVISED 2026-08-14 — the target shape is smaller
>
> ```text
> PlayerMode    = Main | ExpandedWebLyrics       ← three of five values gone
> RightPanel    = None | Queue | WebLyrics       ← Queue is now the docked window (§7)
> LyricsVisible = bool                           ← NEW; mutually exclusive with nothing
> ArtInfoHidden = bool                           ← NEW; ribbon slot 5 (§2.3)
> UiHidden      = bool                           ← NEW; top-right cluster (§6.9)
> Transient     = None | Volume | FineSeek | AddPlaylist      (unchanged)
> Modal         = None | VisualizerConfig | Equalizer         (unchanged)
> ```
>
> **`ExpandedQueue`, `LyricsFocus`, and `FullscreenVisualizer` are all deleted**, following the
> same rule Karaoke's removal followed: *a mode nothing can enter is still a state the reducer has
> to reason about.* Remove them from `PlayerMode` and `PlayerFocusTarget` rather than leaving them
> unreachable.
>
> ⚠ **Three new booleans replacing three modes is only a win if they stay booleans.** The moment
> one of them takes focus, consumes B, or closes another, it has become a mode wearing a different
> type and this whole section reverts. `LyricsVisible` in particular is *paint*. The three may
> combine freely — lyrics visible over a hidden-art layout with the queue docked is a legal,
> coherent state, and the reducer should not special-case it.
>
> The important structural point, and the reason this is a simplification rather than a reshuffle:
> **`LyricsVisible` is a boolean, not a `RightPanel` value.** Lyrics no longer participates in
> mutual exclusion, no longer closes the Queue, no longer takes a back-order rung, and no longer
> has a compact-vs-expanded distinction. It is paint, not state.
>
> ⚠ Correspondingly, §3.2's back order loses rung 4's Lyrics leg and rung 6's Queue/Lyrics
> destinations. **A visible lyrics overlay must not consume B** — it is not a layer. Toggling it
> off is Y's job. If B closed it, it would be a layer again and this whole simplification would be
> undone quietly.

Queue row context menus, playlist pickers, online-lyrics consent, and system dialogs are platform
overlays above this state. They do not create additional Player destinations.

### 3.1 State invariants

- Only one `RightPanel` can be active.
- Only one `Transient` can be active.
- Only one `Modal` can be active.
- A modal closes any transient and right panel before opening.
- Opening a right panel closes the current right panel and transient.
- Opening a transient closes the current transient and right panel.
- Entering any non-`Main` `PlayerMode` closes the right panel, transient, and modal.
- Destinations replace each other; they do not stack inside Player.
- Playback state, queue state, lyric fetches worth retaining, and renderer state outlive page
  templates through application services. A destination must never create a second player.

### 3.2 Back order

Implement B through `IBackHandler`, never page `KeyDown` alone. One press performs one action:

1. close a platform context menu, picker, or dialog;
2. close `Modal` and restore its trigger;
3. close `Transient` and restore its trigger;
4. in Web Lyrics, navigate WebView history if it has an in-scope previous page; otherwise change
   `WebLyrics` to `Lyrics` without leaving Player;
5. close `RightPanel` and restore its ribbon trigger;
6. leave any non-main Player destination for `Main`, with the originating ribbon control focused;
7. if already at plain `Main`, navigate the app frame back.

Hidden full-screen is a deliberate exception to reveal-first patterns: B leaves full-screen
immediately. It does not reveal chrome and require a second press.

### 3.3 Concrete stack examples

These are the cases the explicit model prevents from becoming convoluted:

- **Main → compact Queue → Expanded Queue → row context menu.** B closes the context menu. The next
  B returns directly to Main with Queue focused; it does not reconstruct compact Queue as another
  hidden layer.
- **Main → Lyrics → Web Lyrics → expanded browser.** Web history consumes B while appropriate.
  Once expanded browser is at its entry page, B returns directly to Main with Lyrics focused; it
  does not walk backward through an invisible embedded-browser and compact-lyrics stack.
- **Main → Volume → EQ.** Opening EQ closes the volume popover. B closes EQ and returns focus to
  Volume; it does not reopen the popover automatically.
- **Main → Visualizer Config → Lyrics hold.** The modal owns input, so the long-Y destination
  accelerator does not fire underneath it.

### 3.4 Destination implementation

Expanded Queue, Lyrics Focus, Fullscreen Visualizer, and Expanded Web Lyrics may be
separate `Page` instances or mutually exclusive root templates. Prefer whatever produces the
cleanest focus and lifetime behavior. In either design:

- `App.Playback` remains the only playback engine;
- `ScenePresenter`/native renderer ownership transfers without creating a second live renderer;
- the destination is not added to an internal Player back stack;
- subscriptions are disposed on unload;
- returning to `Main` restores the recorded trigger.

---

## 4. Input and focus contract

### 4.1 Universal rules

- **A selects the focused element.** It is no longer hard-wired to play/pause on Player.
- **B goes back** according to §3.2.
- **X, Y, and RT use focus-or-activate on plain Main:** press once to jump to their hero, **AND**
  press the same shortcut again while that hero remains focused to invoke the same action as A.
  A remains the universal activation input.
- **LB/RB select the previous/next visualizer** on plain Main and Fullscreen Visualizer, matching the
  top scene buttons.
- Left/right follows the on-screen horizontal ribbon order across all three groups.
- Down from any ribbon control moves to the seek bar.
- Up from seek returns to the last focused ribbon control, falling back to Play/Pause.
- Up/down inside Queue, Lyrics, menus, lists, sliders, and destination controls follows their
  visible two-dimensional geometry.
- Menu opens contextual actions for the focused item when actions exist.
- View may remain an app-wide jump to Player outside this page; inside Player it has no required
  action.
- Search remains Y elsewhere in the app. Player vNext has the narrowly scoped Y behavior below.

Set explicit `XYFocusLeft/Right/Up/Down` relationships for the ribbon and seek bar. Do not rely on
distance heuristics across hero-size controls or panel boundaries.

### 4.2 Initial focus

On navigation, focus a page-level input sink so pointer users see no arbitrary selected button.
The first directional gamepad/keyboard input focuses Play/Pause and is consumed; it does not also
move away from Play. If returning from a panel/destination, restore the remembered trigger instead.

### 4.3 X, Y, and RT accelerators

On plain Main, with no modal/transient/right panel owning input:

- X short tap: focus the Visualizer hero when it is elsewhere; when Visualizer is already focused,
  open Visualizer Config—the same action as A.
- X hold: after 500 ms, open Visualizer Config.
- Y press: focus the Lyrics hero when it is elsewhere; when Lyrics is already focused, toggle the
  visual overlay—the same action as A.
- RT press: focus the Play/Pause hero when it is elsewhere; when Play/Pause is already focused,
  toggle playback—the same action as A.

The mnemonic is exact: **“Press a shortcut once to jump, AND again to activate.”** It describes
the common from-elsewhere path, while the implementation is deliberately state-based: if the
target already owns focus because the user reached it directionally, the first shortcut press
activates it. There is no double-click interval, armed flag, or delayed RT/Y action. If focus moved
away after the first press, the next press jumps back rather than activating remotely. A always
activates the focused hero normally and remains the universal alternative.

X remains the exception at the recognition seam, not in semantics: recognize its short tap on
release only if the 500 ms hold did not fire. A hold fires once; ignore repeats and suppress the
matching release. RT and Y act on a fresh press edge. Cancel recognition if the page loses
activation. Modal, transient, Queue, prompt, and destination controls take precedence over these
accelerators; a shortcut must never activate a hero underneath an owned surface.

### 4.4 A-hold special cases

Ordinary controls activate normally. Two focused ribbon controls add a 500 ms A-hold route:

- Add tap: open the compact quick-add submenu. Add hold: open the standard playlist picker.
- Volume remains the honest temporary action until the compact EQ and DSP ship; then that slot
  becomes a direct compact-EQ entry with Advanced controls inside the workshop.

The special recognizer must suppress the normal click when a hold fires and must not affect A on
any other control.

### 4.5 Compact panel focus

Opening Queue or Lyrics focuses the first actionable item in that panel. Opening Web Lyrics focuses
its WebView chrome or first result target, not the browser internals blindly. B returns to the
trigger. Left/right must not leak focus from a panel into obscured ribbon geometry; an explicit
panel action or B exits it.

---

## 5. Main controls

### 5.1 Transport and playback state

- Play/Pause reflects `MediaPlayer.PlaybackSession.PlaybackState`.
- Previous/Next use the existing queue semantics and safe end-of-queue behavior.
- Repeat cycles Off → All → One; a corner badge shows `×`, `∞`, or `1` respectively, and the same
  state is announced accessibly.
- Shuffle toggles the existing playback queue behavior. Visualizer randomization is independent.
- Like delegates to the current source only when that source supports rating/favorite mutation;
  otherwise disable the control with a clear accessible reason.
- All queue-bound collections reconcile in place with Move/Insert/Remove; never `Clear()`.

### 5.2 Primary seek and fine seek

The always-visible seek bar remains below the ribbon and uses normalized playback-session position.
When live/unknown duration makes seeking unavailable, disable it and display live/unknown state.

Fine Seek opens a compact overlay:

- D-pad left/right: ±0.5 second;
- LB/RB: ±5 seconds;
- A commits and closes;
- B cancels back to the entry position and closes;
- bounds clamp to `[0, NaturalDuration]`;
- preview changes do not issue a seek on every repeat; throttle/coalesce, then commit once.

### 5.3 Compact EQ entry — revised 2026-08-15

Once the audio-effect implementation ships, the compact EQ replaces Volume in the Player ribbon.
A opens the same compact EQ workshop Settings owns, showing the active preset without requiring a
second expansion. Advanced controls remain an explicit action inside that one workshop; Player no
longer forces the workshop open in its expanded state. Console/system volume remains outside this
app-owned surface.

Do not relabel the existing Volume transient as EQ or expose a dead EQ control before the DSP is
installed. Until that phase lands, Volume remains the honest shipped action in this slot.

### 5.4 Add to playlist

Persist one local **quick-add playlist** identity per app account/source context. A normal Add opens
a small submenu:

- `Quick-add to <playlist name>` when the target still exists;
- `Choose playlist…` for the standard picker;
- `Set quick-add playlist…` when no valid target exists.

Holding A on Add always bypasses the submenu and opens the standard picker. If the remembered target
was deleted or belongs to a disconnected source, clear it and fall back without an error dialog.

### 5.5 Focus/status label

Every ribbon action supplies:

- an accessible name;
- a concise current-state string;
- an optional usage hint for holds or availability;
- a disabled reason where relevant.

The visual status label shows the name/state momentarily after focus or shortcut input, then fades;
it does not remain as detached persistent text. Narrator receives the same information without
relying on color, icon shape, or the small X/Y badges.

### 5.6 Focusable identity and reusable Track Info destination — decided 2026-08-15

Player's identity surfaces become controls without looking like extra ribbon buttons:

- **Album art + A → Album.** This makes the art itself the direct route and removes the need for
  a duplicate Go to album ribbon control.
- **Track-information block + A → Track Info.** Treat the full metadata composition as one target;
  title, artist, album, source, and quality are not five separate focus stops.
- The vacated ribbon slot becomes **Go to artist**, using the same real-object resolver as the
  existing track context menu. If no artist target resolves, keep the control in the explicit
  focus graph, dim it, name the unavailable state, and refuse activation; never disable an
  `XYFocus` target.

Normal-state focus is spatial and explicit. Up from the Visualizer group enters album art; Up from
the Tools group enters Track Info; the central Playback group keeps its self-Up behavior so the
visualizer's center focal point is not crossed diagonally. Left/right connects album art and Track
Info across the upper field. Down returns to the remembered control in the corresponding ribbon
group, falling back to Visualizer and Lyrics respectively.

When metadata compacts beneath the art because Lyrics or Queue owns the right region, rewire the
visible geometry instead of targeting a collapsed element: art ↔ compact Track Info becomes a
vertical chain above the left group, and the right group does not jump diagonally to it. When the
art/metadata hide toggle is active, all upper routes fall back to their ribbon controls. No
explicit `XYFocus*` property may point at a collapsed or disabled target.

**Track Info is a reusable Frame destination, not a Player mode or overlay.** It can be opened from
Player and from a new `Track information` item in the shared individual-track context menu used by
Album, Search, Playlist, Liked Songs, Queue, and future track surfaces. B follows ordinary Frame
navigation. The navigation payload preserves the primary track and its available merged
candidates so the page can explain which copy is active without refetching metadata.

The first version is read-only and uses data already on `Track`: art and identity; artist/album;
disc and track number; duration; format, bit depth, sample rate, bitrate, and size; source;
direct-stream preference/safety; local path when available; and an Available copies section when a
merged row has alternatives. Omit unknown fields rather than painting placeholders, and do not
show backend ids or credential-bearing resolved stream/art URIs. Menu on this destination reuses
the shared track verbs—excluding the self-referential `Track information` entry—rather than
inventing a second action set.

---

## 6. Visualizer system

### 6.1 Scene catalogue authority

The packaged `.cso` files remain the authority for what can run. Never maintain a second required
hard-coded scene list. Optional `scenes.json` metadata may supply display name, description,
curated-fallback rank, tags, and future thumbnail identity, but missing metadata must fall back to a
mechanical name derived from the stable scene id.

Scene ids are the `.hlsl` filename stems and remain permanent persistence keys. Debug/test scenes
must be tagged or filtered so they cannot appear in release selection.

### 6.2 Local settings model

Persist a hand-written, versioned JSON document in `ApplicationData.LocalSettings` or LocalFolder:

```json
{
  "version": 1,
  "mode": "dynamic",
  "timedSeconds": 30,
  "minimumDwellSeconds": 20,
  "sensitivity": "normal",
  "favoritesOnly": false,
  "favoriteSceneIds": [],
  "disabledSceneIds": []
}
```

Defaults: Dynamic, 30-second timed interval, 20-second minimum dwell, normal sensitivity,
favorites-only off. Keep settings local; no sync in this scope. Parse and write manually with
`JsonDocument`/`Utf8JsonWriter`; never reflection-based serialization.

Keep the already-shipped `VisualizerSceneId` LocalSettings key as the selected/current scene
preference so existing users retain their choice. The new settings document augments it rather than
renaming that stable key. Confirmed manual selections update the existing preference. Timed/Dynamic
changes are session state and do not write LocalSettings every interval; a failed load never
persists the failed id.

Unknown scene ids remain in the persisted sets so a temporarily missing package asset can return
later. Unknown enum values fall back safely and are preserved only if the format supports it.

### 6.3 Modes

`VisualizerChangeMode` has exactly three values:

- **Dynamic:** automatically change on detected musical-section transitions, subject to dwell.
- **Timed:** automatically change on a chosen interval of 15, 30, 60, 120, or 300 seconds.
- **Off:** automatic changes are disabled. Manual previous/next/random/preview remains available.

The main ribbon button cycles Dynamic → Timed → Off. The modal provides explicit selection and the
timed interval. Minimum dwell and sensitivity live under Advanced in that modal.

The control remains a waveform/sine-in-circle glyph with a small mode badge: lightning bolt for
Dynamic, clock for Timed, and `OFF`/pause for Off. The adjacent favorites-only control uses the
lock-with-star artwork and a clear selected state.

### 6.4 Eligibility and invariants

Build the enabled set from packaged, release-eligible scenes minus `disabledSceneIds`.

- Prevent disabling the last enabled scene and explain that one visualizer must remain enabled.
- Favoriting a disabled scene automatically enables it.
- Disabling a favorite automatically removes it from favorites.
- Disabling the current scene immediately selects the next eligible scene and transitions to it.
- If favorites-only is on and favorites exist, automatic and random selection use enabled
  favorites only.
- If favorites-only is on with zero favorites, show a quiet inline warning and use the enabled
  curated fallback set. Do not display an alarming modal.
- If metadata has no curated fallback entries, use the first few enabled production scenes in
  stable catalogue order and log the metadata defect.

### 6.5 Manual and random selection

Previous/next scene uses a stable display-name alphabetical order with scene id as tie-breaker over
the current eligible set. This makes the small top-right bumper controls, full-screen controls, and
future picker agree.

Random, Timed, and Dynamic draw from a no-repeat shuffle bag. Refill only after every eligible scene
has appeared; avoid selecting the current scene as the first entry in a new bag when more than one
scene is eligible. Rebuild the bag when eligibility changes while preserving already-seen entries
where practical.

### 6.6 Dynamic section detection

Do not create a second audio analysis pipeline. A pure `SectionChangeDetector` consumes low-rate
features already produced by `AudioPipeline`, including band energy, `ShelfJump`, `ShelfAge`,
`ShelfPos`, `ShelfLevel`, and `Loudness.Punch`.

Required behavior:

- no automatic change during the first 10 seconds after a track begins;
- reset/suppress around seek, source discontinuity, buffering, pause, resume, and track change;
- enforce the configured minimum dwell after every automatic or manual scene change;
- detect sustained spectral/energy regime changes, not a single beat or transient;
- expose sensitivity as conservative/normal/eager threshold profiles;
- emit only a `section changed` signal; selection and rendering remain separate;
- calibrate constants from captured feature traces and pure unit tests, not visual guesswork.

If the audio tap is unavailable, Dynamic quietly behaves like Timed at the saved interval and shows
that fallback in Visualizer Config.

### 6.7 Direct crossfade

Scene transitions are true A→B crossfades, not fade-to-black, and use the existing single native
renderer, device, swapchain, and `SwapChainPanel`.

Target behavior:

- duration: 600 ms with an ease-in/ease-out mix curve;
- freeze or snapshot scene A's final composited texture;
- initialize scene B with its own cleared feedback state and render it normally;
- composite A and B through a build-time compiled transition shader;
- release the outgoing snapshot and restore the normal render path after completion;
- a new request during transition retargets from the current composited frame rather than flashing;
- backgrounding immediately releases transition-only resources.

Start at full render resolution. Only if real Xbox measurements miss budget may transition frames
run at 75% or 50% resolution, with optional blur on the outgoing snapshot; return to full resolution
after the transition. Never solve load by adding another swapchain or renderer.

### 6.8 Visualizer Config

Long-X opens a full modal with:

- automation mode;
- favorites-only toggle;
- timed interval when Timed is selected;
- Advanced: minimum dwell and sensitivity;
- warning/fallback text;
- searchable or scrollable scene list;
- A to preview/select;
- X to favorite/unfavorite;
- Y to enable/disable;
- current, favorite, disabled, and fallback markers readable without color.

Visualizer favorites are always represented by a **star**. The heart remains reserved for liked
songs and must not appear in this modal.

The initial implementation uses a text list. Thumbnails are a later enhancement and must not create
live shader previews. Moving list focus alone does not run a scene. A selects the focused scene,
shows it through the one background renderer, immediately persists it through the existing scene
preference, and leaves the modal open for comparison; B keeps the most recently selected scene.

The production composition is a controller-first master/detail modal. The scrollable scene library
owns the dominant left side; its header separates the enabled/total count, and each row reserves a
fixed status lane for `NOW`, `★`, `OFF`, and `SAFE`. The narrower right inspector owns Automation,
Favorites only, Timed interval, Advanced, minimum dwell, sensitivity, and a structurally reserved
warning area, so expanding Advanced or showing a fallback warning never moves the library or footer.
A fixed footer carries the A/X/Y/B legend and explicit Close action.

Focus and applied state are deliberately different: focus uses the selected-row fill and bright
outline, while the running scene keeps a persistent accent rail plus `NOW` even when focus moves.
Right enters the inspector, Left returns to the remembered scene row, and the inspector uses an
explicit vertical focus chain that skips unavailable controls without escaping behind the modal.
B closes from anywhere and restores the Visualizer hero.

### 6.9 Fullscreen Visualizer

> ### ⚠ SUPERSEDED — 2026-08-14. This section is history; the mode is deleted.
>
> Noah: *"maybe instead of full screen visualizer view, we could just add a toggle for the album
> art and track information. That way we don't lose functionality for no reason."* Then:
> *"Plus add a 'Hide UI' toggle next to the visualizer name & rb/lb buttons, also decrease the size
> of this section of elements to help justify. That way there's still a way to hide UI, we clean
> stuff up a little, simplify things where I lost the plot a little."*
>
> The observation behind it is correct and worth stating plainly: **Fullscreen buys a clean scene
> by taking away every control**, then spends a lot of machinery buying some of them back — a
> compact transport, a 5-second auto-hide timer, reveal-and-consume input handling, a Hide UI
> button, and a deliberate exception to the back rules (§3.2's "hidden fullscreen B exits
> immediately"). All of that is deleted.
>
> **Replacement, in three parts:**
>
> 1. **`PlayerMode.FullscreenVisualizer` is removed from the enum**, with its transport, timers,
>    reveal handling, and back-rule exception. Same rule as Karaoke and `LyricsFocus`: delete it,
>    do not leave it unreachable.
> 2. **Two toggles at two granularities.** *Hide art + track info* takes the Visualizer ribbon
>    group's fifth slot — the one Fullscreen vacates (§2.3) — and is the everyday clean-scene
>    control, with the ribbon and seek bar still present. *Hide UI* joins the top-right cluster and
>    produces the fully bare scene, preserving what Fullscreen was actually good for.
> 3. **The top-right cluster shrinks** to `[LB] [scene name] [RB] [Hide UI]` at reduced size —
>    Noah's "decrease the size of this section to help justify" the fourth element. §2.2's
>    requirement that these read as bumper silhouettes rather than circular text buttons still
>    holds at the smaller size; verify legibility on a render, not in the editor.
>
> ⚠ **Assumption to confirm in one line**: "1) Plus…" is read as *replace, **and additionally** add
> Hide UI*, hence two toggles. If a single Hide UI control was meant to do both jobs, only part 2's
> first bullet changes.
>
> ⚠ **OLED protection must survive the deletion.** The fullscreen path currently owns the drift
> transform and hidden-chrome lifecycle. A long-running bare scene is exactly the burn-in case, so
> whichever toggle produces it inherits that responsibility. This is the easiest thing here to drop
> silently.
>
> ⚠ **B must not become a fourth way to un-hide.** With the mode gone, hiding is a toggle, so the
> control that hid the UI is what restores it. Giving B a hide-specific job would re-add the
> special case this deletion exists to remove.

Fullscreen has compact track transport rather than an oversized hero button:

- dim B hint; the same top-right `LB · scene name · RB` selector as Main; and a bottom bar containing
  previous track, play/pause, next track, and Hide UI. Scene controls do not move into the transport
  bar;
- Hide UI is the default focused action on entry and whenever hidden chrome is revealed, so
  Fullscreen followed by A immediately produces the clean visualizer view;
- chrome auto-hides after 5 seconds of no input;
- any non-B input reveals chrome and is consumed before acting;
- explicit Hide UI hides immediately;
- B leaves immediately whether chrome is shown or hidden;
- B remains dimly visible in hidden mode;
- manual/automatic scene changes show the scene name for 1.5 seconds;
- OLED protection continues to move or modulate any persistent glyph/text and must include the dim B
  hint.

---

## 7. Queue

> ### ⚠ REVISED 2026-08-14 — one docked window, not two surfaces
>
> Noah: *"the queue will be unified into a right side docked window that has all functionality
> you'd expect in a queue. If it's open the queue takes precedence but of course audio continues
> in the background and visualizer continues to be visible."*
>
> §7.1 and §7.2 below are **merged into one surface**. The two-stage compact→expanded design is
> retired: it made the user press expand to reach the actions they wanted, and split one list's
> behavior across a panel and a destination for no benefit the user could name.
>
> **The docked Queue window:**
>
> - Occupies the right side of Player as a dock, not a small square panel. Taller than the old
>   compact panel, so a useful number of rows is visible without a second surface.
> - **Carries the complete §7.2 action set** — Play now/jump, Play next, Move up, Move down,
>   Remove, Go to artist/album, Add to playlist, Save queue as playlist, and Clear upcoming from
>   a queue-level Menu action with confirmation. None of this is new work; it is **already built**
>   for Expanded Queue and is being re-hosted.
> - Audio continues; the **visualizer continues to render and stay visible** beside and behind it.
>   The one-renderer invariant (§2.1, §15.2) is unchanged and must be re-asserted after the move —
>   a dock is a new visual tree, and this is exactly where a second `SwapChainPanel` gets added by
>   accident.
> - Opening it is `RightPanel = Queue`. There is no `PlayerMode.ExpandedQueue`, no
>   `ExpandQueueButton`, and no compact→expanded transition.
> - Rows still reconcile in place. ⚠ Re-read `CLAUDE.md`'s duplicate-row rule before touching the
>   reconciler: the same track can legitimately appear twice, and a row may be claimed at most
>   once. That bug has already been paid for here once.
> - Menu actions must still re-read live playback state at invoke time, never at menu-build time.
>   "Play next" computed from a stale `CurrentIndex` was a real shipped bug in this exact list.
>
> ✅ **"Takes precedence" defined, 2026-08-14**: the dock **overlays** — album art, metadata, and
> ribbon keep their positions and nothing reflows when it opens — and **the ribbon stays live**,
> so transport is reachable without closing the queue. Precedence means the dock paints on top and
> owns D-pad up/down within its list; it is not total input capture.
>
> ⚠ **That combination is the one genuinely new design in this section**, and §4.5 already forbids
> focus leaking between a panel and obscured ribbon geometry. The contract must be explicit:
>
> - Up/Down stay inside the list; the list does not silently hand focus to whatever is behind it.
> - There is exactly **one deliberate route out** to the ribbon (Down past the last row, or an
>   explicit action) and one back in. Decide it, wire it with explicit `XYFocus*`, and do not
>   leave it to spatial-navigation distance heuristics across a dock boundary.
> - Left/Right must never land focus on a control the dock is covering. A focused-but-invisible
>   control is worse than an unreachable one.
> - ⚠ Do **not** implement "unavailable" here with `IsEnabled=false` on anything another control
>   aims at — that dead-ends traversal silently, and it has already bitten this page twice.
>
> **Everything below this banner is the superseded two-surface design**, retained because its
> action list and reconcile rules carry forward verbatim.

### 7.1 Compact Queue

Queue replaces the right panel, shows the current/up-next context and track count, and focuses the
first actionable row. Its **Expand Queue** action is a small circular expand icon tucked into the
panel corner, not a full-width text button. It does not create another visualizer surface.

Changes from playback reconcile in place to preserve row identity and gamepad focus. Current-track
movement should move the existing row when possible rather than rebuild the list.

### 7.2 Expanded Queue

Expanded Queue is a dedicated, powerful full-player destination with one clean list. Keep permanent
row chrome minimal; Menu on a focused row opens the maximum practical contextual action set:

- Play now / jump to item
- Play next
- Move up
- Move down
- Remove from queue
- Go to artist/album when the source can resolve it
- Add to playlist
- Save queue as playlist
- Clear upcoming, from a destination-level Menu action with confirmation

Disable impossible actions instead of silently doing nothing. A selects/plays the focused row using
the label shown; Menu owns mutation. B returns directly to Main with Queue focused.

---

## 8. Lyrics

### 8.1 Normalized model

All providers normalize into a pure, immutable shape:

```text
LyricDocument
  TrackKey, ProviderId, ProviderVersion, Language, DisplayTitle
  TimingKind = Unsynced | Line | Word
  Lines[]
    Start?, End?, Text, Cues[]
      Start, End?, Text, CharacterStart?, CharacterLength?
```

Preserve provider offsets and language. Word/syllable cues are used when supplied. Line timing is
used when word cues are absent. Plain text remains unsynced; Lanternfish does not guess alignment.

### 8.2 Provider priority

For the current track, resolve in this order:

1. memory cache;
2. positive disk cache;
3. source-native lyrics for the source item id;
4. local sidecar files for local/USB tracks;
5. an approved external metadata lookup provider;
6. a separately approved browser handoff, if product re-decided outside the paint-only overlay.

Initial source support:

- OpenSubsonic `getLyricsBySongId`, preferring structured/enhanced lyrics;
- Jellyfin native audio-lyrics endpoint where the connected server version exposes it, with clean
  404/capability fall-through;
- Emby native/sidecar lyric support where exposed by the server contract, also version-gated;
- local `.lrc`, `.elrc`, then `.txt` beside the audio file;
- LRCLIB-style title/artist/album/duration lookup only after its shipping terms and privacy impact
  pass release review.

**P4 implementation status, 2026-08-14.** Source-native OpenSubsonic and Jellyfin adapters and
local same-stem sidecars are built. Emby performs no guessed request and remains a clean
fall-through until an official retrieval contract can be cited. The external metadata
provider remains intentionally absent because its terms/privacy gate has not passed. None of the
server adapters has been verified against Noah's live servers yet; build-clean is not
provider-verified.

Do not mutate the user's media server, download a lyric onto the server, or scrape arbitrary lyric
websites. An external lookup sends track metadata off-device. If an external provider passes its
release gate, **Online lyric lookup defaults on**, is named plainly in Settings, is documented in the
privacy policy, and can be disabled without affecting source-native or local-sidecar lookup. Do not
interrupt Player with a first-run popup for it.

### 8.3 Match quality and ambiguity

Prefer source item id and exact sidecar association. For metadata search, normalize punctuation and
featured-artist syntax, require title/artist agreement, prefer album agreement, and use duration as
a tie-breaker with a small tolerance. If the best result is ambiguous or materially mismatched, show
no automatic lyric instead of confidently displaying the wrong version. Retain provider/result
identity so a future **Try another version** action can be added without changing the cache model.

### 8.4 Cache and prefetch

Use a hand-written versioned JSON cache under `ApplicationData.Current.LocalCacheFolder`.

- Key: SHA-256 over source id, source track id when present, normalized artist/title/album,
  rounded duration, and provider/version.
- Write atomically through a temporary file and replacement.
- Positive cache budget: 20 MB, LRU eviction.
- Negative cache TTL: 24 hours, scoped per provider/version.
- Do not cache WebView HTML.
- Invalidate naturally through the key/provider version; expose a clear-cache setting.
- Never use reflection-based serialization.

After playback has been stable for 5 seconds, schedule lyric lookup with concurrency 1. Cancel on
queue/source/account change, app backgrounding when resources are needed elsewhere, or playback
pressure. Provider/network work runs below playback preparation and must never delay setting the
next media source. Playback caching and resilient stream preparation take priority over lyric
prefetch.

Before enabling next-two lyric prefetch, measure whether the current server/local pipeline can warm
the next playable item without duplicate downloads or disrupting `MediaPlayer`. The 2026-08-14
repository audit found no independent warm-next seam: `PlaybackEngine` resolves queue entries
directly into `MediaPlaybackList` media sources and owns no bounded audio download cache. P4
therefore uses **current-track-only** lookup; next-two stays disabled until measurement changes
that result. A future playback disk cache must be a separate bounded, source-aware LRU design with
credential/range-request/offline rules; do not hide an unbounded full-song downloader inside
`LyricsService`.

### 8.5 Lyrics overlay — ⚠ REVISED 2026-08-14, replaces "Compact Lyrics"

Noah: *"Lyrics can be dynamically displayed over the visualizer using the open space to the right
of the album art, eliminating the need for a separate view, just a toggle."* And: *"if they are
toggled on its only visual so theres no more need for a separate small view or expanded view in
the way we had it before."*

**Lyrics is a visual overlay with one on/off state.** It is not a panel, not a destination, and not
a `RightPanel` value — see §3's revised state model.

- Renders over the visualizer in the open right region, using the full height available rather
  than a small square box.
- **Purely visual.** It takes no focus, consumes no B press, and has no controls of its own. This
  is the load-bearing property: the moment it owns focus or B, it is a layer again and every
  simplification in §3 is silently reversed.
- Timed lyrics follow playback; word highlighting applies when cue data exists; unsynced lyrics
  render as a readable window. What P5 was going to build at destination scale now renders here.
- **Y follows the shared shortcut rule.** Press Y once to jump to Lyrics, **AND** again while
  Lyrics remains focused to toggle the overlay—the same action as A. This does not give the
  overlay focus: the hero remains the focused control, and `LyricsFocus` stays deleted. Y has no
  hold recognizer.
- Absence state renders in the same region. **No Search-the-web control lives inside this overlay:**
  Noah's 2026-08-14 P4 instruction reiterates that it is paint-only and must not acquire a
  destination, focus mode, or B behavior. Any future browser fallback needs a separately approved
  entry point outside this overlay; it is not permission to smuggle a focused layer back into P4.
- Legibility over live shader output is the risk. Text sitting directly on a bright scene is the
  documented failure this repo has already hit twice (the washed-out chrome, then the letterbox
  seams). Use the established treatment — `Controls/ShadowHost.cs` or a bounded local scrim
  **outside** the `Viewbox` — never a full-canvas scrim inside it.

✅ **Resolved 2026-08-14**: the overlay takes the open right column, and the full track-info
hierarchy **shrinks to the compact composition beneath the album art** — the existing
`TrackInfoCompact` block, unchanged. Lyrics-on and queue-open therefore produce the same left side,
so there is no third layout to design or verify.

📐 **Extent confirmed 2026-08-14, later the same day (N1b conversation).** Noah: *"the lyrics get
the space above the main playback and extended playback control groups to be easier to read from
the couch, it might obscure the central visualizer a little but it's a worthwhile tradeoff to
serve you better when you want lyrics vs a visualizer as the primary focus, without having a
totally separate screen, so I think this checks out."* This is more specific than "the open right
region, full height" above: the overlay's horizontal extent runs across the **main-playback and
extended ribbon groups' width** (roughly x 294..948, i.e. past the open right column and over part
of the center-visualizer focal area §2.1 otherwise protects), not just the right-hand square.
**Explicitly accepted, not a bug**: this means Lyrics-on is allowed to cover part of the
center-visualizer focal content that §2.1/§2.2 otherwise calls load-bearing-unobstructed — Noah's
own tradeoff call, scoped to when Lyrics is deliberately toggled on. Still purely visual per the
bullet above; still takes no focus and consumes no B.

🔨 **Built 2026-08-15 (H3), plus one addition to the contract above.** Line follow, active-line
highlight, and auto-centring are in; **word-level highlighting is not** (cues are parsed and
carried, nothing renders them). Two implementation facts a later session must not undo:

- **The overlay is scrollable and still takes no focus.** The lyric column is a `ScrollViewer`
  with `IsTabStop="False"` inside the existing `IsHitTestVisible="False"` overlay, and **every**
  scroll is programmatic — driven either by playback position or by `NowPlayingPage`'s own key
  handler. Nothing about scrolling required focus, and nothing here may acquire it.
- ➕ **Right stick up/down scrolls the lyric column**, added at Noah's request 2026-08-15 because
  an unsynced sheet longer than the panel was otherwise unreachable. Deliberately **not** gated on
  `WasKeyDown` — unlike the bumpers, a held stick should repeat here; the handler rate-limits
  instead. A manual scroll suspends follow for 8 seconds. Right stick had no prior binding on this
  page, so this takes nothing away; it is live only while the overlay is on.
- ⚠ **Do not wrap this overlay's panel in `ShadowHost`.** `ShadowHost` alpha-masks its shadow only
  for `TextBlock`/`Shape`/`Image`; anything else — including a `Border` — gets an **unmasked
  rectangular** shadow, which behind a translucent panel is an opaque plate that hides the
  visualizer completely. That is what shipped and what Noah reported on 2026-08-15. Shadow the
  text runs individually instead. The bullet above recommending `ShadowHost` means exactly that.

### 8.6 Lyrics Focus — ⚠ RETIRED 2026-08-14, folded into §8.5

`PlayerMode.LyricsFocus` is **deleted, not deferred**. Its content — larger typography, line/word
follow, unsynced scrolling, auto-follow suspend on manual scroll, seek-to-line — is not lost; it
becomes how the §8.5 overlay renders. What is deleted is the *destination*: the separate mode, its
entry gesture, its back rung, its compact transport, and its focus contract.

The original section follows as history.

Lyrics Focus is the Player's dedicated lyric-and-visualizer destination. It was originally scoped
"deliberately short of Karaoke"; with Karaoke cut on 2026-08-14 it is simply the full lyric
experience, and it is what the Lyrics hero's Y-hold and the compact panel's expand button enter:

- larger lyric typography with the visualizer remaining the background;
- no microphone prompt, permission request, monitoring control, or scoring language;
- current line follows playback; current word highlights when cue data exists;
- unsynced lyrics are readable and manually scrollable;
- user scrolling temporarily suspends auto-follow, with an explicit **Resume follow** action;
- selecting a timed line may seek to it after confirmation/clear affordance;
- compact transport remains available without a giant hero control;
- B returns directly to Main with Lyrics focused.

### 8.7 Web Lyrics — deferred for product re-decision; not part of paint-only P4

The design below predates the final paint-only instruction. Do not implement it as a Player
destination, focus mode, or B rung. It remains research for a future browser-fallback decision only.

Search the web constructs an encoded HTTPS Google query from artist, title, optional album, and
`lyrics`, then opens it inside the right-side classic UWP `WebView`. Required chrome:

- Back/forward where available;
- Expand;
- Open in system browser;
- domain/origin display;
- loading and failure states;
- B integration per §3.2.

Use `Windows.UI.Xaml.Controls.WebView` on Xbox. Do not depend on normal key events bubbling from the
WebView; global B handling and external XAML chrome must remain outside it. Expanded Web Lyrics may
obscure the visualizer. Playback continues through the app singleton. B from the entry page returns
directly to Main with Lyrics focused.

---

## 9. Karaoke — ⚠ RETIRED 2026-08-14, kept as history

**This entire section describes a feature that is cut.** See the banner in §1 for Noah's reasoning.
Nothing below is an implementation target. It is preserved because it records what was considered
and why it was rejected, which is what stops it being rebuilt by accident. Lyrics Focus (§8.6) is
the surviving surface.

### 9.1 Phase one: visual Karaoke (retired)

Karaoke initially ships as a dedicated playback-lyrics-visualizer experience:

- large centered current line;
- preceding/following context;
- word-by-word progress when the provider supplies cues;
- line timing otherwise; unsynced display is permitted but clearly marked;
- a display-style toggle between **Visualizer + lyrics** and **Lyrics emphasis**; the latter uses a
  stronger quieting/background treatment and may pause the renderer if fully obscured, but never
  creates another renderer;
- compact transport and visualizer controls;
- no permission prompt or microphone UI;
- no vocal isolation, scoring, recording, or saved performance.

This mode may share lyric rendering primitives with Lyrics Focus but has its own composition and
focus contract. B returns directly to Main with Karaoke focused.

### 9.2 Later live-microphone phase

The current product direction is the no-microphone Karaoke experience. The Xbox foreground 1 GB
budget is not the primary blocker for a bounded live capture graph; routing, end-to-end latency,
device lifecycle, and reliable acoustic-feedback prevention are the material risks. Microphone
monitoring is optional and is not feature-complete until a real Xbox hardware spike proves a safe
path. If that phase proceeds:

- declare and request microphone capability only when the feature is present;
- build one ephemeral `KaraokeMicSession` around `AudioGraph` or the proven Xbox-compatible path;
- never create a file output node and never persist audio samples;
- keep only the minimum bounded in-memory ring required for live processing;
- default to headset/headphone monitoring;
- permit speaker monitoring only if measured echo cancellation/noise suppression prevents feedback
  on supported hardware;
- fail closed: mute/disable monitoring when capture routing or processing support is unknown;
- expose monitor gain and obvious live/muted state;
- release microphone resources immediately on B, suspend, account change, device loss, or page
  unload.

Vocal isolation and pitch/scoring remain separate possible Pro features and must not delay the
no-mic Karaoke experience.

---

## 10. Equalizer and audio-effect chain

EQ is a later phase, but its architecture must be reserved now because the visualizer tap already
uses `MediaPlayer.AddAudioEffect`.

### 10.1 Effect-chain ownership

Replace scattered `RemoveAllEffects()`/add calls with one `PlaybackEngine.ApplyAudioEffects()` path
that installs the configured chain in deterministic order:

1. equalizer when enabled;
2. the existing visualizer audio tap when enabled.

Changing EQ must not accidentally remove the visualizer tap, and enabling visualization must not
reset EQ. Effects remain allocation-free and lock-free in `ProcessFrame` and use only the
netstandard/UWP API surface supported by .NET Native.

### 10.2 Initial EQ contract

- 15 perceptual/log-spaced bands centered at approximately 25, 40, 63, 100, 160, 250, 400, 630,
  1k, 1.6k, 2.5k, 4k, 6.3k, 10k, and 16k Hz;
- ±12 dB per band;
- bypass by default;
- Flat plus a small curated preset set and one custom state;
- automatic headroom at least equal to the largest positive boost unless a proven limiter strategy
  replaces it;
- parameters update atomically without allocations in the render callback;
- unsupported sample rate/channel layouts bypass safely and report why in UI/telemetry logs.

Exact filter Q, smoothing, and CPU strategy are implementation/calibration details. Test worst-case
8-channel/192 kHz input and .NET Native on Xbox before calling the phase hardware-verified.

---

## 11. Services, ownership, and files

### 11.1 Ownership boundaries

- `PlaybackEngine`: the only media player, queue owner, playback events, volume, and audio-effect
  chain coordinator.
- `ScenePresenter`: the only UI/native visualizer bridge and audio-analysis owner.
- `VisualizerSceneCatalog`: packaged-scene discovery plus optional metadata.
- `VisualizerSelectionService`: settings, eligibility, shuffle bag, timed/dynamic/manual decisions.
- `LyricsService`: provider chain, cancellation, matching, cache, and prefetch scheduling.
- `PlayerViewModel : IDisposable`: presentation state and subscriptions; no direct XAML focus calls.
- `NowPlayingPage`/destination pages: focus graph, input recognition, `IBackHandler`, and visual-state
  application.

Every object subscribed to an application-lifetime singleton must unsubscribe deterministically.
Pages wire unload disposal. Services with background work own cancellation tokens and cancel on
shutdown/account/source change.

### 11.2 Proposed production file map

Names may adjust to existing folder conventions, but responsibilities must remain separate:

```text
XboxMusicPlayer/
  NowPlayingPage.xaml(.cs)                 main Player shell
  Player/PlayerViewModel.cs
  Player/PlayerSurfaceState.cs
  Player/HoldGestureRecognizer.cs
  Player/ExpandedQueuePage.xaml(.cs)
  Player/LyricsFocusPage.xaml(.cs)
  Player/ExpandedWebLyricsPage.xaml(.cs)
  Player/Controls/CompactQueueControl.xaml(.cs)
  Player/Controls/LyricsControl.xaml(.cs)
  Player/Controls/VisualizerConfigControl.xaml(.cs)
  Player/Controls/EqualizerControl.xaml(.cs)
  Lyrics/LyricsService.cs
  Lyrics/LyricsCache.cs
  Lyrics/Providers/*
  Visualizer/VisualizerSceneCatalog.cs
  Visualizer/VisualizerSelectionService.cs
  Visualizer/VisualizerSettingsStore.cs
  Visualizer/SectionChangeDetector.cs
  Visualizer/TransitionPS.hlsl
  Playback/PlaybackEngine.cs                volume/effect-chain integration
TrivialiVisualizerEffect/
  EqualizerAudioEffect.cs
Lanternfish.Player.Logic/                   new netstandard2.0 pure-logic assembly
  Lyrics/*                                  immutable models, LRC/ELRC parser, matching
  Visualizer/*                              settings, eligibility, shuffle bag, detector
Lanternfish.Player.Logic.Tests/
```

The portable assembly keeps parsers, selectors, state reducers, and detector logic testable without
a UWP host. It must not reference WinRT. Platform providers/adapters stay in the UWP project.

**This repo uses explicit `<Compile Include>` entries.** Every new `.cs`, `.xaml`, shader, asset,
project reference, and generated output must be added to its project file and verified in build
logs. New shader/codegen steps must fail loudly when their tool is unavailable.

### 11.3 Data and serialization

- Use hand-written `Utf8JsonWriter`/`JsonDocument` persistence only.
- Add format versions and tolerant readers before the first persisted release.
- Store secrets only in `PasswordVault`; Player features should introduce none.
- Visualizer settings and quick-add identity use local app data.
- Lyrics use `LocalCacheFolder`, not roaming settings.
- Microphone audio is never persisted.

---

## 12. Performance, lifecycle, and failure behavior

### 12.1 Budgets and priorities

Priority order under pressure:

1. uninterrupted audio and next-track preparation;
2. controller input and visible Player state;
3. one visualizer render;
4. lyric display from cache;
5. network lyrics and prefetch;
6. thumbnails or other enrichment.

Cancel/defer lower levels rather than compete. No feature may add polling on the UI thread.

### 12.2 Lifecycle

- On background: visualizer rendering and transitions stop/release as current architecture requires;
  playback continues through SMTC/background policy; nonessential lyric prefetch cancels.
- On resume: restore state from services, not stale page objects; do not duplicate subscriptions.
- On account/source change: cancel provider work, clear source-bound quick-add references, and
  resolve lyrics for the new identity.
- On device loss: rebuild the one renderer through the existing recovery path.
- On low memory: drop lyric memory cache, WebView destination, thumbnails, and transition snapshots
  before playback state.

### 12.3 Errors

Use quiet inline states for optional feature failures. Provider failure falls through to the next
provider; final absence offers Web Search. Visualizer metadata failure falls back to mechanical
names. A failed scene loads the next eligible scene and records an error through the stable error
code system if a new code is genuinely required.

Do not turn expected 404/no-lyrics/unsupported-feature outcomes into alarming dialogs. New error
codes are append-only and assigned by hand.

---

## 13. Accessibility and television behavior

- Minimum hit target and focus geometry must work at 10-foot distance on 960×540 effective pixels.
- Every custom image button supplies `AutomationProperties.Name`, help text where holds exist, and
  selected/toggled state.
- Do not encode favorite, disabled, timing, or playback state by color alone.
- Respect high-contrast/readability needs within the app's locked dark theme.
- Respect reduced motion for marquee, crossfade, focus-scale animation, and lyric transitions.
- Lyrics expose line text in reading order; word highlighting must not cause Narrator to announce
  every word repeatedly.
- WebView chrome is reachable without entering an input trap.
- Sliders expose value, minimum, maximum, and small/large change.
- Confirm controller behavior with real hardware; keyboard automation is necessary but not
  sufficient.

---

## 14. Delivery phases

Each phase is a real checkpoint and may be committed independently. Do not combine all features in
one unreviewable landing.

The app is already Store-distributed as an alpha. This sequence describes continued product
development, not a countdown to first submission. Hardware checks recur at every risk-bearing
checkpoint instead of waiting behind one final launch gate.

### P0 — baseline and portable logic foundation — complete

- Finish the existing publication/readiness checkpoint and preserve a known-good production build.
- Create the portable Player logic project/test host and add explicit project references.
- Implement/test state reducer, hold recognizer timing core, visualizer settings/eligibility/shuffle
  bag, lyric model, and LRC/ELRC parser.

### P1 — Player shell, focus, and existing playback — complete

- Build the single-renderer layout and exact three-group ribbon.
- Implement state invariants, `IBackHandler`, explicit XY focus, initial focus sink, X/Y routing,
  RT-to-Play/Pause focus, LB/RB scene stepping, primary seek, transport, and fading status label.
- Add the early compact Queue/Lyrics/fullscreen shells and single-renderer assertions. P3.5 later
  deleted those superseded shapes while retaining the one-renderer guarantee.

### Pre-P2 visual follow-up — complete

- Replace the round RT notification badge with a simple trigger/keycap silhouette while retaining
  its top-right relationship to Play/Pause. The badge is neutral rather than system-accent green.
- Rework the Visualizer hero artwork from the actual production render. The current magic-wand
  composition is explicitly not approved; do not treat “line plus sparkles” as a locked solution.
- Completed as a contained render-polish checkpoint: the production render now uses a connected
  star-tipped wand and a trigger/keycap RT silhouette, with 16:9 and non-16:9 dev-box render checks.

### P2 — visualizer selection and transition — implemented; calibration/hardware gate open

- Catalogue/metadata, settings modal, enable/favorite invariants, stable cycle, shuffle bag.
- Timed and Off modes.
- Native single-renderer direct crossfade.
- Dynamic detector is implemented against the existing audio feature stream with synthetic edge
  coverage; captured-trace threshold calibration and the real-Xbox frame/memory pass remain open.

### P3 — queue and utility actions — implemented 2026-08-14; interaction unverified

- Expanded Queue and row context actions.
- Volume popup, fine seek, like capability state, quick-add submenu and hold-A picker route.
- Persistence/migration for quick-add.

Built with three recorded deviations, all in CHANGELOG's 2026-08-14 entry:

- **Like is local, not source-delegated.** §5.1's "delegates to the current source" cannot be
  implemented as written — no `IMusicSource` here has rating mutation, so it would leave Like
  permanently disabled and disagreeing with the local-backed Liked Songs subcategory.
- **Fine Seek clamps to `PlaybackEngine`'s guard, not to `NaturalDuration`.** Seeking to exactly
  the duration ends the track and, on the last queue item, the list — a scrub gesture must not be
  a stop gesture.
- **Disabled actions stay visible but leave the focus order.** §7.2's "disable rather than
  silently do nothing" is satisfied by a dimmed, unfocusable row; a row focus can land on but A
  cannot activate would *be* the failure the rule names.

⚠ Tests, both build configurations, and static renders are green, but **no P3 interaction flow has
been exercised** — the dev box had no playable track. See HANDOFF's current-state block.

### P3.5 — 2026-08-14 restructure and polish — implemented; interaction/hardware gate open

Inserted ahead of P4 because it *reduces* the surface P4 has to build against. Doing P4 first
would mean building lyric rendering into a destination that is being deleted.

1. **Player spacing + Lyrics-hero plate** (§2.2). The plate bug's root cause was:
   `SetSelected(LyricsButton, …)` writes `Background = Transparent` over `HeroButtonStyle`'s
   `TvInkBrush`, and a local value beats a Style setter — so the hero's white circle never returns
   and its dark glyph paints straight onto the visualizer. `SetSelected` is safe on every other
   caller because those are `RibbonButtonStyle` buttons whose unselected background genuinely is
   transparent; it is unsafe on a hero. The hero case is fixed without changing the shared
   helper's other callers.
2. **Wand artwork** — a solid three-star wand is selected and rendered in the real Player.
3. **Queue → one docked window** (§7 banner). Re-hosts built P3 behavior; not a rewrite.
4. **Lyrics → overlay toggle** (§8.5). Deletes `LyricsFocus` and `RightPanel.Lyrics`.
5. **Art/metadata and whole-UI toggles** replace Fullscreen (§6.9).

Acceptance additions specific to this phase, beyond §15.1:

- The §15.2 single-renderer assertions are **re-run after the Queue dock lands**. A new visual
  tree in the right region is the highest-risk place in this codebase to gain a second
  `SwapChainPanel`.
- `PlayerMode.ExpandedQueue` and `PlayerMode.LyricsFocus` are **absent from the enum**, not merely
  unreachable — grep the reducer and its tests.
- The lyrics overlay is confirmed **not** to consume B and **not** to take focus.
- One static render at 960×540 and one non-16:9, per §15.1 item 5, covers the normal Player
  layout; hands-on testing must still capture the activated dock and Lyrics states.

**Implementation evidence, 2026-08-14.** The three obsolete enum members and their XAML
destinations are deleted. Player Logic tests cover independent presentation toggles and B not
closing Lyrics; 110 Player Logic and 75 Personal tests pass. Debug x64 and Release x64
`SideloadOnly` builds complete, with Release logging `Processing application code` and
`Generating native code`. Freshly registered Release `PrintWindow(..., 2)` captures at a 960×540
canvas and a non-16:9 host confirm the new wand, compact top-right cluster, and clean letterbox
bars. The Queue dock and Lyrics overlay are implemented but their activated geometry/focus state,
as well as both clean-view toggles, remain for Noah's hands-on and Xbox/controller evidence.

### P3.6 — shortcut re-press, focusable identity, and Track Info — implemented 2026-08-15; render/controller evidence owed

- Implement §4.3's state-based **once to jump, AND again to activate** rule for X, Y, and RT,
  preserving X hold and every existing owned-surface suppression boundary.
- Make album art and the single metadata composition real focusable targets with §5.6's
  normal/compact/hidden focus graphs.
- Replace the redundant Go to album ribbon action with Go to artist.
- Build the reusable Track Info Frame destination and add `Track information` to the shared
  individual-track menu, preserving merged candidates without adding a metadata fetch.
- Add portable tests for the focus-or-activate decision, covering suppression by an owned surface,
  autorepeat rejection, focus movement between presses, and directional arrival.
  ⚠ **Corrected 2026-08-15:** an earlier draft of this bullet also asked for "adapter/input tests."
  There is no UWP test host in this repo and never has been, so that deliverable was
  unfulfillable as written. The seam is instead pushed *into* the portable layer — the adapter
  supplies three live booleans and owns no decision — and everything left in the adapter is
  controller-verified by hand, not by a test.

**Implementation evidence.** `ShortcutActivationDecider.Decide(surfaceAcceptsShortcuts,
isFreshPress, targetOwnsFocus)` holds the entire rule and is deliberately stateless; the UWP
adapter (`NowPlayingPage.ApplyShortcut`) only reads live focus, plain-Main ownership, and the
fresh-press edge, and X reaches it through the existing hold recognizer so a fired hold cannot
leak a release tap. 75 Personal and 140 Player Logic tests pass, as do Debug x64 and native
Release x64 `SideloadOnly` builds (ILC log: `Processing application code`, `Generating native
code`). No P3.6 static render, keyboard/UIA flow, or controller/Xbox pass was performed.

**Deviations from §5.6, recorded rather than silently taken.**

1. **Track Info shows an identity monogram, not album art.** §5.6 lists "art and identity" among
   the facts to show, but the same paragraph forbids a fetch to fill the screen, and art is the one
   listed fact that is *not* already on a `Track`: a cache-hit `Track` carries a null `ArtUri` by
   design, so painting art here means calling `ResolveArtUriAsync` and potentially a network GET.
   The build satisfies the honest half of the requirement and omits the half that would need a
   request. Resolving this needs a product decision — memory-tier-only art, a disk-tier read, or an
   accepted fetch — and it is queued in ROADMAP rather than settled by the implementer.
2. **The facts list is a focusable `ScrollViewer`.** A fully-specified local track supplies up to
   thirteen facts plus Available copies, which overflows the 250 epx viewport, and the page has no
   other focusable element — so without a tab stop the overflow was unreachable on a controller.
   Reasoned from the fact count, **not** render-measured.

### P4 — lyrics providers and cache

- Complete the playback-resilience/prefetch resource check in §8.4; current-track-only lyrics are
  acceptable until audio has priority.
- Source-native and local-sidecar providers.
- Cache, matching, cancellation, current-track scheduler, overlay preview, and absence state.
- External provider only after terms/privacy gate.
- Browser fallback is excluded from this checkpoint: the current Lyrics contract is paint-only,
  and no separate entry point has been approved.

### P5 — Lyrics rendering — ⚠ retargeted 2026-08-14

- Shared line/word rendering, auto-follow, unsynced scrolling.
- **Renders into the §8.5 overlay, not a destination.** The Lyrics Focus destination this phase
  used to deliver was retired the same day the Karaoke destination it once shared was cut; only
  the rendering work survives, and it has no focus model, no transport of its own, and no back
  handling to build.
- Accessibility, suspend/resume, and track-change testing. Controller testing shrinks to "the
  overlay never steals focus or B" — which is the property that keeps §3 simple.

### P6 — EQ

- Central effect-chain ownership.
- Native-compatible 15-band effect, UI, presets, headroom, persistence, volume popup entry.
- Worst-case audio-format and real-Xbox performance pass.

### ~~P7 — optional microphone hardware spike and monitored Karaoke feasibility~~ — CUT 2026-08-14

This phase no longer exists. It was always optional and always allowed to end in a no-go; Noah
ended it in advance rather than spending the spike. See §1's banner.

### P8 — refinements

- Static/generated scene thumbnails if still valuable.
- Provider/result switching, richer lyric-language selection, and measured prefetch tuning.
- Consider Pro-only vocal isolation, lyric editing, or scoring as separate product proposals.

---

## 15. Verification and acceptance gates

### 15.1 Required for every production phase

1. Pure logic tests pass, including new Player logic tests.
2. UWP Debug x64 builds clean.
3. UWP Release x64 with `UapAppxPackageBuildMode=SideloadOnly` completes .NET Native; log contains
   `Processing application code` and `Generating native code`.
4. Every new source/asset appears in the relevant project file and output package.
5. Real `PrintWindow(hwnd, hdc, 2)` render at 960×540 and at least one non-16:9 host is reviewed.
6. UI Automation/keyboard verifies focus order and one-layer back behavior.
7. Real Xbox controller verifies A/B, direction, Menu, X focus/hold, the X/Y/RT **once to jump AND
   again to activate** rule, repeat suppression, and focus restoration.
8. Subscription/lifecycle check confirms repeated enter/leave does not retain pages or grow memory.
9. `HANDOFF.md` distinguishes build-clean, render-verified, and hardware-verified.
10. `CHANGELOG.md` records shipped behavior and any deviation from this spec.

### 15.2 Single-renderer acceptance

- Exactly one live `SwapChainPanel`, native renderer, audio tap, FFT/analysis path, and frame loop
  exists while Player is active.
- Closing the right panel removes its visual tree; it does not uncover a duplicate render.
- Queue/Lyrics/Web opening does not increase renderer/device/audio-tap instance counts.
- Scene crossfade does not create another swapchain.
- Memory and GPU load return to steady state after transitions and destination changes.

### 15.3 Focus/back acceptance matrix

At minimum automate and hardware-test:

- first direction → Play;
- horizontal traversal across both group boundaries;
- Down from every ribbon control → seek; Up → remembered control — **including with nothing
  playing and with the duration still unknown.** No ribbon control and no `XYFocus` target is
  ever `IsEnabled=false`: UWP will not focus a disabled element and does not skip past it, so
  a disabled target dead-ends traversal rather than degrading it. Unavailable actions dim,
  say so in the status label and accessible name, and refuse on activation (fixed twice,
  2026-08-14: Like, then `SeekSlider`);
- X first short tap vs second short tap vs 500 ms hold; Y and RT first-press focus vs
  already-focused activation; focus moving away between shortcut presses; repeat and release
  suppression;
- LB/RB scene stepping in plain Main;
- normal-state upper focus: Visualizer group → album art, Tools group → Track Info, art ↔ info,
  Down restoring the corresponding remembered ribbon control; compact and hidden states never
  target collapsed elements;
- album art → Album, metadata/context menu → the same Track Info destination, Go to artist → a
  resolvable Artist, and unavailable artist refusal without a focus dead end;
- Add tap vs A hold; compact EQ entry after its DSP lands;
- compact Queue/Lyrics auto-focus and B trigger restoration;
- modal → transient → panel closure priority;
- row context menu then Expanded Queue B behavior;
- WebView history, web-to-lyrics, and final destination exit;
- Fullscreen enters with Hide UI focused; A hides immediately; hidden fullscreen B exits immediately;
- B at plain Main delegates to frame navigation exactly once.

### 15.4 Provider/cache acceptance

- Enhanced OpenSubsonic word cues preserve UTF-8 byte-offset semantics correctly.
- LRC/ELRC BOM, metadata tags, repeated timestamps, offset tag, malformed rows, and unsynced text are
  covered by pure tests.
- Jellyfin/Emby unsupported endpoints fall through without user-visible exceptions.
- Cancellation during track/queue/source change produces no stale lyric swap.
- Corrupt cache entries are quarantined/deleted individually, not treated as app-wide failure.
- Offline playback uses cached/source-local lyrics without network waits.
- Prefetch never delays current or next media source preparation.

### 15.5 Visualizer acceptance

- No-repeat bag and eligibility changes are deterministic under seeded tests.
- Favorites-only with zero favorites warns and uses curated fallback.
- Last enabled scene cannot be disabled.
- Disabling current scene transitions immediately.
- Dynamic detector ignores beats, seeks, startup, pause/resume, and honors dwell in trace tests.
- Crossfade is visually direct A→B, survives rapid requests, and stays within hardware frame/memory
  budget.

### 15.6 EQ/microphone acceptance

- EQ bypass is bit-transparent within the effect's supported numeric tolerance.
- Parameter updates are click-free and allocate nothing in the process callback.
- Visualizer tap and EQ can be toggled independently without losing either effect.
- Microphone work cannot ship from a PC-only test. Real Xbox capture/routing/feedback and cleanup are
  mandatory, and no file or durable audio buffer may be created.

---

## 16. Approved flexibility and remaining design refinement

Behavior above is buildable without another broad requirements pass. The following may be refined
in implementation/mockup review without changing the product contract:

- exact text sizing, spacing, tint strength, and focus animation;
- final Visualizer wand silhouette and sparkle treatment—the 2026-08-12 production render was
  explicitly rejected, so the current code-native composition is reference material, not approved art;
- exact RT trigger-badge contour, provided it reads immediately as RT, stays at Play/Pause's
  top-right corner, remains neutral rather than system-accent colored, and stays visually simpler
  than a literal controller drawing;
- compact panel row count at different title lengths;
- precise Dynamic detector thresholds after trace calibration;
- crossfade downscale/blur only if hardware measurements require it;
- EQ filter Q/smoothing and initial preset names;
- the final Visualizer Config composition and thumbnail treatment;
- whether a destination is a separate Page or a mutually exclusive template, provided §3 holds.

Any change to single-renderer ownership, A/B semantics, X/Y shortcuts, state/back rules, provider
privacy, recording policy, or feature scope requires an explicit product decision and an update to
this document before implementation diverges.
