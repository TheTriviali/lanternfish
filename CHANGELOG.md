# Changelog

Condensed, dated record of what's shipped. See [`HANDOFF.md`](HANDOFF.md) for current
state and what's next; see git history / commit messages for full forensic detail on any
individual bug fix.

## 2026-08-17 — Hide UI moves to RS; the diagnostics panel becomes a plain LS toggle

Noah's call, before going public. Build-clean (Debug + Release `SideloadOnly`, both ILC stages;
75 + 195 portable tests green). Decided as one change because they are the same physical pair.

**Hide UI's hint said `A`, and `A` was never a binding.** A is the generic "activate the focused
element", so the hint advertised a dedicated shortcut that in fact only worked once you had
already walked focus onto that one button — a promise the Player could not keep from anywhere
else. It is now **RS** (right stick click): a real shortcut, reachable from anywhere on the
Player, keeping the right-hand grouping the other Player shortcuts use (RT/X/Y). A still activates
the button when it is focused, like every other control. Keyboard alias **H**.

⚠ **The RS case sits deliberately ABOVE the `UiHidden` branch** in `NowPlayingPage_KeyDown`. That
branch swallows every key except B and A so invisible controls cannot be activated under a hidden
chrome — so RS has to be let through before it, or the press that hides the UI could not bring it
back.

**The visualizer diagnostics panel is now a single LS click**, replacing the four-press LS/RS
sequence. Not a simplification for its own sake: the sequence's own comment justified itself with
*"stick clicks are otherwise unbound, so consuming even a partial sequence cannot disturb
playback"* — a premise that died the moment RS was bound — and `HandleDebugPanelShortcut` returned
`true` for **any** stick click, so leaving RS in the sequence would have made Hide UI *unreachable*
rather than merely conflicting with it. Accidental discovery is answered by the panel **stating its
own exit** ("Hidden feature — LS to hide"), which is a better answer than a handshake nobody
remembers: an accidental overlay with no visible way out is the real failure mode.

`Lanternfish.Player.Logic/Player/PressSequenceRecognizer.cs` lost its only consumer here. It is
portable and unit-tested, so it was **left in place rather than deleted** — flagging it rather
than quietly removing tested code.

⚠ **Unverified:** RS on a real controller (including that it toggles back from the hidden state,
which is the case the ordering above exists for), the RS glyph's rendering, and the panel's new
footer line.

## 2026-08-17 — Four fixes from Noah's first 0.7.0 hardware photos

Build-clean only (Debug + Release `SideloadOnly` with both ILC stages; 75 + 195 portable tests
green). All four came from photographs of a real console, and two were silent-failure bugs of a
kind this repo already has a rule about.

**1. Home showed a dead feature card over its own empty state.** After skipping onboarding, a
Play / Shuffle / "Try something new" card with a `?` placeholder sat above "Add a source to get
started." **The `HasContent` logic was correct and nothing was reading it.** `FeatureCardControl`
sets `DataContext="{Binding FeatureCard}"`, and an element's own bindings resolve against its own
`DataContext` — so the visibility path `{Binding FeatureCard.HasContent}` looked for a
`FeatureCard` property *on* `FeatureCardViewModel`, found nothing, and **failed silently**. A
failed binding doesn't collapse the element; `Visibility` simply keeps its default of `Visible`.
The XAML comment had asserted the card was gated since Phase I — the same
"distrust a comment that asserts a rule is already satisfied" failure as the Phase C `Clear()`
bug. Swept the whole repo for the pattern: this was the only `DataContext="{Binding …}"` in the
app, so the class is closed rather than merely fixed.

**2. Player's LB/RB scene steppers were a box inside a box.** `BumperButtonStyle` draws its own
bumper-shaped `BumperPlate`, and the `GamepadGlyph` inside drew its own outlined 22×13
`ShoulderGlyph` on top of it. Added an **opt-in `ShowPlate` property** to `GamepadGlyph` (default
`true`) that suppresses only the shoulder/trigger form's own border/background, and set it `False`
at the two Player call sites. Opt-in deliberately: every other site in the app puts the glyph on
bare chrome where its plate is what makes it legible, and `HomePlayerDockControl`'s RT badge
comment explicitly forbids fixing contrast by editing this shared control.

**3. Hero shortcut badges enlarged to 27 epx.** Player's X / RT / Y quick-jump glyphs sat at the
glyph's natural size (15 epx face, 22 shoulder) on 80 epx heroes — 19%, unreadable at ten feet.
First taken to 35 epx to match `HomePlayerDockControl`'s 44% proportion; Noah, on hardware, called
that **"a bit too big"**, so they settled at **27** — the midpoint, ~34% of the hero. ⚠ The lesson
worth keeping: the dock's 44% was tuned for a **50 epx** control and is not a target other hosts
must match. A badge has to be legible, and legibility does not scale with its host — copying the
ratio to an 80 epx hero is how it overshot. All three share one width so the heroes read as a set,
and each is `Viewbox`-scaled at the call site rather than by resizing the shared glyph.

**4. Settings toggle focus rings overhung into the scrollbar.** Every focusable `ToggleSwitch`
carries `Margin="0,0,-12,0"` so the visible pill sits flush with the card padding (see App.xaml's
`ToggleSwitchThemeMinWidth` note). The focus rectangle is drawn around the **control's** bounds,
so it inherited that 12 epx overhang and landed past the card edge, under the pane's overlay
scrollbar. All seven now carry `FocusVisualMargin="0,0,12,0"`, which insets the ring by the same
12 without moving the switch. The source-row toggle is `IsTabStop="False"` and needs none.

⚠ **Unverified — every one of these is a visual change with no render:** the three 35 epx badges'
negative margins were **re-guessed, not re-derived**, and need a capture to confirm they sit in
each hero's corner void without clipping (the hosts don't set `CornerRadius`, so they shouldn't —
but that is exactly the assumption `HomePlayerDockControl` got wrong once); the LB/RB plate
removal has not been seen rendered; and the focus-ring inset is arithmetic against a photo, not a
measurement.

## 2026-08-17 — 0.7.0 Alpha: version scheme, Settings → About, public-repo prep

**Build-clean only.** Debug x64 and Release x64 `SideloadOnly` both clean with both ILC stages in
the log; `Lanternfish.Personal.Tests` (75) and `Lanternfish.Player.Logic.Tests` (195) green. **No
render and no hardware pass** — see the unverified list at the end of this entry.

**Version scheme, set by Noah.** `Major.Minor.Build.Revision` = release-level · maturity ·
iteration · always-0. Minor is the maturity gate (`7` alpha, `8` beta, `9` RC, then `1.0.0`);
build increments within a maturity. `Package.appxmanifest` bumped `0.5.1.2` → **`0.7.0.0`** and
remains the single source of truth. Recorded as a locked-decisions row in `CLAUDE.md`.

**`Core/AppInfo.cs` (new)** derives the displayed version *and* the maturity word from
`Package.Current.Id.Version` at runtime rather than a constant, so there is no second copy to
forget; also maps `AnalyticsInfo.VersionInfo.DeviceFamily` to "Xbox"/"PC", falling through to the
raw string rather than guessing.

**Settings → About (new pane, seventh rail entry).** The app displayed its version *nowhere*,
which made the one thing an alpha exists for — a bug report — unanswerable on both of the first
two questions asked. The pane shows version, maturity, and Xbox-vs-PC, plus what to include in a
report and the support address. It deliberately has **no focusable controls**; that's safe only
because the rail is focusable and is how the user arrives, so the page keeps focus and its
`KeyDown` accelerators stay live. The pane's own comment says not to copy the pattern elsewhere.

**Public-repo prep.** `README.md` added at root (there was none). Three claims in the drafted copy
were wrong and were corrected before they could ship: the visualizer was described as **"75+
scenes" when `scenes.json` ships 35** (the 74 came from a pre-cull build-log artifact of the
`%(Filename)` packaging bug, not a scene count); LRCLIB lyrics were listed as planned when R5
shipped 2026-08-16; and an untested Edge-download path was cut rather than shipped as a hedged
feature claim. Also added `SECURITY.md` and `.github/ISSUE_TEMPLATE/` forms that require version,
platform, source kind, and input device.

**Git history squashed to a single initial commit** (Noah's call) ahead of the first public push.
It carried a LAN test-server address and its credentials; those were scrubbed from the working
tree first, since a squash preserves current file contents and would otherwise have carried them
straight into the new root commit. Full pre-squash history is preserved outside the repo as
`../lanternfish-history-pre-squash.bundle` (`git bundle verify` clean). Three stale Codex
worktrees were removed — they were pinning the old objects and defeating `gc`.

⚠ **Unverified, and the checklist for the next hands-on pass:**
- **The About pane has never been rendered.** Its three cards are new static layout, which is
  exactly the class the dev-box render check catches. Specifically unchecked: whether the
  two-column top card's right-aligned "RUNNING ON" block collides with a long version string; the
  wrapped body copy's descenders against `TextBlock` defaults; and total pane height against the
  340 epx content band.
- **The rail now has seven entries** where it had six, inside a `ListView` with `Margin="48,88,0,45"`
  and `VerticalScrollBarVisibility="Disabled"`. At 40 epx plus a 4 epx margin per item that is
  308 epx against roughly 407 available, so it fits by arithmetic — but arithmetic is what the
  grid-tile bugs also passed, and scrolling is disabled, so overflow would silently truncate
  rather than scroll.
- **`AnalyticsInfo` has only ever been read on a dev box**, where it returns `Windows.Desktop`.
  The `Windows.Xbox` branch is reasoned, not observed.
- Version display against a real Store-installed package (the manifest read path is identical, but
  it has not been seen on hardware).

## 2026-08-17 — `VisualizerDesktop` confirmed permanent; docs reconciled

Noah's call: the PC scene preview added 2026-08-16 is **permanent**, and is planned to ship
bundled with a PC debug build of Lanternfish on GitHub (stated difference: keyboard glyphs on by
default). That distribution is **not built** — it's next-session work, and nothing here starts it.

Docs across the repo still said the visualizer harness was retired with dead run instructions,
which after 2026-08-16 was half true and dangerously so. Reconciled in root `CLAUDE.md`
(rewritten section "Visualizer scene source, and the two PC preview tools"),
`Visualizer/Scenes/CLAUDE.md` (banner on the quarantined historical section), and
`docs/shader-authoring-packet.md` (new §0.6). The distinction that had to survive: **the retired
`VisualizerHarness` stays retired and its run instructions remain dead law**, while
`VisualizerDesktop` is a different tool whose instructions are its own — a future session must not
read "there's a preview again" and resurrect the old one's workflow.

Two hazards recorded in all three places rather than discovered again later:

- **`VisualizerDesktop` presents uncapped** (`Present(0, …)`) where the app is vsync-locked. This
  is the configuration that corrupted a previous scene audit — per-frame behaviour (feedback trail
  decay above all) changes character at 1500–2000 fps — so pacing and trail verdicts from it are
  unsound until it is capped. Time-driven motion is unaffected.
- **Runtime `D3DCompile` is legal on PC and forbidden on Xbox**, so a scene rendering in the
  preview is not evidence it builds in the app. A preview render is also *not* `render-verified`
  in this repo's sense.

Also corrected: **the scene cbuffer is now hand-matched across four places, not three** —
`VisualizerDesktop/SceneConstants.cs` is the fourth, and being a separate host it gets no
exact-byte-count check, so drift there renders scrambled values silently. Verified all four agree
today at 20 floats / 80 bytes in identical order.

## 2026-08-16 — R5: lyrics external fallback (LRCLIB), build-clean only

Q-ENRICH's answers (`docs/enrichment-and-scrapers.md` §6) unblocked R5; the implementation packet
that scoped it (`glm-work.md` §4) has been deleted per its own instruction now that its last item
shipped — this entry, ROADMAP's R5 row, and HANDOFF's banner carry what it held.

**What shipped.** LRCLIB (https://lrclib.net, keyless, community-sourced) is now a fourth lyrics
provider plugged into the existing `ILyricsSource`/`LyricsCache`/`LrcParser` seam that already
serves Subsonic-structured, Jellyfin/Emby `LyricDto`, and local-sidecar lyrics — not a new
subsystem, and no persisted-format or `IMusicSource` change:

- `Lanternfish.Player.Logic/Lyrics/LrcLibResponseParser.cs` (new, portable, no network) — parses
  LRCLIB's `/api/get` single-object and `/api/search` array shapes, hand-written with
  `JsonDocument`/`Utf8JsonReader`. Owns the one correctness signal available without a manual
  picker: a candidate whose reported `duration` differs from the track's own by more than ±2s
  (`DurationToleranceSeconds`) is rejected outright; an `instrumental: true` candidate is a clean
  miss regardless of any text field present. Unit-tested in
  `Lanternfish.Player.Logic.Tests/LrcLibResponseParserTests.cs` (11 tests: synced/plain happy
  paths, empty array, instrumental, duration rejection/acceptance, closest-match search-array
  ranking, unknown-local-duration skip, malformed/partial JSON).
- `XboxMusicPlayer/Lyrics/LrcLibLyricsProvider.cs` (new, UWP) — the only file touching
  `HttpClient`. Keyless `GET /api/get`, a required descriptive `User-Agent` (LRCLIB rejects a
  missing/generic one outright, not a soft throttle) pointing at the app's own support inbox
  rather than a developer's personal address, an 8s timeout, a network-reachability short-circuit
  via `NetworkInformation`, and a narrow catch (`HttpRequestException`/`JsonException`/timeout)
  that returns null — a provider failure is a lyric miss, never a playback fault, mirroring
  `LyricsService.LoadCurrentAsync`'s existing shape around a source's own `GetLyricsAsync`.
- **The trigger gate — the one real architecture call this packet made.** The existing scheduler
  (`LyricsService.LoadCurrentAsync`) fires ~5 seconds after every track change regardless of
  whether lyrics are ever viewed; fine for free source-native lookups, but plugging LRCLIB into
  that same schedule would violate Noah's Q-ENRICH answer ("don't fetch pre-emptively, don't hit
  API limits"). Instead, `LyricsService.NotifyLyricsSurfaceVisible()` is a new entry point, called
  from `PlayerViewModel.Dispatch` exactly on the `LyricsVisible` false→true edge, and is a no-op
  unless the source-native lookup already finished and came back negative for the *current* track,
  that track hasn't already been attempted this session, and the Settings toggle is on. A track
  that finishes playing before the overlay is ever opened never triggers an external call at all.
  Reuses the existing `LatestLyricRequestGate`/`CancellationTokenSource` machinery rather than
  adding a second scheduler, so a track change still invalidates an in-flight external attempt the
  same way it already invalidated an in-flight source-native one.
- `XboxMusicPlayer/Core/ExternalLyricsSettings.cs` (new) — one sticky `LocalSettings` bool,
  default **on** per Q-ENRICH, same shape as `QualityBadgeSettings`. Settings → Library gained a
  matching toggle card ("Fetch missing lyrics online") with a one-line disclosure of what gets
  sent (title/artist/album only).
- A one-shot toast on `NowPlayingPage` (`PlayerViewModel.ExternalLyricsFetched` →
  `LyricsService.ExternalLyricsFetched`, reusing the existing `ShowFocusLabel` transient-text
  idiom rather than starting a second toast subsystem) fires only for a genuine fresh LRCLIB
  network hit — deliberately not for a routine source-native hit, and not replayed on a cache hit
  from an earlier fetch this session, to keep it "surprising, worth telling you" rather than noise.
- `docs/privacy-policy.html` — new bullet disclosing the LRCLIB lookup (what's sent, when, and how
  to turn it off), plus an updated short-version summary and "Last updated" date, landed in the
  same change as the network call rather than after.

**Do-not list honored:** no bulk/background enrichment pass over the library, no manual lyric
picker, no `LyricCacheRecordCodec` schema touch (the existing `(SourceId, TrackId, …, providerId,
providerVersion)` key already supports a fourth `providerId` with zero change), no gating on the
existing 5-second timer, no scope creep into local album-identity/art or artist photo/bio
scraping (still unscoped, separate work).

**Verified:** Personal 75/75, Player Logic 195/195 (184 + 11 new), Debug x64, Release x64
`SideloadOnly` with both `Processing application code`/`Generating native code` present in the
log. **Not verified — needs a live LRCLIB round-trip, a controller, and a real library:** actual
match quality and rate-limit behavior against Noah's own library, the toast's render/timing/focus
on hardware, and whether the visibility-gated trigger feels prompt rather than laggy in practice.
None of that is knowable from a dev-box static render.

## 2026-08-16 — Focus-box parity audit: project-wide scan complete, no new fixes

Ran the repeatable procedure from [`docs/focus-box-parity-audit.md`](docs/focus-box-parity-audit.md)
across every `.xaml` file under `XboxMusicPlayer/` (not just `NowPlayingPage`, where the bug class
was first found — see the entry below). Both §3 greps run project-wide; every hit from the
"sized inner panel" grep was cross-referenced by hand against its enclosing element, since the
doc's first grep is line-based and most real `Button` tags in this app span multiple lines.

**No controls were changed.** The only two outcomes were controls confirmed **safe** (either by
the §2 safe list — `RibbonButtonStyle`/`HeroButtonStyle`/`BumperButtonStyle`/`IdentityButtonStyle`
all verified `UseSystemFocusVisuals="False"` with their own hand-drawn, control-sized focus
visual by reading the style definitions, not assumed — or because the candidate shape doesn't
apply: no inner panel with an independently fixed size exists to drift, e.g. plain-string
`Button.Content`, or a `DataTemplate` for a `GridView`/`ListView` item, which is a `SelectorItem`
rather than a `ButtonBase` and outside this bug's scope) and one control that stays **flagged,
unverified**:

- `HideUiButton` (`NowPlayingPage.xaml`) — same risk shape as the already-fixed `BackButton`
  (`UseSystemFocusVisuals="True"`, no explicit `HorizontalContentAlignment`), but the fixed size
  sits on the *Button itself*, not an inner panel one layer down, so Button's own content
  centering may already save it. Left untouched per the doc's bar: not confirmable from XAML
  alone, and this pass does not fix on a guess. Needs a render in both input modes.

Full per-control ledger (every scanned control, not just the exceptions) is in
`docs/focus-box-parity-audit.md`'s findings table.

**Verified:** Personal 75/75, Player Logic 184/184, Debug x64, Release x64 `SideloadOnly` with
both ILC stages. **Not verified at commit time:** `HideUiButton` was still flagged pending a
render — **closed the same day**: Noah checked it directly and confirmed it's fine. Zero
remaining flagged items; the audit is fully closed.

## 2026-08-16 — Two small render-caught fixes: Player's "Go Back" focus box, Tab-as-View conflict

Noah's render of the Visualizer Config screen caught two unrelated bugs at once:

1. **`NowPlayingPage`'s "Go Back" system focus visual was visibly wider than its content**, with
   the Esc glyph and text hugging the left edge. Root cause: the `Button`'s content `Grid` had a
   hand-tuned `Width="102"` that was never actually kept equal to the real content width —
   `GamepadGlyph` sizes ITSELF per input mode (a fixed circle in gamepad mode, a dynamic keycap
   width in keyboard mode), so a separate fixed number one level up can only be right for
   whichever mode it happened to be tuned against, and here it wasn't right for either. Fixed by
   dropping the fixed `Width` and letting the `Grid` auto-size to its `StackPanel` content — the
   system focus visual then hugs the button's real rendered bounds in every input mode, with
   nothing left to keep in sync.
2. **Keyboard `Tab` was mapped as the alternate for the View/"jump to Player" action** in
   `GamepadKeyboardMap` (the app-wide keyboard-fallback map every page's `KeyDown` switches
   through) — but Tab is XAML's own forward-focus-navigation key, driven by a separate engine from
   the one that respects a page's `e.Handled = true`, so it competed with normal focus movement
   instead of cleanly replacing it (caught by Noah, not from a render). Remapped to **`V`** (a real
   mnemonic for View, unclaimed elsewhere in the map) — single source of truth, so every page's
   hint bar and every `GamepadGlyph Button="View"` picks up the new label automatically.

**Verified:** Debug x64, Release x64 `SideloadOnly` with both ILC stages. **Not verified:**
unrendered/untested on a keyboard — the Tab conflict itself was reasoned from how UWP's focus
engine handles Tab vs. routed KeyDown, not confirmed against previous broken behavior on this
build.

A repeatable audit method for the focus-box class of bug (a `UseSystemFocusVisuals="True"`
control whose declared/hardcoded content size drifts from its actual content) is recorded in
ROADMAP's LATER table — see "Focus-box parity audit."

## 2026-08-16 — Artist page: second render-feedback round (build-clean only)

Noah's second look at the Artist page (his first, R1/R3/R4, was "approved in substance") found
four things:

1. **The bio panel read as loose and cramped** against the far-right edge, with a big empty gap
   between it and the header buttons. Given its own card treatment (`TvCardBgBrush`, rounded,
   padded) matching a new card wrapping the whole subcategory-tabs/sort/album-grid region below
   it; its column widened 300 → 420 epx, which moves its left edge left automatically (it's the
   last column, so growing it shrinks the flexible middle column instead); and vertically
   centered in the 120 epx hero row instead of pinned to the top, matching the art column's own
   treatment. "View the whole bio" is answered by the new **Artist Info** button below rather
   than a second inline control — one wasn't added here because the panel is deliberately
   non-focusable/non-interactive (its own long-standing comment explains why), and an inline
   link would need exactly the focus stop that comment says to avoid.
2. **New Artist Info page** (`ArtistInfoPage.xaml`, `ArtistInfoRequest`) — art, name, genres, and
   the FULL biography (scrollable, not `MaxLines`-capped), reached via a new header button.
   Reuses the already-decoded `ArtBitmap`/`ArtistPhoto` bitmaps `ArtistAlbumsViewModel` loaded
   for the hero slot rather than re-fetching — see the request class's own header. Same read-
   only-Frame-destination shape `TrackInfoPage` established: one focusable `ScrollViewer` as the
   page's only tab stop, `View` jumps to Player, `B` is the ordinary `Frame.GoBack` (no
   `IBackHandler` needed — this page has no modal overlay of its own).
3. **"Play" renamed "Play All"**, not split into two buttons. Noah's own framing floated "maybe
   we should have both" as an open question; asked directly, he chose the simpler answer —
   relabel what already exists (queues every album in the current sort order, starting track 1 of
   the first) rather than add a "resume the existing queue" concept that doesn't exist anywhere
   else in the app and would raise the identical question on Album/Playlist. See ROADMAP's
   decision log.
4. **X retired as "play the whole artist"** (redundant with the new Play All button) and
   **repurposed as "play the highlighted album"** on the Albums subcategory — mirroring
   `BrowsePage.PlayFocusedAlbumNow`/`PlayAlbumNow` exactly, the "dedicated control to play album
   when an album is highlighted" Noah asked for. Scoped to Albums only (no album tile exists on
   Tracks); the hint bar's `X` label swaps with the subcategory, same as `PrimaryActionHint`/
   `MenuHint` already do. **Default focus now lands on Play All** instead of the album grid on
   page load (falls back to the grid if the button somehow isn't focusable yet — CLAUDE.md's
   "always check what `Focus()` returned").

**Verified:** Personal 75/75, Debug x64, Release x64 `SideloadOnly` with both ILC stages.
**Not verified — unrendered:** every visual change above (card spacing/centering, the widened
bio column, the three-button header's focus chain, the Artist Info page's layout and scroll
behavior) and every controller change (X's new per-album meaning, default focus landing on Play
All, the hint bar's per-subcategory `X` label swap). This round did not touch R3/R4's still-open
live-server verification.

## 2026-08-16 — R7: bounded lazy queue preload (build-clean only)

`PlaybackEngine.SetQueueAsync` used to `await TryBuildItemAsync` sequentially for every entry
before returning — on a real library, a Songs "play all" was a ~1 minute apparent freeze (Noah
measured it). Noah explicitly asked for bounded lazy preload built properly rather than a cap,
a "queue only the clicked track" shortcut, or a progress spinner.

**Shape:** the whole queue still lands in `_playbackList.Items` up front — nothing is capped,
nothing is added later on a timer/scroll trigger. Only the entry at `startIndex` is resolved
eagerly (so playback starts immediately and a fully-dead queue still reports an error
synchronously); every other entry gets a `Windows.Media.Core.MediaBinder`-backed
`MediaPlaybackItem`, whose real `StorageFile`/`Uri` is resolved lazily in a `Binding` event the
platform raises only when it actually needs that item (its own gapless look-ahead). This is the
lead flagged in `glm-work.md`/`ROADMAP.md`'s R7 packet as worth trying first, because — if it
works — it collapses the whole "app-owned shuffle/repeat/lockstep" redesign the packet's
invariants warned about: since every item is really in the list from the start, `Shuffle`
(`MediaPlaybackList.ShuffleEnabled`) and `Repeat.All` (`AutoRepeatEnabled`) still see the real,
full queue; the `_playbackList.Items[i]` ↔ `_queueTracks[i]` ↔ `_queueCandidates[i]` lockstep and
every public index (`JumpTo`/`RemoveAt`/`Move`/`CandidatesAt`/`CurrentIndex`/`Queue`) are
unchanged; and failover naturally moves from build time to play time by living inside the
`Binding` handler instead of `TryBuildItemAsync`.

**One real API surprise mid-implementation:** `MediaBindingEventArgs` has no `SetMediaSource` —
only `SetStorageFile`/`SetStream`/`SetStreamReference`/`SetUri`/`SetAdaptiveMediaSource`
(confirmed by reflecting the real projected type, not docs). The lazy path therefore resolves
down to a `StorageFile`-or-`Uri` pair (`TryResolveBindingTargetAsync`), one level earlier than
the eager path's `MediaSource` (`TryResolveMediaSourceAsync`) — both share the same
`ResolveStreamUriForReferenceAsync` candidate-walk underneath.

`InsertTracksAsync` (Add to queue / Play next) is **unchanged** — still eager, out of scope for
the reported stall, left alone to keep the diff minimal.

**Verified:** Personal 75/75, Player Logic 184/184 (unchanged — no portable logic touched),
Debug x64, Release x64 `SideloadOnly` with both ILC stages (`Processing application code` /
`Generating native code` both present).

**Explicitly NOT verified — needs ears, a controller, and a real library, per this project's
build-clean/render-verified/hardware-verified distinction:**
- Whether `MediaFailed` actually fires for an item whose `Binding` handler completed its
  deferral without calling `SetStorageFile`/`SetUri` (the total-candidate-failure branch) — if
  it doesn't, a fully-dead lazy entry could stall silently instead of skipping.
- Whether `Binding` fires early enough for the platform's own look-ahead to stay gapless.
- Whether the visualizer tap still negotiates against a binder-created source
  (`NegotiationCount` — the tap's registration-before-first-item ordering is unchanged, but the
  *item* it's negotiating against is a new kind of object).
- Whether SMTC metadata still populates correctly for a still-unresolved item.
- Shuffle reaching tracks the old code would have needed a load window for, and Repeat All
  wrapping the whole queue, under real playback.
- The actual promptness of "A on a Songs row against a full library" — build-clean proves the
  loop no longer awaits per-track resolution before returning, not that the perceived stall is
  gone.

Re-opens ROADMAP's D1 (queue panel hands-on pass) and part of D2 (gapless/shuffle/repeat under
real playback) — see HANDOFF's banner.

## 2026-08-16 — CRASH FIX: now-playing highlight raised `PropertyChanged` off the UI thread

Noah hit a hard process-killing exception on a real render, with a debugger stack:
`System.Exception: The application called an interface that was marshalled for a different
thread` (`RPC_E_WRONG_THREAD`, `0x8001010E`), thrown from
`SearchTrackRowViewModel.IsPlaying.set` ← `LibraryViewModel.ApplyNowPlayingToSongs`.

**Root cause.** `PlaybackEngine.CurrentTrackChanged` is raised from
`MediaPlaybackList.CurrentItemChanged`, a WinRT callback the platform delivers on a
**media-pipeline thread**. R2's now-playing-highlight feature (shipped earlier the same day)
subscribed to it and set an `[ObservableProperty]` directly from the handler. That raises
`PropertyChanged`, and under .NET Native `PropertyChangedEventArgs` is a projected WinRT type
with a thread-affine factory — so *constructing the event args* throws, out of an event handler,
with nothing above it to catch. The failure is in the **notification**, not the assignment.

**Scope was wider than the report.** This was not specific to the "ghost" track Noah pressed, and
not a playback failure at all: it fired on the **first track change after opening the tab,
whether or not the track played correctly**. Both view-models that the highlight feature touched
had it — `LibraryViewModel` (Songs) and `AlbumViewModel` (Album view) — the second simply hadn't
been pressed yet. Fixed together.

**Why it survived review:** every *other* subscriber to this same event already marshalled —
`HomePlayerDockControl` and `PlayerViewModel` via `RunOnUi`, `HomeViewModel` via `QueueRebuild`'s
dispatcher hop — and in both broken cases the same method is *also* called from a genuine
UI-thread path (`ApplySongsProgress`, `LoadTracksAsync`), so the direct call looks obviously
correct at one call site while being fatal at the other. Both handlers now hop through
`CoreDispatcher.RunAsync` and re-check a `_disposed` flag inside the callback;
`AlbumViewModel` gained that flag and a dispatcher for the purpose. CLAUDE.md gained a
convention entry for the whole class of bug.

**Verified:** Personal 75/75, Player Logic 184/184, Debug x64, Release x64 `SideloadOnly` with
both ILC stages. **Not verified:** the crash repro has not been re-run by the agent — Noah's
hands-on pass is what confirms it gone.

## 2026-08-16 — Home render feedback round two: feature-card centering, RT badge rebuilt

Both from Noah's own F5 pass.

- **Feature card text/buttons centered horizontally.** His original *"the info is biased to the
  left"* was read by the previous session as a **vertical** top-anchoring complaint and only
  `VerticalAlignment` was changed; his follow-up clarified he meant the block should move right
  and each line should center rather than sit ragged-left. Both now done (`TextAlignment="Center"`
  on all three text rows, an explicit `HorizontalAlignment="Center"` on the button row — a
  horizontal `StackPanel` lays out from its own left edge regardless of the parent's alignment,
  so centering the text alone would have left Play/Shuffle hanging left — and margin 30 → 60).
  ⚠ Deliberately **not** true-centered across the full column: the right-anchored top-right slot
  has no width cap, and Title is ellipsis-trimmed at a fixed 430 because real album titles fill
  the box, so true-center math would make collision the common case, not an edge case.
- **The dock's RT badge was clipped and near-invisible; rebuilt.** Noah: *"faintly visible but
  malformed and not appearing on top."* It had been placed inside `PlayPauseButton`, copied from
  Player's 80 epx `PlayButton`. Three problems, only the last shared with Player: the dock button
  carries `CornerRadius="25"` and a Border/ContentPresenter **with** a corner radius clips its
  children, so the badge's negative-margin overhang was cut and the radius curved through the
  remainder ("malformed"); `GamepadGlyph`'s trigger form is near-white on a 14%-alpha plate drawn
  for dark chrome and disappears on a saturated green fill ("faint"); and 22 epx of badge on a
  50 epx control is 44% of its width vs 27% on Player's. It is now a **sibling** of the button
  inside the wrapper `Grid` (Grids don't clip; declared after the Button so it also wins z-order),
  sitting in the circle's top-right corner void over dark dock glass, with its own backing plate.
  `GamepadGlyph` itself was deliberately not touched — it is shared by every LB/RB/LT/RT hint in
  the app and is already correct on dark surfaces.

**Verified:** Debug x64 and Release x64 `SideloadOnly` clean, both ILC stages; Personal 75/75,
Player Logic 184/184. **Not verified:** both are unrendered — they are responses to feedback on a
render, not themselves re-rendered.

## 2026-08-16 — R6: ArtistPage's sort-mode `Clear()` focus bug, fixed

`ArtistAlbumsViewModel.ApplySortMode` called `Albums.Clear()` on the bound `GridView` collection
directly under a comment claiming it "reconciled in place" — it did not. `Clear()` raises a
`Reset`, which drops every `GridView` container and any gamepad focus riding on one; the comment
asserted the CLAUDE.md bound-collection rule was honoured when the code right below it violated
it, exactly the "distrust a comment that asserts a rule doesn't apply here" failure mode CLAUDE.md
already documents. Found 2026-08-16 while writing R1's packet, logged as ROADMAP's R6.

Fixed by routing through `AlbumTileReconciler.Reconcile` — the same Remove/Insert/Move-only
algorithm `LibraryViewModel.ReconcileAlbums` uses for `BrowsePage`'s Albums grid, extracted from
that class specifically so `ArtistPage` could share it instead of a second hand-rolled copy (its
own header said so; it just hadn't been wired up here yet). A sort-mode switch never changes which
albums are present, only their order, so in practice this is Move-only and every tile — and its
already-loaded art bitmap — survives untouched, which also makes the old manual
`tile.ReleaseArt()` loop before `Clear()` unnecessary. The comment is corrected to describe what
the code now actually does.

**Also checked per this row's own instruction:** `BrowsePage`'s Albums grid, which uses the same
`AlbumSortMode` combo. It was already correct — `LibraryViewModel.OnSortModeChanged` → `Rebuild()`
→ `ReconcileAlbums`, never `Clear()` — so no change was needed there.

**Verified:** Personal 75/75, Player Logic 184/184, Debug x64, and Release x64 `SideloadOnly`
(both `Processing application code` and `Generating native code` in the ILC log) all pass.
**Not verified:** unrendered — a sort-mode switch on ArtistPage has not been pressed on a
controller since this fix; see ROADMAP's D9 for the rest of R2/Artist-adjacent hardware debt.

## 2026-08-16 — RT-on-Home correction: the dock's Play button, not the hero card's

Noah's original ask ("add RT behavior matching RT's actions on Player's Play button to Home's
Play button - plus the glyph") was implemented against the wrong button - the hero
`FeatureCardControl`'s own Play button. His correction: *"for the RT I meant the big play button
on the bottom of the screen of Home not the play button in our widget."* That's
`HomePlayerDockControl`'s `PlayPauseButton`, the 50 epx round transport control in the bottom dock.

Reverted `HomePage.xaml.cs`'s `GamepadRightTrigger` case back to its original, ALREADY-correct
form - `ApplyShortcut(..., HomePlayerDock.PlayShortcutTarget, HomePlayerDock.ActivatePlayShortcut)`
- which is itself "RT's actions on Player's Play button": the same `ApplyShortcut`/
`ShortcutActivationDecider` jump-or-activate mechanism Player's own RT case uses on its
`PlayButton`. The only thing genuinely missing was the glyph, which now lives on
`HomePlayerDockControl.xaml`'s `PlayPauseButton` (same overlay position/control Player's 80×80
`PlayButton` carries, scaled to this button's 50 epx). Removed from `FeatureCardControl.xaml`.

**Verified:** Debug x64 and Release x64 `SideloadOnly` clean (both ILC stages in the log), Personal
75/75, Player Logic 184/184. **Not verified:** unrendered - the dock's RT glyph has not been seen,
and RT's behavior on Home was never actually pressed to begin with (it predates this session).

## 2026-08-16 — Home's shelf filler mechanism retired (Noah's follow-up)

Same-session follow-up to the entry directly below. After seeing the `ShelfWrapPanel` full-width
fix land, Noah clarified what he'd actually wanted: *"kinda just wanted From your library to
extend across the whole field horizontally until Recently Played enters the picture."* That's a
layout answer, and `ShelfWrapPanel` already gives it — so the DATA-borrowing half of the
2026-08-15 filler decision (promoting up to two disabled-by-default shelf kinds to fill a thin
Recently played's gap) is retired and deleted, not left disabled: `HomeViewModel`'s
`FillerPriority`/`MaxFillerShelves`/`_fillerSuppressed`/`SuppressFiller`, `ShelfViewModel.IsFiller`,
and `HomePage.HideShelfAsync`'s filler-vs-persist branch are all gone. `HomeViewModel.Rebuild` now
shows exactly the shelves whose `ShelfPreference` is `Enabled` — nothing borrowed. CLAUDE.md's
locked-decisions section updated in the same change so the doc and the build don't disagree.

**Confirmed working before this change landed:** filler promotion itself — Noah, after three real
plays: *"now that ive played 3 things recently played is appearing which is cool."* This isn't a
bug fix; it's removing a mechanism that worked but wasn't what was wanted, in favor of a simpler
one that already existed.

**Still open, unchanged:** a genuinely empty-history library (no plays, no likes, no playlists) has
no shelf to promote and no mechanism to reach for anymore — Home will look sparse in that specific
case. Noah's own words, same session: *"still havent fully addressed the case where we dont have
anything recently played and still want the home screen to look full."* Explicitly left open as a
product question, not guessed at.

**Verified:** Debug x64 and Release x64 `SideloadOnly` clean (both ILC stages in the log), Personal
75/75, Player Logic 184/184. **Not verified:** unrendered, like everything else in today's
render-feedback round — see HANDOFF.md.

## 2026-08-16 — first real render/hardware feedback on Songs, plus Home follow-ups (build-clean only)

Noah's first hands-on pass against a real library (his own screenshots, a real dev-box/PC
window, and a confirmed real Quick Connect run) surfaced a real regression, three scoped Songs
requests, a genuine cross-cutting gap, and two Home issues. In order:

- **Quick Connect: verified end to end.** Noah: *"Quick connect can be recorded as tested
  working."* ROADMAP's D6 moved out of standing verification debt.
- **Jump bar regression, fixed.** `LibraryViewModel.Rebuild()` kicked off the async
  `LoadSongsAsync` and called `RebuildJumpBar()` in the same breath, so the rail was always built
  against the STALE (empty) `DisplayedSongs` - nothing re-triggered it once the load actually
  finished, which is why the rail only ever appeared after navigating away and back (that
  re-entry's own `Rebuild()` call happened to run against already-populated data). `LoadSongsAsync`
  and its new progress callback (below) now call `RebuildJumpBar()` themselves once real content
  lands.
- **Songs loading is now incremental, with a toast instead of a blocking spinner.** Noah: *"I'd
  prefer if songs appeared as they loaded and a smaller toast-style element let the user know the
  status."* `MusicLibrary.LoadAllSongsAsync` streams throttled (~1s), already-sorted progress
  publishes instead of one result at the end - same cadence/"bool not a sentinel" discipline as
  the album crawl's own `PublishPageAsync`. `LibraryViewModel` reconciles `DisplayedSongs` on each
  publish (never `Clear()`) and the status text now shares `StatusRowControl`'s existing crawl-
  progress zone (`CombinedStatusText`) rather than a second floating element - this file's own
  header already documents two prior bugs from exactly that pattern. The old centered
  `ProgressRing` overlay is gone.
- **Tab order changed** to Artists, Albums, Songs, Liked Songs, Playlists (Songs moved one slot
  right of its original E2 placement).
- **LT/RT now cycle Browse's subcategories directly**, usable from anywhere on the page. Noah:
  *"with 5 subtabs and dense info below it could take a while to swap through raw dpad nav."*
  `GamepadGlyph`/`InputHint` gained a `LeftTrigger` glyph (only `RightTrigger` existed before,
  even though Home's own LT-for-Settings shortcut had shipped a session earlier with no on-screen
  hint anywhere). ⚠ Flagged in-code as an implementer's judgment call, not a re-derivation of a
  locked decision - LT/RT were unclaimed on Browse, and pairing them with the shipped LB/RB
  jump-bar pair mirrors Home's own LT/RT (Settings/Play) pairing.
- **X removed from the Songs subcategory.** Noah: *"Having the X play control in here isn't even
  really necessary because all you have to do is hit A when it's selected anyways."* True for
  Songs and Liked Songs (both flat row lists where X's "play from here" is byte-for-byte what A
  already does) but NOT for Albums/Artists (X plays immediately, A opens - genuinely different
  actions), so only the Songs branch was deleted, not the whole X-on-a-row-list pattern.
- **Now-playing highlight, added to Songs and Album view.** Noah: *"no highlight or feedback for
  what song is playing."* `SearchTrackRowViewModel` and `TrackRowViewModel` are both observable
  now with an `IsPlaying` bool, set from a `PlaybackEngine.CurrentTrackChanged` subscription
  (`LibraryViewModel` for Songs, `AlbumViewModel` for Album - both unsubscribe in `Dispose`, per
  CLAUDE.md's app-lifetime-singleton rule). Rendered via the SAME `BoolToAccentOrInkBrushConverter`
  the Now Playing queue panel already uses for its own current-row highlight, so Search's Songs
  section and (once wired) Liked Songs/Playlists inherit the same visual for free through the
  shared `PersonalTrackRowTemplate` - not wired for those two yet, deliberately out of scope here.
- **Home's hero card text is vertically centered**, not top-pinned, so it reads balanced against
  the full-height art tile beside it (Noah: *"the info ... is biased to the left"* - read as the
  same top-anchoring imbalance, not a separate horizontal ask; horizontal position is unchanged,
  per the file's own documented eye-tracking reasoning for the fixed 430 epx text width).
- **RT now activates Home's hero Play button directly when it owns focus** (which it does by
  default - it's Home's first-focus target), instead of always jumping away to the dock's
  Play/Pause toggle first. Noah: *"add RT behavior matching RT's actions on Player's Play button
  to Home's Play button - plus the glyph."* The glyph is the same overlay Player's own 80×80
  `PlayButton` already carries, scaled to the hero's 30 epx pill.
- **`ShelfWrapPanel` no longer strands a lone visible shelf in a half-width column.** Noah: *"From
  your library is only taking up half the screen and there's nothing where Recently played used to
  be."* The panel always measured/arranged every child at the fixed half-column width regardless
  of how many were actually visible; a row with exactly one visible shelf (Recently played hidden
  below its 3-tile floor, nothing eligible to promote as filler) now spans the full row width
  instead. Pure layout fix - does not touch which shelves show or when filler promotes.
  **⚠ Explicitly does NOT address the deeper case Noah flagged in the same round**: *"still havent
  fully addressed the case where we dont have anything recently played and still want the home
  screen to look full."* Filler promotion is confirmed working (Noah, same session, after three
  real plays: *"recently played is appearing which is cool"*) - what's still open is a genuinely
  empty-history library where nothing exists to promote at all. That's a product question (what
  else could fill the space), not a bug this pass fixes.

**Verified:** Debug x64 and Release x64 `SideloadOnly` clean (both ILC stages in the log), Personal
75/75, Player Logic 184/184. **Not verified:** none of this has been rendered or run on a
controller since these changes - see HANDOFF.md's top banner for the itemized list.

## 2026-08-16 — R2's remainder ships: All Songs is a real Browse subcategory (build-clean only)

Completes the packet the previous R2 entry below left explicitly unbuilt. All three pieces
`glm-work.md`'s R2 packet called for, in order:

- **`LocalFileSource.GetSongsAsync`** (`ISongEnumerationSource`'s fast path) — sorts the
  already-built in-memory index by Title (`OrdinalIgnoreCase`) then Id (`Ordinal`), no extra I/O.
- **`MusicLibrary.GetSongsAsync`** — the correctness path, and the one that actually matters per
  `ISongEnumerationSource`'s own header: walks the merged `Albums` list and resolves each album's
  tracks through the existing `ResolveTracksAsync`/`TrackListCache` path, the same aggregation
  `ArtistAlbumsViewModel.LoadTracksAsync` already does for one artist, reused here for the whole
  library. **Deliberately does not dispatch to `ISongEnumerationSource` anywhere** — combining
  per-source fast-path results into one globally-sorted, cross-source-deduped list is a real
  design question the packet didn't ask this pass to answer, so every source (Subsonic included)
  is served by the same walk-the-album-index path today. The built list is cached and invalidated
  from `ApplyMerged` (a generation counter discards a build that was superseded by an invalidation
  while it was still in flight, so a slow build can't resurrect stale data after a crawl publish).
  Explicitly **not incremental** in the sense `docs/large-library-scalability-investigation.md`
  flags as unsolved — the first call after an invalidation resolves every album's tracks, not just
  the page asked for; offset/limit only slice the already-built list.
- **The Songs subcategory UI** — `BrowseCategory` gained `Songs` (inserted after `Artists`, per
  that enum's own header comment written in anticipation of this); `BrowseStateSettings` — which
  already stored the category by *name* specifically to survive this insertion — gained the
  missing `"Songs"` case in its round-trip switch (found while implementing, not part of the
  original packet: without it a persisted `"Songs"` value would have silently fallen through to
  the `Albums` default). Rows reuse `SearchTrackRowViewModel` and Search's own
  `PersonalTrackRowTemplate` rather than a fourth near-identical row type/template. Full
  A/X/Menu parity with Liked Songs and Search's song rows: A/X play from that row through the
  rest of Songs, the context menu's own Play now plays just that one track (same distinction
  Search already draws), Play next/Add to queue/Like/Add to playlist/Go to album/Go to
  artist/Track information all wired through the existing `TrackVerbMenuBuilder`. Reconciled
  in place (`Move`/`Insert`/`Remove`), never `Clear()`'d, since a crawl publish can trigger a
  background refresh while Songs is the active tab. Songs also gets the Title-sorted jump bar
  for free (`RebuildJumpBar`'s existing per-category switch, one added case).

**Verified:** Debug x64 and Release x64 `SideloadOnly` (both ILC stages in the log), Personal
75/75, Player Logic 184/184. **Not verified — nothing here has been rendered or run against a
real server or a controller.** See `HANDOFF.md`'s top banner for the itemized list.

## 2026-08-16 — R2/R3: the All Songs and artist-identity contract decision, and the Artist page gets real artist info

Noah: *"can we also pull more artist info from sources to show in the top right maybe? it would
also be really great if we could get an artist photo — i know this means building scraper support."*

**It did not mean building scraper support.** All three server families already serve artist images
and biographies; what the app lacked was any **artist entity at all** — `ArtistSummary` synthesises
artists by grouping the album index on the `Album.Artist` *string*, which is why the Artist page's
hero image was the first album's cover. Only local/USB genuinely needs an external provider, which
narrows R5's scraper to the case Noah actually cares about.

**The contract decision (R2 + R3 together, because they look like one question and are not):**
`IMusicSource` did **not** change. Both got optional capability interfaces, for opposite reasons —
the full reasoning is in each interface's own header and in CLAUDE.md.

- **`IArtistInfoSource`** — a genuine *absence*: `LocalFileSource` has no artist entity and never
  will. Same shape as `IVolumeAwareSource`. Keyed on the artist's **name**, not an id, because
  taking an id would force artist ids into the persisted `LibraryIndex` to serve a decorative panel.
- **`ISongEnumerationSource`** — a genuine *performance* difference, not an absence. Every source
  has songs; Subsonic just has no sorted all-songs endpoint. So **All Songs is a `MusicLibrary`
  browse-layer projection** and this interface is only a fast path. Capability-gating the *feature*
  would have left Subsonic users' All Songs tab empty — a headline feature silently absent because
  of a detail of their server's API.

**Built:**
- `ArtistInfo` (new, non-persisted, deliberately the *intersection* of what the three families
  return: biography, image, genres, similar-artist names, and a MusicBrainz id carried purely as a
  bridge to R5's matching).
- `IArtistInfoSource` on `MediaBrowserSourceBase` (one implementation, both Jellyfin and Emby) via
  `MusicArtist` items, and on `SubsonicSource` via `search3` → `getArtistInfo2`. Both filter a fuzzy
  server search back down to an **exact case-insensitive name hit** — "Tool" must not resolve to
  "Toolshed" and inherit another artist's biography.
- `MusicLibrary.GetArtistInfoAsync` — priority-ordered fan-in over the artist's *own* sources,
  first useful answer wins, sequential rather than a fan-out because the first good answer ends the
  work. Fails soft in every direction: a source without the capability is skipped, a source that
  throws is skipped, nobody-knew-anything is null.
- **Artist page (R4):** biography + genres in the previously-empty top-right, collapsed entirely
  when no source has anything (an empty labelled box reads as broken; no box reads as "no blurb").
  A real artist photo now layers over the hero album cover — monogram → cover → photo, last wins,
  so a local-only artist is pixel-identical to before. The photo caches under a synthetic
  `artist:{key}` item id, never the resolved URI, because Subsonic's image URLs are third-party and
  the MediaBrowser ones embed an `api_key`.
- `ISongEnumerationSource` + the MediaBrowser implementation (one sorted paged `Items` query).

**Not built, and named so it isn't mistaken for done:** `LocalFileSource`'s song-enumeration fast
path, `MusicLibrary`'s All Songs fallback projection, and the Songs subcategory UI. R2 is a decided
contract with one implementation, not a shipped feature.

**Verified:** Debug x64, Release x64 `SideloadOnly` with both ILC stages, Personal 75/75, Player
Logic 184/184. **Not verified:** anything visual — the info panel and artist photo are
**unrendered**, and no server call was made against a real Jellyfin, Emby, or Subsonic instance, so
every parse path here is reasoned from the APIs' documented shapes rather than observed.

## 2026-08-16 — R1: the Artist page gets the blurred album-art ambient bed

Noah, on his own Artist-page render: *"black background is too simple, we should do blur."*
`ArtistPage` now hosts the same `AmbientArtBedControl` Home established (Phase I), as the **first
child** of the 960×540 grid so it paints under everything — same placement rule as Home's own bed.

- **New `ArtistAlbumsViewModel.HeroAlbum`** — the first alphabetical album, decided once in the
  constructor, and `LoadArtAsync` now reads it. The page feeds `AmbientBed.SetAlbum(HeroAlbum)`
  synchronously on navigation. One derivation, so the bed and the hero thumbnail can never show
  different albums; the control does its own 24 px art fetch at its own cap by design, so no
  second art-resolution path was added.
- **An artist with no albums gets no bed** (`HeroAlbum == null` → `SetAlbum(null)` clears), and a
  hero album with no `ArtUri` clears inside the control — the same path Home already exercises.
- **Verified:** Debug x64 and Release x64 `SideloadOnly` (both ILC stages in the log), Personal
  75/75, Player Logic 184/184, and a **measured dev-box render on a deliberately non-16:9 window**
  (1100×780): letterbox bars exactly flat `#07100C` (no overscale bleed — the control's own
  historical bug, invisible on 16:9), bed lit and hue-consistent with the hero art (the measured
  colour delta matches the 0.55-opacity + `#BF07100C` scrim composite arithmetic), and the bottom
  scrim's gradient profile is smooth over the lit bed with no hard band — **stops left unchanged**,
  the same 168 epx / 0.36-offset tuning Home already ships over its bed.
- **Not verified:** the no-art-artist bed-absent path (reasoned only, not rendered), and the
  ten-feet aesthetic read of bed strength vs. scrim — Noah's eye.

## 2026-08-16 — The EQ workshop gets a wide two-column layout, and stops needing a scrollbar

Noah on the first Player render: *"I'm not really happy with the spacing/layout, maybe you can
recenter things, expand the card and make it so the toggles are on the right and eq controls on the
left so scrollability isn't required?"*

**`EqualizerControl` now has two layouts, chosen by a new `WideLayout` property.** The Player modal
sets it (card 700 → **880 epx**); Settings does not. This is a **width capability, not a
preference**: the two-column form needs ~854 epx of interior and Settings' pane is 638, where it
would overflow horizontally and clip band labels. The narrow form stacks the same two panels and
scrolls, which that host already did.

- **Wide:** bands on the left, everything that trims the output — preamp, balance, night mode, mono
  — in a 300 epx column on the right, under an `OUTPUT` heading. The card's height becomes
  `max(left, right)` instead of their sum, which is the whole point: stacked, the same controls came
  to ~577 epx against a 540 epx canvas.
- **Band columns are star-width with a 34 epx floor** (were fixed 34), so the strip fills its column
  in either host instead of hugging the left edge of the wider one.
- **The actions row is declared once and re-parented.** Its correct position in the narrow layout is
  last, below both stacked panels; in the wide layout `ApplyAdvancedLayout()` moves it into the left
  column, which was otherwise ~150 epx of dead space under the shorter band strip. Reclaiming that
  is what finally brought the card under the height cap — trimming alone did not.
- **Band sliders 128 → 110 epx** (`BandSliderHeight`, with `BandStrip.Height` 168 → 132 to match).
  Chosen over pushing the card out to the canvas edge: a control at the frame edge is a real
  overscan risk on a TV, not just an optical one.
- Descriptions in the right column are shorter than the one-column originals — at 300 epx the old
  copy wrapped to four lines and gave back everything the pairing saved.

**The scroller stays as a safety net**, not as the layout. It should never scroll now; if it starts
to, something grew. A `MaxHeight` *without* a scroller reintroduces the clipped-card bug exactly.

Took four render cycles to land — each one measured, not reasoned. Both hosts re-rendered; the
narrow Settings layout is unregressed. Player Logic 184/184, Personal 75/75, Debug x64, Release x64
`SideloadOnly` with both .NET Native stages.

## 2026-08-16 — Q-EQVOL answered: the EQ takes the Player ribbon's Volume slot, and absorbs volume

Noah, asked where master volume goes if EQ takes the slot: *"we don't even need master volume…
although now that i think about it a master gain on the eq also being available would be fine so i
guess theres our answer."* So the ribbon's Volume button became the **EQ button**, and master
volume became a row inside the workshop that button opens — a superset of what the slot used to do.

- **`PlayerTransient.Volume` and `PlayerFocusTarget.Volume` were deleted, not orphaned**, same rule
  Karaoke set: a state nothing can enter is still a state the reducer has to reason about.
  `PlayerModal.Equalizer` went the other way — it had sat unreachable since the A8 work added it in
  anticipation, and is now actually entered. `PlayerFocusTarget.Equalizer` replaces the deleted
  member. The reducer test that used Volume as an arbitrary transient now uses AddPlaylist.
- **⚠ The volume row drives `MediaPlayer.Volume`, not a gain stage in `EqProcessor`,** and that is
  load-bearing rather than convenient. A DSP master gain breaks two things at once: spec §15.6's
  bypass bit-transparency depends on a bypassed EQ being a raw buffer copy with *no* gain stage, so
  a DSP gain either ends that or makes volume dead whenever the EQ is switched off; and SMTC and
  the system mixer write `MediaPlayer.Volume` from outside the app, which a DSP gain can neither
  observe nor reflect. Hosting the control in the EQ card is a UI decision; the signal path is
  unchanged. `EqualizerControl` subscribes to `VolumeChanged` directly (and unsubscribes on
  Unloaded) for exactly the reason `NowPlayingPage`'s old hook existed.
- **`ModalOverlayState` is now pushed by two modals**, so the page tracks *which* one owns the push
  (`_pushedModal`). Without that, closing the EQ workshop would have run the visualizer modal's
  automation-reset side effect.

**Two bugs the render caught, both invisible in the Settings host:**

- **The expanded workshop is taller than the 540 epx canvas.** On the Player it lost its title and
  preset row off the top and Reset plus the B-Close hint off the bottom. Settings never showed this
  because its pane is already a `ScrollViewer` in a 340 epx band — the Player host inherited the
  assumption without the mechanism. Now `MaxHeight="466"` inside a scroller; focus-driven scrolling
  makes it work on a controller with no key handling, since every control inside is focusable.
- **`TvCardBgBrush` is translucent, so the lit ribbon and the running visualizer read straight
  through fifteen band sliders.** The scrim does not fix it — the scrim is *behind* the card, so it
  darkens what the card is transparent to. Now an opaque `#FF102018` backing, matching
  `FineSeekTransientLayer`. (Not the `ShadowHost` case: there a solid plate defeats a deliberately
  translucent panel. Here the solid plate is the point.)

The EQ modal also gets its own focus-containment guard. `EqualizerControl`'s outward `XYFocus`
wiring is designed for the Settings host, where a category rail to its left is a legitimate target;
in the Player host there is only the ribbon behind the scrim. B is deliberately *not* intercepted —
it belongs to `IBackHandler`, since a handled `KeyDown` doubles the shell's back rather than
suppressing it.

Player Logic 184/184, Personal 75/75, Debug x64, Release x64 `SideloadOnly` with both .NET Native
stages, dev-box renders of both hosts. **Unverified:** every interaction on a controller, and
everything by ear.

## 2026-08-16 — Settings splits into six categories, and the EQ pane gets its first render

**Noah's call, immediately after the EQ workshop landed:** the workshop had "enough to make a
separate equalizer tab rather than shoehorning it into Audio," and then "sources could just hold
the source list." Both are the same problem — a pane whose first item is tall buries everything
under it — so both were done together. The rail goes from four categories to six:
**Sources · Library · Visualizer · Equalizer · Audio · Input**.

- **Equalizer out of Audio.** The workshop led the Audio pane, so the two streaming settings behind
  it lived permanently below the fold. It also earns the split on gamepad grounds: the band strip
  is a fifteen-stop focus run with two exits, and nothing should have to traverse it to reach a
  bitrate combo box. **Advanced now starts expanded in this host** (`StartExpanded="True"`) — the
  compact default was right when two settings were queued behind it; on its own category the
  collapsed card fills a third of the band and leaves the rest empty.
- **Library out of Sources.** Sources is now the source list and its add tile, nothing else. That
  also aligns the pane with its own gamepad map: `SettingsPage.xaml.cs` gates X/LB/RB/Menu on
  `IsSourcesSelected` to act on the focused *source row*, and with the four settings cards gone,
  every focusable thing on the pane is a source row.
- **"Which copy wins" moved the other way, from Audio into Library**, where it always belonged — it
  chooses a copy of an album, it does not affect sound.

**Three things the render caught** (this pane had never been rendered — HANDOFF listed it as owed):

- **The Advanced button clipped its own expanded label to "Hide advance."** `Width="104"` was sized
  against `"Advanced"`, not against `"Hide advanced"` — the worst-case-string trap CLAUDE.md
  records, shipped again. Now 132, deliberately fixed rather than `Auto`: an auto-sized button
  would resize the curve preview beside it on every toggle.
- **Library's Cached data section began exactly past the fold** — three album cards ended at 417 epx
  against a 432 epx band, so the lyrics-cache control was invisible with no peek and the screen
  read as finished. Spacing 8 → 6 and the section header's top margin 10 → 2 recover 16 epx, which
  is enough for the header plus a sliver of card: a scroll peek, the same device Phase G's shelves
  use.
- **The fifteen-band arithmetic was right.** 34 epx slots across a 610 epx interior, and the
  `25`…`16k` Consolas labels — flagged in HANDOFF as the likeliest thing to clip — render clean.
  That was the single largest unverified layout claim in the EQ work.

Debug x64, Release x64 `SideloadOnly` with both .NET Native stages, Player Logic 184/184, Personal
75/75. **Still unverified:** everything on a controller (the band strip's focus model above all),
everything by ear, and everything on hardware — the split changes no DSP, so HANDOFF's EQ checklist
is unchanged apart from the static-layout items now struck off.

## 2026-08-16 — A8 / P6: the EQ workshop, and the effect chain gains a single owner

**The visualizer's pass-through audio tap became a chain that also writes.** `AudioTapEffect` reads
its frame and hands it on (`UseInputFrameForOutput => true`); the new `EqualizerAudioEffect` owns
its output frame, which is the one change that carries a 15-band equalizer, a preamp, a night mode
and mono/balance in at once (ROADMAP A8, Player spec §10).

**Contract, from spec §10.2:** 15 log-spaced bands (25 Hz … 16 kHz), ±12 dB each, bypassed by
default, Flat plus four curated presets plus one custom curve, automatic headroom ≥ the largest
positive boost, and parameters that update atomically with no allocation on the render callback.

**Where the code lives, and why:**

- **`Lanternfish.Player.Logic/Audio/`** — `EqSettings`, `EqPresets`, `PeakingBiquad`
  (RBJ peaking coefficients + per-channel state), `EqHeadroom`, and `EqProcessor`, which is the
  entire signal path: sanitise → preamp+headroom → 15 bands → night-mode compressor → mono →
  balance. Portable on purpose. "Correctness here is audible" is only half true — the checkable
  half (magnitude response, stability, bypass transparency, NaN containment) is only checkable
  where xunit can reach it, and the UWP projects have no test host. **44 new tests.**
- **`TrivialiVisualizerEffect/`** — `EqState`, a seqlock mirroring `SampleBus`'s discipline in the
  opposite direction (UI thread writes, audio thread reads), and `EqualizerAudioEffect`, which is
  WinRT frame plumbing and nothing else. The component gained a `ProjectReference` to the portable
  assembly.
- **`XboxMusicPlayer/Audio/`** — `EqSettingsStore` (hand-written `Utf8JsonWriter`/`JsonDocument`,
  schema **range** 1..1, never `JsonSerializer`) and `EqSettingsService`, an app-lifetime
  `Current`/`Changed` singleton that owns all policy: headroom and balance are resolved to linear
  gains before they reach the audio thread, which does no dB arithmetic.
- **`XboxMusicPlayer/Controls/EqualizerControl.xaml`** — one workshop control, compact by default
  (active preset, live curve preview, on/off) with Advanced expanding **in place**. Hosted in
  Settings → Audio.

**`PlaybackEngine.ApplyAudioEffects()` replaces `EnableVisualizerTap()`** as the single owner of
the chain (spec §10.1), installing **EQ first, tap second** so the visualizer analyses post-EQ
audio — the recommended answer to **Q-EQTAP**, which spec §10.1 already fixed this way.

**Four deliberate deviations from `docs/eq-scaffolding.md`, each for a reason:**

1. **Both effects are added unconditionally**, not gated on `Enabled`. `MediaPlayer`'s chain is
   fixed once a source opens, so a conditional add would mean flipping the EQ switch mid-song did
   nothing until the next track. `Enabled` travels through `EqState` instead, and a bypassed effect
   is a raw buffer copy with no gain stage — which is what makes bypass bit-transparent rather than
   merely quiet.
2. **Coefficients are shared across channels, state is per channel** (`BiquadCoefficients` +
   `BiquadState`), not one filter object per channel per band. Same result, no duplicated
   coefficient recomputation.
3. **The band strip is fifteen vertical `Slider`s**, so Left/Right walks bands and Up/Down adjusts
   through ordinary spatial navigation — no custom key handling at all, where the scaffolding
   proposed a strip-focus-plus-custom-keys model.
4. **Saves are debounced 500 ms** with a suspend-time flush. A held D-pad on a band slider
   autorepeats far faster than a `LocalFolder` write completes.

**Also:** `EqBand.Count` changing is now documented as a schema break (a stored curve is a
positional array); `ErrorCodes.EqSettingsSaveFailed` = `XMP-CFG03`;
`ResolveAssemblyWarnOrErrorOnTargetArchitectureMismatch=None` on the effect project, required
because building the app as x64 stamps AMD64 into the netstandard2.0 reference's header while the
component stays pinned to AnyCPU, and the WindowsXaml targets raise that as an error.

**Verification:** Player Logic 184/184 and Personal 75/75 pass; Debug x64 and Release x64
`SideloadOnly` pass with both `Processing application code` and `Generating native code` in the ILC
log. **No render, controller, listening, or hardware pass was performed** — see HANDOFF for the
explicit list of what that leaves unverified, which for an audible feature is most of it.

## 2026-08-15 — Lock Search's query-first X binding

**Search is the one explicit X-button carve-out.** When a query is nonempty, X clears it and
returns focus to the query field. This treats the query—not a result row—as Search's primary
object; the general X = play-now/primary-action rule remains unchanged elsewhere, apart from
Home's separately documented shortcut override. No product code changed.

## 2026-08-15 — Respect the cache-freshness window at launch

**Launch now follows the same stale-while-revalidate rule as foreground return.** After the
disk-only load restores each source's last-successful-crawl timestamp, reconnect calls
`RefreshStaleAsync` rather than forcing every enabled source through a full crawl. Sources older
than 30 minutes and sources without a cached crawl still refresh immediately; Settings' manual
per-source refresh remains the explicit force-sync route.

**Verification:** Personal 75/75 and Player Logic 140/140 pass; Debug x64 and Release x64
`SideloadOnly` pass, with Release reaching the .NET Native application-code and interop-code
generation stages. No render, controller, or hardware verification was performed.

## 2026-08-15 — Retrofit error codes across older user-visible failures

**Older playback and persistence failures now identify themselves.** Album, Artist, Browse, Home,
Playlist, Search, Player, and Settings routes append stable `XMP-*` codes for unavailable tracks,
failed play/queue commands, action exceptions, track-list loads, unavailable navigation targets,
quick-add preference writes, lyric-cache clearing, and post-open media failures. Existing
`PersistResult` codes now survive each page boundary instead of being discarded.

**New codes are append-only:** `XMP-LIB03–04`, `XMP-PLY02–06`, and `XMP-CFG01–02`. No existing
identifier moved or changed meaning.

**Verification:** Personal 75/75 and Player Logic 140/140 pass; Debug x64 and Release x64
`SideloadOnly` pass, and Release completed both .NET Native code-generation stages. No render,
controller, or hardware verification was performed.

## 2026-08-15 — Record the API-key server test matrix

**Static audit complete:** [`docs/api-key-auth-static-audit.md`](docs/api-key-auth-static-audit.md)
records that `ApiKeyAuthStrategy` does no network validation—its successful add flow proves that
the API key/User ID pair was stored, while the first crawl, art request, and stream prove server
authorization. The document enumerates expected valid, invalid-key, wrong-user, empty-library,
and Emby-prefix response shapes for the live test. No product behavior changed.

## 2026-08-15 — Home/Player seek geometry and dock symmetry

**The Home route chevrons now sit 18 epx closer to transport.** Only the glyphs move: Lyrics
shifts right and Visualizer shifts left, preserving the labels, preview, button bounds, and focus
graph that already read correctly in the latest capture.

**Home and Player now have symmetric seek-slider endcaps.** The stock UWP horizontal thumb is
8 epx wide but its track previously began and ended under the thumb edges, making min/max read
unevenly. Both seek controls carry 4 epx of horizontal padding — exactly half the thumb width —
which centers the visible endpoints while retaining the full control size, input hit target, and
existing focus/D-pad seek behavior.

**Verification:** Personal 75/75 and Player Logic 140/140 pass; Debug x64 and Release x64
`SideloadOnly` pass, with both .NET Native ILC stages present. **Still unverified:** the Home
render with real library data, both dock chevron positions, and Home/Player seek-thumb geometry
under controller input.

## 2026-08-15 — Home dock feedback, second render pass

**Removed the dotted line above the dock without disabling the Home visualizer.** That line was
the silent floor of Home's 48 ambient-spectrum bars (`Height=2`), not a separator in dock chrome.
Home now uses `MinimumBarHeight=0`; Browse and Player keep their two-epx floor.

**Rebalanced the dock’s right zone from the supplied capture.** The Lyrics/Visualizer composition
moves 18 epx right into the observed slack, while the remaining-time label has a 16-epx right
inset to clear the seek track. The shared Feature/dock edge now combines its normal glass stroke
with low-alpha outer and inner layers, which creates a soft halo without adding a Composition or
Win2D blur dependency.

**Verification:** Personal 75/75 and Player Logic 140/140 pass. Debug x64 and Release x64
`SideloadOnly` pass; the Release ILC log contains `Processing application code` and `Generating
native code`. **Still unverified:** a Home render with real library data, especially the spectrum
baseline’s absence at silence, the shifted right zone, label clearance, soft glass edge, and all
controller focus/scrubbing behavior.

## 2026-08-15 — Home render feedback, clarified and completed

**The requested inward arrows are the Lyrics/Visualizer discoverability chevrons, not the track
transport controls.** Lyrics keeps its right-facing `E76C` glyph and the Visualizer route now uses
the left-facing `E76B`, so both point into the central transport cluster. Previous and Next retain
their conventional skip directions (`E892` and `E893`).

**The Feature card and Home player dock are now one translucent glass layer.** Noah clarified that
"add opacity" meant more transparent. Both share `HomeGlassSurfaceBrush` (`#A617261F`, ~65%
opaque) and `HomeGlassStrokeBrush` (`#2AEAF2ED`): the darker translucent surface keeps text and
controls legible, while the light edge and the existing blurred ambient art beneath give both
cards the same glass treatment. No new blur/rendering path was added.

**Verification:** Personal 75/75 and Player Logic 140/140 pass. Debug x64 and Release x64
`SideloadOnly` builds pass; the Release ILC log contains both `Processing application code` and
`Generating native code`. **Still unverified:** a Home render with a real library (including the
reduced card opacity, shared glass edge, inward chevrons, shelf peek, and dock alignment) and
controller focus/scrubbing.

## 2026-08-15 — Home render feedback, first implementation pass

**The shelf’s half-clipped fourth tile was a real geometry mismatch, not the intended scroll
affordance.** The shared shelf pitch is 120 epx, but Home’s two-column wrapper had 408-epx strips:
three full slots consume 360 epx and left 48 epx of a fourth 96-epx tile, which read as accidental
cropping. The columns now have a 96-epx gap and each shelf is 384 epx wide, restoring a deliberate
24-epx fourth-tile peek. Full-width shelves (including Search) remain 864 epx and keep their
seven-full-tile geometry.

**Home’s player dock now has the requested usable seek affordance.** The display-only progress
rule is replaced by elapsed/remaining clocks and a compact, focusable slider. It remains focusable
when duration is unknown (dimmed, with a refusal path, so the dock’s explicit Down targets never
dead-end); when it is seekable, D-pad repeats accumulate from the visible slider and rate-limit
writes rather than using the lagging media-session position. The visualizer preview/text also now
align to the dock’s right edge instead of retaining a second interior inset.

**Verification:** Personal 75/75 and Player Logic 140/140 pass. Debug x64 builds clean. Release
x64 `SideloadOnly` completes the .NET Native `Processing application code` and `Generating native
code` stages. **Still unverified:** a Home render with real library data (including the revised
shelf peek and dock right edge), controller focus/scrubbing, and whether the retired display-only
progress rule was the dashed line Noah meant. The two held decisions remain: which arrows should
face inward, and whether “add opacity” means more opaque or more transparent.

## 2026-08-15 — the accent color itself goes green too

**§9.2's "Accent: `SystemAccentColor`, inherit-don't-hardcode" is retired.** `TvAccentBrush` was
still reading the signed-in profile color after the neon aura went green (below), and on the dev
box used for these renders that profile color is blue/cyan — sitting right next to the new green
aura and reading as two unrelated products' accents on one screen. Noah's call, live against the
render: make both the same green rather than have the aura chase whatever profile is signed in.
`TvAccentBrush` now reads the same `NeonGreenColor` as the aura, everywhere it was already used —
focus visuals, chip-selected state, format tags, the Play/"Something else" chrome, the top-nav
active-tab highlight. `PHILOSOPHY.md` §9.2's table is updated to match rather than left
disagreeing with the build. ⚠ Unverified: whether an accent-filled control sitting inside or next
to the aura (now the same color) still reads as intended once it's no longer a color contrast, just
a brightness one.

## 2026-08-15 — the neon goes green; album actions get a hierarchy; two Home regressions fixed

**The Figma dock's cyan aura (`#32F3E6`) is now green (`#4CF24C`)** — Noah's call: next to the
Xbox shell it read as some other product's accent. The value is not eyeballed. Xbox's brand green
`#107C10` has `R == B` with the green channel carrying everything, which puts it on hue 120
exactly; `#4CF24C` is the same construction at neon brightness, so it is that hue and not a green
that merely looks close. Keep `R == B` if it is ever retuned.

The hue had been spelled out as **ten literals across two controls plus one hardcoded
`SolidColorBrush` in code-behind**, with the feature card's aura and the dock's aura accidentally
6/255 apart. It is now four named brushes in `Styles/Palette.xaml` (`NeonGreenBrush`,
`NeonAuraOuterBrush`, `NeonAuraInnerBrush`, `NeonSeekFillBrush`, `NeonHoverWashBrush`). The dock's
five spectrum-preview bars carry their weight as `Opacity` rather than a baked alpha channel so all
five share one brush, and the hover wash is a XAML-set colour toggled by opacity — it was the copy
that a grep for the hue across `.xaml` files could never have found.

⚠ The neon is deliberately **not** `TvAccentBrush`. That one is the user's Xbox profile colour and
is the app's focus/selection language; this is a fixed decorative aura behind one primary action per
surface. Collapsing them would set every focus visual in the app glowing.

**`AlbumPage`'s three action buttons were visually identical** — same transparent fill, same chrome
stroke, same ink label — so the screen's primary action was indistinguishable from a navigation link
two buttons to its right. They now use the three-tier language the feature card already established
on Home: Play takes the accent fill, the neon aura and a dark semibold label; Shuffle keeps the
chrome stroke with an ink label; Go to artist is a step quieter again in muted ink, because it
navigates away while the other two are why the player opened the page. All three gained a Segoe MDL2
glyph and an explicit focus-visual pair (ink ring on the filled button, accent ring on the outlined
ones — the default light ring reads as a second border on an outlined button and vanishes against
the accent fill).

The row moved y 199 → 202 to clear the aura, which bleeds 3 epx above its button: the hero's fixed
box ends at y 195 and a UWP `Grid` does not clip, so the source pills can sit on that line. ⚠ The
aura's vertical reach here is `-3`, not the feature card's `-5`; Home's card has an empty card row
to bleed into and this row does not.

**Two regressions in the same-day Home shelf rework, found by audit.**

1. **Hidden shelves were being built on every publish.** Making `RebuildShelfList` target every
   `ShelfKind` rather than only the enabled ones was right for container churn, but `Rebuild` then
   built tiles for all six on every publish — including the four that are hidden and off by
   default. `BuildRecentlyAddedTiles` is an `OrderByDescending` over the whole album list, so at the
   20,000-album target a hidden shelf cost a full sort roughly once a second for the length of a
   crawl. Which kinds are *in* `Shelves` and which kinds get *built* are now separate questions,
   exactly as `NeedsArtistIndex` already had to become. ⚠ The live set is decided **before**
   anything is reconciled: the obvious shape — clear the disabled shelves, then promote filler
   afterwards — empties and refills a promoted filler shelf every rebuild, which is a `Reset` on a
   bound `ListView` about once a second and takes gamepad focus with it. `ApplyShelfVisibility` was
   folded into `Rebuild` because its "run after every shelf's tiles exist" ordering was the cause.

2. **The feature card flipped state on transient buffering.** `isActivelyPlaying` tested
   `PlaybackState == Playing` exactly, and `MediaPlaybackState` dips through `Opening`/`Buffering`
   on every track change and every seek — so Home's largest element flashed a different album, art
   and primary button each time the engine rebuffered, then flashed back. It now tests "not `Paused`
   and not `None`": buffering is still *going*, and only a genuine pause is something there is
   anything to resume from.

## 2026-08-15 — planning docs condensed; verification cadence changed

**`HANDOFF.md` went from 2,578 lines to a single current banner.** It had been growing by
accretion: each session prepended a new "start here" block without deleting the last, so twelve
dated banners coexisted and disagreed about what was current. Its own line 711 already marked 72%
of the file as historical. Essentially all of that narrative was already duplicated, dated, and
better organised here in the CHANGELOG, and the rest remains in git history at `a2c9d74`. What had
no other home was migrated rather than dropped: still-open work into `ROADMAP.md`, and the
routed-`KeyDown`-needs-focus trap — *"my controller takes several tries, or works after I press one
random thing first"* — into `CLAUDE.md`, where it belongs as standing scar tissue.

**`ROADMAP.md` was rebuilt as a forward plan rather than a diary.** Completed features collapse to
one-line rows pointing here; a new **Delegate now** section at the top carries explicit ownership
tags (`[DELEGATE: Sonnet/Terra]`, `[COORDINATOR: Claude]`, `[HARDWARE]`, `[BLOCKED/EXTERNAL]`) with
concrete files and acceptance criteria per item, and open decisions that need Noah are collected in
one place instead of scattered through feature prose. Standing verification debt keeps its table
and gains a bundled checklist for the next hardware sitting.

**Verification cadence changed (Noah's call).** `build-clean`, `render-verified`, and
`hardware-verified` remain three distinct claims that must never be conflated — that discipline is
unchanged. What changed is frequency: portable tests, Debug x64, and native Release x64 stay
required at every checkpoint, while dev-box renders and Xbox/controller passes are now scheduled at
real risk or integration milestones instead of after every change. The price is paid in writing —
stopping at build-clean now obliges an exact list of what went unverified.

Also corrected: `AGENTS.md`'s stale test counts (Player Logic is 140, not 125) and its implied
promise of "adapter/input tests" for UWP code — there is no UWP test host in this repo, so that
deliverable was never fulfillable and the seam belongs in the portable assemblies instead. Three
2026-08-15 entries that had been appended to the bottom of this file, below entries from a week
earlier, were moved into its newest-first block, and one mojibake heading was repaired.

## 2026-08-15 — N7 / Player P3.6: re-press shortcuts, focusable identity, and Track Info

Player X, Y, and RT now obey the state-based “once to jump, again to activate” rule. A fresh
shortcut focuses its Visualizer, Lyrics, or Play/Pause hero unless that exact control already owns
focus; then it invokes that hero's ordinary action. Directional focus is therefore enough for the
first shortcut press to activate. X retains the existing 500ms hold path to Visualizer Config and
suppresses the matching release tap. Modal, transient, queue, prompt, and destination ownership
still takes precedence.

Album art now opens its resolved Album and the complete track-information composition opens a new
read-only `TrackInfoPage` Frame destination. The upper focus graph is rewired for normal, compact,
and hidden presentations without aiming XYFocus at collapsed or disabled controls. The redundant
Player ribbon action became Go to artist; an unresolved artist remains focusable/dim and reports
why it cannot navigate.

Track Info receives the primary track and already-known failover candidates only; it does not
request metadata. It shows available identity, format, quality, source-display, direct-stream,
path, and copy facts, omitting unknowns and never exposing backend IDs or resolved stream/art
URIs. `Track information` is now in the shared individual-track verb builder for Album, Search,
Playlist, Liked Songs, Queue, and Player, but omitted from Track Info's own shared menu.

**Audited and corrected before commit** — the checkpoint was build-clean but not finished:

- The two new identity targets carried **no `Style`**, so they fell back to the default SDK
  `Button` template, whose `PointerOver`/`Pressed` visual states paint theme brushes onto the
  template's own root border — which a local `Background="Transparent"` cannot override. That would
  have washed a system plate over the album art on hover. A new `IdentityButtonStyle` paints
  nothing but a focus ring, and deliberately drops `RibbonButtonStyle`'s 1.08 focus scale: at
  224–256 epx, growing these would push into their neighbours and out through the Viewbox.
- They carried **no `Tag`**, which is what the focus/status label reads — so focusing album art or
  the metadata block said nothing at all. Both now carry availability-tracking tags, so an
  unresolvable album is announced before the press rather than refused after it.
- **Track Info's facts list could not be scrolled on a controller.** Thirteen facts plus Available
  copies overflow its 250 epx viewport and the page had no focusable element; the `ScrollViewer` is
  now a tab stop, focused on navigation.
- **Playlist and Browse passed `TimeSpan.Zero`** into Track Info, hiding a duration the same row
  displayed two columns away. `PersonalTrackRowViewModel` now exposes the raw `Duration`.
- The portable decision was a **boolean identity with two tautological tests**. It now models
  surface suppression and press-freshness as well, so the rule the adapter used to hold informally
  is testable: 11 tests cover owned surfaces, autorepeat rejection, directional arrival, focus
  moving between presses, and a held trigger toggling exactly once.

**Deviation from spec §5.6:** Track Info shows an identity monogram, **not album art**. Art is the
one listed fact that is not already on a `Track` — a cache-hit `Track` has a null `ArtUri` by
design — so painting it means a resolve and possibly a network GET, which this same contract
forbids. Queued as a product decision rather than settled by the implementer.

**Verification boundary:** 75/75 Personal and 140/140 Player Logic tests pass; Debug x64 and
Release x64 `SideloadOnly` build, with both `Processing application code` and `Generating native
code` in the ILC log. **No render and no controller/hardware pass was performed** — neither was
requested, and both are recorded as owed rather than assumed.

## 2026-08-15 — switchable Xbox and Keyboard input glyphs

Every scoped hint now renders through one shared `InputHint`/`GamepadGlyph` system instead of
literal `A`, `LB / RB`, `Menu`, and arrow text. Xbox mode uses self-contained XAML shapes with
colored face buttons; Keyboard mode uses compact monochrome keycaps. Player shortcut badges use
the same source, so X/Y/RT, the top scene bumpers, Hide UI, and Back change with the hint set too.

The choice is persisted app-wide under a new Settings category named **Input**. That name is
deliberate: it can hold future controller/keyboard preferences without pretending the setting is
about the machine running the app or burying it under Visualizer. `Ctrl+Shift+K` explicitly selects
Keyboard and `Ctrl+Shift+X` explicitly selects Xbox, with brief confirmation; both stand down in
text fields and modal overlays. Preferred key labels live in `GamepadKeyboardMap` beside the real
bindings. Up/Down and Page Up/Page Down now truthfully cover D-pad vertical input and right-stick
lyric scrolling rather than displaying keys that do nothing.

**Verification boundary:** 75/75 Personal tests, 125/125 Player Logic tests, Debug x64, and
Release x64 `SideloadOnly` pass; Release logged `Processing application code` and `Generating
native code`. Fresh Release `PrintWindow(..., 2)` captures verify Home and Player in both modes in
a deliberately non-16:9 window. The first Keyboard render exposed a clipped right-edge Search
hint; giving runtime-switched glyphs explicit measured widths fixed it. A wizard-state capture,
Settings interaction, text/modal shortcut guards, and real Xbox/controller/ten-foot legibility
remain unverified.

## 2026-08-15 — Align the Home dock to Noah's Figma controls

- **Restore the established upper Home content.** The generated image concepts are no longer
  layout references, so the feature card returns to its 148 epx production geometry and loses the
  concept-only colour bed. Its neon Play treatment remains as the one visual-language experiment
  Noah wants to refine and potentially distribute later.
- **Complete the Figma control chain.** Like and Add join Repeat, Shuffle, Previous, Play/Pause,
  and Next as real actions. Like uses the current queue's primary candidate identity so failover
  cannot create a duplicate; Add opens Home's existing playlist picker and restores focus to the
  Add control when it closes.
- **Fill in the small state details.** The right target names the persisted visualizer scene without
  loading a renderer, the progress strip occupies the Figma's lower seek band, empty Like/Add
  actions report why they cannot act, and every dock action has explicit horizontal and upward
  focus routing.

**Verification:** 75/75 Personal tests and 129/129 Player Logic tests remain green. Debug x64 and
Release x64 `SideloadOnly` builds pass, including the .NET Native AOT stages. Home render and
controller refinement remain intentionally for Noah's later pass.

## 2026-08-15 — Replace the unbuilt Home/Recents proposal with the Home player dock

- **Keep the three-tab IA and retire Recents before it existed in code.** Noah's supplied Home
  sketch supersedes the N6 proposal for `Home · Browse · Search · Recents`; the active IA remains
  `Home · Browse · Search`, and Home's shoulders remain fixed Browse/Search destinations.
- **Make the upper Home composition more cinematic.** The feature card grows to 166 epx and starts
  directly below the status row, with a restrained colour bed and a neon primary Play aura. The
  horizontal shelf remains a full readable row below it; neutral browsing surfaces deliberately
  stay free of decorative borders and glow.
- **Add Home's focused player dock.** It replaces only Home's compact chrome, not the global
  mini-player: the current identity/art entry opens a fresh Player with Lyrics already visible;
  the visualizer preview opens normal Player; repeat, shuffle, previous, play/pause, and next are
  real Home transport actions. The cover falls back to a title monogram when artwork is unavailable
  and all playback callbacks marshal to the UI thread before painting.

**Verification:** 75/75 Personal tests and 129/129 Player Logic tests pass. Debug x64 and Release
x64 `SideloadOnly` builds pass, with Release completing the .NET Native `Processing application
code` and interop/native compilation stages. Static Home render and dock/controller interaction
remain unverified; no new hardware pass was requested.

## 2026-08-15 — Add the Player visualizer diagnostics shortcut

- **Added the controller-only V2a route to the existing persisted visualizer debug panel.** On
  Player, **LS → RS → LS → RS** within three seconds toggles
  `VisualizerPreference.DebugPanelEnabled` and updates the active panel immediately. The matcher
  uses fresh press edges, consumes stick-click repeats, and resets on any other fresh input,
  timeout, or deactivation; neither partial nor failed input can reach Player navigation or
  transport behavior. There is no keyboard alias, duplicate setting, or Player Menu entry.

**Verification:** 75/75 Personal tests and 129/129 Player Logic tests pass. Debug x64 and Release
x64 `SideloadOnly` builds pass, with Release completing `Processing application code` and
`Generating native code`. Controller interaction, static debug-panel render, and live-audio/Xbox
visualizer verification remain unverified.

## 2026-08-15 — browsing GPU-scene expansion cut from scope

Full GPU scenes remain exclusive to Player. Home and Browse keep their existing lightweight
`SpectrumVisualizerControl` preview; the proposed native device-cache and ambient swap-chain work
is cut rather than deferred. This restores the glyph sweep, EQ, and Home work to their prior
priority and keeps the remaining product scope more finishable.

## 2026-08-15 — live PCM no longer poisons every visualizer

The follow-up F5 sharpened the black-screen report: a newly opened Player reacted for roughly one
second, then every visualizer went black as soon as playback supplied live audio; pausing let a
fresh Player render its baseline again. That disproved the earlier track-change ownership race as
the whole explanation and isolated the failure to samples entering the analysis pipeline.

`AudioTapEffect.ProcessFrame` was iterating the `IMemoryBuffer` allocation **capacity** instead of
`AudioBuffer.Length`, the valid byte count for that frame. Padding/stale bytes beyond `Length` were
therefore interpreted as float PCM. One non-finite value permanently poisons the stateful
K-weighting biquads and FFT path, which exactly explains “reacts briefly, then black until the
pipeline is reconstructed.” The tap now reads only `Length` (bounded defensively by capacity), and
`SampleBus` rejects non-finite or impossible-amplitude samples before they can enter persistent DSP
state. The prior per-instance compare-and-clear remains valid protection for the separate
track-change race; it was necessary but not sufficient.

**Verification boundary:** 75/75 Personal tests, 125/125 Player Logic tests, Debug x64, and Release
x64 `SideloadOnly` pass; Release logged `Processing application code` and `Generating native code`.
The real-buffer failure itself remains F5-unverified until live playback continues reacting beyond
the first seconds and across track/page changes.

## 2026-08-15 — visualizer debug panel

Settings → Visualizer gains a persisted, off-by-default **debug panel** that overlays the Player
with frame rate and frame time, scene id and buffer resolution, audio-tap health, intensity
(bass/mid/treble/level), BS.1770 loudness, and the full section-detection state — bars for reading
movement, digits for reading a steady state.

It reads a snapshot built inside the render tick rather than polling `AudioPipeline` itself, so
the numbers are exactly the ones the shader was handed; a panel sampling on its own tick would show
values that never fed a frame. Updated at 10Hz, because at 60fps the digits are unreadable and the
bars carry the movement anyway.

It is reached from Settings rather than the Player's Menu on purpose: Menu there is scoped to the
queue dock, and giving the Player a second menu shape is a design decision rather than plumbing.
The tap row is the one that earns its place — `SampleRateHz` reading 0 while audio plays is the
exact signature of the black-screen bug below, which took a full code read to find.

⚠ **No static render yet.** The panel has never been seen.

## 2026-08-15 — the visualizer no longer dies mid-session, plus an A-batch review pass

**The visualizer going black after a while, and staying black even after leaving and re-entering
the Player, was a track-change race in the audio tap.** `SampleBus` is process-wide static state,
but `AudioTapEffect` is instantiated *per playback item*, and `MediaPlaybackList` pre-rolls the
next item while the current one is still playing. So a track change routinely ran the incoming
instance's `SetEncodingProperties` **before** the outgoing instance's `Close()` — and `Close()`
zeroed the published format unconditionally, retracting a tap that was live and still filling the
ring. `ScenePresenter.PumpAudio` gates its whole drain loop on `SampleRateHz > 0`, so from that
moment the scenes received no audio at all and every envelope decayed to nothing. Nothing
republishes until the next track change, which is why it never recovered on its own, and why
reopening the Player didn't help: the renderer is per-page, that state is per-process, so a fresh
presenter drew its first frame and then starved exactly like the old one. `Close()` is now a
compare-and-clear against a per-instance owner id, so an instance can only retract its own format.
⚠ **Reasoned from the code, not reproduced** — it needs Noah's next session to confirm.

**Review of the A1–A7 batch** (three defects, all found by reading rather than rendering):
Playlist's row menu offered `Play next` and `Add to queue` **twice** with nothing to tell the
track-scoped pair from the playlist-scoped pair — the playlist block now sits under a
`Playlist ▸` section caption, the same disambiguation Phase G built for shelves and the Player's
`Queue ▸`. Album's always-visible `Go to artist` button silently did nothing when no artist
matched, where the menu's equivalent is simply absent; it now says why. Subsonic's new
`discNumber` parse (and the `track` parse it was copied from) are `ValueKind`-guarded, since
`GetInt32` on a string throws and would take out a whole album's track list.

## 2026-08-15 — hands-on Album and Player response

Album's Play, Shuffle, and explicit Go to artist actions now form one horizontal controller strip
between the identity block and track list instead of a detached top-right island. Shuffle chooses
a randomized starting track (and avoids immediately repeating the prior roll when possible)
instead of always passing index zero. The already-built artist lookup remains the destination.

On Player, Y again focuses Lyrics without activating it; A is required to toggle the overlay.
Hide UI now presents a real A glyph followed by its action label rather than putting `HIDE` inside
a bumper silhouette. Lyric text shadows are co-located XAML text layers, removing the composition
shadow's visible coordinate drift while keeping the visualizer visible through the panel.

The EQ direction was re-decided but not faked into this build: compact EQ will replace Volume in
the Player ribbon and open the same compact workshop as Settings, with Advanced EQ available from
inside it. The DSP/effect-chain and listening pass remain A8; Volume stays honestly labelled until
that implementation exists. Play artist and the empty/orphaned-artist error were accepted as-is;
the interim Audio-tab navigation was deliberately left for the EQ workshop.

**Verification:** 75 Personal tests, 125 Player Logic tests, Debug x64, and Release x64
`SideloadOnly` pass; Release contains both `Processing application code` and `Generating native
code`. Static render, controller input, and Xbox hardware verification remain to be run/recorded.

## 2026-08-15 — A4–A7: ten-foot search, playlist identity, Audio settings, and the remaining audit

**A4 — Search.** Recent queries persist locally (bounded to eight and hand-written JSON for .NET
Native), selecting one returns it to the focused query box, and X clears the current query. Artist
and playlist result menus now contain real navigation actions instead of doing nothing.

**A5 — Playlists.** The header has a guarded four-cover mosaic from the existing art cache, an
unavailable-entry roll-up, and whole-playlist Play next/Add to queue. Adding an already-present
track deliberately still creates a duplicate (the user chose the action), but says so after the
save; the same honest warning now covers album adds.

**A6 — Audio settings.** A focused Audio tab exposes direct versus transcoded remote playback,
the remote transcode bitrate cap, and whether duplicate albums prefer a local copy or highest
quality. MediaBrowser and Subsonic stream URLs consult those persisted preferences, while album
merging uses the selected copy priority. Prefetch is intentionally absent: the engine resolves
the entire queue eagerly, so a configurable amount would be inactive until a bounded preload
subsystem exists.

**A7 — audit.** Artist, Browse, and all source/onboarding wizard paths were passed. Browse
Artists' advertised Menu no longer silently no-ops: it offers Play artist. The remaining Artist
depth is recorded in ROADMAP rather than inflated into an unattended feature pass; wizard paths
need no extra control because cancellation and visible failure already carry their job.

**Verification:** Debug and native Release builds pass; the Release log contains `Processing
application code` and `Generating native code`. Existing test suites pass (75 Personal, 125
Player Logic). Static renders, controller input, and Xbox hardware verification remain owed.

## 2026-08-15 — A1–A3: one track menu and a complete Album page

**A1 — common track verbs.** `TrackVerbMenuBuilder` now supplies Play now, Play next, Add to
queue, Like/Unlike, and Add to playlist on every track-row surface: Album, Search, Playlist, and
Liked Songs. Page-specific actions extend that base rather than replacing it, so Playlist keeps
its ordering commands. Like's label is captured when the menu opens, while its command toggles
against live personal state; queue commands likewise consult the live playback engine at invoke
time.

**A2 — navigation is continuous.** Track menus can now open their album and artist wherever the
destination is in the indexed library; the Album page deliberately omits its self-referential
album command. The Album header artist is a real focusable third action and opens the existing
Artist page.

**A3 — Album now has depth.** Play and Shuffle are on-screen buttons; Menu on the header opens
album-level Play now, Play next, Add to queue, Add all to playlist, and Go to artist. The header
shows year, count, total runtime and an honest single-quality or mixed-quality roll-up. Remote
track metadata now carries disc number (MediaBrowser `ParentIndexNumber`, Subsonic `discNumber`),
and Album groups a multi-disc track list with real Disc headers. `TrackListCache` schema v4
invalidates earlier entries so a cached old list cannot silently flatten a multi-disc album.

**Verification:** Debug and native Release builds pass; the Release log contains `Processing
application code` and `Generating native code`. Existing unrelated nullable warnings remain.
Static render and controller verification are still owed.

## 2026-08-15 — C2–C4: the URL step now proves the server before anyone types a password

Noah's test for the whole flow: *"otherwise there's no reason to not make the whole login process
just 1 page in the first place."* A multi-step wizard only earns its extra steps if each step
validates something, and step 1 previously accepted anything — it parsed the text, fired a
Jellyfin-only Quick Connect probe whose result controlled one card's visibility, and advanced
unconditionally. Typing `https` at a plain-HTTP server therefore hid the Quick Connect card
(indistinguishable from the server having the feature off) and let him walk forward and enter
credentials for a server the app had already failed to reach.

**C2 — a real reachability gate.** New `Core/Sources/ServerProbe.cs` asks the unauthenticated
`/System/Info/Public`, which both families expose and which answers the identity question for
free, so no credentials are needed to validate the address. Four outcomes, each with its own
wording: reachable (advance), wrong family, something-answered-but-not-a-media-server, unreachable,
timed out. Nothing past this point is reached without an answer from the address.

- ⚠ The Emby **path prefix participates** — a server behind `/emby` is unreachable without it, so
  the probe composes base+prefix+path exactly the way `MediaBrowserSourceBase.BuildUrl` does.
  `NormalizePathPrefix` now also fixes a latent bug in its own right: `BuildUrl` concatenates raw,
  so a user typing `emby` instead of `/emby` produced `http://host:8096embyUsers/…`. The wizard
  normalizes what it *stores* as well as what it probes, so the two can't disagree.
- ⚠ A missing `ProductName` is **not** treated as failure. Jellyfin sends it; older Emby builds
  don't. Refusing to connect to a working server because it declined to name itself would be a
  worse bug than the one being fixed.

**C3 — the scheme retry.** On an unreachable result where the user typed the scheme *explicitly*,
the other scheme is probed once; if it answers, the failure message says so and a button offers it.
Accepting rewrites the box. It is **offered, never applied** — silently moving someone from TLS to
plaintext is wrong on its own terms, and a credential gets stored against that address. A
scheme-less entry still defaults to `http://` as before, and gets no offer, because the user never
asserted a scheme. `TrySwapScheme` drops an *implied* port when swapping, so `https://host`
doesn't become `http://host:443`.

**C4 — "unavailable" now means one thing.** `ProbeQuickConnectEnabledAsync` returned `false` for
four unrelated situations; it is now `ProbeQuickConnectAsync` returning
`Available` / `DeclinedByServer` / `CouldNotAsk`. When the server genuinely declines, the method
picker *says* Quick Connect is turned off instead of silently showing one fewer card — an absent
card is indistinguishable from a bug, which is the exact report this work came from. The note never
shows for Emby, which has no Quick Connect at all, so "turned off" would be a false statement.

New code `XMP-SRC06` (wrong kind / not a media server). Verified against Noah's live Jellyfin
10.11.11 from the dev box: `/System/Info/Public` → 200 with `ProductName: "Jellyfin Server"`, and
`/QuickConnect/Enabled` → `true` — so Quick Connect was enabled all along and the wrong scheme was
the entire reason his card vanished.

⚠ **Built, not hands-on verified.** The probe's real responses are confirmed against a live server;
the wizard's behaviour around them needs Noah's pass. Quick Connect end-to-end remains untested,
per the brief.

## 2026-08-15 — C1: the add-source wizard can no longer crash the app

Noah's report: adding his Jellyfin server **crashed**, with the debugger stopped on
`ConnectSourcePage.PasswordConnectButton_Click`'s `ErrorText.Text = error;` and
`ArgumentNullException: "Null strings may not be marshalled in Windows Runtime arguments."` His
own trigger was typing `https` at a plain-HTTP server. A hard crash in onboarding, on a
Store-distributed build.

**The reported throw site is not the throw site, and this is recorded rather than papered over.**
Every path into that line was read: `TryConnectAsync` returns a non-null message on all three of
its failure paths, `ConnectMediaBrowserAsync` only ever forwards that value, and
`PasswordAuthStrategy.ParseAuthResponse` cannot return a result carrying a null token or user id
(it returns `null` instead). String interpolation of a null also yields `""`, never `null`. So
`error` cannot be null there. In an `async void` handler resuming after an `await`, VS names the
nearest user-code frame rather than the frame that threw — the brief predicted this, and reading
the code confirmed it.

**So the fix targets the class, not the guess.** The add-source flow no longer has an unguarded
`async void`:

- `ConnectSourcePage`'s four Click handlers become plain `void` delegating to `Func<Task>` bodies
  through a single `Guarded` method. Anything that throws anywhere in that flow — WinRT string
  marshalling, `PasswordCredential`, the source-registry write, library registration, navigation —
  now surfaces as a readable error with `XMP-SRC02` instead of terminating the process.
- `QuickConnectPage.RunQuickConnectAsync` is fire-and-forget, so it failed the opposite way: the
  unguarded tail after a successful approval (credential vault, registry, library) would be
  swallowed as an unobserved task exception, leaving the user watching a pulsing dot forever after
  approving on their phone. It now reports `XMP-SRC05`.
- `AddSourcePage`'s local-files path had nowhere at all to report a failure, so a failure could
  only be silent or fatal. It gains a collapsed `ErrorText` and reports `XMP-SRC02`.
- The cheap sweep the brief asked for regardless: every `.Text =` from a `string?` in the wizard
  pages takes `?? string.Empty`.

**Error codes** (append-only, `Core/ErrorCodes.cs`): `XMP-SRC02` unexpected wizard failure,
`XMP-SRC03` server unreachable, `XMP-SRC04` sign-in rejected, `XMP-SRC05` Quick Connect approved
but not saved. SRC03/SRC04 close the brief's note that "Couldn't reach the server" reached the
screen with no code.

`CLAUDE.md` gains the general trap as one convention bullet, including the debugger-attribution
half — the part that made the original diagnosis wrong.

⚠ **What this does not claim.** The original fault was never reproduced and its stack never
captured, so this makes the crash non-fatal and legible without proving the underlying throw is
gone. If it recurs, it now arrives as a coded message naming the exception, which is what a second
report needs. **C2's reachability gate is the fix that stops the user reaching this state at all**
and is next.

### Follow-up the same day — "it doesn't crash, but it doesn't say incorrect password either"

Noah's next hands-on pass. The guard held; the feedback did not. The server was checked directly
from the dev box rather than guessed at: a bad password on `POST /Users/AuthenticateByName` returns
a clean **401**, so `TryConnectAsync` does produce "Sign-in failed - check your username and
password." The message was being set. Three reasons it did not reach him, all in the same page and
all provable by reading:

1. **`ErrorText` was page chrome, not part of the form.** It sat bottom-left at
   `Margin="48,0,48,70"` in 12px dim red, on the reasoning that it was "transient feedback, not the
   form" — while the user is looking at the centered button they just pressed, on a TV. It now
   lives in the form column directly under the panel, centered, collapsed when empty.
2. **`SetBusy` destroyed focus and never gave it back.** `IsHitTestVisible = false` on the page
   makes every descendant unfocusable, so the focused control loses focus when a connect starts and
   UWP does **not** restore it. Invisible with a mouse — which is how it survived every dev-box
   test — and on a controller it leaves the page with no focus at all, so nothing responds
   afterwards. The focused element is now captured on the way in and restored on the way out.
3. **The method picker never focused itself.** Every other panel swap on the page focuses its first
   control; this one left focus on the panel it had just collapsed. Both swap sites now call
   `FocusMethodPanel` (Quick Connect when offered, otherwise the password card).

Every write to `ErrorText` also now goes through one `ShowError` method, so the null guard and the
collapse cannot drift apart across eight call sites.

⚠ **Reasoned, not reproduced.** These are read from the code and from the server's real 401; none
of the three is render- or hands-on-verified, because reaching the state needs a driven wizard.
Noah's next pass is what confirms it.

Verified from this dev box while working C2/C3's evidence: `http://192.168.1.20:8097/System/Info/Public`
answers 200 and self-identifies as `Jellyfin Server` 10.11.11, and the same URL over `https`
fails the TLS handshake ("unexpected packet format"). That confirms both the endpoint C2 should
probe and the exact failure C3's scheme retry has to recognise.

## 2026-08-15 — Five hands-on reports: overlay opacity, Now Playing art, lyric follow, source names, scene-switch bound

All five from one of Noah's hands-on passes. Root causes, not symptom patches.

**The lyrics overlay was opaque, not translucent.** Its panel was wrapped in `ShadowHost`,
which draws an **unmasked** rectangular drop shadow behind anything that isn't a
`TextBlock`/`Shape`/`Image` — so a blurred 0.92-opacity black rect sat directly under a
`#99`-alpha border and the running scene could not show through. That is precisely the "a solid
plate would defeat it" failure `ShadowHost`'s own header warns about, arriving through its
unmasked branch. The panel now carries no shadow; every text run inside it is individually
wrapped in `ShadowHost`, where the alpha mask makes the shadow a real text halo, and the
background dropped to `#59`.

**Now Playing showed no album art for Jellyfin while the library grid did.** Two independent
causes, both fixed. `Track.ArtUri` is deliberately not persisted by `TrackListCache` (session
tokens expire), so any cache-hit track reached the Player with a **null** art URI — the exact
hazard that class's header flags for "whoever wires a cache-hit Track into an art-displaying
view." And `MediaBrowserSourceBase` built track art from the **song's** item id, which on
Jellyfin/Emby usually has no Primary image (it belongs to the album) and answers 404 rather than
walking up to the parent; the grid never hit this because it builds from album ids. `Track` gains
`ArtItemId` — an id, not a URI, so it carries no token and *is* persisted (`TrackListCache`
schema v3) — MediaBrowser falls back to `AlbumId` when the song has no `ImageTags.Primary`,
Subsonic carries its own `coverArt` id, and Now Playing re-resolves through the source at the
1080px cap instead of reusing a 300px grid URI.

**Lyrics said LINE-SYNC and did not move.** The overlay was a static first-seven-lines preview by
design; following was P5. It now renders a real line column with the active line highlighted and
auto-scrolled to centre, riding the existing 250ms progress tick rather than a second clock.
**Right stick up/down scrolls it** — for unsynced sheets, which is the only way to read past the
panel, and to read ahead of a synced one; a manual scroll suspends follow for 8 seconds.
⚠ The §8.5 invariant is intact: the column is a `ScrollViewer` with `IsTabStop="False"` inside the
existing non-hit-testable overlay, and every scroll is programmatic, driven by the page's own key
handler. The overlay still takes no focus and consumes no B.

**Sources can be named.** `SourceConfig.DisplayName` always existed and was always auto-set to
`uri.Host`; nothing could change it. Now: an optional Name box on the connect forms (one on the
MediaBrowser URL step, which every auth route passes through, so Quick Connect gets it free), a
"Name this source" card on onboarding's All set, and **Rename…** in Settings' source row menu.
`SourceStatus.DisplayName` became settable and notifying, so a rename repaints the Settings row,
the Album page's source pill, and Search's per-source labels immediately; the persisted config is
what the next launch rebuilds the source from.

**Switching visualizers fast could take the app down.** Scene switching was unbounded: every
press opened the package file, read the `.cso`, created a pixel shader, and started a crossfade,
with only a generation counter to *discard* the results afterwards — which is not the same as not
doing the work. It is now a single-flight pump with latest-request-wins and a 320ms floor, and
`NextManual` gained an overload that steps from the in-flight target so fast presses still
accumulate. Note the renderer was never drawing two scenes at once — the crossfade blends against
one frozen composite — so the cost that needed bounding was the load-and-swap, not the drawing.

Verified: Debug x64, Release x64 `SideloadOnly` (both `Processing application code` and
`Generating native code`), 125 Player Logic + 75 Personal tests. **Not verified:** any of this
against a real render or on hardware — every one of the five needs a state the render check
cannot reach without driving the app (lyrics toggled on, a track playing from Jellyfin, a rename
prompt open, a burst of scene presses).

## 2026-08-14 — P4 lyric providers, bounded cache, and resilient current-track scheduling

Built the first production lyric pipeline without changing Player navigation or renderer
ownership. OpenSubsonic sources now gate `getLyricsBySongId` on the advertised `songLyrics`
extension/version and normalize v2 enhanced cues, including inclusive UTF-8 byte offsets.
Jellyfin uses its native audio-lyrics response and treats 404/405 as an ordinary capability miss.
Emby performs no guessed request: it remains a clean fall-through until an official retrieval
endpoint can be cited. Local/USB
tracks look beside the audio file for same-stem `.lrc`, `.elrc`, then `.txt`, respecting the
existing `StorageFile`/FutureAccessList permission boundary.

Added the rebuildable lyric cache under `LocalCacheFolder`: SHA-256 provider/version-aware keys,
handwritten versioned JSON, temp-then-replace writes, 20 MB LRU eviction, 24-hour negative entries,
and per-entry corrupt-file isolation. Settings now exposes a clear-cache action which deliberately
does not touch local sidecars. The portable host gained provider JSON normalizers, cache-codec, and
request-policy tests; Player Logic is now 125 passing tests (Personal remains 75).

`LyricsService` is app-owned and latest-request-wins. It waits five seconds for stable playback,
checks cache before provider I/O, cancels on track/queue changes, background entry, and memory
pressure, and keeps provider/cache failures out of the playback error path. The required playback
resource audit found no independent bounded warm-next seam beneath `MediaPlaybackList`, so P4 is
intentionally current-track-only; next-two remains disabled pending real measurement.

The existing Lyrics overlay now shows loading, absence, provider/timing identity, and a bounded
static lyric preview. Per Noah's final visual note, its scrim is `#99101D17` rather than
`#D9101D17`, so the single visualizer remains visible through it, and `TrackInfoCompact` moved 20
epx left to center on the album art. The overlay remains paint-only: no destination, focus mode,
control, or B behavior was added. External metadata lookup remains behind its terms/privacy gate;
the older Web Lyrics proposal was not built because it conflicts with that paint-only instruction.

**Build-clean, not render- or hardware-verified:** Debug x64 and Release x64 `SideloadOnly` both
succeed; the Release .NET Native log contains `Processing application code` and `Generating native
code`. Live OpenSubsonic/Jellyfin and sidecar checks, activated overlay/Settings renders, and
Xbox/controller/background-memory/GPU verification remain open.

## 2026-08-14 — N2: Visualizer wand replaced with a solid three-star composition

Noah: *"can we find one online we can use maybe or you can make me multiple concepts to pick
from... I've tried several times to get AI to make me a magic wand icon and it just won't work
out."*

Started with an 8-concept original-art sheet per ROADMAP's recommendation (avoid a licensing
obligation on a Store-live app). Superseded when Noah supplied a real MIT-licensed icon —
"Magic Wand with Sparkles" from Stash Icons (Pingback LLC,
https://github.com/stash-ui/icons) — which resolved the licensing objection outright and matched
his taste. Rendering it at real shipping size (48 epx inside the 80 epx hero) against its actual
ribbon neighbors surfaced the real remaining problem: it's an **outline** icon next to two
**solid-mass** peers (Play, Lyrics), and it went soft at simulated ten-foot TV distance where the
solid icons held up.

Built three solid-fill redraws of the identical composition (wand + 3 sparkle stars in the same
relative positions — MIT permits modification), varying only the tip-star-to-flanker-star size
ratio. Noah picked the **"subtler" ratio** (tip star R 6.2, flanking stars R 7.6) after catching
that an earlier draft had the largest star at the tip and the smaller ones flanking — backwards
from the MIT original's own proportions; corrected to smallest-at-the-tip.

**Shipped**: `NowPlayingPage.xaml`'s `VisualizerButton` composition (shaft + 3 stars, all filled
with `TvBackgroundBrush`), replacing the previous code-native star-and-collar wand — whose collar
read as a slot cut through the handle and whose shaft outweighed its sparkle, per the diagnosis on
the concept sheet. New [`LICENSE-THIRD-PARTY.md`](LICENSE-THIRD-PARTY.md) records the MIT source
and license text and states plainly that the shipped glyph is a redraw, not the original SVG —
satisfying spec §2.2's provenance requirement.

**Not render-verified this session** — built and committed at a deliberate session boundary
(Noah: get it implemented and committed, verify next time). The next session's dev-box render
check should confirm actual on-device legibility before this is called done, same standard as
N1/N1b.

## 2026-08-14 — N1b: center the album art and TrackInfoRight on the ribbon groups below them

Built the item ROADMAP recorded as "decided, unbuilt" the same day, looking at the N1 render.
Noah: *"the track details and album art can be vertically centered with the control group below
them... the album art might already be centered but I can tell that the track info isn't by eye."*

Two one-line margin changes in `NowPlayingPage.xaml`, both re-deriving the ribbon groups' fixed
x-centers (Visualizer group 146, extended group 810) rather than eyeballing the mockup:

1. **Album art left margin 38 → 34**, moving its x-center 150 → 146 to land on the Visualizer
   group's center — a 4 epx correction, matching Noah's own "might already be close" read.
2. **`TrackInfoRight` right margin 38 → 22**, moving its x-center 794 → 810 to land on the
   extended group's center, where `LyricsButton` was already exactly centered — this was the
   real, visible 16 epx offset Noah caught by eye. No width narrowing was needed: at width 256 the
   block now sits x 682..938, ten epx inside the 276-wide extended group on both sides.

**Render-verified**, not just re-derived on paper, per this repo's own standing rule. Registered a
fresh Release build via the dev-box render-check procedure and captured the Player page with
`PrintWindow`: the album art tile measured left/right edges of 45/281px against a predicted
center of 163.8px (measured center 163px — under 1px off), and the "Nothing playing" title text
(the empty-state `TrackInfoRight` binding) measured a horizontal center of ~872px against a
predicted 867.6px — both within a few epx of exact, down from the 16 epx offset before the fix. A
crop of each ribbon group shows the art centered on the visualizer wand hero and the title text
centered on the Lyrics (Aa) hero beneath it.

Both build configs clean, including the Release ILC pass. `Lanternfish.Personal.Tests` (75) and
`Lanternfish.Player.Logic.Tests` (110) pass unaffected. The top-right visualizer-name cluster's own
810 center (queued for N5, once it's resized) is unbuilt — recorded as an N5 requirement, not
attempted here.

## 2026-08-14 — N1: Player spacing and the Lyrics hero plate

Three notes from Noah on the real Player render, `docs/brief-n1-player-polish.md`.

1. **The Lyrics hero's white plate had disappeared.** Root cause: `HeroButtonStyle` paints the
   plate via a `Background` Style setter, but `ApplyState` calls `SetSelected(LyricsButton, ...)`,
   which writes a **local** `Background` value on every call — `Transparent` when unselected,
   which is correct for the other three `SetSelected` callers (plain `RibbonButtonStyle`, whose
   real unselected background is `Transparent`) but wrong for a hero, whose local value now beats
   the Style setter permanently. `SetSelected` gained optional `selectedBrush`/`unselectedBrush`
   parameters (default `null` → old behavior, unchanged for Queue/Volume/FineSeek); the Lyrics
   call site passes `TvAccentBrush`/`TvInkBrush` explicitly, both light enough to keep
   `HeroButtonStyle`'s fixed dark glyph legible — the same accent-bg/dark-glyph pairing already
   used by the ribbon's state badges. **Render-verified** (unselected/white-plate state only — the
   selected state depends on the Y-hold/tap shortcut-recognition timing, which the render-check
   doc's §0 explicitly rules unreliable to drive by injected input; selected is reasoned from the
   same code path, not observed).
2. **Album art moved down and shrank**, 256²@(38,76) → 224²@(38,120), landing its center at
   canvas y 232 — the low end of the accepted 232–252 band, chosen deliberately because
   `TrackInfoCompact` below has only ~15 epx of slack before it collides with `FocusLabelText`/the
   ribbon. **Render-verified**: measured art-tile top/bottom edges matched the predicted pixels
   (200/458 px in one capture, 257/496 px in another, both dead-on) at two different window sizes.
3. **`TrackInfoRight` re-centered on the art's new center** (top margin 124 → 182, ~100 epx tall
   content, center 174 → 232). **Render-verified**: the "Nothing playing" title's measured rows
   landed at the top of the predicted band, as expected for the first line of a top-aligned stack.
4. **`TrackInfoCompact`'s new position (margin 337 → 348) is reasoned, not render-verified** — it
   only shows with the Queue or Lyrics panel open, which needs interaction the render check can't
   drive. Arithmetic is in the element's own XAML comment; added to the owed-evidence list below.
5. **Follow-up caught live on the render, not in the original brief**: the seek bar sat flush
   against the canvas's bottom edge (zero bottom margin) — Noah's own words, "the slim seek bar is
   cut off." Beyond reading wrong, a control flush to the frame edge is a real overscan risk on a
   real TV. Lifted 8 epx via `Margin="20,0,20,8"` on that row's `Grid` only — the ribbon `Canvas`
   above it (`Height="103"`, bottom-aligned) was deliberately left untouched, per Noah's "don't
   move the control bars, they're positioned just right." **Render-verified**: a crop of the
   bottom edge before/after shows the row lifted off the letterbox boundary with daylight below it.

Both build configurations clean, including the Release ILC pass (`Processing application code` /
`Generating native code` present). `Lanternfish.Personal.Tests` (75) and
`Lanternfish.Player.Logic.Tests` (110) pass unaffected. Verified via `PrintWindow` renders at two
window sizes (a 16:9-ish content window and a deliberately non-16:9 one) per
`docs/dev-box-render-check.md` — pixel measurements matched predicted canvas coordinates almost
exactly, and the non-16:9 capture showed clean letterbox bars with no bleed.

Noah's F5 still owes: the Lyrics hero's **selected** appearance (TvAccentBrush plate), the
tap/hold shortcut-recognition timing itself, `TrackInfoCompact`'s position with a panel open, and
general controller/focus behavior around all of the above.

## 2026-08-14 — Transparent Visualizer Config; Karaoke retired and folded into Lyrics

Two changes, both Noah's call.

**Visualizer Config is now near-transparent over the running scene.** The point of the panel is
choosing a visualizer, and you could not see the visualizer you were choosing. The full-bleed
scrim dropped `#D9` → `#3A` and the panel body went from opaque `#FF102018` to a ~35–47%
gradient with a large soft drop shadow lifting it off the scene.

Legibility is now carried by shadows rather than by an opaque plate, which needed a real one:
`Controls/ShadowHost.cs` is a new `Grid` subclass that draws a composition `DropShadow` behind
its single child, masked by the child's own alpha for `TextBlock`/`Shape`/`Image` (so text gets a
halo, not a grey box) and unmasked for panels. ⚠ The alpha mask is a **snapshot, not a live
brush** — it is re-acquired on the child's `SizeChanged` and, for a `TextBlock`, on `Text`
changes; anything else that repaints a child without changing either needs an explicit
`Invalidate()`. Applied to the panel, every standalone label, the footer hint, the warning line,
and both columns of the scene-row template. Buttons keep a readable plate instead
(`ConfigPlateBrush`), and `SetConfigSelected`'s unselected value changed from `Transparent` —
which would have put mode-button labels straight onto moving shader output — to that plate.

Fixed in passing, and it is the documented dead-end class again: **`TimedIntervalButton` was
`IsEnabled`-bound to "mode is Timed."** It is `ConfigFavoritesOnlyButton`'s `XYFocusDown` target,
so with the default Dynamic mode, Down out of Favorites-only went nowhere at all. It now dims,
says "(Timed mode only)", and refuses on click.

**Karaoke is retired and Lyrics absorbed it.** Noah: a mic experience needs the microphone, the
audio routing, *and* correctly-fetched timed lyric data to all line up — "too many things have to
go right," worth something in a commercial setting, "too complex for us" here.

- The right hero is now **Lyrics** with the Aa glyph (`E8D2`); the mic glyph is gone. A on it
  toggles the compact lyrics panel, whose existing "Open Lyrics Focus" button enters the
  destination — the same shape Queue already had. Y tap focuses it, Y hold enters Lyrics Focus.
- The small ribbon slot the compact-lyrics toggle vacated became **Go to album**, closing a real
  gap: the Player had no route back into the library for what was playing. It reuses the
  `NavigateToAlbum` the Menu overflow already had, and presents unavailability by dimming rather
  than by `IsEnabled`, for the dead-end reason above.
- `PlayerMode.Karaoke`, `PlayerFocusTarget.Karaoke`, and the `KaraokeDestination` shell were
  **deleted, not left dead** — a mode nothing can enter is still a state the reducer must reason
  about. Reducer tests re-pointed at surviving modes; 110 pass.
- `design/player-vnext-spec.md` §9 is retired in place rather than deleted, with a banner in §1,
  so the rejection is on record and doesn't get rebuilt by accident. P7 (the mic spike) is cut.

Both build configurations are clean, including the Release ILC pass. **Neither change has been
verified against a render or hardware** — the config panel needs a playing track to show a scene
behind it, and the ribbon changes are interaction. Noah's F5 owns both.

## 2026-08-14 — Three more reasoned Player bugs, ahead of Noah's hands-on pass

A second reading pass over P3 and the code around it, before an F5. All three are reasoned from
the code, not observed; the same "owed evidence" caveat as the P3 entry below applies.

1. **A duplicate track in the queue collapsed two rows into one.** `PlayerViewModel`'s rebuild
   matched an existing row view-model by `ReferenceEquals(row.Track, track)` with no
   claimed-already check, so the same `Track` instance at two queue positions mapped both to one
   row. The in-place reconciler then resolved the second occurrence as a **Move** of the first
   rather than an Insert, so the rendered queue came out short and `IndexOf`-based row actions
   pointed at the wrong position. The same instance genuinely can appear twice — adding one song
   to the queue twice hands back the same cached object, and duplicate playlist entries are
   legal (`PlaylistDetailViewModel` says so explicitly). Each existing row is now reused at most
   once per rebuild.
2. **`SeekSlider` was `IsEnabled`-bound to `CanSeek`**, and every one of the ribbon's 17 controls
   points `XYFocusDown` at it — UWP will not move focus to a disabled target, so Down dead-ended
   whenever the duration was unknown. This is the identical bug class as P3's Like fix (#2 below),
   carried since P1; the slider now stays focusable and reports unavailability through dimming,
   the focus label, and its accessible name, and the D-pad seek branch **refuses** rather than
   seeking against an unknown duration (still consuming the key, so it cannot fall through to
   spatial navigation).
3. **Expanded Queue's "Play next" used a stale current index.** The target was computed when the
   menu was built, but playback keeps advancing while the menu is open, so the row landed after
   whichever track was current a few seconds earlier. The target is now computed at invoke time;
   availability still comes from the open-time snapshot, which is what the user is looking at.

**Verification:** Player Logic 110/110, Personal 75/75. Debug x64 and Release x64 `SideloadOnly`
both build clean, Release through the full `ilc` AOT pass. Not render- or hardware-verified — the
queue-duplicate and Play-next fixes both need a real playing queue to exercise.

## 2026-08-14 — Player vNext P3: queue and utility actions

Replaced the Player ribbon's four deferred P3 placeholders with real behavior and rebuilt the
Expanded Queue as the destination the spec describes.

**Like** uses the local personal library, a deliberate deviation from spec §5.1's
"delegates to the current source" sentence. No `IMusicSource` in this repo has rating mutation, so
implementing it literally would leave Like permanently disabled *and* disagreeing with the Liked
Songs subcategory, which is local-backed. Like state reads the **primary candidate**, not the
playing track: those differ after a failover, and testing the playing track would report a liked
row as unliked and then create a duplicate on toggle.

**Volume** is a reducer-owned transient bound live to `MediaPlayer.Volume`, announcing percentage
and following external changes (SMTC, system mixer) rather than assuming its slider is the only
writer. No EQ entry point ships, per §5.3's instruction to withhold it until the audio-effect
phase.

**Fine Seek** is a transient whose nudges move only a preview; the single seek is issued on
commit, so a held direction cannot produce one seek per repeat. Its clamping follows
`PlaybackEngine` rather than the spec's plainer "[0, NaturalDuration]": the ceiling parks 500 ms
short of the end because seeking to exactly `NaturalDuration` ends the track and, on the last
queue item, the whole list; and an unknown duration refuses forward movement instead of
proceeding unbounded.

**Quick-add** persists only a playlist id, re-reading the name on every resolve so a rename shows
through. A deleted target clears silently and presents the no-target menu. A on Add is a tap/hold
gesture — tap opens the submenu, hold opens the standard picker — using a third
`HoldGestureRecognizer` alongside X and Y.

**Expanded Queue** is now one clean list with Menu owning every mutation: Play now/jump, Play
next, Move up, Move down, Remove, Go to artist, Go to album, Add to playlist, then a `Queue ▸`
section carrying Save queue as playlist and Clear upcoming with confirmation. Go to artist/album
resolve through `AlbumKey`/`ArtistGrouping`, because both destination pages take real objects and
a track whose artist or album is absent from the merged index genuinely cannot be navigated to —
which is exactly §7.2's "when the source can resolve it".

Extended the shared `ContextMenuControl` with a disabled item state so "disable impossible actions
instead of silently doing nothing" is real. Disabled rows stay visible and dimmed but leave the
focus order, by the same container mechanism sections already use. `IsEnabled` defaults true, so
every pre-existing caller is unchanged.

Added `PlaybackEngine.CandidatesAt` so likes and playlist entries persist the full failover
candidate list; `Queue` exposes only resolved winners, so persisting from it would have silently
discarded the alternates.

**Five bugs found by reasoning over the new code and fixed before release:**

1. **Play next was off by one.** `Move` is remove-then-insert, so moving a row from *before* the
   current track shifts the current track down first, and targeting `currentIndex + 1` landed the
   row after the track that was already next. `[A,B,C,D,E]` with C playing gave `[B,C,D,A,E]`.
   `PlayNextTargetIndex` returns `currentIndex` in that direction; the test applies the same
   remove-then-insert and asserts the resulting order rather than restating the arithmetic.
2. **Disabling Like would have broken ribbon traversal.** UWP will not move focus to a disabled
   `XYFocus` target, so `IsEnabled = false` with nothing playing dead-ends Right from Next
   instead of skipping. Like now stays focusable and reports availability through opacity, the
   status label, and its accessible name.
3. **A menu→menu chain recorded the wrong return focus.** Choosing "Choose playlist…" closes the
   first menu and opens the second, so re-capturing focus on the second open recorded whatever
   held focus in the gap. The origin is captured once per chain and cleared only when the chain
   ends.
4. **A menu with no invokable rows opened inert** — reachable only by B. `ShowPlayerMenu` now
   refuses to open one.
5. **The Volume popup went stale** against changes made outside it.

**Verification:** Player Logic tests pass **110/110**, up from 75; Personal passes **75/75**.
Debug x64 and Release x64 `SideloadOnly` both build clean, Release through the full `ilc` AOT pass
with `Processing application code` and `Generating native code`, with only the repository's six
pre-existing `ScenePresenter`/`SceneRenderer` nullability warnings. Every new file is registered
in its csproj. `PrintWindow(hwnd, hdc, 2)` renders of Home and Player were reviewed at a
deliberately non-16:9 1120×720 window, both with clean letterbox bars and no overlay bleed, the
GPU scene live behind the Player, and all P3 ribbon controls present.

⚠ **The P3 interaction behavior is NOT verified.** No queue mutation, row menu, transient, or
quick-add flow has been exercised — the dev box has no removable drive, and `LocalFileSource`
scans only `KnownFolders.RemovableDevices`, so no playable track was reachable. The five fixes
above are reasoned, not observed. Noah's hands-on pass and the real-Xbox pass both remain owed.

## 2026-08-12 — RT changed to a focus-only Player shortcut

Changed RT from a global Player play/pause action into the third hero quick-focus shortcut. On
plain Main, RT now jumps to Play/Pause without activating it, using the same remembered-ribbon and
directional-entry path as X-to-Visualizer and Y-to-Karaoke. A remains the activation input. RT is
consumed without changing focus while a panel, modal, or destination owns Player input.

Recolored the RT trigger/keycap badge from the system accent treatment to neutral charcoal with
white lettering. The trigger silhouette and its top-right relationship to Play/Pause are unchanged.

**Verification:** Personal and Player Logic tests pass **75/75** each. Debug x64 and Release x64
`SideloadOnly` builds succeed; Release completed `Processing application code` and `Generating
native code`, with only the repository's existing shader/nullability warnings. The scratch Debug
package (`1.0.220.1`, source manifest unchanged at `0.5.1.2`) was verified through real
`PrintWindow(hwnd, hdc, 2)` renders at a 976×581 outer window and a deliberately non-16:9
1120×720 outer window with clean letterbox bars. Injected X then RT moved focus from Visualizer to
Play/Pause while the accessible state remained `Play`; RT also left compact Queue's Expand action
focused while that panel owned input. This is dev-box render/input verification, not
Xbox/physical-controller verification.

## 2026-08-12 — Visualizer Config master/detail redesign

Rebuilt the P2 configuration modal around the approved scene-library concept. The scene catalogue
now owns the dominant left side with a separate enabled/total count and fixed marker lane; Automation
is a narrower right-side inspector with a full-width mode segment, property rows, and a reserved
Advanced/warning region that does not reflow the library or footer. The applied scene retains an
accent rail and `NOW` independently of the focused row's fill and outline.

Added explicit controller routing across the new information architecture: Right enters Automation,
Left returns to the remembered scene row, and the inspector's vertical chain skips the disabled
Timed Interval control without escaping behind the modal. Expanded Advanced fits in its reserved
space. B closes from anywhere and restores focus to the Visualizer hero.

**Verification:** Personal and Player Logic tests pass **75/75** each. Debug x64 and Release x64
`SideloadOnly` builds succeed; Release logs both `Processing application code` and `Generating
native code`, with only the repository's existing shader/nullability warnings.
The scratch package (`1.0.219.2`, source manifest unchanged at `0.5.1.2`) was inspected through real
`PrintWindow(hwnd, hdc, 2)` renders at 960×540 content and a deliberately non-16:9 1120×720 outer
window. Injected input verified scene→inspector→Advanced traversal, disabled-control skipping,
focus/applied-state separation, remembered-row return, modal focus containment, and B restoration.
This remains dev-box render/input verification, not Xbox/physical-controller verification.

## 2026-08-12 — Player vNext P2 visualizer selection and direct crossfade

Implemented the production visualizer catalogue and session-owned selection policy. Packaged CSOs
remain authoritative, optional metadata supplies display/fallback ranking, release excludes debug
scenes, and the persisted hand-written JSON settings cover Dynamic/Timed/Off mode, timed interval,
minimum dwell, sensitivity, favorites-only, favorites, and disabled scenes. Manual LB/RB order is
stable; Random uses a no-repeat bag; failed loads skip forward; automated choices do not overwrite
the user's saved manual preference. The modal supports preview/select, favorite, enable/disable,
mode, interval, dwell, and sensitivity with in-place row reconciliation and accessible state names.

Added a pure, portable section-change detector with startup suppression, sustained spectral-regime
fallback, confirmed shelf-jump handling, transient rejection, dwell enforcement, pause/seek/track
continuity resets, and a two-second grace period before Dynamic falls back to Timed. Thresholds have
synthetic coverage but still require calibration from captured real playback traces.

Added a native direct A→B crossfade on the existing device/swap chain/`SwapChainPanel`: only the
outgoing composited frame is frozen, the incoming scene clears feedback, rapid retargets snapshot
the current composite, and transition resources release on completion/background. Reduced-motion
settings disable the transition. No second renderer, audio tap, analysis loop, or swap chain was
introduced.

**Verification:** Personal tests pass **75/75** and Player Logic tests pass **75/75**. Direct Debug
x64 and Release x64 `SideloadOnly` builds succeed; Release contains both `Processing application
code` and `Generating native code`. The scratch Debug package (`1.0.215.2`, source manifest still
`0.5.1.2`) contains 74 scene CSOs, metadata, and the native renderer. `PrintWindow(hwnd, hdc, 2)`
verified the modal, mode persistence/relaunch, favorites and enable invariants, Advanced controls,
focus restoration, a visible direct A→B midpoint, rapid retargeting, and clean non-16:9 letterbox
bars. This is dev-box build/render/input verification only; Dynamic trace calibration and
Xbox/physical-controller, background-audio, 128 MB background-memory, and GPU-budget checks remain
owed.

## 2026-08-12 — Store-alpha posture and next-session documentation reconciliation

Reconciled the live documentation after Noah confirmed Lanternfish is already distributed through
the Microsoft Store as an alpha. Retired the current-status “one gate before first submission” and
alpha-rush framing; hardware/controller, background-memory, and GPU validation remain recurring
quality requirements rather than a single pre-submission finish line. Marked `COMBINED-PLAN.md` and
the P1 implementation brief as historical where they still preserve the old sequencing.

Recorded the next contained Player visual checkpoint without changing production code: redesign the
currently unapproved magic-wand hero and shape the RT corner badge as a simple trigger/keycap rather
than a round notification badge. P2 behavior remains unstarted until that render follow-up is shown.
Also clarified that the portable lyric model/parser/matching/cache-key foundations exist while all
production providers, cache orchestration, and UI binding remain outstanding; arbitrary website
scraping is still excluded. Core Karaoke remains microphone-free, with any headset-first monitoring
work optional and gated by real-Xbox routing/latency/feedback evidence rather than foreground RAM.

## 2026-08-12 — Player P1 control-glyph follow-up

Applied the second screenshot-feedback pass without pulling P2 forward. Compact Queue and compact
Lyrics now use small circular expand icons instead of full-width text actions. Repeat displays a
corner badge for all three modes (`×` Off, `∞` All, `1` One) while retaining matching accessible
state names. Visualizer, Play/Pause, and Karaoke use matching top-right X, RT, and Y badges; the
visible hero labels no longer carry permanent tap/hold instructions because onboarding owns that
gesture education.

Refined the code-native Visualizer wand to one clean line with a coherent two-sparkle tip cluster
and no decorative dots. The Main and Fullscreen scene selectors now render LB/RB as shoulder-button
silhouettes instead of circular text controls. All Player Back affordances lost their filled pill
background and now float over the scene with only the B glyph, label, and a subtle offset shadow.

**Verification:** real `PrintWindow(hwnd, hdc, 2)` renders covered Main, compact Queue, compact
Lyrics, Repeat Off/All/One, Fullscreen chrome and hidden chrome, plus a deliberate 1120×720
non-16:9 window with clean letterbox bars. UI Automation confirmed Repeat's three accessible state
names and Hide UI as Fullscreen's default focus. Both portable suites remain green (**75/75**
Personal, **63/63** Player Logic); Debug x64 builds clean. Release x64 `SideloadOnly` completed the
.NET Native pass, with `ilclog.csv` containing both `Processing application code` and `Generating
native code` and ending in `Compilation finished`. The dev-box render package used scratch version
`1.0.212.2`; the source manifest remains `0.5.1.2`. Xbox/physical-controller verification remains
owed.

## 2026-08-12 — Player vNext P1 visual and controller polish

Refined the production Player from the first Xbox screenshot and the original Figma composition.
The full track-information hierarchy now uses the open right column when Queue/Lyrics is closed,
leaving the visualizer's common center focal point unobstructed. Opening either compact panel moves
a smaller title/artist/album/source-quality composition beneath the album art. The optional right
panel still owns no renderer. The three ribbon groups moved down into the freed space, while the
stock session-backed seek control keeps its existing hit area and behavior with a lower-profile
visual treatment.

Reworked the ribbon artwork for optical alignment and consistency: the Visualizer hero is an
original code-native magic-wand composition, Favorites/automatic-mode/random use centered original
or platform shapes, Like/Add share matching outlined geometry, and the X/Y accelerators now read as
corner notification badges rather than detached circles. The mockup SVGs remain reference-only
because their redistribution provenance is unresolved. Focus/status text now appears immediately
above the ribbon after focus or shortcut input and fades after a short interval instead of remaining
detached over the scene.

Added RT as the direct Player play/pause shortcut while keeping A focus-relative. Main and
Fullscreen now use LB/RB for previous/next scene and display matching bumper-labelled controls
instead of arrow glyphs. Fullscreen mirrors Main's complete top-right `LB · scene name · RB`
selector; it disappears with the rest of `FullChrome`. The bottom Fullscreen bar now contains only
previous track, play/pause, next track, and Hide UI. Hide UI owns default focus on entry/reveal, so
Fullscreen followed by A produces the clean scene immediately.

**Verification:** both portable suites remain green (**75/75** Personal, **63/63** Player Logic).
Final direct Debug x64 and Release x64 `SideloadOnly` builds succeed; Release completed both
`Processing application code` and `Generating native code`. Warnings remain only the known shader
X3571 and six existing visualizer nullability warnings. The source manifest remains `0.5.1.2`.

The final Debug package was scratch-registered on the dev box at `1.0.211.8`. Real
`PrintWindow(hwnd, hdc, 2)` renders covered live local playback, default/Queue metadata placement,
the centered visualizer, the polished icons and fading label, the low-profile seek control,
Fullscreen's revised top/right and bottom chrome, A-to-hide via the shipping keyboard fallback,
and a deliberate 1120×720 non-16:9 window with clean letterbox bars. Injected Player input also
exercised RT play/pause and RB scene stepping. This is dev-box render/input verification only;
Xbox/physical-controller, background-audio, memory, and GPU-budget verification remain owed.

## 2026-08-11 — Player vNext P1 production shell completed

Replaced the legacy production `NowPlayingPage` composition with the P1 single-renderer Player
shell. One code-letterboxed 16:9 host now contains the only `SwapChainPanel`, a matching scrim, and
the 960×540 XAML overlay; Queue, Lyrics, modal, fullscreen chrome, and destination layers all reuse
that background and never create a second renderer. `ScenePresenter` remains the only native scene,
audio-analysis, and frame-loop owner. The XAML spectrum fallback is now lazy: it is constructed only
after native startup fails and the failed presenter has been disposed.

Added the production `PlayerViewModel`, explicitly included by the UWP csproj. It adapts the P0
immutable Player reducer to the app-lifetime `PlaybackEngine`, exposes real track/session state,
reconciles queue rows in place without `Clear()`, marshals singleton events to the UI dispatcher,
and unsubscribes on disposal. Page unload also stops every timer, cancels artwork/hold work, pops an
owned modal marker, detaches `CoreWindow.Activated`, disposes the presenter, and removes the fallback.

P1 implements the exact Visualizer / Playback / Tools ribbon order and oversized Visualizer,
Play/Pause, and Karaoke heroes; explicit left/right neighbors across both group boundaries; a
page-level initial focus sink; first-direction-to-Play; Down-to-seek from all 17 controls; and
seek-Up restoration to the remembered ribbon control. A now selects the focused element. Existing
play/pause, previous/next, repeat, shuffle, current scene stepping, and stable `VisualizerSceneId`
persistence use the real production services.

Primary seek is now a focusable live slider. It uses the new absolute `PlaybackEngine.SeekTo` path,
the existing fail-closed duration and 500 ms end-of-track guard, ±5-second D-pad steps, and 100 ms
repeat throttling. D-pad input is intercepted only while the slider owns focus because UWP otherwise
runs spatial navigation instead of changing its value. A 500 ms UI hold preserves the requested
thumb position while `MediaPlaybackSession.Position` lags, after which the thumb resumes following
playback even while focused.

X tap focuses Visualizer and X hold opens the P1 Visualizer Config shell; Y tap focuses Karaoke and
Y hold enters the P1 Karaoke shell. The P0 recognizer preserves the exact-500-ms boundary, repeat and
release suppression, and deactivation/unload cancellation. Accelerators only run on plain Main, so
modal/panel/destination controls own their input. Compact Queue uses real rows and A-to-jump;
compact Lyrics reflects the real current track. Both autofocus and restore their trigger after B.
Expanded Queue, Lyrics Focus, Karaoke, Visualizer Config, fullscreen, and plain Main execute exactly
one reducer-returned back action; hidden-fullscreen B exits without reveal, while other first input
reveals compact chrome and is consumed.

P1 intentionally does not implement later phases. Visualizer Config is current-scene-only; there is
no P2 persistence/settings service, shuffle-bag selection, timer/dynamic detector, or crossfade.
Favorites/change-mode/random ribbon positions are focusable P2 placeholders. Like/Add/Volume/Fine
Seek are focusable P3 placeholders. Expanded Queue has no mutation utilities, Lyrics has no
provider/cache/WebView, Karaoke has no P5 rendering, and EQ/microphone work is absent. The isolated
mockup's custom SVG glyphs were not promoted because their redistribution provenance is unresolved;
production uses original/platform glyph compositions. No package identity, activation name, source
manifest version, scene id, error code, provider, renderer/native implementation, EQ, or microphone
contract changed.

**Verification:** `Lanternfish.Personal.Tests` passes **75/75** and
`Lanternfish.Player.Logic.Tests` passes **63/63**. Direct Debug x64 and final Release x64
`SideloadOnly` builds succeed; Release completed `Processing application code` and `Generating
native code`. The only warnings are the known shader X3571 warning and six existing visualizer
nullability warnings; P1 adds none. Package inspection found the native app, all 74 scene CSOs, and
`NowPlayingPage.xbf` in `resources.pri`; the new view-model is explicitly compiled.

The final Debug app was scratch-registered on the dev box only at version `1.0.211.5` (the source
manifest remains `0.5.1.2`). `PrintWindow(hwnd, hdc, 2)` renders were inspected at a 976×581 outer
window yielding exact 960×540 XAML content and a non-16:9 1120×720 outer window with a 1104×621
Player host; letterbox bars remained clean with no visualizer/child bleed. UI Automation passed the
full 17/17 seek-focus matrix, both group boundaries, compact panels, destinations, modal, fullscreen,
plain-Main back, exact-500-ms holds, repeated-key suppression, and shortcut ownership. A real
42.55-second local track proved +5/-5 seek and live thumb following. This is dev-box verification,
not an Xbox/physical-controller, background-audio, memory, or GPU-budget pass; P1 is **not
hardware-verified**.

## 2026-08-11 — Player vNext P0 portable logic foundation completed

Added `Lanternfish.Player.Logic`, a WinRT-free `netstandard2.0` assembly with explicit source items,
and `Lanternfish.Player.Logic.Tests`, a headless xUnit host. The UWP project now has an explicit
project reference, so building `XboxMusicPlayer/XboxMusicPlayer.csproj` directly builds and consumes
the new assembly.

P0 implements the immutable Player surface state/reducer and deterministic one-layer back
transitions; an injected-monotonic-clock 500 ms tap/hold decision core with repeat, cancellation,
timer-race, and release suppression behavior; visualizer defaults/normalization, production-scene
eligibility, favorite/disabled invariants, last-enabled protection, current-scene replacement,
favorites-only curated fallback, stable manual ordering, and a seeded no-repeat shuffle bag.

P0 also adds immutable lyric documents/lines/cues; BOM/metadata/offset/multiple-timestamp/duplicate/
out-of-order/malformed/mixed-timing/enhanced LRC/ELRC parsing without invented alignment; lyric
metadata normalization and match scoring with ambiguity rejection; and deterministic,
length-prefixed lyric cache-key input construction for a later platform SHA-256 cache adapter.
OpenSubsonic UTF-8 byte-offset conversion remains in the later provider adapter by design. No
production UI, provider, persistence store, playback, WebView, microphone, EQ, native renderer,
scene id, or existing `VisualizerSceneId` preference was changed.

**Verification:** existing portable tests pass **75/75** and Player logic tests pass **63/63**.
Direct Debug x64 and Release x64 `SideloadOnly` UWP builds both succeed; Release completed
`Processing application code` and `Generating native code`. The Player logic assembly appears in
the app dependency outputs and Debug package layout, and Release ILC consumes/transforms it before
folding managed dependencies into the native package payload. Known pre-existing shader/nullability
warnings remain; P0 adds none. Render verification is **not applicable** because P0 has no visual
change. No deployment or hardware/controller verification was performed.

## 2026-08-11 — Player vNext requirements integrated as the build specification

Added [`design/player-vnext-spec.md`](design/player-vnext-spec.md), the canonical implementation
contract combining the feature brief, Noah's complete review answers, Figma form, revised scaffold,
and final single-renderer clarification. It specifies the three-group focusable ribbon; A/B and
X/Y tap/hold behavior; explicit panel/destination/back state; Queue, Lyrics, Web Lyrics, visual
Karaoke, later microphone safety, volume/EQ, quick-add, visualizer eligibility/automation/dynamic
detection/direct crossfade, persistence, ownership, delivery phases, and verification matrices.

Added [`docs/player-vnext-technical-research.md`](docs/player-vnext-technical-research.md) for the
provider and platform evidence behind that contract: OpenSubsonic/Jellyfin/Emby/local lyric paths,
UTF-8 cue offsets, external-provider privacy/licensing gates, Xbox UWP WebView input constraints,
AudioGraph/microphone unknowns, the existing single-renderer seam, dynamic-analysis reuse, and the
audio-effect-chain requirement for EQ.

Revised the isolated scaffold so Queue/Lyrics/Web are the only contents that can occupy the right
container. With them closed, the container collapses and exposes the one existing background
visualizer; there is no second visualizer simulation or renderer in that box. The retained
non-16:9 preview and mockup README describe the current reference behavior.

Updated `AGENTS.md`, `CLAUDE.md`, `PHILOSOPHY.md`, the historical queue proposal, and the current
`HANDOFF.md` banner so legacy Now Playing shortcuts no longer contradict the approved vNext Player
while the browsing mini-player remains non-focusable. This checkpoint changes documentation and the
isolated mockup only; production UWP behavior was not changed or re-verified.

## 2026-08-11 — Figma Player concept saved as an isolated XAML scaffold

Added `Mockups/PlayerConcept/`, a standalone UWP app that translates Noah's Figma Player concept
into an interactive 960×540 XAML surface without touching the shipping `XboxMusicPlayer` project.
It prototypes the equal-weight album-art/metadata/visualizer stage, dense grouped transport ribbon,
focus teaching, play/pause, synthetic visualizer motion and progress, track changes, toggle states,
context panels, X/Y shortcuts, B/Escape, and a full-screen state. A non-16:9 real UWP render is
retained as `player-concept-preview.png`.

Noah accepted this as **scaffolding and the basis for the eventual final implementation**, while
noting that it still has several UI mishaps he will describe later. It is deliberately not an
approved final spec and has not been integrated into production. His detailed UX document and
explicit notes come before any port into `NowPlayingPage`.

**Verification:** the isolated project builds clean in Debug and Release; Release completed the
full .NET Native `Processing application code` / `Generating native code` pass. It was rendered at
1200×800 to exercise Viewbox letterboxing, and Play was invoked through UI Automation, visibly
changing to Pause while the visualizer and progress advanced. No production build/test claim is
made from this work because production files were unchanged. The next checkpoint is a GitHub
publication-readiness pass and Noah-directed push before Player implementation resumes.

## 2026-08-10 — Emby/Jellyfin Opus transcode fallback

Real Xbox hardware rejected the first direct Opus attempt. MediaBrowser-family Opus tracks now use
the server's universal audio endpoint to transcode to HLS/AAC, formats Xbox supports natively;
every other MediaBrowser format remains `static=true`, and Subsonic remains raw/direct. This is a
codec-specific exception to the v1 streaming rule, not a general adaptive-quality policy. Local/USB
Opus remains discovery-visible but still needs an in-app decoder if Xbox cannot decode it directly.
Track-list cache schema v2 forces one metadata refetch so a cached v1 `Ogg` classification cannot
bypass the new Opus resolver.

## 2026-08-10 — Direct Opus playback attempt

`.opus` is now a first-class format throughout the library: USB discovery and the picker accept
it, the package declares it for scoped removable-storage access, all three source adapters label
it `Opus` rather than the ambiguous `Ogg`, and quality badges apply the efficient-codec thresholds.
Playback deliberately uses the existing `MediaSource` path unchanged—no server-transcoding policy
was changed. Debug and Release/.NET Native builds are clean and 75/75 portable tests pass; **real
Xbox playback remains the required verification**, because the inbox Xbox codec table does not
guarantee an Opus decoder.

## 2026-08-10 — Store association, privacy policy, and handoff prep

Partner Center paperwork and a handoff to a different agent/author. No app behaviour changed;
Debug and Release both build clean, 75/75 tests green.

- **Store association applied** (via VS's *Associate App with the Store*). Package `Identity` is
  now `Name="Triviali.Lanternfish"`, `Publisher="CN=41F9992B-…"`, `Version="0.5.1.0"`, and the
  csproj gained the Store packaging properties (`AppxBundle=Always`, `AppxBundlePlatforms=x64`,
  and friends). Release now emits a submission-ready
  `AppPackages\Lanternfish_0.5.1.0_x64_bundle.msixupload`. ⚠ **The Identity is now tied to a
  real Partner Center account and must not be renamed** — see AGENTS.md's "never rename" list.
  The same VS step also reformatted parts of the csproj (collapsing multi-line elements); that is
  cosmetic and was left as VS wrote it rather than reverted.
- **Privacy policy** added at [`docs/privacy-policy.html`](docs/privacy-policy.html) and published
  as a GitHub Gist for the Partner Center field. States plainly: nothing collected by the
  developer, no analytics or ads, server credentials stored locally in Windows' Credential Locker
  and sent only to the server the user configures, gamertag read locally for display only.
- **`AGENTS.md` added at repo root** — a tool-agnostic entry point for coding agents that look for
  that filename rather than `CLAUDE.md`. Deliberately a pointer plus the silent-failure traps, not
  a duplicate of `CLAUDE.md`, which stays the single source of truth.
- **`tools/` added** so the shipped art is reproducible instead of being PNGs nobody can
  regenerate: `make_app_icon.py` (all manifest-referenced icons — verified to reproduce the
  packaged assets byte-identically) and `make_store_art.py` (listing poster and box art, output
  gitignored). Both previously existed only in a temp scratchpad.
- **Comprehensive source rename approved and applied.** The app, portable library, and test
  projects are now `Lanternfish`, `Lanternfish.Personal`, and `Lanternfish.Personal.Tests`; their
  namespaces, assembly names, solution/project paths, build documentation, and references changed
  with them. The Store package Identity and `TrivialiVisualizerEffect` activation name are
  intentionally unchanged. The retired `VisualizerHarness` project was removed after its HLSL
  deliverable moved to `Lanternfish/Visualizer/Scenes/`, where `Lanternfish.csproj` compiles it.
  **Verification:** 75/75 portable tests passed; Debug and Release/.NET Native builds succeeded
  after a fresh restore, producing the renamed Release upload.

## 2026-08-09 — Alpha sprint: visualizer scene picker, Lanternfish rename, icon

Noah: *"lets sprint to alpha on xbox store, the main thing i need now is in player being able
to actually swap thru visualizers."* Debug and Release both clean; verified on a dev-box
render only, not yet on hardware — see HANDOFF's alpha-sprint banner for the full list of
what was deliberately compromised to hit this checkpoint.

- **Visualizer scene picker + persistence** — the last open item from the GPU-visualizer work.
  `NowPlayingPage`'s Menu overflow gained "Change visualizer…", opening a second
  `ContextMenuControl` (`VisualizerMenu`) listing every scene, current selection marked. Scene
  ids are enumerated at runtime from `Package.Current.InstalledLocation\Scenes\` (whatever this
  build actually packaged, minus the four `debug-*` scenes) rather than a hardcoded catalog, so
  the picker can't drift from `CompileVisualizerScenes`' output. Selection persists via the new
  `Visualizer/VisualizerPreference.cs` (`ApplicationData.LocalSettings`, one string key — argued
  in that file's header as a considered "this doesn't need a JSON schema" call, not a shortcut)
  and `NowPlayingPage` now starts from the saved id instead of the old hardcoded `SpikeSceneId`.
- **Renamed to Lanternfish.** `Package.appxmanifest` ×2, `Properties/AssemblyInfo.cs` ×2
  (`TrivialiVisualizerEffect`'s own `AssemblyTitle` deliberately untouched — that's a project
  name, not a display name), `OnboardingPage.xaml`'s welcome text, and CLAUDE.md. The
  `Lanternfish.*` namespace, csproj files, `TrivialiVisualizerEffect`, and the package
  Identity GUID are all unchanged on purpose. This also resolves the standing "App name risk"
  note — the old DisplayName's "Xbox" was the actual Store-policy risk, and it's gone.
- **A real (intentionally simple) app icon** replaced the default UWP template art across every
  manifest-referenced asset — a dark teardrop "lanternfish" body with a glowing lure, in the
  app's own dark palette. Placeholder-quality by design, not a design pass; see HANDOFF.

## 2026-08-09 — Now Playing: end-of-queue crash on RB/LB

Found on hardware by pressing D-pad Right near the end of a track. Three defects on one chain,
all fixed; Debug and Release both clean.

- **`PlaybackEngine.Next()`/`Previous()` were unguarded `MoveNext()`/`MovePrevious()` calls**,
  which throw `System.Exception` 0xC00D36BF (`MF_E_INVALIDINDEX`, "Invalid index") out of the COM
  call whenever there's no valid current item. That lands **unhandled in `NowPlayingPage_KeyDown`**
  — a crash, not a no-op. Two states reach it: an empty queue, and a queue that has run off its
  end (`MediaPlaybackList` nulls `CurrentItem` after the last item finishes with AutoRepeat off).
  The second is reachable **just by letting the last track play out**, so this was never exotic.
  Both now re-enter the list at the appropriate end instead of throwing.

- **`Seek` clamped forward seeks to exactly `NaturalDuration`**, which *ends the track* — and on
  the last queue item, ends the whole list. One D-pad Right near the end of a song was enough to
  drop the page into "Nothing playing" and arm the crash above. A ±10s nudge is a scrub gesture,
  not a stop gesture, so it now parks 500ms short and lets the track finish on its own.

- ⚠ **The clamp fix above was not sufficient — a HELD D-pad still ran the track off its end**,
  and the reason is two bugs only autorepeat can reach. First, `NaturalDuration` transiently
  reads **Zero** mid-seek/rebuffer, and the clamp's `duration > TimeSpan.Zero &&` guard meant an
  unknown duration **skipped the clamp entirely** instead of failing closed — it seeked unbounded
  past the end. Second, `Position` lags a pending seek by design, so every repeat computed its
  target from a playhead two or three seeks old. Seek now accumulates its target locally within a
  900ms window, falls back to the last non-zero duration this item reported (reset per item in
  `OnCurrentItemChanged`), and **refuses a forward seek outright** when no duration has ever been
  seen rather than issuing one unclamped. `NowPlayingPage` also rate-limits held seeks to one per
  100ms — still 100s of scrub per second held — so repeats stop stacking `Position` writes onto a
  session that's already mid-seek.

- **`RefreshProgress` read the session even with no current track**, so the readouts held the
  dead track's elapsed/remaining under a full progress rail while the title said "Nothing
  playing." It reads zeros when `CurrentTrack` is null. (`NowPlayingStripControl` already
  guarded this correctly.)

## 2026-08-09 — Audio pipeline ported into the app; two hardware bugs fixed

Debug and Release both clean (Release through the full `ilc` AOT pass), 75/75 tests green (was
57). ⚠ **Not verified: reactivity, GPU cost, the 128MB ceiling, or anything on hardware.** Every
visualizer capture is still the at-rest state — that the scenes animate is proven, that they
*listen* is not.

- **The harness audio pipeline now runs in the app.** `AudioPipeline` / `LoudnessMeter` /
  `ShelfAnalyzer` feed the 80-byte cbuffer directly, so shelf and BS.1770 loudness are real
  values instead of fallbacks and the 74 scenes get the spectrum they were tuned against. The DSP
  is a deliberate line-for-line copy (change one, change both); the mechanical edits are forced by
  netstandard2.0 under .NET Native — no `MathF`, no `Math.Clamp`. This closes the seven-way
  divergence in [`docs/visualizer-harness-log.md`](docs/visualizer-harness-log.md).

- ⚠ **An eighth divergence nobody had listed, found by measuring rather than reading.** NAudio's
  forward FFT scales by 1/N; this project's `FftProcessor` scales by 2/N. Every band would have
  read **+6.02 dB hotter in the app than where it was tuned** — ~10% on every scene, with nothing
  anywhere to indicate it. A test now pins the constant against NAudio as the external reference.

- **`SampleBus` gained `WriteCursor`/`ReadFrom`** for contiguous, exactly-once consumption.
  `FillLatest` returns "the newest N" on every call, which is right for an FFT and meaningless
  for a BS.1770 meter whose biquads carry state. `FillLatest` is untouched for its callers.
  Silence is now explicit too: the app's tap stops dead on pause where WASAPI loopback would keep
  delivering zeros, so without `PushSilence` every envelope would freeze at its last audible value.

- **Back could go dead app-wide**, reported as "can't leave Settings in Now Playing". It was
  neither Settings nor local. `ModalOverlayState` is a counter and `ContextMenuControl.Close()`
  was its only decrement, so a page torn down with an overlay open leaked it at 1 and *every*
  subsequent back press was swallowed, on every page, for the rest of the process. The tear-down
  was possible because `NowPlayingPage.OnNavigatingFrom` peeled fewer layers than `HandleBack`,
  and on hardware the shell back-navs directly rather than raising `BackRequested`. Both paths
  now peel the same four layers in the same order; the overlay controls release the state on
  `Unloaded` so no other page can leak it either.

- **A track that won't play now says why.** `OnMediaFailed` took a `MediaPlayerFailedEventArgs`
  and used none of it, so the one place that knows why a stream refused to open was discarding the
  HRESULT — and the on-screen message ("no available source") read the same whether the console
  couldn't decode the file, couldn't reach the server, or was refused by it. The cause is now
  captured before every early return, shown in plain language where there's an actionable answer,
  and always with the raw HRESULT plus `XMP-PLY01`. ⚠ **Diagnosis, not a fix** — Noah's
  server-tracks-don't-play bug is still open, and the next deploy is what identifies it.

## 2026-08-09 — GPU visualizer scenes run in the app

Noah's call, mid-session: ship the existing 74 HLSL scenes inside the app for the alpha, wonky
allowed. (Authoring *new* scenes is parked — he and a friend are building a separate standalone
game-engine visualizer. The two are not the same decision.) Debug and Release both clean, Release
through the full `ilc` AOT pass; verified on a real render, not just a build.

- **`native/XmpVisualizer/` — a new hand-authored native UWP DLL** owning a D3D11 device and
  drawing into a XAML `SwapChainPanel`. Flat C exports, P/Invoked from C#: no C++/WinRT, no
  `.idl`, no `midlrt`, no NuGet. Exactly one pointer crosses the boundary (the panel's
  `IUnknown`). The reasoning for every one of those choices is in `Renderer.cpp`'s header.
  Its render contract is byte-identical to the harness's `VisualizerHost.cs`.

- **All 74 scenes compile to `ps_5_0` with zero source changes**, at build time, via `fxc`.
  ⚠ Xbox blocks runtime shader compilation, so the harness's `D3DCompile` path could never have
  shipped — there is deliberately no shader compiler in the app.

- Managed side: `Visualizer/SceneRenderer.cs` (P/Invoke + lifetime), `ScenePresenter.cs` (render
  loop, swap-chain sizing from `CompositionScale`, per-frame constants), `SceneConstants.cs`
  (the 80-byte cbuffer, size **derived** rather than hardcoded, with the native side rejecting
  anything not a multiple of 16 — the harness's silent-scramble trap made loud).

- The render loop is gated by `AppForegroundState` **and** `Unloaded`, same as
  `SpectrumVisualizerControl` and for the same reason: backgrounding the app does not fire
  `Unloaded`. It matters more here — this one holds a GPU device, and the product thesis is that
  a game runs in the foreground.

- The XAML spectrum bars remain as the **fallback** when no D3D11 device is available.

**Two bugs a real render caught that reading the code did not** — the third session running:
1. Chrome washed out illegibly over a bright scene, which the scenes are designed to be.
2. ⚠ The scrim added to fix (1), placed inside the `Viewbox` with the chrome it protects, covered
   only the 960×540 canvas and left **bright unscrimmed bands with hard seams** above and below.
   Same class as Phase I's ambient-bed overflow, and **invisible on a 16:9 window**.

**Not done, and not claimed:** the scene is hardcoded (no picker, no persistence); the audio
pipeline is still the old `SpectrumSource`, so shelf and BS.1770 loudness fields sit at fallbacks
and scenes do not yet look as tuned; nothing has been measured for GPU cost on real hardware; and
every capture so far is the at-rest state — that it animates is proven, that it *listens* is not.

Also recorded in CLAUDE.md: two MSBuild traps this cost real time on (`%(Filename)` batching
inside a target, and a generated-asset step that "succeeded" with zero output because
`$(WindowsSdkDir)` was empty), plus UWP's ban on the static CRT.

## 2026-08-09 — Phase I notes pass: Player, LB/RB tabs, two shelves per row

Three notes from Noah on the built Phase I, all in. Debug and Release (full `ilc`) clean, 57/57
green, verified on a real render.

- **"Now Playing" is now "Player"** everywhere it is user-visible — the seven hint bars and the
  Player page's own overflow-menu fallback title. Code identifiers (`NowPlayingPage`,
  `NowPlayingStripControl`) are deliberately unchanged: renaming them churns every call site and
  the git history for zero user-visible gain, and the display strings are the whole ask.

- **On Home, LB is Browse and RB is Search**; shelf stepping is deleted. It was the weaker use of
  the app's only free shoulder pair — the shelves are a short stack D-pad Down already walks, so
  LB/RB duplicated an axis that was never hard to travel. Deliberately NOT a left/right cycle:
  each shoulder is a fixed destination, so the gesture is "LB is Browse", not "LB is whatever is
  one to the left of here". Routed through a new `TopNavControl.ActivateTab` so it obeys the
  pop-don't-push back-stack rule — a bare `Frame.Navigate` would grow the stack per press, and
  shoulders are exactly the buttons a player mashes. The hint bar names both destinations.

- **Home lays shelves out TWO PER ROW** (`Controls/ShelfWrapPanel.cs`). Noah: *"since i only have
  1 recently played its a little sparse."* One tile in an 864-wide row now becomes two categories
  side by side — Recently played and From your library — in the same vertical band, at
  (864 − 48) / 2 = 408 per column. ⚠ A **custom panel, not a `VariableSizedWrapGrid`**, and that
  is the point of the file: an empty shelf on Home is **collapsed, not removed** (a deliberate
  rule — shelves fill in one after another during a crawl, and removing rows would destroy
  containers and gamepad focus about once a second), and every stock wrapping panel assigns cells
  by child *index*, so a collapsed shelf would leave a hole. This one assigns by visible order.
  `ShelfControl`'s strip lost its hardcoded `Width="864"` and stretches to whatever column it is
  given, so the column width has one source of truth.

- **The shelf edge fade is now measured in absolute epx**, not as a fraction of strip width.
  Strips come in two widths now, and a proportional ramp would fade over 90 epx on a half shelf
  and 72 on a full one — the same treatment looking different depending on how many columns a
  shelf happened to land in. A fade is a fixed physical distance at ten feet or it is nothing.

## 2026-08-09 — Phase I BUILT: Home = concept A1, and a new bottom chrome app-wide

Built to [`design/ui-plan-home-i.html`](design/ui-plan-home-i.html), the approved spec. Builds
clean Debug **and** Release (full `ilc` AOT), 57/57 tests green, and **verified against a real
render** on the dev box — which is what caught three of the bugs below. Not run on hardware.

**1. Feature card, 148 epx** (`Controls/FeatureCardControl.xaml`,
`ViewModels/FeatureCardViewModel.cs`). Two states in one layout, and its primary button is
Home's first focus — decision 1's whole point is that A on a cold launch starts music.
- *Resume*: the currently loaded album, else the most recent **album** history row. Deviations,
  both from what the data can honestly support: the button says **"Resume — track N" only when a
  queue is live in this process** (nothing persists a playback position, and `RecentEntry` is
  per-container by design), and otherwise says "Play"; and a history row that is a playlist,
  artist or Liked Songs is left to the Recently played shelf rather than growing a second card
  layout.
- *Discover*: an album outside the recent 12, added ≥30 days ago, drawn from the 60 oldest so
  the reroll actually rerolls. The reason line reads **"Not played recently", not the mockup's
  "Never played"** — the history caps at 12 rows, so "never" is not knowable. Same discipline as
  Recently added excluding albums with no `DateCreated`.

**2. Ambient layer promoted** — blurred art bed (`Controls/AmbientArtBedControl.xaml`) plus the
spectrum at **0.34 / amplitude 1.10** (was 0.16 / 0.55), anchored y 280..432 so its tops die
around the shelf art. Browse deliberately keeps 0.16/0.55. The "blur" is a 24 px decode
upscaled, not a gaussian: a real one needs Win2D, and a native-code package through `ilc` is
the risk CLAUDE.md already rejects `SQLitePCLRaw` over.

**3. Shelf right edge fades** (`Core/StripEdgeFade.cs`) — ⚠ **as per-container alpha, NOT the
`CompositionMaskBrush` the spec names.** Checked against the SDK metadata, not from memory:
`Windows.UI.Composition.Visual` has no `OpacityMask`, and the only way to mask live XAML content
is a `CompositionVisualSurface` capture, which requires hiding the real ListView — not focusable,
not hit-testable, on a screen whose entire job is focusing tiles. The spec's *reason* for
demanding a mask is honoured exactly: this changes alpha and paints nothing, so the bed and
spectrum behind the strip stay undimmed. Cost is sub-tile smoothness; the ramp is sampled per
tile (~0.88 then ~0.25 over the last two). Focus always forces full opacity.

**4. Bottom chrome rebuilt, app-wide** (`Controls/BottomChromeControl.xaml`). The 1 epx
`#22EAF2ED` rule is **deleted**; Now Playing and the hint bar are one rounded panel at
x 48..912 / y 442..516, r4, 8 epx padding, 9 between rows, separated from content by a 10 epx
gap. Bottom margin **14 → 24**, matching the top. Applied to Home, Browse, Album, Artist,
Playlist, Search and Settings; the six hint-bar-only pages take the 14 → 24 margin alone.
**The content band is 340 epx (y 92..432), not 358** — every content margin is now
`48,92,48,108` and the scrim is 168 tall with its stops re-solved so full opacity still lands
exactly on the clip.

**The album/artist/playlist grid was retuned, and only a render proved it had to be.** At the
old tile size the 340 band cut the second row's captions mid-glyph — two rows of art, no
readable artist names, on the app's main browsing screen. Noah's call was to keep the panel and
find the room in the grid. `12 + 168 + 13 + 168 = 361` became `6 + 161 + 10 + 161 = 338`: top
padding 12 → 6, vertical gutter 13 → 10, and the rest out of **art, 131 → 124 square**. The
three text rows are untouched — those are the numbers this repo has already had to fix twice for
clipped descenders. **Horizontal is byte-identical: `ItemWidth` 144, six columns, an 864 box.**

**Two bugs the real render found that reading the code did not:**
- The art bed's 1.3× overscale **painted outside the 960×540 canvas** and washed the letterbox
  bars with blurred album art — a UWP `Grid` does not clip its children, and neither does a
  `Border` without a `CornerRadius`. Now clipped from `SizeChanged`.
- The card's `ArtBitmap` was declared and bound and **nothing ever assigned it**, so the card sat
  on its monogram plate while the shelf tile directly below showed the same album's real cover.

**Fixed on Noah's first use of the built card (2026-08-09), and it was a spec gap, not a build
gap:** the approved discover state moves the state-switch button out of the top-right corner and
fills that corner with the reason lines, so *"the button to return ain't visible in the top right
where I expect it, text replaces it."* Worse, the mockup's discover state has **no way back at
all** — `↻ Something else` only rerolls, so pressing "Try something new" was a one-way door out
of your own listening until you left Home and came back. The corner is now a **fixed slot holding
exactly one button in both states** (`↻ Try something new` / `↩ Where you left off`) with the
reason lines tucked underneath rather than in place of it. The return button is gated on a resume
state actually existing, so a fresh library doesn't get a button to nowhere.

**Not built, deliberately:** shelf auto-sort (Noah's call — ordering behaviour, independent of
this visual pass, and reordering is the documented focus-destroying bug class), and the panel's
small spectrum bars from the mockup (they would need `SpectrumVisualizerControl` reshaped for
band count and fill, and they duplicate Home's now-promoted spectrum).

## 2026-08-09 — Phase H BUILT: first-run onboarding

Built to the approved gate, [`design/ui-plan-onboarding-h.md`](design/ui-plan-onboarding-h.md).
Builds clean Debug **and** Release (full `ilc` AOT), 57/57 tests green. **Not run on hardware,
and not yet run on a real render** — see the two verification notes at the end.

Noah's framing this closes: *"the program shouldn't be able to exist in a state where the
library is navigable and there are no sources."*

- **Two new pages**, both inheriting `AddSourcePage`'s already-approved geometry verbatim (the
  centered 700-wide column, 76-high cards at 16 gap, hint bar at `48,0,48,14`) — which is why
  the gate was a written spec rather than a pixel mockup. `OnboardingPage` (Welcome: *Add a
  source* / *Skip for now*) and `OnboardingDonePage` (All set: *Add another source* / *Done*,
  subtitled with what was just added — "Added Jellyfin (nas.local)."). Both bind a real
  `ItemsSource` of data objects rather than declaring `ListViewItem`s in XAML, deliberately:
  that is the exact shape of the `e.ClickedItem` trap that cost BrowsePage two consecutive
  shipped bugs.
- **`Core/OnboardingPolicy.cs`** — one `LocalSettings` bool, same shape as
  `AutoLocalSourcePolicy`. Trigger is
  `!HasRun && SourcesRestored && Library.Sources.Count == 0`, evaluated on
  `SourcesRestoredChanged` because that event is precisely where "are there genuinely zero
  sources" first becomes answerable — earlier would race both the silent reconnect and the USB
  auto-add. `HasRun` is set on every first completed launch **unconditionally**, including when
  onboarding never triggered because a USB drive was auto-detected; it means "first run has
  happened", not "the user completed the flow" (otherwise pulling that stick would show a
  brand-new user the welcome on their *second* launch).
- **`App.IsOnboarding` + `App.FinishWizard`** — the three existing wizard pages
  (`AddSourcePage`/`ConnectSourcePage`/`QuickConnectPage`) each had their own private copy of
  the same `while (Frame.CanGoBack) GoBack()` unwind-to-Settings loop at their success path.
  All four copies collapse into one `App.FinishWizard`, which keeps that behaviour verbatim
  outside onboarding and forward-navigates to "All set" inside it. Rejected, per the gate:
  threading an onboarding flag through the navigation parameters — those are already typed and
  load-bearing (`SourceKind`, `ConnectContext`), and this is a property of the *session*, not
  of the step. One owner, one lifetime, versus four call sites to forget.
- **B is consumed on both new pages via `Core/IBackHandler`**, never in `KeyDown` — the rule
  the 2026-08-08 hardware finding established, and which a sixth page violated as recently as
  the previous entry below. Welcome consumes B because there is nothing behind it but the empty
  Home that H exists to make unreachable; "All set" consumes it because the source is already
  added and there is no coherent back. Inside the wizard B keeps its normal meaning and steps
  back to Welcome, which is the floor.
- **Both exits clear the back stack.** `App.ExitOnboarding` is the single way out to Home for
  both Done and Skip: it clears `IsOnboarding` *and* `rootFrame.BackStack`, satisfying the
  constraint `App.xaml.cs` had been carrying in a comment for Phase H since G. Without the
  clear, B on a fresh Home walks a new user back into the welcome flow.
- **`BrowsePage`'s header "+ Add source" button is deleted** (gate §5), along with
  `LibraryViewModel.ShowAddSourceButton`. Home's empty-state button stays. Noah's reason is
  stronger than the header-overflow one already on file: *he does not want the button to move* —
  after H it lives in exactly one place, permanently.
- **Fixed in passing, caused by that deletion**: `LibraryViewModel.LibraryEmptyMessage` read
  "Add a source **above** to get started." — pointing at the button that no longer exists. It
  now names Home, where the button actually is. This is the same class of stale-prose bug
  CLAUDE.md's "distrust a comment that asserts a rule" note is about, just in user-facing copy;
  it would have shipped as an instruction to press something that isn't on screen.
- **Zero new error codes** (gate §6.7 asks for this to be stated rather than omitted): neither
  new page introduces a failure mode. Connect failures still render inline on
  `ConnectSourcePage` exactly as before, and only a *successful* connect advances to "All set".

**⚠ Two things deliberately NOT claimed.** (1) The gate's §3 requires the **no-flash** behaviour
— Home's neutral loading state, then Welcome, with nothing onboarding-shaped painting in
between — to be *verified against a real render*, and it has not been. The reasoning holds
(Home's Add Source button is already gated on `SourcesRestored`, and a zero-source reconnect
makes no network calls, so the window is short) but Home's empty-state *text* is not gated the
same way, so a brief "Add a source to get started." before Welcome is the specific thing to look
for. (2) None of this has run on console; the flow is by definition first-install-only, so
testing it a second time means clearing `LocalState` — which on this project means
re-registering, never `Remove-AppxPackage`.

## 2026-08-09 — Phase H design gate approved; a sixth page found with the B bug

Two app-side changes, plus a convention audit that came back mostly clean.

- **Phase H's design gate is approved** — [`design/ui-plan-onboarding-h.md`](design/ui-plan-onboarding-h.md).
  A written spec, not a pixel mockup, because H's two new screens inherit `AddSourcePage`'s
  already-approved geometry and steps 3–4 of the flow are the existing wizard unchanged; what
  is new is flow control. **Noah overturned the proposed trigger**: onboarding is
  **first-install-only** via a persisted `HasRun` flag, and the add-then-remove case is handed
  to Home's existing empty state rather than re-running a welcome at a long-time user. That
  also pins the Add Source button to one permanent location, which was his objection to the
  pre-H behaviour. Skip stays, kept as a cheap escape hatch rather than a needed path.
- **`TextPromptControl` closed itself on B in `KeyDown`** (`59d4e22`) — the exact pattern the
  2026-08-08 hardware finding banned, in a control written before that fix landed. A handled
  `KeyDown` doesn't mark the matching `KeyUp` handled, and `KeyUp` raises `BackRequested`, so
  B closed the playlist-name prompt **and** popped the host page, on all five pages hosting it.
  The correct path (page `IBackHandler` → the control's `HandleBack`) already existed and
  worked; the local branch just ran first and cleared `IsOpen`, so the page then honestly
  answered "nothing open" and the `Frame` popped. **Found by audit, not by hitting it — so it
  is reasoned, not observed.** The mechanism itself is hardware-confirmed (the Now Playing
  queue, August); add "cancel a playlist rename with B" to the next hardware pass.
- **Convention audit, whole app, came back clean on six of seven**: all 89 `.cs` files are in
  the csproj (no silent-omission trap), zero `JsonSerializer` uses, every `Clear()` on a bound
  collection is documented and correct, schema versions are right (rebuildable caches
  exact-match, `PersonalLibrary` a range), no bare `Resources[...]`, and every subscribing
  view-model is `IDisposable`. The seventh was the bug above. Recorded so a future session
  doesn't re-derive it: **as of 2026-08-09 there is no general backend cleanup run owed.**

## 2026-08-09 — visualizer harness: shader fixes, then an audio-pipeline rewrite

**Harness only — nothing here ships.** 15 commits (`16d2316`..`5e6059b`), none touching the
app outside `VisualizerHarness/`. Full detail in
[`docs/visualizer-harness-log.md`](docs/visualizer-harness-log.md); the headlines:

- **The "90di" seam fixed across 21 sites** (the 18 catalogued scenes plus two the audit
  missed), and the three genuine `fmod` misuses, via a new `ModPositive` in `_common.hlsli`.
- **That seam fix was a regression, and the real cause was upstream.** "Dark on the left" on
  ~9 scenes wasn't geometry — `AudioPipeline` had no per-band normalization, so music's
  natural spectral rolloff left one end of any band-to-angle mapping permanently dark. Noah
  diagnosed it himself. Fixed at the root.
- **Audio pipeline rebuilt over five rounds**: bands respanned to 40 Hz–8 kHz, per-band
  adaptive normalization, spectral tilt, upward compression, program-dependent attack, an
  output smoothing stage Noah *chose by eye* from a purpose-built comparison lab, and finally
  **ITU-R BS.1770 K-weighting + LUFS loudness implemented from the standard** (coefficients
  derived, not copied — they reproduce the published 48 kHz values to 14 decimal places).
- **Section-level dynamics** (`ShelfAnalyzer`): a decaying loudness histogram finds a song's
  loudness plateaus, exposing `ShelfPos`/`ShelfIndex`/`ShelfAge`/`ShelfJump`/`Headroom` so a
  scene can react *relative to its section* rather than to absolute loudness.
- **Three debug labs** (`debug-spectrum`, `debug-smoothing-lab`, `debug-intensity-lab`,
  `debug-shelves`), a GUI audio-device picker, and a scene-list window.
- **Rendering defects**: `data-center` square artifacts + blown core, `psychedelic-magma`
  cone-traced AA at 64 steps, plus five others. Four scenes deleted per review.

⚠️ **Carry-forward**: the harness pipeline now differs from the app's `SpectrumSource` in
seven ways and the cbuffer grew 48 → 80 bytes, so **no scene can be ported until that is
reconciled**; and every reactivity verdict in `visualizer-audit.txt` is now stale.

## 2026-08-09 — three hardware-found behaviour bugs, one of them a whole class

From Noah's first real controller session. The first item looked like one screen's bug and
was actually the mechanism every page relies on being wrong.

- **B is decided in ONE place now (`App.HandleBack` + `Core/IBackHandler.cs`).** Reported as
  *"when queue is open... you hit b [and it] backs all the way out of now playing"* — and the
  queue's handler already set `e.Handled = true`, which is what made it interesting. **A
  handled `KeyDown` does not suppress the shell's back**: it doesn't mark the matching `KeyUp`
  handled, and `KeyUp` is what raises `BackRequested`. So the press did both things.
  `ModalOverlayState`'s header had asserted the exact opposite ("Gamepad B is unaffected") since
  it was written — on a PC keyboard, where B takes a different path. Every page's B handling
  (7 of them) moved out of `KeyDown` and into an `IBackHandler.HandleBack` ordered by what's
  visually on top; the chain is correct under either mechanism, which matters because the
  mechanism can't be verified from the dev box. **B on the queue now closes the queue and
  leaves you on Now Playing**, as asked.
- **Home: D-pad down focused a tile below the fold without scrolling to it** — *"it appears
  that nothing is highlighted, then when dpad down is pressed again it scrolls."* XYFocus picks
  the geometrically-correct container; the outer vertical `ScrollViewer` only caught up on the
  next press. A page-level `GotFocus` now calls `StartBringIntoView` for anything inside the
  shelf stack. Only ever showed up on the vertical axis, since each shelf's own `ListView`
  handles its own.
- **Home and Browse now open focused on content, not on the nav row's Home pill.**
  `FocusHelpers.EnsureListFocus` could never do this: it stands down when the page already has
  focus, and on entry the page always does — the nav row is the first tab stop, so it takes
  focus before any content exists. New `FocusContentOnEntry` guards on *where* focus is instead
  of *whether* it exists, and is one-shot per page visit so a crawl (which raises the same
  collection-changed path ~1/sec) can't drag the player back to the grid mid-navigation.

## 2026-08-08 (latest) — a plugged-in USB drive just works, no picker

Noah, on the first Xbox run: *"when i try to add local files it comes up with a file picker
and i cant see the external drive plugged in there."* The picker was the whole problem, and
it has no fix — `PickerLocationId` has **no removable-devices value**, so nothing can aim it
at a drive. The answer was to stop needing it.

- **`removableStorage` + file-type associations in the manifest.** The capability was already
  declared and was doing nothing: `KnownFolders.RemovableDevices` throws access-denied without
  at least one FTA, and the FTA is what scopes access to the six audio extensions. Both are
  now present, with the reasoning inline in `Package.appxmanifest`. **Retires PHILOSOPHY.md
  §4.6's "deliberately no new manifest capability"** — that call was speculative, made before
  any hardware existed. `broadFileSystemAccess` stays rejected; different mechanism, unchanged.
- **`LocalFileSource` walks the drive on every index build**, merged with the picked-files list
  and deduped by path (picked files win — their token keeps working where the capability
  doesn't). Bounded at 20,000 files / 12 levels as a guard against a pathological drive, with
  per-folder try/catch so `System Volume Information` costs that folder and not the scan.
- **`Core/LocalFileRef.cs` — local files are now named by token *or* path.** The
  `FutureAccessList` caps near 1000 entries (~70 albums), which a real USB library exceeds
  immediately; a path has no ceiling. Encoding is **append-only** — a bare string decodes as a
  token — so every `TrackListCache` id written before today still resolves. `LocalFileUri`,
  `ArtCache` and `PlaybackEngine` all resolve through the ref instead of the raw token.
- **First launch configures the source itself** (`App.TryAutoAddRemovableSourceAsync`): probe
  for the *first* audio file, and if one exists register a local source through the same
  `UpsertSourceConfigAsync` path the wizard uses — so an auto-added source is indistinguishable
  downstream and can be reordered, disabled or removed like any other. Noah: *"then you
  wouldn't have to hit anything for the program to just work."*
- **`Core/AutoLocalSourcePolicy.cs`** stops that from being pushy: removing the local source in
  Settings is remembered, so it does **not** silently reappear on the next launch. Adding one
  by hand clears the flag.
- **Verified on a real drive, not on paper**: sideloaded the Debug build with a 15-file exFAT
  stick plugged in; `SourceRegistry.json` gained `"usb"` unprompted and `LibraryIndex/usb.json`
  came back with all 15 files in 3 tag-derived groups, every art URI in the new path form.
  Builds clean Debug + Release (full `ilc` AOT pass), 57/57 tests green.
- ⚠ **Not yet verified: playback through a path-form ref, and any of this on the console.**
  The resolve path changed for local files, so a play from USB is the first thing to try on
  hardware.

## 2026-08-08 (later still) — Home's empty state names an action instead of a place

- **"Add a source in Settings to get started." → "Add a source to get started.", plus a real
  button** (`HomeViewModel.EmptyStateMessage`, `HomePage.xaml`). Noah's call: naming Settings
  is a worse instruction than a button that just goes there, and Browse already had one. The
  new button is gated on `HomeViewModel.ShowAddSourceButton` — `App.SourcesRestored &&
  Sources.Count == 0`, deliberately the *same* two inputs as
  `LibraryViewModel.RefreshShowAddSourceButton`, so the two tabs can't disagree about whether
  a source exists (and so it can't flash on every launch before reconnect finishes).
- Gated separately from `ShowEmptyState` on purpose: the empty state also covers "sources
  exist, still crawling," where add-a-source is the wrong next action.
- `RestoreFocus` now falls back to that button when there are no shelves — otherwise a
  first-run Home leaves the controller with nothing focusable below the nav row.

## 2026-08-08 (late) — Phase E1 built, and the app ran on an Xbox

- **🎉 First successful Xbox deploy and launch.** Dev Mode → VS Remote Machine → activated and
  browsed on real hardware. Two traps recorded in CLAUDE.md: an **MSA must be signed in inside
  Dev Mode** or activation fails with `0x8004090A` ("Operation not supported" — the message
  never mentions accounts), and **Dev Mode memory limits are not retail's**, so Device Portal
  graphs there are directional only. This does *not* pay down the F5 debt — it was a launch and
  a browse, not the pass.

- **Phase E1 — song search, all four parts.** Design gate
  [`design/ui-plan-search-e1.md`](design/ui-plan-search-e1.md), approved with one reversal.
  - `IMusicSource.SearchTracksAsync` on all three sources, each reusing its existing parser
    (`MapSong` / `MapTrack`) so no second track-parsing path exists to drift. Subsonic's
    `search3.view` was already returning songs and discarding them at `songCount=0`.
  - **Phase 6.5 item 13's "IMusicSource is locked" rule formally retired**, with Noah's
    approval, and CLAUDE.md's locked-decisions section updated in the same commit rather than
    left to contradict the code.
  - `SearchRanking` in the **portable** assembly (12 new tests, 57 total). Ordering is by match
    **quality** first, count only as a tiebreak — Noah's case is 40 substring artist hits losing
    to one exact match, which count-first ranking (the obvious implementation) gets backwards.
    Section comparison is a verified total order, so identical data cannot render two ways.
  - `MusicLibrary.BeginTrackSearch` fans out to enabled sources without awaiting, so the caller
    owns the timing policy. Per-source failures are captured, never thrown (`XMP-SRC01`, first
    use of the reserved `SRC` area). **Per-source latency logs `[E1 search]` on every query** —
    deliberately, because nobody yet knows how often the 800ms gate fires on real servers.
  - `SearchViewModel`: 350ms debounce, render when all sources answer or 800ms elapses, rank
    once, never re-rank. Late sources append *inside* their section. Initial render rebuilds
    wholesale (user-driven, the `PlaylistDetailViewModel` exception); straggler append
    reconciles in place (background-driven, the case the no-`Clear()` rule exists for).
  - `SearchPage` rebuilt as ranked sections — songs as rows, others as shelves — with a hero
    that appears only on a unique exact match, and in-place See-all.
  - **Design finding:** the old Search never called `SearchAlbumsAsync` at all; it filtered the
    crawled index. So albums, artists and playlists stay local and instant, and **only songs
    touch the network** — which is what the whole timing policy exists for.

- **Recently-played TRACKS approved but deliberately not built** (§7). The original
  container-only rule was a *persistence* constraint, not a UX one: `PersonalLibraryStore`
  rewrites the whole document per mutation, so per-song writes would rewrite every playlist and
  like once per track. Plan is a separate `RecentTracks.json`, recording **standalone plays
  only** (Noah's call) so an album doesn't flood the shelf with its own tracks.

- **Bug fixes.**
  - **Browse subcategory clicks had never mapped.** `Items.IndexOf(e.ClickedItem)` did not
    resolve, so every click fell through to the switch default — invisible while that default
    was Albums. Took two attempts: `ReferenceEquals` on the containers failed identically and
    presented as "stuck on one tab" on the first Xbox run. Root cause, now in CLAUDE.md:
    **`e.ClickedItem` is not reliably the `ListViewItem` when items are XAML-declared.**
  - **Shelf tile focus visual** overhung the art by the full 24 epx gutter. Container is now 96
    wide like the tile; `ItemWidth` stays 120 so gutter, columns and peek are untouched — the
    fix that doesn't trade a load-bearing number for a cosmetic one. Also closes the ~2 epx text
    overlap deferred to Phase I.
  - **The UWP csproj has no globbing** — new `.cs` files not listed in it are silently not
    compiled while MSBuild still reports success. Two E1 view-models built "clean" twice without
    being compiled at all. Now in CLAUDE.md as the project's second false-green-light trap.
  - Browse subcategories reordered to **Artists · Albums · Liked Songs · Playlists** (All Songs
    inserts at position 2 at E2); tile captions centred across all four tile templates; shelf
    strip geometry extracted to `SharedTemplates.xaml` so Home and Search share one definition.
  - `ErrorCodes.Annotate` moved from `PersonalLibraryService` (which now forwards) once a
    non-personal caller needed it.

- **Known and not fixed:** the crawl counter still advances in jumps of 200 (plan is to *tween
  the displayed number*, not shrink `PageSize` — 200 is deliberately under Subsonic's 500 clamp);
  `LocalFileSource.SupportedExtensions` omits `.opus` though the format mapper handles it;
  Home's "Add a source" empty state is gated wrong in both directions (deferred to Phase H — fix
  the condition, not the copy); **"Add to queue" on an empty queue may self-start playback** via
  `AutoPlay = true`, unconfirmed, and must be fixed with a guard rather than by flipping that
  flag (the visualizer tap's registration order already depends on it).

## 2026-08-04

- **Phase 1 — shell compiles.** Classic .NET Native UWP app project + hand-authored
  `TrivialiVisualizerEffect` `winmdobj` Windows Runtime Component project. Builds clean
  Debug and Release x64, launches on PC.
- **Phase 2 — visualizer tap validated on PC.** `MediaPlayer.AddAudioEffect` +
  `IBasicAudioEffect` tap proven against a local FLAC file and an HTTP stream, Debug and
  Release. Fixed: too-narrow `SupportedEncodingProperties` list (silently dropped the
  effect on 24-bit/88.2kHz audio), the tap not surviving repeated `SetQueueAsync` calls,
  unhandled exceptions on the audio pipeline thread.
- **Phase 3 — Subsonic proven end-to-end.** Real server (legacy API 1.16.1), real FLAC
  playback, visualizer tap active on the resulting stream. Fixed: `format=raw` needed
  explicitly or the server silently transcodes FLAC despite `maxBitRate=0`.
- **Phase 4 — background lifecycle + `ArtCache`.** Two-tier art cache (memory LRU + disk)
  wired up; `MemoryPressureManager` reacting to `AppMemoryUsageLimitChanging`. Verified
  against real Subsonic art (1080px now-playing cap, 300px grid cap).
- **Phase 5 — Jellyfin password auth proven end-to-end** against a real miniserver
  (connect, browse, play FLAC, art loads). Quick Connect: 3 of 4 legs curl-verified (the
  4th needs a human to approve a code from another device — still true). `ApiKeyAuthStrategy`
  written but unverified against a live server — still true. Emby not started.
- **Phase 6 — `LocalFileSource` complete, verified on real hardware** (a real local FLAC
  album: audio played, art appeared, track count matched). Fixed a latent race:
  `EnableVisualizerTap()` needed to run before any track was queued, not after — local
  sources open fast enough to expose it, remote sources' connect latency had been masking
  it.
- **Art disk-cache key bug found and fixed.** The disk cache was keyed on the full
  resolved art URI, which embeds per-session credentials (Subsonic's `s=`/`t=` salt,
  MediaBrowser's `api_key`) — so it never hit across launches, and with no eviction wrote
  a full second copy of the library's art on every relaunch. Re-keyed on stable
  `(SourceId, itemId, cap)` identity; added count-based LRU eviction.
- **Phase 6.5 — library index & cache, all items code-complete**: `LibraryIndex` (per-
  source album snapshots), `MusicLibrary` (the browse aggregate — crawl/merge/refresh-
  state machine), `AlbumKey`/`AlbumMerger` (normalization + dedup ranking),
  `TrackListCache` (per-album lazy track cache), `SourceRegistry`/`SourceReconnect`
  (config persistence + silent reconnect on launch), `Album.Sources[]` (merged-row
  provenance). Background/foreground lifecycle and `PlaybackEngine` both moved onto
  `App` as singletons.

## 2026-08-05

- **Phase 7a — Library + Album screens, real MVVM.** `CommunityToolkit.Mvvm` landed.
  Real Library (merged grid, source filter chips, sort toggle) and Album (hero, source-
  provenance pills, track list) screens replace all spike UI. Confirmed working by Noah.
- **Phase 7b — Now Playing, three visualizer states, OLED protection.** Ambient (dimmed,
  behind browsing) / Now Playing (full, with metadata) / full-screen (no chrome).
  Render-loop lifecycle fixed to gate on an explicit foreground/background signal rather
  than assuming `Loaded`/`Unloaded` covers app-level backgrounding. Sticky 60fps ambient
  toggle added (temporary home behind a dialog, pending Settings).
- **Phase 7c — Settings + add-source wizard.** Mockup-approved-before-code (comparable-
  app research + pixel spec). Settings rail (Sources & Library / Visualizer), three-page
  add-source wizard (kind → connect → Quick Connect), capability-probed auth picker.
  First F5 pass found and fixed: a stuck-state bug from a stale cached page instance,
  connect attempts with no real timeout/reason, an address field requiring an explicit
  `http://` prefix, unreadable default-theme form controls, and a silent local-playback
  failure path.
- **Fixed: MainPage/LibraryViewModel memory leak.** `MainPage` never disposed its
  `LibraryViewModel` on `Unloaded`, so every navigation back to Library left the old
  view-model's event subscriptions on the app-lifetime `MusicLibrary` singleton alive
  forever — pinning one decoded album-art bitmap per album in the library, per leaked
  instance. Fixed; `AlbumViewModel` hardened with the same `IDisposable`/`Unloaded`
  pattern pre-emptively.
- **Added: incremental crawl publishing + non-blocking add-source.** The add-source
  wizard no longer awaits the full first crawl before returning to Settings.
  `MusicLibrary` now publishes crawl pages progressively (throttled, unioned with
  whatever was already being served) instead of publishing once at the end, with a
  visible "Adding X — N albums so far…" progress line.
- **Fixed: Now Playing crash on open.** A bare `Resources["TvInkDimBrush"]` indexer in
  code-behind resolved against the page's own (empty) resource dictionary instead of
  `Application.Resources`, throwing a `COMException` on the very first progress tick.
- **Added: persistent mini-player strip on every browsing screen.** Extracted to a
  reusable `NowPlayingStripControl`; added to Album, Search, and Settings (previously
  only on Library) along with a `View`-button jump to Now Playing on each. Known issue:
  layout/overlap not fully settled yet — see `HANDOFF.md`.
- **Fixed: album-open latency.** `AlbumViewModel` awaited art before even starting the
  track-list fetch, so a near-instant `TrackListCache` disk hit stayed hidden behind
  the spinner for as long as (usually-uncached) art took. Split into two independent
  fire-and-forget loads.
- **Store-certification pass** (against an external architecture/cert review): added
  `privateNetworkClientServer` capability (LAN servers are private-network under UWP
  isolation, `internetClient` alone doesn't cover them) and
  `RequiresPointerMode = WhenRequested` (keeps Xbox's virtual mouse off by default).
  Everything else in the review was already conformant or a deliberate, documented
  deviation.
- **Fixed: Now Playing's Pause bug.** Root cause was structural, not a logic error:
  `NowPlayingPage` was the only page in the app with zero focusable elements and never
  called `.Focus()` on anything, so `KeyDown` (a routed/bubbling event) had no focused
  element to ever fire from — A and X were likely dead the whole time; B only worked
  because `SystemNavigationManager` handles it separately at the App level. Fixed by
  making the page itself the focus target (`IsTabStop`/`UseSystemFocusVisuals`), adding
  no visible focus chrome.
- **Added: Now Playing transport controls.** LB/RB for previous/next track, D-pad
  left/right for a new `PlaybackEngine.Seek(TimeSpan)` (coarse ±10s, clamped) — the
  agreed v1 seek surface, no scrub slider.
- **Added: Now Playing queue side panel.** Design-gated
  (`design/ui-plan-nowplaying-queue.html`, approved after dropping a row-number column
  and confirming past tracks stay visible). View toggles it, A jumps/plays, X removes,
  LB/RB reorders. `PlaybackEngine` gained `Queue`/`CurrentIndex`/`JumpTo`/`RemoveAt`/
  `Move`/`QueueChanged`; `QueueRowViewModel` and its `ObservableCollection` reconcile in
  place (no `Clear()`). This is the page's first-ever focusable UI, with an explicit
  open/close focus handoff back to the Pause fix's page-level focus sink.
- **Added: album/track context menus.** Design-gated
  (`design/ui-plan-context-menu.html`, revised once after Noah's feedback moved
  Settings out of the menu). Shared `Controls/ContextMenuControl.xaml` on Library/
  Search (album: Play now/Play next/Add to queue) and Album (same three, track-scoped).
  Menu is now the universal context-menu trigger everywhere, no longer a Settings
  shortcut. `PlaybackEngine` gained `AppendAsync`/`InsertNextAsync` (refactored around
  a shared `TryBuildItemAsync`/`InsertTracksAsync`); `MusicLibrary` gained
  `ResolveTracksAsync(Album)`, promoted out of `MainPage` to a shared home.
- **Added: Settings gear icon + cosmetic profile monogram.** Settings' new home,
  top-right of the Library header, wired into the grid's real XY-focus chain. Profile
  circle reads the signed-in Xbox gamertag (`Core/UserProfileInfo.cs`) — cosmetic only;
  real per-profile source/credential isolation turns out to already exist for free via
  OS-level `ApplicationData`/`PasswordVault` scoping, so it wasn't built as a separate
  feature. True concurrent multi-user was considered and rejected — doesn't fit a
  single-audio-stream player.

  Everything in this block is code-complete and builds clean Debug + Release (full ilc
  AOT pass) but **not yet run on hardware** — see `HANDOFF.md` for the specific
  per-item verification notes.

- **Quality-audit pass** — Noah ran the built app and filed a screenshot-by-screenshot
  UX/bug list (`Quality Audit 08052026.txt`) across Library, Settings, Add a Source, and
  the Subsonic/Jellyfin/Emby connect forms. Fixed:
  - **Grid tile math** (`MainPage.xaml`/`SearchPage.xaml`'s `AlbumGridView`/
    `ResultsGridView`): `ItemWidth` was double-counting the tile's own gutter against the
    `ItemContainerStyle` margin (147 = 131 tile + 16 margin, THEN another 16 margin on
    top) — only 5 of 6 spec'd columns fit, reading as left-aligned. `ItemWidth` now
    matches the tile's real content width (131) with the margin as the only gutter
    (131+13 × 6 = 864, PHILOSOPHY.md §9.4's safe box exactly, nothing left over).
  - **Grid tile artist-name clipping** (`Styles/SharedTemplates.xaml`): the artist row was
    a fixed 12 epx tall holding an 11px-font line — shorter than the font's own line
    height, so descenders got hard-clipped rather than trimmed. Bumped to 16.
  - **Source chip / Settings rail selected-item visual**: both `ListView`s were relying
    on the platform's default full-tile accent-fill for `IsSelected`, which didn't line
    up with either the chip's rounded pill or the rail's left-accent-bar treatment.
    Suppressed via `ListView.Resources` theme-brush overrides (a `Setter` can't target
    `Resources` directly - not a DependencyProperty); the Library chip now draws its own
    selected state (thin accent border, no fill) off a new `SourceFilterOption.IsSelected`
    reactive flag, mirroring `SettingsCategoryOption`'s existing pattern.
  - **Settings source-row Kind badge race**: `SettingsSourceRowViewModel.Kind` was a
    get-only property set once at construction; `RebuildRows()` reuses the same row
    instance across rebuilds (by SourceId, to preserve gamepad focus), so a row built
    before `LoadRegistryAsync`'s disk read finished kept `Kind=null` ("?"/"Unknown")
    forever even after the real Kind resolved. `Kind` is now an `ObservableProperty`,
    refreshed on every `RebuildRows()` pass like `PriorityLabel` already was.
  - **Quality badge widened from lossless-only to every track** (Noah's ask): the grid
    tile's format tag ("FLAC"/hi-res numbers, lossy hidden entirely) is now a 4-tier
    Max/High/Standard/Low Quality badge classified off an approximate MP3-equivalent
    bitrate ladder (`Converters/CommonConverters.cs`'s `AlbumDisplay.Quality` — AAC/Vorbis
    get lower cutoffs than MP3, since they're meaningfully more efficient per bit; best-
    guess approximations, not a citation-grade table). New Settings toggle ("Show quality
    badges", `Core/QualityBadgeSettings.cs`) opts back out of the whole thing.
  - **"+  Add source" chip-row shortcut** (`MainPage.xaml`) straight to the add-source
    wizard, so a first-run empty library doesn't need a Settings detour first.
  - **Hint bars → real 3-column Grid zones** (left/center/right) on `MainPage`/
    `SettingsPage`, replacing the `StackPanel` + `HorizontalAlignment="Right"`+margin
    hack HANDOFF.md had already flagged as fragile.
  - **Glyph centering** (Settings gear, Add-a-source "+"): bare `TextBlock`s with no
    `HorizontalAlignment`/`VerticalAlignment` default to top-left within their container,
    not centered — fixed on both, plus a `LineHeight`/`BlockLineHeight` trim for the
    small single-glyph cases where default line leading biased them further.
  - **Settings polish**: Merge Duplicates/Visualizer toggles' stray right-side gap fixed
    (`ToggleSwitch` reserves label width even with empty `OnContent`/`OffContent` —
    `MinWidth="0"` fixes it); source rows and the Add-a-source tile gained real
    background contrast (dashed-outline look replaced per Noah's call); priority label
    simplified "1st" → "1.".
  - **Add a Source / connect forms reflow**: `AddSourcePage` now a centered column with
    taller cards and more spacing (was overlapping text - "you" collided with the first
    card); `ConnectSourcePage`'s Subsonic/Jellyfin/Emby panels are now vertically AND
    horizontally centered as one block instead of pinned top-left; dropped the "just the
    address and port" helper line and renamed the field "Server Address & Port" for
    clarity.

  Two items from the same audit are flagged, not fixed: album art not populating until
  the first interaction after adding a fresh source (real repro needed, not a blind
  guess); the crawl-progress-text/header-collision bug (HANDOFF's own #2) stays parked
  behind the still-open toast-shape question in HANDOFF §4. All of the above builds clean
  Debug + Release (full ilc AOT pass) but is **not yet run on hardware**.

- **Quality-audit pass 2** — Noah reviewed the pass above and filed regressions plus a
  second round of refinements. **First pass verified on a real render this time** (app
  sideloaded and driven on the dev box, screenshots measured) rather than reasoned on
  paper — which is how the tile regression below was confirmed fixed rather than
  re-guessed. Fixed:
  - **Grid tile clipping — a regression introduced by pass 1.** `ItemWidth` is the panel's
    SLOT width and must include the gutter; pass 1 set it to the tile's own width (131)
    while also keeping a 13 epx container margin, so each slot's content box was 118 and
    every tile with its hard `Width="131"` got clipped 13 epx on the right — non-square
    art, and the "N sources" badge lost its right half. Slot is now 131 + 13 = 144, the
    container margin is gone entirely, and the tile is centred in its slot, so the 13
    splits 6.5/6.5 and the outer columns sit symmetrically. Verified on a real render:
    art measures exactly 131 units square, tile pitch exactly 144, 6 x 144 = 864 = the
    safe content box.
  - **Library header rebuilt as one inline row** (Noah's spec): Library / All Music /
    source chips / + Add source / Sort / Settings / Profile, every one of them centred on
    the same 32 epx band. It was previously two independently-anchored blocks, which is
    what made the bar read as inconsistent. The chips column is the only elastic one and
    is a `ListView`, so it clips and scrolls instead of overflowing into its neighbours -
    which also closes HANDOFF's header-collision bug (#2) structurally: adding a source
    can no longer shove the sort picker into the gear icon. Title "All Music" -> "Library"
    (the row already has an "All Music" chip). Chips are now rectangles matching the sort
    picker's shape/stroke/text colour exactly, via a shared `TvChromeStrokeBrush`.
  - **Crawl progress line moved** out of the header's band into its own band below it, and
    left-anchored under the title - the relocation half of bug #2's fix. Whether it should
    become toast-shaped instead is still the open question in HANDOFF §4, untouched.
  - **Scrollbar no longer crosses the Now Playing strip's separator.** The album grid ran
    to the literal bottom of the canvas, so its scrollbar did too. The viewport now ends
    exactly on the strip's border line (bottom margin 90) and the bottom scrim's gradient
    was steepened to reach full opacity at that same line, so content still fades out
    rather than hard-cutting. Same on `SearchPage`.
  - **Grid top margin 64 -> 82** so tiles scrolling past stop crowding the header.
  - **ToggleSwitch right-alignment — actually fixed this time.** Pass 1's `MinWidth="0"`
    could never have worked: the 154 epx minimum is hardcoded on a left-aligned Grid
    *inside the SDK's ControlTemplate*, not on the control, so the 44 epx knob always sat
    ~110 epx left of the control's right edge. Redefining `ToggleSwitchThemeMinWidth` in
    App.xaml re-points that lookup; a -12 margin absorbs the template's fixed spacer
    column. Verified on a real render - the knobs now sit flush against the card padding.
  - **Settings refinements**: cards behind the toggle rows (matching the source cards
    Noah approved); the priority ordinal moved ahead of the kind badge where he'd
    originally asked for it, instead of sitting next to the status with no relationship;
    every status now carries a state-coloured dot (green/amber/red/muted) instead of only
    Offline having one; "Settings" title given real clearance above the rail; the Add-a-
    source tile's icon aligned to the source rows' badge column.
  - **Header row height un-fixed (follow-up).** `Height="32"` on the header Grid silently
    squeezed the source chips: a `ListViewItem` carries presenter chrome on top of its
    content, so a 30 epx chip plus chrome exceeded 32, the non-scrolling viewport clipped
    the difference, and the chip's Border arranged at ~22 epx. Measured on a real render:
    chips at y 80..110 against the button's y 74..118 - the chips read as "sitting lower"
    because their box was shorter, not mispositioned. The row now sizes to its tallest
    child; all four header controls re-measured at y 80..124 (exactly 30 epx), edges
    pixel-identical.
  - **"+ Add Source" button content**: the "+" is now a bold accent-coloured `Run` sharing
    one `TextBlock`/baseline with the label rather than a separate centred element (two
    independently-centred text elements can't align, since "+" draws around the font's
    math axis and letters sit on the baseline), and the label is title-cased so its ink
    box is all cap-height and therefore symmetric about the line centre.

## 2026-08-07 — Phase B: personal-library foundation + track-level failover

- **New project `Lanternfish.Personal`** (netstandard2.0, no `Windows.*` usings) holds
  the durable client store for playlists/Likes (`TrackReference`/`PlaylistEntry`/
  `Playlist`/`LikeEntry`, per COMBINED-PLAN.md's Decision 2/3) plus `TrackFailoverResolver`,
  a pure candidate-list walker. `PersonalLibrarySerializer` hand-writes/reads the one JSON
  envelope with `Utf8JsonWriter`/`JsonDocument` (never `JsonSerializer`), same discipline as
  `SourceRegistry`/`LibraryIndex`. Unlike `SourceRegistry.SaveAsync`'s silent
  `catch { /* best-effort */ }`, `PersonalLibraryStore.SaveAsync` returns an observable
  `PersistResult` — a write failure reaches the caller instead of being swallowed, per
  Phase B's explicit requirement that personal listening data not inherit source
  configuration's silent-loss tradeoff.
- **New project `Lanternfish.Personal.Tests`** (net10.0, xunit, plain `dotnet test`,
  same "different stack, different rules" territory as `VisualizerHarness`) — 15 tests
  covering serialization round-trip, duplicate playlist entries surviving intact,
  schema-mismatch/corrupt-file handling, unavailable entries staying present rather than
  being dropped, candidate-order-respecting fallback, and the write-failure-surfaces-to-
  caller behavior above. First test project/test coverage anywhere in this repo.
- **Track-level failover wired into `PlaybackEngine`** — `MusicLibrary.ResolveTracksAsync`
  now returns the full `TrackMergeResult` (ranked candidates) instead of discarding
  everything but the winner; `PlaybackEngine.SetQueueAsync`/`InsertTracksAsync` (and their
  `AppendAsync`/`InsertNextAsync` wrappers) take `TrackMergeResult` entries and try every
  candidate in rank order via `TrackFailoverResolver` before giving up on a track. New
  `MediaPlayer.MediaFailed` subscription — previously absent entirely (confirmed by a full
  read, flagged in HANDOFF/COMBINED-PLAN by name) — fails over to the next untried
  candidate for whatever's currently playing, or skips the track if every candidate is
  exhausted, raising a new `PlaybackError` event (a seam, not yet consumed by any UI —
  that's a later phase). `TrackRowViewModel` now keeps `Candidates`, not just `Primary`, so
  `AlbumPage`'s single-track menu actions can pass the full failover list through too.
- Builds clean Debug and Release (full `ilc` AOT pass) with the new `ProjectReference`.
  Live source-outage failover isn't independently hardware-verifiable without a real
  multi-source dropout, so it stays reasoned-not-yet-hardware-confirmed in HANDOFF, same as
  the rest of the still-pending Phase 0 F5 pass.
- No UI work in this phase — playlist/Likes screens are Phase D. `PersonalLibraryBackend`
  (the WinRT-backed `IPersonalStoreBackend`, over `ApplicationData.Current.LocalFolder`) is
  built but not yet instantiated anywhere app-wide; there's no consumer until Phase D.

## 2026-08-08 — Phase C: Artists grid, jump bar, mode switch

Design-gate-approved 2026-08-07
([`design/ui-plan-artists-songs-jumpbar.html`](design/ui-plan-artists-songs-jumpbar.html)),
built 2026-08-08.

- **`MainPage`'s static "Library" title is now an Albums/Artists mode switch** (two
  `ToggleButton`-style pills, `LibraryViewModel.LibraryMode`) — same page, no new
  `Frame.Navigate` destination. My Music is deliberately not a third pill yet (Phase D's
  scope; shipping an empty one would be the "disabled/misleading placeholder" the design
  doc argues against for All Songs, generalized).
- **The live source-filter chip row and persistent "+ Add source" button are retired**,
  per the design gate's own revision — the direct cause of two real header-overflow bugs
  previously (CLAUDE.md's locked-decisions table). Add Source is onboarding-only now
  (`LibraryViewModel.ShowAddSourceButton`, visible only while zero sources are configured).
  Per-source enable/disable moves to Settings — scoped, **not built this phase**.
- **New Artists grid** — `LibraryViewModel.DisplayedArtists`/`RebuildArtists` groups the
  same merged album list Albums mode already shows by
  `AlbumKey.ForArtist(album.Artist)` (`ViewModels/ArtistSummary.cs`), the same
  normalized-string exact-match policy `AlbumMerger` already uses for albums — no new
  fuzzy-matching machinery. Reuses the Albums grid's exact 131/144/6-column/864-box tile
  math (PHILOSOPHY.md §9.4) via a new `ArtistTileTemplate`
  (`Styles/SharedTemplates.xaml`) that typesets the full artist name in a
  `Viewbox Stretch="Uniform" StretchDirection="DownOnly"` rather than per-character-width
  math — real text shaping, handles any script/RTL/combining marks for free, per Noah's
  explicit ask not to hard-code Latin-script assumptions. No artist-photo backend exists
  yet, so every tile renders this fallback today.
- **New jump bar** (`Controls/JumpBarControl.xaml`, `LibraryViewModel`'s
  `JumpBarEntries`/`ShowJumpBar`/`StepLetter`/`JumpToEntry`, `Core/JumpBarKey.cs` for
  script-agnostic first-grapheme bucketing via `StringInfo`) — lives inside the existing
  48 epx right safe-area margin, never touches the grid's content box. **LB/RB** step the
  previous/next non-empty letter from anywhere on the page — the source-filter row's old
  LB/RB meaning, now free. The rail is reachable via ordinary XYFocus geometry (no manual
  wiring); B while the rail has focus returns to the grid instead of navigating back
  (mirrors the existing context-menu-open KeyDown pattern). Shown only when the active
  list has more than 12 entries, and only for the Alphabetical sort in Albums mode
  (Recently Added has no letter-ordering promise to keep).
- **New `ArtistPage`** — artist → its albums (reusing `AlbumTileTemplate`/
  `AlbumTileViewModel`, same art realize/release discipline) → back, via a plain
  `Frame.Navigate` and the app's existing B/Escape → `Frame.GoBack` wiring. `X` plays the
  whole artist (every album's tracks, queued in title order) through a new shared
  `ArtistPlaybackHelper`, used by both `MainPage`'s Artists grid and `ArtistPage` itself.
- `ViewModels/AlbumTileReconciler.cs` — `LibraryViewModel`'s existing O(n)
  reconcile-in-place algorithm (Remove/Insert/Move, never `Clear()`) extracted verbatim so
  `ArtistPage`'s own album grid can reuse it instead of a second hand-rolled copy.
- PHILOSOPHY.md §9.6's stale "Artists view: deliberately absent" line and §3's superseded
  filter-chip bullet both now point back to the design doc/this entry instead of silently
  contradicting the shipped code.
- Builds clean Debug + Release (full `ilc` AOT pass). **Not yet hardware-verified** —
  COMBINED-PLAN's Phase C calls for a focused controller checkpoint (Artist/Album
  navigation, jump-bar entry/exit, back navigation) specifically, not a full Phase 0
  re-run; Phase 0 itself stays paused per Noah's 2026-08-07 call, so this isn't bundled
  into it by default.
- **Deliberately NOT done this phase**: My Music mode, Settings-side per-source
  enable/disable, an Artists-grid context menu (no artist-scoped actions exist yet).

### Phase C follow-up fixes (same day, found reviewing the above)

- **Jump bar destroyed gamepad focus during a crawl.** `RebuildJumpBar` rebuilt its
  collection with `Clear()` — a `Reset`, which drops every container in the bound
  `ListView` — and it runs on every coalesced album change, i.e. roughly once a second for
  the length of a crawl. Exactly CLAUDE.md's "reconcile in place, never `Clear()`" rule,
  broken in new code by a comment that claimed the rail was a non-virtualizing
  `ItemsControl` when the XAML says `ListView`. Now reconciled in place, with
  `JumpBarEntryViewModel` made mutable/observable so entries survive; `JumpBarControl`
  keeps container `IsEnabled` in sync via a per-entry `PropertyChanged` subscription, since
  `ContainerContentChanging` no longer re-fires for an already-bound item.
- **`RebuildArtists` ran on every rebuild even in Albums mode** — at the 20,000-album
  target that's re-grouping the whole library and sorting ~5,000 artists per second, on the
  UI thread, for a collection nobody is looking at. Same shape as the bug the 2026-08-07
  scalability pass fixed. Projections are now rebuilt per active mode only.
- **The `#` overflow bucket rendered last but sorts first.** Both displayed collections sort
  `OrdinalIgnoreCase`, where digits and punctuation precede letters — so `#`'s `FirstIndex`
  was ~0 while it sat at the bottom of the rail, making LB/RB stepping jump *backwards* on
  the last step. The rail was quietly lying about ordering, which is the exact correctness
  bug the design gate's collation note warns about. `#` now leads the rail.
- **Global accelerators died while the jump bar had focus** — the rail's key handler
  returned unconditionally, swallowing Y (search) and View (Now Playing). It's not a modal
  overlay, so it now intercepts only B and lets everything else through.
- **"+ Add Source" flashed on every launch.** Sources register asynchronously after
  `MainPage` is constructed, so "are there zero sources?" was answered wrong for a moment
  and the onboarding-only button appeared then vanished — the layout shift PHILOSOPHY.md's
  P2 argues against. New `App.SourcesRestored` flag/event gates the question until the
  launch-time reconnect has actually finished.
- `ArtistPage` gained the `Unloaded` → `Dispose` wiring CLAUDE.md's convention calls for,
  which also releases its tiles' decoded bitmaps promptly (page teardown never recycles
  containers, so `ContainerContentChanging` never fires to release them).

## 2026-08-08 — Phase D: client playlists, Liked Songs, shuffle/repeat

- **`PersonalLibraryService`** (`Core/Library/`) — the app-lifetime singleton over Phase B's
  `PersonalLibraryStore`, which that phase deliberately built and left uninstantiated as "a
  seam, not a feature." Owns the live `Playlists`/`Likes` collections, mutate-then-persist
  sequencing, and **rollback on a failed save**. Every mutation returns an observable
  `PersistResult` and every call site routes it to an on-screen line — that is Phase D's
  stated exit condition, and the reason Phase B built a store that reports failures instead
  of copying `SourceRegistry.SaveAsync`'s silent swallow.
- **`PersonalLibraryEdits`** (portable `Lanternfish.Personal` assembly) — the pure list
  transforms behind every playlist edit, deliberately placed there rather than in the UWP
  project *because that's the half that can be unit-tested*. **11 new tests** (26 total,
  all green) cover the cases where "obviously correct" and "correct" diverge: removing one
  of two duplicate entries by `EntryId`, moves in both directions, out-of-range moves
  clamping instead of throwing, and an edited playlist surviving a serializer round-trip
  with its duplicates intact.
- **`PersonalTrackResolver`** — turns stored `TrackReference` candidate lists back into
  playable `TrackMergeResult` queue entries by synthesizing `Track`s from identity plus the
  stored display snapshot. This is the payoff of Decision 2's "store identity, never a
  stream URL," and it works because all three sources resolve a stream from `track.Id`
  alone (verified by reading each `ResolveStreamUriAsync`). Art is resolved best-effort so a
  playlist-played track still gets in-app and SMTC artwork.
- **My Music** — the third mode pill, with Liked Songs and Playlists sub-tabs. **All Songs
  is deliberately absent**, per COMBINED-PLAN Decision 4's "no disabled or misleading All
  Songs placeholder": it has no backing index until Phase E. New `MyMusicViewModel`,
  `PersonalTrackRowViewModel` (shared by Liked Songs and playlist detail),
  `PlaylistTileViewModel`, `PlaylistTileTemplate`, `PersonalTrackRowTemplate`. Unavailable
  entries dim and gain an inline tag but stay visible and selectable — Decision 2 made
  concrete.
- **`PlaylistPage`** — detail view with focusable Play/Shuffle header buttons (a list-header
  action, not transport chrome, so PHILOSOPHY.md §7 doesn't apply), LB/RB reorder, and a
  Menu overflow for remove / move-to-top / rename / delete. Reorder explicitly re-focuses
  the row at its new index, pre-empting the focus-loss bug HANDOFF already describes for
  Settings' equivalent.
- **Like / Add to playlist** in the existing context menus. Like is offered on *track* rows
  only, never on an album tile: a like is per-track, so an album-level Like would silently
  create a dozen invisible rows. "Add to playlist…" reuses the same context-menu control
  for its second pass rather than introducing a nested flyout.
- **Shuffle and repeat** — `PlaybackEngine.Shuffle` delegates to
  `MediaPlaybackList.ShuffleEnabled` (so `Queue`/`CurrentIndex`/the queue panel keep
  describing the real user-visible order) and `RepeatMode` Off/All/One maps onto the two
  separate platform knobs it actually takes. Exposed through Now Playing's **Menu** overflow
  with a persistent state line — the only placement that neither rebinds a locked button
  (Y is reserved for Search app-wide) nor adds the focusable transport chrome §7 rules out.
  Plus **save queue as playlist**.
- **`PlaybackError` finally has a consumer** — Phase B raised it as a seam with nothing
  listening; Now Playing now reports a skipped track and how many sources were tried.
- **New `Controls/TextPromptControl`** for playlist naming — modelled on the app's proven
  context-menu modal shape rather than `ContentDialog`, which would fight the dark
  960×540 Viewbox canvas and render text at the wrong effective size.
- Builds clean Debug + Release (full `ilc` AOT pass). **Not yet hardware-verified.**

### Bug found and fixed in passing: the keyboard back shortcut ate typed input

`App.xaml.cs`'s dev-convenience `CoreWindow.KeyDown` handler treated Escape **and the
literal "B" key** as back-navigation, unconditionally. `CoreWindow.KeyDown` fires *before*
XAML's routed chain, so no page or control could suppress it. Two real consequences, both
shipped and unnoticed since the literal-B alternate was added 2026-08-07 (a controller
never hits this path, and keyboard use was only ever meant for quick dev testing):

- **Typing "b" in Search's query box navigated away from the page.**
- **Escape dismissed the page instead of an open context menu** on any page with a back
  stack.

Fixed with `Core/ModalOverlayState.cs` (a small open-overlay counter the context menu and
text prompt push/pop) plus a focused-element check, so the shortcut stands down when a text
field has focus or a modal is up. Gamepad B was never affected — it routes through
`SystemNavigationManager`, which a handled `KeyDown` does suppress.

## 2026-08-08 — Phase G built: Home, the three-tab shell, Browse, schema v2, error codes

Builds clean Debug + Release (full `ilc` AOT), **45/45 tests green** (26 existing + 19 new).
Console-unverified like everything since Phase 0 — but unlike previous phases, the layout
numbers here **were checked against a real render on the dev box**, which is what caught the
one geometry bug below.

- **The three-tab shell.** `Controls/TopNavControl.xaml` — Home · Browse · Search as
  icon+label pills, shared by all three pages so the row is defined once, with the gear and
  profile monogram moved into it out of `MainPage`. Glyphs are Segoe MDL2 (`E80F`/`E8F1`/
  `E721`), and the gear switched from a literal `U+2699` to `E713` so the row is one font.
  **Level 1 is the navigation `Frame`** — the platform guarantees one live page — and level 2
  is a single enum on Browse. There is no app-level "which tab" field that could disagree with
  anything.
- **Pop-don't-push back stack** (§02), implemented by trimming `BackStack` down to the target
  and calling `GoBack()` **once**, not by calling `GoBack` in a loop — a loop runs one page
  transition per pop, flickering through intermediate pages and constructing/destroying
  view-models that subscribe to app-lifetime singletons on the way. **Verified on a real
  render**: Home → Browse → Search, then activating Home, collapses the stack to empty rather
  than growing it to three.
- **`HomePage` + `HomeViewModel`** — shelves rendered from a persisted `{kind, enabled, order}`
  list. Six shelf kinds ship; "Top artists" does not, and the `PlayCount` counter that would
  back it does (§04 — "top" derived from a 12-entry history would be "what you happened to
  start recently" presented with the authority of a statistic).
- **`Controls/ShelfControl.xaml`** — one horizontal shelf, 96 epx art on a 120 epx pitch,
  7 tiles plus a 24 epx peek of the 8th. Pitch is the **slot**; the gutter lives in the slot,
  never as a container margin (CLAUDE.md's grid-tile-math rule). One deliberate difference from
  the album grid, re-derived rather than copied: tiles are **left**-aligned in their slot, not
  centred, because this strip deliberately overflows to create the peek — centring would have
  halved it to 12 epx. Measured off a real render: pitch 120, art 96, peek 24, exact.
- ⚠ **A geometry bug the approved mockup's arithmetic hid, found by rendering it.** §03's
  `tile = art + 4 + 13 (title) + 11 (subtitle)` takes those two text numbers from the mockup's
  CSS, which sets `line-height` *below* `font-size`. In a browser that is harmless. Here the
  row sits inside a clipping `ItemsWrapGrid` slot, so **every tile's subtitle had its
  descenders hard-cut** on the first render — the same failure `AlbumTileTemplate`'s row 3 hit
  and fixed (12 → 16). Re-derived from §03's real constraint
  (`2 × (36 + tile) + 15 + peek ≤ 358`, so every +1 on tile costs 2 on the peek): tile is now
  **127** (96 + 3 + 15 + 13), keeping art at 96 and paying for it with the third shelf's art
  sliver (18 → 12). Both text rows now carry explicit `LineHeight` + `BlockLineHeight` so this
  cannot silently regress when a font size is touched.
- **The frozen random sample.** "From your library" is drawn **once** per page instance and
  held as merged album *keys* (not `Album.Id`, which changes when a merge winner changes).
  A crawl publishes ~1/second and rebuilds every shelf; re-sampling per rebuild would reshuffle
  tiles under the player's thumb and destroy the focused container each time. Withheld entirely
  while the library is still crawling — a sample over a partial library is worse than none.
- **Focus restore by identity, not index** (`Core/HomeFocusMemory.cs`). The trap §09 names
  fires in the most common case there is: you play an album, come back, and it is now *first*
  on Recently played, so a remembered index points at whatever it displaced.
- **`MainPage` → `BrowsePage`, and the mode-plus-sub-tab structure is gone.** `LibraryMode`
  and `MyMusicSection` collapsed into **one `BrowseCategory` enum**. That is not tidying: the
  2026-08-08 "No liked songs yet painted across the Albums grid" bug existed precisely because
  those were two peer fields in one view-model that four content views ANDed by hand, and one
  site forgot half the condition. With one enum there is no second condition to forget — the
  bug is now unrepresentable. `MyMusicViewModel` lost its `Section` field entirely.
- **A live overlap bug fixed structurally**, found reading `MainPage.xaml` during the gate:
  `SubTabPanel` (`Margin="48,60,48,0"`) and `RefreshProgressText` (`Margin="48,72,48,0"`) were
  both top-left-anchored and **overprinted each other during a crawl in My Music mode**. Both
  now live in one three-zone `Controls/StatusRowControl.xaml` (`Auto`/`*`/`Auto`) at the same
  y on *every* tab — Noah's call, so crawl progress doesn't jump when you switch tabs.
- **`RecentEntry` + schema v2** in the portable `Lanternfish.Personal` assembly, recorded
  per **container** (album/artist/playlist/Liked Songs), never per track — `PersonalLibraryStore`
  rewrites the whole document per mutation, so per-track history would rewrite the
  playlists-and-likes file once per song forever. Deduped by `(kind, containerKey)`, moved to
  front with an incremented count, capped at 12. Hand-written `Utf8JsonWriter`/`JsonDocument`;
  kinds serialized as **strings, never ordinals**, so inserting an enum case can't silently
  reinterpret stored rows.
- ⚠ **`CurrentSchemaVersion` 1 → 2 needed a readable-version RANGE, not a bumped constant.**
  `Decode` required an exact match and returned an empty document plus a "could not be read"
  warning otherwise. Bumping the constant under that rule would have told **every existing
  user their personal library was corrupt and started their playlists and likes over** on the
  first launch after the update. v1 and v2 differ only by two added arrays, so a v1 file now
  decodes as a valid v2 document with those empty. There is a test for exactly this.
- **Error codes** (`Core/ErrorCodes.cs`, §06) — `XMP-<AREA><nn>`, append-only, never
  renumbered or reused, never derived from type names or paths (anything derived changes under
  refactoring, which is exactly when a stale bug report is being read). Wired through every
  personal-store persist. **History writes get a code, not an exemption** — the design gate's
  rev 1 proposed making them the one silent failure and Noah ruled no exception, so Phase D's
  "every persist failure is observable" rule stays absolute.
- **Search promoted to a tab**; `Y` unchanged and still opens it from anywhere (speed
  affordance vs. discovery affordance, §08). Its hint bar drops its own `Y Search` entry and
  gained real left/center/right zones.
- **Launch retargeted to `HomePage`.** ⚠ Phase H inherits a constraint: onboarding must finish
  with `Navigate(typeof(HomePage))` **and clear `rootFrame.BackStack`**, or B on Home walks a
  brand-new user back into the welcome flow.
- **Deliberate deviations from the approved design, all documented in the code:**
  `ShelfTileReconciler` is a second instance of `AlbumTileReconciler`'s algorithm rather than a
  call into it (that file is typed to `AlbumTileViewModel`/`Album.Id`, and three of the six
  shelf kinds hold no albums); `ShelfTileKind.Track` was added because §04's catalog lists a
  shelf of liked *songs* while §09's controller table only assigns A to album/artist/playlist;
  and an empty shelf **collapses** rather than being removed from the bound list, which
  satisfies §04's "omitted entirely" visually while keeping the outer list stable during a
  crawl.

## 2026-08-08 — Phase G design gate approved; incremental publishing found dead and fixed

**Design gate for Phase G (Home) went through two revisions and is approved** —
[`design/ui-plan-home.html`](design/ui-plan-home.html). No Phase G code exists yet; this
entry records the approved shape and one shipped-code bug the design discussion surfaced.

- **Navigation IA settled, superseding both the shipped structure and the interim agreement
  in HANDOFF's START HERE banner.** Top level is **three tabs — Home · Browse · Search**,
  as three pages. Browse owns the subcategories **Albums · Artists · Liked Songs ·
  Playlists** (Songs inserted at E2). This replaces the previously-agreed flat
  `Home | Albums | Artists | Songs | Playlists`, and it also **reverses that agreement's
  "Liked Songs pinned as the first entry inside Playlists"** — Liked Songs is a peer
  subcategory again.

  Rev 1 proposed the flat row and argued *against* a two-level nav, on the grounds that it
  re-creates the mode-plus-sub-tab structure behind the 2026-08-08 "No liked songs yet
  across the Albums grid" bug. Noah overruled it with the better argument: a flat row must
  expose Albums and Artists while hiding Songs until E2, which is incoherent, and adding
  Songs later makes six pills. Under a Browse container, Songs appears as a subcategory and
  the top row never changes — which dissolves rev 1's "the Songs pill can't ship in G"
  contradiction rather than working around it. Header worst case also drops from ~777 of
  864 epx (flat, post-E2) to ~498.

  The objection was answered structurally rather than waved off: **each level of the
  hierarchy is owned by a different mechanism** — level 1 is the navigation `Frame` (the
  platform guarantees exactly one page is live), level 2 is a single `BrowseCategory` enum
  on `BrowsePage` alone. No two app-level values *can* disagree, which is stronger than the
  flat row managed, since there mode and sub-tab both still lived on `MainPage`.

- **⛔ `MusicLibrary`'s incremental publishing never ran, once, since it was written.**
  Found while checking Noah's report that the crawl-progress line "just always says 0 until
  the whole library loads." `PublishPageAsync`'s throttle initialised `lastPublishMs` to
  `long.MinValue` and then evaluated `elapsed - lastPublishMs < 1000`. That subtraction is
  `elapsed + 2^63`, which overflows `long`; this csproj sets no
  `CheckForOverflowUnderflow`, so it wrapped **silently** to `elapsed - 2^63` — negative for
  every possible `elapsed`, so the guard was always true. It returned *before* the line that
  advances `lastPublishMs`, so it never self-corrected either.

  Consequences, both live since 2026-08-05: the album grid did **not** fill progressively
  during a crawl (the whole library appeared at once at the end), and `CrawlProgressCount`
  stayed at the `0` set at crawl start, which is the "0 albums so far…" Noah saw. The
  feature was written, reviewed, and dead the entire time. **Fixed** — first-publish is now
  a `bool`, not a sentinel folded into arithmetic. This also means the fallback Noah
  proposed (drop the count, show a spinner and "this might take a while") is not needed:
  the real count was always obtainable.

- **Approved alongside the gate, both to be built in Phase G**: crawl progress moves into a
  three-zone status row at the same y on *every* tab (it currently sits at y72 on the
  library and would have sat in Browse's subcategory row — two different places); and
  **user-visible error codes** (`XMP-<AREA><nn>`, central append-only `const string` file,
  never renumbered or reused, never derived from type names or hashes) so a failure quoted
  in a GitHub issue resolves to one call site. Noah also ruled that Phase D's
  "every persist failure is observable" rule stays **absolute** — history writes get no
  exemption, they get a code.

- **Also found by reading, fixed structurally by the above rather than patched now**:
  `SubTabPanel` (`Margin="48,60,…"`, y≈60–80) and `RefreshProgressText`
  (`Margin="48,72,…"`, y≈72–87) are both top-left anchored at x=48, so during a crawl in My
  Music mode they overprint. Phase G deletes the My Music mode and gives the row real
  zones, which removes the collision rather than nudging a margin.

Builds clean Debug + Release (full `ilc` AOT), 26/26 tests green. Still hardware-unverified,
like everything else on the stack.

## 2026-08-08 — bugfix pass ahead of the F5 pass

Per Noah's call to run bugfixes/hardening before the controller pass rather than opening
Phase E. Items from HANDOFF's F5-pass punch list; the app-side fixes are still
hardware-unverified like everything else on the stack — builds clean Debug + Release (full
`ilc` AOT), 26/26 tests green.

- **Settings LB/RB reorder focus-loss, fixed.** Same failure class Phase D had already
  pre-empted on `PlaylistPage` (`MoveFocusedEntryAsync`): a `ListView`'s virtualizing panel
  doesn't reliably keep the same *container* focused across `SettingsViewModel.MoveAsync`'s
  `ObservableCollection.Move`, even though the row *instance* is reused. `SettingsPage_KeyDown`
  now locates the row's container at its new index after the move
  (`RowsListView.ContainerFromIndex`) and calls `.Focus(FocusState.Programmatic)`, deferred
  one dispatcher tick since the container isn't realized synchronously right after the move —
  copied straight from the `PlaylistPage` reference implementation.
- **Now Playing strip's clipped duration, fixed.** `NowPlayingStripControl.xaml`'s time
  column was a fixed `Width="46"` holding `"{position} / {total duration}"` with no
  `TextTrimming` — nowhere near enough for `"M:SS / M:SS"` at 10.5px Consolas (~70-90px), so
  trailing digits were clipped rather than trimmed. Switched the column to `Width="Auto"`;
  the control's title column is already `*`-sized so it absorbs the difference with no
  other layout change needed.
- **`SubsonicSource._password` dead field, deleted.** Only ever written (in the
  constructor, to seed `_token`'s MD5 hash) and never read afterward — flagged for deletion
  "next time that file is touched" in an earlier pass.
- **`cymatic-fold.hlsl` dangling visualizer manifest entry, deleted** — confirmed with Noah
  first (fiancée's thread) since it's creative-authoring territory, not app code. Confirmed
  pre-existing since the very first VisualizerHarness commit, not a regression from the
  recent 37-scene batch. Turned up a bigger finding while verifying: the real files are
  `cymatic-fold-nebula.hlsl`/`cymatic-fold-radiant.hlsl`, both on disk, **neither ever wired
  into `scenes.json`** — left unwired (Noah had no preference; `displayName`/measured `notes`
  are the author's call). See `docs/visualizer-harness-log.md`'s 2026-08-08 update.
- **100 visualizer scenes, wired.** Separately, Noah asked to copy `E:\scenes` (105 files,
  100 `.hlsl`) over the project's scenes folder to "ship with 100 off the jump." 92 were
  already byte-identical to what's in the project; copied just the 8 net-new files rather
  than a blind overwrite, and generated `scenes.json` entries for all 51 previously-unwired
  files (mechanical: id/file from filename, title-cased displayName, tier "both", the
  standard "TBD ms @1080p on TBD GPU" notes) rather than copying `E:\scenes`'s own
  `scenes.json`, which was a stale 50-entry snapshot that still had the dangling
  `cymatic-fold` entry. `scenes.json` now covers all 100 files, zero dangling references,
  zero duplicate ids. Also copied Noah's own per-scene critique notes
  (`visualizer-audit.txt`) — new content, directly useful for the "half need mild tweaks,
  half need a redo" pass he described.

### Settings-side per-source enable/disable

The one item on this pass's punch list that was a real feature, not a bugfix — went through
a written design proposal and Noah's approval first, per CLAUDE.md's design-gate convention
for new UX surface. His approval added two requirements beyond the initial proposal:
re-enabling a source should restore its last-cached snapshot instantly rather than forcing a
full network re-crawl, and each source needs a manual "Refresh now" for troubleshooting.

- **`LibraryRefreshState` gains `Disabled`.** Deliberately its own state, not a repurposed
  `Offline` — "the user turned this off" and "we tried to reach it and failed" must not
  share one label/icon. `ComputeAggregateState` excludes `Disabled` sources from every one
  of its rules (not just given its own bucket) so one disabled source among otherwise-healthy
  ones can't quietly prevent the aggregate from ever reading `Offline`, and the degenerate
  "every source disabled" case correctly falls through to `Empty`, matching what
  `BuildMerged` reports (an empty `Albums` list) in that state.
- **`MusicLibrary.SetSourceEnabledAsync(sourceId, enabled)`** — the live half. Disabling
  cancels any in-flight crawl and drops the source from `BuildMerged`/`RefreshAllAsync`/
  `RefreshStaleAsync` via a new `SourceEntry.IsEnabled` flag (`volatile`, same reason
  `Albums` already is: read outside the lock via a snapshot array, same as `Albums`), but
  leaves the `SourceConfig`/credential untouched — re-enabling needs no re-auth. Enabling
  restores whatever's already cached in `entry.Albums` to the merged view **synchronously**
  (Noah's "instant" requirement), then kicks an unawaited background `RefreshSourceAsync` to
  bring it current. Idempotent (a no-op if already at the requested state) because
  `ToggleSwitch.Toggled` in UWP fires again when its bound `IsOn` updates programmatically —
  exactly what happens right after this method's own state change reaches the row.
- **`SourceConfig.Enabled`** (default `true`, so a pre-existing registry file loads every
  source enabled, no schema version bump needed — same "missing means true" convention
  `SourceRegistrySnapshot.MergeDuplicates` already uses). `App.xaml.cs`'s
  `SilentReconnectAsync` applies it after `EnsureLoadedAsync` (which unconditionally sets
  `Ready` on every entry it loads a snapshot for — applying disabled state any earlier would
  just get overwritten) and before `RefreshAllAsync` (which already skips disabled entries
  on its own). A disabled source still gets one `ConnectAsync` at cold launch like every
  other configured source — deliberately not optimized away, since e.g. `SubsonicSource`'s
  `IsOpenSubsonic` flag is set inside `ConnectAsync` and skipping it risks a real correctness
  regression for a startup-latency saving nobody asked for.
- **Settings UI**: each source row gets a refresh glyph (hidden while disabled — a
  visible-but-inert button just invites "why didn't this do anything?") and a ToggleSwitch,
  both **`IsTabStop="False"`** — deliberately not new gamepad XYFocus stops. This row already
  has an established controller model (the `ListViewItem` itself is the one focus target;
  X/LB/RB act on whatever row has focus) and every other button is already spoken for (Y is
  reserved app-wide for Search, B is back) — so gamepad access to both actions is via a new
  **Menu-triggered contextual overflow** (`SourceContextMenu`), the same convention every
  other screen in this app already uses, mirroring `PlaylistPage`'s `EntryContextMenu`
  wiring (including its `GamepadB`-closes-the-menu and refocus-on-close handling) rather than
  inventing new per-row focus topology. Mouse/pointer users get the toggle/button directly,
  which matters for this app's PC/dev-box workflow as much as the console one.

## 2026-08-08 — shipped-UI bug fixes + review of the same day's enable/disable work

Two bugs Noah caught by launching the build, plus three found reviewing that day's earlier
work before the F5 pass. Builds clean Debug + Release (full `ilc` AOT), 26/26 tests green.

### "No liked songs yet" painted across the Albums grid (Noah's screenshot)

**Root cause: four My Music surfaces gated on the sub-tab but never on the mode.**
`MyMusicViewModel.IsLikedSongsSection`/`ShowLikedEmptyState` answer *"which sub-tab is
selected"*, and `Section` defaults to `LikedSongs` and stays there — so they are **true in
Albums mode too**, and anything bound straight to them renders over the album grid.

The empty-state text was only the *visible* half. `LikedSongsListView` and
`PlaylistGridView` carried the identical binding and were invisible purely because both
collections happened to be empty — **the first liked song would have started spilling real
rows onto the Albums grid.** The correct pattern already existed six lines away in the same
file (`ShowLikedSortCombo`/`ShowNewPlaylistButton` both AND the mode in); it just never got
carried down to the content. Fixed with mode-gated `ShowLikedSongsList`/`ShowPlaylistsGrid`/
`ShowLikedEmptyState`/`ShowPlaylistsEmptyState` on `LibraryViewModel` (UWP has no
multi-binding, so the AND has to happen in the view-model, not XAML).

### Spinner + "Finding your music…" over a library with nothing to find (Noah's report)

`MusicLibrary.State` collapses *"crawling, nothing indexed yet"* and *"there is nothing to
crawl at all"* onto the same `Empty`, and the spinner bound straight to that — so a fresh
install with zero sources sat under a `ProgressRing` promising music that was never coming.
PHILOSOPHY.md §5.5 says a spinner is *legal* in `Empty`; it doesn't say it's *honest* there.

Split into `ShowLibrarySpinner` (requires ≥1 **enabled** source) and `ShowLibraryEmptyMessage`
(a plain muted line naming the next action). The message distinguishes the two ways to have
nothing to crawl, because they need different next actions: `"Add a source above to get
started."` vs `"Every source is turned off. Turn one back on in Settings."` — the latter also
covers the all-disabled case the same day's enable/disable feature newly made reachable. Both
are mode-gated: this is the Albums/Artists crawl's status and says nothing about My Music,
which is why Noah's second screenshot showed the spinner *and* a My Music empty state at once.
`RefreshStateToSpinnerVisibilityConverter` was **deleted**, not left unused — a converter
still named "SpinnerVisibility" encoding the now-known-wrong rule is an invitation to bind
back to it.

### Found reviewing the same day's per-source enable/disable work

- **Disabled state was silently clobbered by two pre-existing writers.**
  `EnsureLoadedAsync` set `Ready` and `DropMemoryIndex` set `Empty` on **every** source,
  neither aware of `Disabled`. Since `EnsureLoadedAsync` is idempotent and re-runs after every
  `DropMemoryIndex`, a memory-trim → `LeavingBackground` cycle would flip a disabled source's
  Settings toggle **visibly back ON** while `SourceEntry.IsEnabled` stayed false — the merge
  stayed correct, so the toggle would simply have been lying. Both now preserve `Disabled`.
- **`ToggleSwitch` container-recycling hazard.** The row's toggle passed its `SourceId` via a
  bound `Tag`, but `Toggled` fires on *any* `IsOn` change — including the one the binding
  pushes when a recycled container rebinds to a **different** source — at which point `Tag`
  and `IsOn` may not yet agree, i.e. disable the wrong server. Both handlers now read
  `DataContext`, which is correct by construction: it *is* the row the container currently
  shows, so a rebind-fired `Toggled` resolves to that row carrying that row's own value, which
  `SetSourceEnabledAsync` no-ops on.
- **Two error lines anchored to the identical spot.** `MyMusic.StatusText` and
  `PlaybackErrorText` were separately anchored at the same `Margin="48,0,48,96"`/Bottom/Left
  on `MainPage` and would have overprinted into unreadable noise the first time both had text
  (a persistent save failure plus any transient playback error — entirely reachable). Now one
  `StackPanel` so they stack. Swept every other page for the same shape: each has only one
  element in that band, so `MainPage` was the only instance.

### Header: "+ Add Source" and the sort combo swapped (Noah's call)

Noah: *"the add source button moves as we switch thru tabs, it would make more sense to have
it closer to the settings button anyways."* Both halves check out.

- **Why it moved.** Column 1 is the elastic (`*`) one, so everything from column 2 rightward
  is *right-packed* — a control's x position is set by the total width of everything to its
  **right**, not its left. In column 2, Add Source sat left of the sort combo, whose width
  changes with the mode (132 epx in Albums and Liked Songs, 0 in Artists and Playlists), so it
  slid as you switched tabs. Add Source is now column 3, where the only thing to its right is
  the fixed-width gear/profile block — constant position in every mode. Grouping it with the
  gear is also semantically right: Add Source and Settings are the same errand.
- **It fixed a live overlap.** "+ New Playlist" shared column 2 with Add Source, on the design
  doc's assumption that the two are mutually exclusive — **they are not.**
  `ShowAddSourceButton` means "zero sources configured" and says nothing about the mode, so a
  fresh install on My Music → Playlists drew both buttons on top of each other. They're in
  different columns now. (New Playlist still shares column 2 with the two sort combos, which
  *are* pairwise exclusive.) Reachable in Noah's exact current state — zero sources.
- **Focus wiring rule, established.** An explicit `XYFocus*` target is only safe when the
  target is *always* visible; the documented behaviour is that an explicit target beats
  geometry, so one pointing at a `Collapsed` element stops the navigation instead of falling
  back. This header is mostly conditional chrome, and several links pointed into it:
  `XYFocusDown` from the Albums pill → `AlbumGridView` (Collapsed in Artists/My Music), the
  gear's `XYFocusLeft` → `SortModeCombo` (Collapsed in Artists), and the sort combos'
  `XYFocusRight` → the gear, which after this swap would have jumped clean over Add Source.
  Pill-to-pill left/right is kept (always visible, deliberate order); everything crossing into
  conditional chrome now uses geometric navigation, which provably skips `Collapsed` elements
  and needs no maintenance as chrome comes and goes.

**Not visually verified.** The installed package is registered from VS's loose
`bin\x64\Debug\AppX` layout, which `msbuild` does not refresh (CLAUDE.md), so confirming this
against a real render would have meant re-pointing the registration immediately before a
hardware pass. Judged not worth destabilising the install for a `Grid.Column` swap — but this
is a layout change and this repo's history is unkind to unverified layout arithmetic, so the
header is the first thing to look at on the F5 pass.

## 2026-08-10 — Visualizer-picker selected-row restoration

- **Picker opens on the current scene.** Noah reported that the scene picker could show its top
  rows while the actually selected visualizer lived off-screen. `ContextMenuControl.Show` now
  accepts a preferred focus index, and `FocusHelpers` scrolls that item into view before forcing
  layout and focusing its container. `NowPlayingPage` passes the saved scene's sorted-list index,
  so the checkmark and controller focus agree immediately on open. This is deliberately not a
  reintroduction of LB/RB cycling: current Player behavior cycles directly with D-pad Up/Down.
  Debug and Release build clean; hardware re-test remains owed.

## 2026-08-10 — Fix Release activation on Xbox

- **Declare the retail Visual C++ UWP framework dependency explicitly.** The Release native
  renderer imports `vccorlib140_app`, `VCRUNTIME140_APP`, and `VCRUNTIME140_1_APP`, but the
  package did not declare `Microsoft.VCLibs.140.00`; Device Portal therefore accepted the
  package and then rejected activation with `0x8D160120`, before app code or the debugger could
  run. `Package.appxmanifest` now requires the console-present retail `14.0.33519.0` framework
  package. Verified in the generated Release `ForBundle` manifest. The old assumption that the
  packaging step would discover this dependency automatically was false; the loose `AppX` layout
  is stale after direct MSBuild and must not be used to inspect the Store/upload manifest.

## 2026-08-10 — Restore the historical main project container

- **Correct the preceding activation conclusion.** Adding the explicit retail VCLibs dependency
  was necessary packaging metadata, but Noah's follow-up Release deployment still failed to
  activate with the same return to Dev Home. The dependency change therefore did not establish
  the root cause.
- **Restore only the main source folder/project filename.** By Noah's explicit decision,
  `Lanternfish/Lanternfish.csproj` is again `XboxMusicPlayer/XboxMusicPlayer.csproj`. This does
  not revert the Lanternfish implementation: namespaces, assembly output, UI/Store branding,
  package Identity, `TrivialiVisualizerEffect`, scene ids, and error codes remain unchanged. The
  portable projects also remain `Lanternfish.Personal` and `Lanternfish.Personal.Tests`.
- **Build verification complete; hardware verification pending.** Debug and Release/.NET Native
  build successfully from the restored project path, 75/75 portable tests pass, and the Release
  manifest still declares `Triviali.Lanternfish` with `Lanternfish.exe` / `Lanternfish.App` plus
  retail VCLibs. Xbox activation must be re-tested before this rollback is called a fix.

## 2026-08-10 - Make Debug/F5 activation work on Xbox

- **Link the native visualizer's Debug DLL against the retail UWP CRT.** `XmpVisualizer.dll`
  previously imported `vccorlib140d_app`, `VCRUNTIME140D_APP`, and `ucrtbased`; Xbox Dev Mode
  normally does not include that debug VCLibs framework, so Visual Studio could deploy a Debug
  package successfully and then see it close before `App.OnLaunched` or the managed debugger
  attached. The Debug configuration now uses `MultiThreadedDLL`, matching Release and the
  package's explicitly declared retail `Microsoft.VCLibs.140.00` dependency. Debug symbols
  remain emitted. `dumpbin` verifies that both DLLs now import only the retail `*_APP`
  libraries. Debug and Release builds are clean (aside from existing compiler/shader warnings),
  and the portable suite is 75/75 green. Xbox activation remains the outstanding hardware
  verification.

## 2026-08-10 - Clarify the resolved Xbox launch issue

- **The Dev Home return was stale Visual Studio deployment registration, not the source-project
  container.** Re-registering the app with Visual Studio restored launch. The main UWP project
  remains at `XboxMusicPlayer/XboxMusicPlayer.csproj` for now, but its historical name is not a
  stable app identifier or an architectural constraint; future work should not reopen this theory
  without a fresh deployment error. The Lanternfish app identity, package identity, native WinRT
  activation name, and visualizer scene IDs remain the protected identifiers.

## 2026-08-10 - Fix Xbox visualizer quadrant cutoff

- **Allocate the scene swap chain at the panel's effective XAML size, not at
  `ActualSize * CompositionScale`.** Noah reported that the scene still showed only a magnified
  top-left quadrant and caused lag on a 1080p Xbox/TV setup. The former hypothesis blamed an
  oversized `Resolution` constant, but the reported `celestial-sound-rings` shader uses normalized
  UV coordinates and reads `Resolution` only for its aspect ratio, making that theory incapable of
  producing a 4x crop. The composition swap chain itself was oversized instead: Xbox's XAML
  compositor applies `CompositionScale` while it presents the panel, and feeding that scale back
  into the swap-chain allocation requested a 4K buffer for the effective 960x540 surface. The
  compositor then displayed its top-left quadrant. `ScenePresenter` now allocates from
  `ActualWidth`/`ActualHeight` alone, while constants remain derived from the native renderer's
  actual buffer size. This also eliminates the unnecessary 16x pixel workload. **Debug and
  Release/.NET Native build clean; fresh console verification is still required.**

## 2026-08-10 - Fix Release/F5 package mode on Xbox

- **Diagnose the Release-only pre-start failure as a Store payload deployed directly to Xbox.**
  Device Portal reproduced `0x8027025B` before `App` construction. The ignored local
  `XboxMusicPlayer.csproj.user` had `UapAppxPackageBuildMode=StoreOnly`, which intentionally skips
  local .NET Native compilation and emits IL for Store ingestion. Debug therefore launched while
  Release could not. The local mode is now `SideloadOnly`; the corrected Release build runs the
  ILC `Processing application code` and `Generating native code` stages. Build instructions now
  force that mode so a green Store-only build cannot be mistaken for an Xbox-ready Release build.
  The native payload was copied over the existing loose Release layout (no uninstall and no
  `LocalState` change); Device Portal activation returned 200 and the Lanternfish process remained
  running on the Xbox, so the Release launch correction is hardware-verified.

## 2026-08-10 - Force a fresh Xbox loose-package registration

- **Correct the preceding hardware-verification claim.** An already-running Lanternfish process
  made the first Device Portal activation check look successful. After Visual Studio cleaned the
  loose Release layout, both shell and Device Portal activation returned `0x80070002`. Copying the
  complete .NET Native and VCLibs runtime dependencies app-local did not change the result, ruling
  out a missing imported DLL. This matches the repository's established same-version registration
  failure: re-registering `0.5.1.0` can retain a deleted layout without reporting an error.
- **Bump the package version to `0.5.1.1`.** The next Release/F5 deployment must therefore create a
  fresh Xbox registration instead of reusing the dead `0.5.1.0` path. No package removal is needed,
  so existing `LocalState` remains intact. Visual Studio `Build > Deploy Solution` registered the
  new version for both `DefaultAccount` and `UserMgr0`; Device Portal activation returned 200 and a
  fresh Lanternfish process remained alive. Release launch is hardware-verified.

## 2026-08-14 — P3.5: simplify Player surfaces into overlays and toggles

- **Delete three obsolete Player modes.** `FullscreenVisualizer`, `ExpandedQueue`, and
  `LyricsFocus` are removed from `PlayerMode`; `Lyrics` is removed from `PlayerRightPanel`; and
  the old destination/compact-panel markup is gone. `PlayerSurfaceState` instead owns independent
  `LyricsVisible`, `ArtInfoHidden`, and `UiHidden` booleans. Reducer tests pin that they can
  coexist, survive ordinary layer open/close operations, and that visible Lyrics adds no B rung.
- **Lyrics is now visual paint.** The Lyrics hero and Y both toggle a non-hit-testable overlay over
  the Playback and Tools columns. The full metadata hierarchy uses the existing compact block
  below the art while it is visible; Y has no hold route and B does not close it.
- **Queue is one right-side dock.** It re-hosts P3's existing queue ListView and complete Menu
  action set without a second renderer. Up/down stays in the list, Left/Right is contained, Down
  past the list has one explicit route to the visible Queue button, and that button has the
  matching Up route back into the dock.
- **Fullscreen is replaced, not hidden.** The fifth Visualizer ribbon slot toggles artwork plus
  metadata; the smaller fixed-width top cluster is `[LB] [scene name] [RB] [HIDE]` centered on
  the extended ribbon group. Hide UI leaves the one native scene visible and is restored by the
  same A toggle, never B; a ten-minute bare-scene dimmer retains OLED protection without a
  fullscreen destination or reveal timer.

**Verification:** Player Logic 110/110 and Personal 75/75 pass. Debug x64 and Release x64
`SideloadOnly` builds are clean; the Release log includes `Processing application code` and
`Generating native code`. A fresh Release registration at expanded-only version `1.0.235.1` was
captured via `PrintWindow(..., 2)` at a 960×540 Player canvas and a deliberately non-16:9 host.
The wand, top-right cluster, and clean letterbox bars render correctly. Activated Lyrics/Queue
states, both toggle interactions, real controller behavior, and all standing Xbox performance /
background-audio debt remain unverified.
