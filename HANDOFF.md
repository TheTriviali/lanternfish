# Handoff — current state

> **New author?** Start with [`AGENTS.md`](AGENTS.md), then [`CLAUDE.md`](CLAUDE.md).
> **"What's next?" is not here** — it is [`ROADMAP.md`](ROADMAP.md), which is the ordering
> authority. This file answers only *what is the tree's state right now, and what is unverified.*
>
> ⚠ **This banner is edited IN PLACE, never stacked on.** This file previously grew to 2,578 lines
> by having each session prepend a new banner without deleting the last, which meant twelve
> "current" statuses disagreeing with each other. The pre-2026-08-15 narrative was removed on
> 2026-08-15: essentially all of it was already duplicated, dated, and better organised in
> [`CHANGELOG.md`](CHANGELOG.md), and the rest is in git history at `a2c9d74` and earlier. The few
> items that had no other home were migrated — open work into `ROADMAP.md`, the routed-`KeyDown`
> focus trap into `CLAUDE.md`. **If you finish something, shrink this file.**

---

## Worktree — background performance PR (2026-12-16)

Branch `perf/background-playback`, based on `57983ce94864bae773ae591970175ea9d2bff4e0`.
[Draft PR #3](https://github.com/TheTriviali/lanternfish/pull/3), a proposed contribution to D2
and related D1/D9 verification debt, not a shipped release or a new maintainer-approved
roadmap sequence. The upstream 0.7.0 checkpoint below is historical baseline evidence.

- Background transitions close presentation admission, cancel retired catalog/USB/art
  operations, stop transport timers and visualizer capture, and retire Player renderer resources.
  Browse/Home preserve focusable row identity and release decoded art; ordinary rebuilds wait
  for the restored catalog. Retaining row metadata is a deliberate tradeoff pending real memory
  and controller evidence.
- Artwork loads have provisional encoded-byte and concurrency bounds. The latest disk reader
  bounds the actual read on the opened stream and does not delete a potentially in-progress
  zero-byte write. Songs builds have a single draining owner, cancellation-aware waiters,
  generation checks and coalesced progress.
- Removable storage uses bounded pages and incremental indexing, retaining the existing
  accepted-file and depth limits. It now snapshots managed metadata, groups albums once per
  index, builds only requested album pages, and retrieves album tracks by key. Retired scans
  drain before replacement; independent waiters detach, and an abandoned scan is canceled.
  Application activation initializes services/handlers once and waits for a visible root
  before evaluating first-run onboarding.
- Queue reconciliation reuses exact row occurrences with compact indexed chains; ordinary
  playback changes avoid Home shelf rebuilds. MediaPlayer/MediaPlaybackList, EQ and traversal
  policy are preserved. No new dependencies, schema/identity changes, queue caps or forced
  quality reductions. Native buffer defaults are unchanged.

**Executed evidence** at published source `2641fcef6d0d32078dba368813326661cc871f6d`:
287/287 portable tests (75 Personal + 212 Player Logic), zero failed/skipped; production-source
catalog harness 8/8; USB harness 6/6 versus 1/6 at the preceding PR head. The byte-identical
candidate tree passed all six USB scenarios in 30 consecutive runs (180 scenario executions).
Real C# 9 reference-assembly compilation of all 137 app and five effect project sources passed
for preceding and published source, in both Debug and Release symbol modes, including
effect winmdobj compilation and the actual MVVM source generator; compiler warning-message
multisets are unchanged. XAML fields were synthesized declarations, not compiled XAML.
Git tree identity and diff whitespace checks passed.

In a fake-storage 2,000-file/200-album query fixture, 15 alternating runs per revision
(tiering off) yielded median 28,878,464 → 2,954,632 bytes of temporary current-thread managed
allocation and median 25.35 → 10.29 ms; repeated projected tag-property reads fell from 855,999
to zero. These results exclude initial indexing, retained group references, native memory,
disk latency and Xbox execution. The earlier queue target-selection benchmark remains valid
at its own source checkpoint; reordered cases may allocate more than upstream, and the
duplicate-heavy selection trades some measured CPU time for fewer allocations.
[Latest reproducible scripts and receipts](https://github.com/wyattowalsh/lanternfish/tree/979be34ead9dc955c0e9cf22ff906c2fec873bb0/validation/usb-followup).
[Earlier catalog/compiler/queue evidence](https://github.com/wyattowalsh/lanternfish/tree/b6f1463d7406f2e8163e9c0ed1169c130e44789f/validation/followup).

**Not build-clean, render-verified, or hardware-verified.** Hosted CI's matrix and independent
no-action runner probe failed before recorded steps; no native Windows build result exists.
Required: Windows Debug x64 and Release x64 SideloadOnly with both ILC stages; package activation,
prelaunch/onboarding, controller/focus, artwork disk read/write and renderer restore checks;
native queue/failover, gapless, shuffle/repeat, EQ, SMTC and source compatibility; real USB
scan/tag/volume behavior and Xbox background-memory/audio-continuity measurements in applicable
dev/retail environments. No confirmed crash cause, measured console speedup or Xbox One S
support guarantee is claimed. Aggressive view eviction, native buffer tuning and changed
traversal policy require separate evidence. Keep PR in draft.

### Upstream baseline notes (2026-08-17)

⚠ **Git history was squashed to a single root commit on 2026-08-17** ahead of the first public
push (Noah's call — it carried a LAN test-server address and credentials, scrubbed from the
working tree first since a squash preserves current file contents). The full pre-squash history is
preserved **outside the repo** as `../lanternfish-history-pre-squash.bundle`, verified complete.
That bundle is the only copy; do not delete it, and do not commit it.

## Latest checkpoint: 0.7.0 Alpha, and the first batch that is ✅ HARDWARE-VERIFIED

**Version is now `0.7.0.0`** (`Package.appxmanifest`, the single source of truth). Scheme: major =
release level, minor = maturity (7 alpha, 8 beta, 9 RC, then 1.0.0), build = iteration, revision
always 0. Locked-decisions row in `CLAUDE.md`; `Core/AppInfo.cs` derives both the displayed version
and the maturity word from the manifest so they cannot drift.

**✅ Hardware-verified 2026-08-17 by Noah, on a real console — these are NOT build-clean-only.**
He reported all five from photographs of the running app and then confirmed each fix in place:

1. **Home's dead feature card** — a Play/Shuffle/"Try something new" card rendered *over* Home's own
   "Add a source to get started" empty state after skipping onboarding. Root cause was a **silently
   failing binding**, not the card's logic: `FeatureCardControl` sets `DataContext="{Binding
   FeatureCard}"`, and an element's own bindings resolve against its own `DataContext`, so the path
   `{Binding FeatureCard.HasContent}` looked for a `FeatureCard` property *on* `FeatureCardViewModel`.
   A failed binding leaves `Visibility` at its default of **Visible**. Swept every `.xaml`: this was
   the app's only `DataContext="{Binding …}"`, so the class is closed.
2. **Player LB/RB scene steppers were a box inside a box** — `BumperButtonStyle` draws its own
   bumper plate and `GamepadGlyph` drew its own on top. Fixed with an **opt-in `ShowPlate`**
   property on `GamepadGlyph`, set `False` only at those two call sites.
3. **Player hero shortcut badges (X/RT/Y) resized to 27 epx** via a call-site `Viewbox`. Went 15/22
   natural → 35 (too big, per Noah) → 27. ⚠ The 44% that produced 35 was copied from
   `HomePlayerDockControl`, whose ratio was tuned for a **50 epx** control — legibility does not
   scale with host size, so that ratio is not a target for other hosts.
4. **Settings toggle focus rings overhung into the scrollbar** — the `-12` right margin that makes
   the pill sit flush was also inherited by the focus rectangle. All seven focusable toggles now
   carry `FocusVisualMargin="0,0,12,0"`.
5. **Settings → About (new)** — version, maturity, and Xbox-vs-PC, because the app displayed its
   version nowhere and that is the first thing a bug report needs.

**Still unverified from that batch:** nothing Noah reported. The About pane's layout was never
captured by a dev-box render, but he has now seen the build on hardware.

⚠ **Landed AFTER that verification pass, so it is build-clean only: RS = Hide UI, LS = the
visualizer diagnostics panel.** Hide UI's hint used to read `A`, which was never a binding (A is
the generic "activate the focused element"). The diagnostics panel's old four-press LS/RS sequence
had to go because `HandleDebugPanelShortcut` consumes *any* stick click, which would have made
Hide UI unreachable. **Untested on a controller** — above all that RS restores the chrome *from*
the hidden state, which is the entire reason its case sits above the `UiHidden` branch in
`NowPlayingPage_KeyDown`. Full reasoning in `CLAUDE.md`'s Player gamepad-map section.

`Lanternfish.Player.Logic/Player/PressSequenceRecognizer.cs` lost its only consumer in that change.
It is portable and unit-tested, so it was left in place rather than deleted — **decide whether it
goes**, don't just leave it drifting.

## Going public — state as of 2026-08-17

- ✅ **The repo is LIVE and PUBLIC: https://github.com/TheTriviali/lanternfish** (`main`, 5 commits
  at time of writing). `README.md`, `SECURITY.md`, and `.github/ISSUE_TEMPLATE/` forms are in it.
  ⚠ **Discussions is not enabled yet** and the issue-template `config.yml` already links to it, so
  that link is currently dead — turn it on in Settings → Features. Topics are unset too.
- ✅ **Privacy policy re-published** to the existing Gist
  (`gist.github.com/TheTriviali/a17ed7ab742b24b5e707d7504e487108`), so the Partner Center URL is
  unchanged. It had been stale since 2026-08-10 and did not disclose LRCLIB; it does now.
- ✅ **Store package built:** `XboxMusicPlayer\AppPackages\XboxMusicPlayer_0.7.0.0_x64_bundle.msixupload`,
  11.6 MB. Verified by opening it: Identity `Triviali.Lanternfish`, version `0.7.0.0`, 35 scene
  `.cso`s, `XmpVisualizer.dll`, `TrivialiVisualizerEffect.winmd`. ⚠ The filename prefix changed
  from the 0.5.1.0 upload (`Lanternfish_…` → `XboxMusicPlayer_…`); that is the csproj name, **not**
  the Identity, which is unchanged. Noah is submitting it himself.
- ✅ **`XboxMusicPlayer.csproj.user` is on `SideloadOnly` again** (confirmed 2026-08-17 building the
  Windows sideload release below). If a future session finds it on `StoreOnly`, that's from a Store
  package build in between — switch back before any local Xbox deploy or F5, or activation fails
  with `0x8027025B` before app code runs. This is the trap in `CLAUDE.md`'s environment section.
- ✅ **Windows sideload release published, 2026-08-17:** W1's second channel (self-signed
  sideloadable MSIX on GitHub Releases) is built and live —
  https://github.com/TheTriviali/lanternfish/releases/tag/v0.7.0.0. Full detail in `ROADMAP.md`'s
  W1 section (signing, what's in the zip, what's still open — Store PC-visibility, `VisualizerDesktop`
  bundling, keyboard-glyph default). **Install-flow not independently verified by any session** —
  see that same section before treating it as done-done.
- ⏳ **Noah owns:** the Store submission, listing copy, screenshots, and sourcing demo music.

### Demo music for screenshots — findings, so this is not re-derived

Noah asked for freely-licensed music to populate screenshots, then took it over himself. What was
learned before handing it back, worth keeping:

- **"MIT music" does not exist in practice** — MIT is a software licence. The audio equivalents are
  **CC0** (public domain) and **CC BY**. Avoid **`-NC`** (NonCommercial): harmless for screenshots,
  but a problem the moment audio goes under a promo video.
- **Lyrics for local files come from a same-stem sidecar** — `LocalFileSource.GetLyricsAsync` reads
  `<same name>.lrc`, `.elrc`, or `.txt` next to the audio file. No server needed to demo lyrics.
  ⚠ A **synced** `.lrc` needs timings that can only come from listening; a `.txt` sidecar renders
  unsynced lyrics and is enough for a still screenshot.
- **Where the CC music is:** the Internet Archive `netlabels` collection filtered by licence, e.g.
  `https://archive.org/search?query=mediatype%3Aaudio+AND+collection%3Anetlabels+AND+licenseurl%3A%22http%3A%2F%2Fcreativecommons.org%2Flicenses%2Fby-sa%2F3.0%2F%22`
  (~1,315 albums). ⚠ **The CC0 audio pool there is almost entirely sermons and podcasts, not
  music** — do not repeat that search. For actual albums with good art use
  **ektoplazm.com**; for **vocal** tracks with published lyrics use **ccmixter.org**.
- ⚠ **Process note:** enumerating archive.org item metadata one HTTP call at a time is slow and was
  a waste of a session. Hand Noah browsable search URLs first and let him pick.

## Previous checkpoint: five build-clean rounds on 2026-08-16, none re-rendered yet

Same day (2026-08-16), in landing order — each is build-clean/portable-tests-green only, full
narrative in the matching CHANGELOG entry:

1. **R7 (bounded lazy queue preload)** — `SetQueueAsync` no longer resolves every entry before
   returning (the ~1 minute Songs stall); only `startIndex` resolves eagerly, the rest is
   `MediaBinder`-lazy. Detail below under "R7", since it carries the largest unverified list.
2. **Artist page, second render-feedback round** — bio panel gets its own card (wider, vertically
   centered), a new **Artist Info** page shows the full biography, the header's Play button is now
   **Play All**, and **X** now plays the highlighted album instead of the whole artist. See
   CHANGELOG's "Artist page: second render-feedback round."
3. **Two small render-caught fixes** — `NowPlayingPage`'s "Go Back" system focus box was visibly
   wider than its content (a hand-tuned `Width="102"` that never matched `GamepadGlyph`'s real,
   per-input-mode size; fixed by letting it auto-size), and keyboard `Tab` — mapped as the View
   alternate — conflicted with XAML's own forward-focus-navigation, remapped to `V`.
4. **Focus-box parity audit, project-wide — scan complete, zero remaining flags.** Ran the
   repeatable procedure from #3 across every `.xaml` file under `XboxMusicPlayer/`, not just
   `NowPlayingPage`. No control changed: every candidate resolved to either
   confirmed-safe-by-construction (the four shared ribbon/hero/identity styles, verified
   `UseSystemFocusVisuals="False"` by reading their definitions) or not-this-bug's-shape (no inner
   panel with an independently fixed size exists to drift). `HideUiButton` (`NowPlayingPage.xaml`)
   was the one flagged-unverified item — Noah checked it directly the same day and confirmed it's
   fine, so the audit is now fully closed with no open items. Full per-control ledger in
   [`docs/focus-box-parity-audit.md`](docs/focus-box-parity-audit.md); ROADMAP's LATER row points
   at it as done.
5. **R5 (lyrics external fallback, LRCLIB) — ✅ BUILT 2026-08-16, build-clean only.** Q-ENRICH's
   answers are in [`docs/enrichment-and-scrapers.md`](docs/enrichment-and-scrapers.md) §6. The
   implementation packet that scoped this (`glm-work.md` §4) has been **deleted** per its own
   header instruction ("delete the file when R5 lands") — its detail is now in this entry, R5's
   ROADMAP row, and the CHANGELOG entry, or in git history if more is needed. Shipped:
   `LrcLibResponseParser` (portable, unit-tested — happy path synced/plain, empty results,
   instrumental, duration-mismatch rejection, malformed JSON), `LrcLibLyricsProvider` (the only
   file touching `HttpClient`; keyless, descriptive User-Agent, timeout, narrow catch), the
   `LyricsService.NotifyLyricsSurfaceVisible` trigger gate (fires only once the source-native
   lookup has already confirmed a miss for the current track AND the lyrics overlay has actually
   gone visible — never on the existing 5-second/every-track schedule, per Noah's "don't fetch
   pre-emptively" answer), an `ExternalLyricsSettings` toggle (Settings → Library, default on,
   with a disclosure line), a one-shot `ShowFocusLabel` toast on a genuine external hit (never on
   a routine source-native one, never on a cache replay), and a `docs/privacy-policy.html`
   paragraph disclosing LRCLIB in the same change as the network call. No persisted-format change,
   no `IMusicSource` change, no new store — LRCLIB plugs into the existing lyrics seam
   (`ILyricsSource`/`LyricsCache`/`LrcParser`) as a fourth provider.

**Verified across #1–#5:** Personal 75/75, Player Logic 195/195 (+11 for
`LrcLibResponseParserTests`), Debug x64, Release x64 `SideloadOnly` with both ILC stages. **Not
verified:** #1–#3 and #5 are unrendered; #1 and #3 also need a controller/keyboard pass. #4 needed
no code-driven render — its one open item was closed by Noah's own check instead. #5's own
unverified list: real LRCLIB network behavior and match quality against Noah's real library, the
toast's render/timing/focus behavior, and whether the visibility-gated trigger feels prompt on
hardware rather than laggy — none of that is knowable from a dev-box static render.

### R7 detail (bounded lazy queue preload), build-clean only

`PlaybackEngine.SetQueueAsync` no longer resolves every queue entry before returning (the ~1
minute stall on Songs) — only `startIndex` resolves eagerly, everything else is a
`Windows.Media.Core.MediaBinder`-backed item the platform resolves lazily. Full shape and the one
real API surprise (`MediaBindingEventArgs` has no `SetMediaSource`) are in CHANGELOG's 2026-08-16
R7 entry. **Not verified — needs ears, a controller, and a real library:** whether `MediaFailed`
fires for a lazy item that never got a source, gapless across the lazy boundary, tap negotiation
(`NegotiationCount`), SMTC on an unresolved item, shuffle reaching tracks past the eager window,
Repeat All wrapping the full queue, and the actual felt promptness of "A on a Songs row." Re-opens
**D1** (queue panel — now a mix of eagerly/lazily-resolved rows) and part of **D2**
(gapless/shuffle/repeat), both updated in ROADMAP. `InsertTracksAsync` (Add to queue/Play next) is
deliberately unchanged — not the reported stall, still eager.

### Settled this session, recorded so it isn't re-litigated

- **"Ghost" `(unknown)` rows stay visible** (Noah's call). They are real items his Jellyfin server
  reported — `MediaBrowserSourceBase` renders `Name` while `AlbumArtist`/`Artists`/`Album` and
  `RunTimeTicks` are missing — most likely untagged loose files, presumably playable. Hiding them
  would make All Songs silently drop real music. ⚠ They caused **neither** the crash **nor** the
  stall; both were separate bugs that merely surfaced when he pressed one. Reasoning is in
  ROADMAP's decision log.
- **Verification is now chunked by environment** in ROADMAP's "Verification sittings, grouped by
  what each one NEEDS" — use that rather than re-deriving an order from the D-table.
- **Minor, logged to ROADMAP's LATER table, not fixed:** `BrowsePage.xaml:486`'s `X · Play` hint is
  unconditional, so Songs advertises an action that is now a no-op.

## Earlier checkpoint: ROADMAP reconciled against this file's own checkpoints; R6 fixed. Build-clean only.

ROADMAP's R2 row still read "partially built, remainder ready to delegate" even though the
"R2's remainder" and "first real render/hardware feedback" checkpoints below had already shipped
the Songs subcategory UI, `LocalFileSource`'s fast path, and `MusicLibrary.GetSongsAsync` — this
file was accurate, ROADMAP was stale. ROADMAP's R2/R6 rows, its DELEGATE NOW intro, and its LATER
section are now updated to match: **R1–R4 and R6 are all built**, and a new **D9** verification-
debt row and a new **"Combine per-source All Songs fast paths"** LATER row capture what R2
genuinely still leaves open (real-Subsonic correctness/scale, and the deliberately-unwired
`ISongEnumerationSource` fast path) instead of leaving it implied inside a "remainder" label that
no longer described anything real.

**R6 fixed in the same pass:** `ArtistAlbumsViewModel.ApplySortMode` called `Clear()` on the bound
`GridView` collection under a comment asserting it reconciled in place — it didn't. Swapped for
`AlbumTileReconciler.Reconcile` (the same algorithm `BrowsePage`'s Albums grid already uses via
`LibraryViewModel.ReconcileAlbums`, extracted specifically for this reuse). `BrowsePage`'s own
Albums sort was checked and was already correct. Detail in CHANGELOG's 2026-08-16 R6 entry.

**Verified:** Personal 75/75, Player Logic 184/184, Debug x64, and Release x64 `SideloadOnly`
(both ILC stages in the log) all pass. **Not verified:** unrendered — R6's fix has not been
pressed on ArtistPage's sort combo since landing.

R5 remains blocked on Noah's Q-ENRICH answers and was not started.

## Earlier checkpoint: first real render/hardware feedback round on Songs + Home, an RT correction, then Home's shelf filler retired. Build-clean only — nothing re-rendered, no controller yet.

Full detail in [`CHANGELOG.md`](CHANGELOG.md)'s three 2026-08-16 entries ("first real
render/hardware feedback", "RT-on-Home correction", "Home's shelf filler mechanism retired"). This
is the response to Noah's first hands-on pass against a real library and a real render — one
confirmed regression fix, three scoped Songs requests, a cross-cutting gap, two Home layout issues,
a same-session correction to one of them, and a same-session follow-up that retired a whole
mechanism rather than patching it further. **Quick Connect is now verified end to end** (ROADMAP's
D6 closed).

**Fixed:** the Songs jump-bar regression (rail never appeared until nav-away-and-back — a real
bug in the previous checkpoint, root-caused to `Rebuild()` computing the rail against stale data
before the async load finished, with nothing re-triggering it after). **Built:** incremental Songs
loading with a toast-style status line sharing `StatusRowControl`'s existing zone (replacing the
old blocking `ProgressRing`); reordered subcategory tabs (Artists, Albums, Songs, Liked Songs,
Playlists); LT/RT subcategory cycling (an implementer's judgment call, not a locked decision — see
`LibraryViewModel.CycleCategory`'s own header); X removed from Songs (redundant with A there,
unlike Albums/Artists where the two differ); a now-playing highlight on Songs and Album view rows
(`SearchTrackRowViewModel`/`TrackRowViewModel` are both observable now, `IsPlaying` driven by
`PlaybackEngine.CurrentTrackChanged`); Home's hero card text vertically centered; `ShelfWrapPanel`
no longer strands a lone visible shelf in a half-width column.

**Corrected, same session:** the RT-glyph/behavior work initially landed on the hero
`FeatureCardControl`'s own Play button. Noah: *"for the RT I meant the big play button on the
bottom of the screen of Home not the play button in our widget."* `HomePage.xaml.cs`'s RT case is
back to its original, already-correct `ApplyShortcut` call onto `HomePlayerDockControl`'s
`PlayPauseButton`; the glyph moved there too. The hero card's vertical centering (a separate,
correctly-scoped request) is untouched.

**Then retired, same session:** Home's shelf-filler-promotion mechanism (`FillerPriority`/
`MaxFillerShelves`/`_fillerSuppressed`/`SuppressFiller`/`ShelfViewModel.IsFiller`) is **deleted**,
not disabled. Noah, after seeing the `ShelfWrapPanel` width fix render in his head: *"kinda just
wanted From your library to extend across the whole field horizontally until Recently Played
enters the picture"* — that's exactly what the width fix alone already does, so the extra
data-borrowing mechanism was retired rather than kept alongside it. CLAUDE.md's locked-decisions
section was updated in the same change.

**Still explicitly open — Noah's own words, unchanged by any round:** *"still havent fully
addressed the case where we dont have anything recently played and still want the home screen to
look full."* A genuinely empty-history library (no plays, no likes, no playlists) now has no
mechanism to reach for at all — that's an open product question, not a bug, and there is
deliberately no code answering it yet.

### ⚠ Unverified — the checklist for the next hands-on pass

**Nothing in this checkpoint has been rendered or pressed on a controller yet** — it's three
rounds of response to feedback on the PREVIOUS render, none itself re-verified:
- The reordered tab strip, the toast-style status line's position/collision against
  `StatusRowControl`'s existing crawl-progress text (shares one zone now, by design — see
  `LibraryViewModel.CombinedStatusText`'s header — but never seen with both active at once), and
  rows actually streaming in as they load.
- The now-playing highlight's actual visibility/contrast on Songs and Album rows — reasoned off
  the Queue panel's existing converter, never looked at in these two new contexts.
- LT/RT cycling and the new hint chip — first use of a `LeftTrigger` glyph anywhere in the app,
  never seen rendered (`RightTrigger` was the only trigger glyph that existed before this).
- The hero card's vertical centering — reasoned layout, never pressed. RT itself on the dock's
  `PlayPauseButton` predates this session and was never actually pressed to begin with; only the
  new glyph overlay on it is new and unrendered.
- **`ShelfWrapPanel`'s full-width lone-shelf fix is now the ENTIRE mechanism for Home not looking
  sparse with a small library** (filler no longer exists as a second line of defense) — never
  rendered against Noah's own library, which is the one case it specifically targets. If this
  reads wrong on the next render, there is no fallback to catch it.
- Everything still open from the R2 checkpoint below (Subsonic correctness, large-library
  performance) is unchanged by this round.

## Earlier checkpoint: R2's remainder — All Songs ships. Build-clean, dev-box render feedback received and largely addressed above.

Full detail in [`CHANGELOG.md`](CHANGELOG.md)'s 2026-08-16 "R2's remainder" entry (`glm-work.md`
§2 was the packet; that file's R2 section can now be deleted per its own "delete each packet as
its item ships" rule). `IMusicSource` still did not change — everything here is either an
`ISongEnumerationSource` implementation or a `MusicLibrary`/`LibraryViewModel`/`BrowsePage`
addition.

**Built:** `LocalFileSource.GetSongsAsync` (the fast path); `MusicLibrary.GetSongsAsync` (the
correctness path — walks the merged `Albums` list, resolves via `ResolveTracksAsync`, cached and
invalidated from `ApplyMerged`); `BrowseCategory.Songs` plus the Songs tab/list/context
menu/jump-bar in `BrowsePage`; the missing `"Songs"` case in `BrowseStateSettings`' persisted-name
switch (found while implementing — without it a remembered Songs tab would have silently reverted
to Albums on relaunch).

**`MusicLibrary.GetSongsAsync` never calls `ISongEnumerationSource`.** Every source (Subsonic
included) is served by walking the album index today; the fast-path interfaces
(`LocalFileSource`'s new one, `MediaBrowserSourceBase`'s from R2's first half) are built and
correct but unwired, same state R2's `IArtistInfoSource` half already left things in. Combining
per-source fast-path results into one globally-sorted, cross-source-deduped list is a real
question, not answered by this pass — see the interface's own header.

**Still unverified from this checkpoint (not superseded by the round above):**
- The fallback's correctness on Subsonic specifically — the whole point of R2's design (see
  `ISongEnumerationSource`'s header) — has not been run against a real Subsonic/Navidrome
  instance. Every path is reasoned from the code, not observed.
- **Performance at any real library size.** The fallback resolves every album's tracks on first
  build after an invalidation; nothing here has been measured against more than a handful of
  albums. `docs/large-library-scalability-investigation.md`'s "still genuinely unsolved" section
  applies directly and is not addressed by this pass.
- The context menu's Menu-button actions (Play next/Add to queue/Like/Add to playlist/Go to
  album/Go to artist/Track information) on a Songs row specifically — wired through the same
  handlers Liked Songs/Search already use on hardware, but never pressed as Songs.

## Earlier checkpoint: R2/R3 contract decided; R3+R4 built. Build-clean only — nothing rendered, no real server contacted.

Full detail in [`CHANGELOG.md`](CHANGELOG.md)'s 2026-08-16 R2/R3 entry; the decision itself is in
CLAUDE.md's `IMusicSource` section and in each new interface's own header.

**`IMusicSource` did not change.** R2 and R3 both resolved to optional capability interfaces, for
opposite reasons: `IArtistInfoSource` because local files genuinely have no artist entity, and
`ISongEnumerationSource` because Subsonic has no *fast* enumeration — which is why **All Songs is a
`MusicLibrary` projection** and that interface is only an optimisation.

**Built:** `ArtistInfo`; `IArtistInfoSource` on `MediaBrowserSourceBase` (Jellyfin + Emby) and
`SubsonicSource`; `MusicLibrary.GetArtistInfoAsync` (priority-ordered, fails soft); the Artist
page's top-right bio/genres panel and the artist photo layered over the hero cover;
`ISongEnumerationSource` plus its MediaBrowser implementation.

### ⚠ Unverified — the checklist for the next hands-on pass

**Never rendered.** Nothing about R4 has been seen:
- The **top-right panel's real widths.** It is a fixed 300 epx column and the hero's middle column
  went from `MaxWidth="600"` to `*`. Both are arithmetic, not observation. Check a **long
  real-world biography** (they run to paragraphs) and a long artist name in the same shot — this
  project's own repeat bug is right-anchored/variable-width text colliding with a sibling.
- The bio is capped at `MaxLines="6"` with explicit `LineHeight`. Six lines was chosen to fit the
  120 epx hero band; confirm it neither overflows into the subcategory tabs at y 163 nor clips a
  descender.
- **The artist photo in the 120×120 hero slot.** Artist photos are usually landscape and album
  covers are square, so `UniformToFill` will crop faces. This is the R4 item most likely to look
  wrong, and it is a design call, not a measurement.
- The panel collapsing cleanly for a local-only artist (should be pixel-identical to R1's state).

**No real server was contacted.** Every parse path is reasoned from documented API shapes:
- Jellyfin/Emby: that `MusicArtist` search returns `Overview`, `Genres`, `ImageTags.Primary` and
  `ProviderIds.MusicBrainzArtist` under the `Fields` requested. The **exact-name filter** over a
  fuzzy `SearchTerm` is the part most worth watching — if a server normalises names differently,
  the panel will silently never appear.
- Subsonic: the two-step `search3` → `getArtistInfo2`. ⚠ Deliberately **not** `getArtistInfo`
  (the legacy non-ID3 variant); if artist info comes back empty on a real Navidrome, that pairing
  is the first thing to check.
- Whether `getArtistInfo2`'s `largeImageUrl` (often a third-party last.fm URL) is reachable from a
  console at all. If it isn't, the photo silently doesn't appear — the panel still works.

## Earlier checkpoint: R1 — Artist page ambient bed. Build-clean, dev-box render-verified.

Noah's note on his own Artist-page render (*"black background is too simple, we should do blur"*),
shipped 2026-08-16. `ArtistPage` now hosts `Controls/AmbientArtBedControl` — Home's existing bed,
same first-child placement — fed from a new `ArtistAlbumsViewModel.HeroAlbum`: the first
alphabetical album, decided once in the constructor, so the bed and the hero thumbnail derive from
the *same* album and cannot disagree. The bed does its own 24 px fetch at its own cap by design; no
second art-resolution path was added, the hero's decode cap and the album-grid geometry are
untouched. Full detail in [`CHANGELOG.md`](CHANGELOG.md)'s 2026-08-16 R1 entry.

**Render-verified on the dev box by measurement** (1100×780 non-16:9 window, `PrintWindow`
capture): letterbox bars exactly flat `#07100C` — no repeat of the control's overscale-bleed bug,
the thing the non-16:9 check exists for; bed lit and hue-consistent with the hero art (measured
delta matches the 0.55-opacity + `#BF07100C` scrim composite arithmetic); bottom scrim profile
smooth with no hard band, **stops left unchanged** (identical tuning Home already ships over a lit
bed). Personal 75/75, Player Logic 184/184, Debug x64, Release x64 `SideloadOnly` with both ILC
stages in the log.

Still owed on R1: the **no-art artist** path (bed absent, no crash — reasoned only, same
`SetAlbum` clear Home already exercises; not rendered) and Noah's **ten-feet eye** on bed strength
and scrim. Housekeeping: the dev-box scratch registration was bumped to `0.5.1.54` (temp layout
under `opencode\lf-r1`, will break when that folder is cleaned), and the app window was left at
1100×780 by the capture.

## Earlier checkpoint: A8 / P6 — the EQ workshop is BUILT. Build-clean and unit-tested; nothing has been listened to.

Full description in [`CHANGELOG.md`](CHANGELOG.md)'s 2026-08-16 entry. What matters here is the
state, and the state has an unusually sharp split: **the arithmetic is verified and the sound is
not.** 184 portable tests pin magnitude response, filter stability at all eight declared sample
rates, bypass bit-transparency, headroom, preset shape and NaN containment. None of that says the
presets sound good, that Q=1 is right, or that the night-mode knee is anything but a guess.

**Shipped shape:** `EqProcessor` (portable, tested) does preamp+headroom → 15 RBJ peaking bands →
downward compressor → mono → balance. `EqualizerAudioEffect` (new, WinRT) writes its output frame;
`EqState` is the seqlock carrying parameters to the audio thread.
`PlaybackEngine.ApplyAudioEffects()` is now the single chain owner and installs **EQ then tap**, so
the visualizer sees post-EQ audio. The workshop UI lives in **Settings → Equalizer**, its own rail
category as of later the same day (Noah: it has "enough to make a separate equalizer tab rather
than shoehorning it into Audio"), with Advanced expanded by default there. The same pass split
**Library** out of Sources, so Sources holds only the source list — six categories now:
Sources · Library · Visualizer · Equalizer · Audio · Input.

### ⚠ Unverified — the checklist for the next hands-on pass

Written as a checklist deliberately, per CLAUDE.md's verification cadence: a build-clean stop has to
enumerate exactly what is owed.

**~~Never rendered~~ — RENDERED 2026-08-16, and the pane moved to its own category while we were
there** (Settings → **Equalizer**, not Settings → Audio; see CHANGELOG's split entry). Struck off:
- ✅ **The fifteen-band arithmetic holds.** 34 epx slots inside the 610 epx card interior, and the
  `25`…`16k` Consolas labels — called out here as the likeliest thing to clip — render clean.
- ✅ Card fits the content column; nothing collides with the bottom chrome at y 442.
- ✅ Two layout bugs found and fixed: the Advanced button clipped `"Hide advanced"` to
  `"Hide advance"` (104 → 132 epx), and Library's Cached data section began exactly past the fold
  with no peek.
- ⚠ **Still an open question, and it is Noah's eye, not a measurement:** *does the compact curve
  preview read as a curve at ten feet, or as noise?* On the dev-box render the boosted bands read
  as bright ticks and the flat ones as dim dots — legible, but "bar strip" rather than "curve".
  Left alone deliberately; changing it is a design call.

**Never exercised on a controller** (and the workshop now has TWO hosts — Settings → Equalizer and
the Player ribbon's EQ button — so each item below is owed in both):
- **The band strip's focus model is the single most likely thing to need changing.** A focused
  vertical `Slider` consumes Up/Down, so the strip has exactly two exits: Left off band 0 (to the
  category rail) and Right off band 14 (to Preamp). Fifteen focus stops with no vertical escape may
  simply feel wrong. This is the "iterate on hardware, don't ship blind" item.
- Advanced expand/collapse focus handoff (explicit `Focus()` with checked return, both directions).
- Held D-pad on a band slider: the 500 ms save debounce and the live audible response.

**Never listened to — this is the real acceptance test and it is Noah's ears:**
- The five preset curves and their names. `bass`/`treble`/`vocal`/`loudness` are a starting point,
  not a decision; spec §16 lists preset names as refinable.
- `EqBand.DefaultQ = 1.0`. One number, one place, chosen for "adjacent bands overlap enough that a
  smooth curve stays smooth". Untested by ear.
- Night mode's four constants (−24 dBFS threshold, 4:1, 10 ms attack, 300 ms release, no makeup
  gain). Named `Night*` in `EqProcessor` so they are trivially findable.
- Whether automatic headroom feels right or merely correct. A +12 dB preset makes everything else
  12 dB quieter; the UI says so in plain words, but saying so is not the same as it being pleasant.

**Never run on real hardware (the risk that could sink the phase):**
- **Two custom effects in one `MediaPlayer` chain has never run on an Xbox.** The tap alone is
  proven; the pair is not. Confirm both activate, in order, and that neither drops the other.
- Worst case is 15 biquads × 8 channels × 192 kHz ≈ 23M filter steps/sec on the audio thread under
  a foreground game, on a Series S. Spec §10.2 requires testing this before the phase is called
  hardware-verified. If it loses, the fallback order is Q/strategy first, then a **declared** bypass
  of layouts above 48 kHz stereo with the "reports why" text — never silent degradation.
- **Noah's own ask, 2026-08-16:** background-play a **WAV** (and a hi-res/multichannel file) with EQ
  on and watch Device Portal. Reasoned answer, to be checked rather than trusted: EQ allocates a
  couple of KB once per negotiated format and nothing per frame, so memory should not move; the
  cost is CPU, and dropouts, not growth, are the symptom to listen for.
- Bypass bit-transparency and EQ/tap independent toggling on real audio (§15.6 acceptance).
- The 128 MB background ceiling, unchanged.

### The Player-ribbon host — BUILT 2026-08-16, Q-EQVOL answered

Noah settled it the same day: *"a master gain on the eq also being available would be fine so i
guess theres our answer."* The ribbon's Volume button is now the **EQ button**, master volume is a
row inside the workshop, and `PlayerTransient.Volume`/`PlayerFocusTarget.Volume` were deleted rather
than left unreachable. Both intended hosts now exist. Detail in CHANGELOG.

⚠ **The volume row drives `MediaPlayer.Volume`, never a DSP gain** — a gain stage in `EqProcessor`
would either end §15.6 bypass bit-transparency or make volume dead with the EQ off, and could not
reflect SMTC/system-mixer writes. Do not "simplify" it into the DSP.

**The workshop has two layouts** as of the same day, after Noah's notes on the first Player render:
`WideLayout` gives bands-left / output-right in an 880 epx card (Player), and the narrow stacked
form stays in Settings. ⚠ It is a **width capability**, not a preference — the wide form needs
~854 epx of interior and Settings' pane is 638. Both were re-rendered; neither clips or scrolls
where it shouldn't.

**Owed on the Player host specifically** (its render-caught bugs were all invisible in the
Settings host, so assume that asymmetry continues):
- The modal's focus containment on a controller — `EqualizerControl`'s outward `XYFocus` wiring
  targets Settings' category rail, which does not exist here; the guard in `Page_KeyDown` is
  reasoned, not exercised.
- **How the band strip's Right edge behaves now that a focusable column sits beside it.** In
  Settings the strip's right end had nothing to its right; in the wide layout Right off band 14
  lands in the output column. Reasoned to be an improvement — it gives the strip a second exit,
  which is the thing flagged as most likely to need redesigning — but it is unexercised.
- That B closes the modal and nothing else (it routes through `IBackHandler`, deliberately not
  `KeyDown`).

Two smaller things still left for Noah rather than guessed: **mono semantics for 5.1/7.1** (currently
a flat average of every channel, not a downmix matrix) and whether the preset set should be
different or smaller.

**One idea he raised in passing, not built and not scoped:** *"loudness equalization if implemented
right should remove the need for master volume."* That is loudness **levelling** — ROADMAP already
holds it as out of A8's scope, since it needs an in-house ITU-R BS.1770 meter (servers report a
track's loudness inconsistently and USB files not at all, so it has to be measured live). Night mode
is a downward compressor and is not the same thing.

## Earlier checkpoint: Track Info art + streaming-format fact, Player single-press pause — build-clean, render mostly unconfirmed

Closes ROADMAP's former Delegate-now #1 (`Q-ART`) and adds two items Noah raised live against a
real render on his own dev box (real Jellyfin library, `Deftones — Gore`):

1. **Track Info shows real art when it's already cached.** `ArtCache.TryGetCachedAsync` is a new
   disk/memory-only accessor (never a network fetch, matching this page's own "deliberately
   performs no lookup" header) — `TrackInfoPage` tries the track's own cached identity
   (`NowPlayingDecodeCap`, what Now Playing/the Home dock cache), then its album's
   (`GridDecodeCap`, what the library grid caches from ordinary browsing), falling back to the
   monogram on a double miss. **Render-confirmed working** — Noah's own screenshot showed real
   Deftones/Gore art.
2. **Track Info layout: vertically centered, then re-centered per his Paint mockup.** Both columns
   now sit centered in the 392 epx content band instead of pinned to its top (render-confirmed by
   his first screenshot), then a second pass centered each identity line on a shared vertical axis
   and capitalized "Track Information" (**not yet re-rendered** — built against his mockup, not
   yet confirmed).
3. **New "Streaming as" fact exposes real transcode state.** `Track.Format` is library metadata
   and never reflects what a server actually sends — Noah caught this live on a Jellyfin Opus
   track (`Format: OPUS`, actually streaming transcoded AAC/HLS per the locked Streaming decision).
   Added `IMusicSource.DescribeStreamFormat(Track)` → `StreamFormatInfo` (synchronous, no network,
   same branch each source's own `ResolveStreamUriAsync` already takes, read instead of acted on).
   Implemented in all three sources: local is always direct, Subsonic/MediaBrowser report direct
   or transcoded-with-reason per their existing preference logic. **Not yet rendered.**
4. **Player: single RT press now pauses from a cold entry.** `ShortcutActivationDecider`'s first
   press on an unfocused target only FOCUSES it (by contract — see its own header); Player used to
   land with nothing focused, so pressing RT as the very first input (Noah's stated use case: "hear
   someone speak, pause quickly") only jumped focus to Play/Pause and needed a second RT to
   actually toggle. `OnLoaded` now focuses `PlayButton` directly instead of the page itself, so
   `ownsFocus` is already true on entry. Loses the old "Use a direction to enter controls" hint
   (replaced by `PlayButton`'s own Tag-driven focus label, "Play"/"Pause") — a real behavior change
   to Player's documented neutral-entry state, not a pure bugfix, so flag it specifically on the
   next hands-on Player pass. X/Y's own first-press-jumps behavior is untouched.
5. **Track Info gained the standard View → Player jump** every other browsing page already has
   (`AlbumPage`/`ArtistPage`/`BrowsePage`/etc.) — it was the one page missing it, also Noah's catch.

Personal 75/75, Player Logic 140/140, Debug x64, and Release x64 `SideloadOnly` (both
`Processing application code` and `Generating native code` in the ILC log) all pass. **No render or
hardware pass was performed by the agent this session** — Noah drove the dev box himself and
supplied two of the confirmations above directly; items 2-5 are build-clean only, unconfirmed
either way, pending his own next look (he asked to stay off his mouse/keyboard mid-session, so
render-checking reverted to "ask Noah" rather than agent-driven `PrintWindow` capture).

Two things surfaced but deliberately NOT built this session, both needing Noah's own call: a
background-visualizer-blend redesign for Home (heavier blur/liquid-glass look, GPU-cost-aware —
flagged as its own balancing task, not a quick tweak), and whether `NowPlayingStripControl`'s
non-focusable rule (PHILOSOPHY.md §7) should gain a focusable transport control anywhere — Noah's
own resolution was to skip that and rely on the View-jump above instead, so §7 stands unchanged.

**Same-day second checkpoint: Artist page built out.** Hero art (first alphabetical album's cover,
`NowPlayingDecodeCap`) + album/track/source facts, Play/Shuffle (`ArtistPlaybackHelper.PlayAllAsync`
gained a `shuffle` param, sets `PlaybackEngine.Shuffle` same as AlbumPage's own button), an
Albums/Tracks subcategory split gated by one new `ArtistSubcategory` enum on
`ArtistAlbumsViewModel` (Tracks lazily flattens every album via the existing
`MusicLibrary.ResolveTracksAsync`, grouped by album, full `TrackVerbMenuBuilder` context menu), and
the same `AlbumSortMode` combo Browse's Albums grid already uses. Deliberately NOT built — no cheap
data to back them, same standard as ROADMAP's "Similar albums" rejection: **top tracks** (no source
reports popularity), **appears-on** (would need a whole-library track scan with no index),
**true album-type grouping** (needs a `ReleaseType` field no `IMusicSource` reports — an interface-
contract question, not a frontend one). Debug x64, Release x64 `SideloadOnly` (both AOT stages),
Personal 75/75, and Player Logic 140/140 all pass. **Entirely unrendered and untested on hardware**
— Noah asked to stop agent-driven app control mid-session ("horrifically slow... I like to use my
PC"), so this is build-clean only, pending his own F5 pass.

**Verification-debt correction (Noah, 2026-08-16):** his own prelim testing found the visualizer's
background reactivity, debug panel, and underlying data all working/good/ok — a real signal that
D3/D5 in ROADMAP's verification-debt table were overstated as fully open. The actual live gap, in
his words, is that "how the visualizers actually interpret the data" is "pretty hard to interpret" —
logged as a new LATER item (section/structure detection, e.g. changing scene every 16-32 bars,
possibly shown as roman numerals) rather than a verification task, since it's a real DSP feature
that needs scoping, not a bug.

## Earlier checkpoint: launch-refresh freshness — build-clean, render/hardware unchanged

`App.SilentReconnectAsync` now calls `RefreshStaleAsync` after its disk-only load, matching
foreground return. A source whose cached crawl is younger than 30 minutes skips the network crawl;
stale and uncached sources still crawl, and Settings' manual per-source refresh remains the
force-sync route. Personal 75/75, Player Logic 140/140, Debug x64, and Release x64 `SideloadOnly`
(including the .NET Native code-generation stages) pass. No render, controller, or hardware pass
was performed; the standing N6/N7 and Player verification checklists below are unchanged.

**SaveAsync options draft verified — docs only, no build run (2026-08-16).** A prior session's
delegate left `docs/source-registry-save-policy-options.md` (plus `docs/ux-audit-pages-2026-08-15.md`
and the ROADMAP edits referencing both) drafted but **uncommitted**. Coordinator audit this session
re-checked every `file:line` claim in the draft against the current tree — all accurate — tightened
one imprecise phrasing, and moved the item from ROADMAP's Delegate-now table to **Q-SAVE** (Noah's
decision). No source file was touched, so no test/build pass was run; the launch-refresh checkpoint's
green state above is unaffected.

**Earlier checkpoint: pre-Phase-G error-code retrofit.**

**Locked controller convention:** Search is the one explicit X carve-out. When its query is
nonempty, X clears it and returns focus to the query field; the general X = play-now/primary-action
rule remains unchanged everywhere else (apart from the separately documented Home override).

Roadmap's completed first delegate item retrofits every visible older playback, queue, track-list,
personal-save, quick-add, lyric-cache, and playback-media failure with an append-only `XMP-*` code.
`ErrorCodes` gained `LIB03–04`, `PLY02–06`, and `CFG01–02`; the UI now routes existing
`PersistResult` codes instead of dropping them at page boundaries. Personal 75/75, Player Logic
140/140, Debug x64, and Release x64 `SideloadOnly` (including both .NET Native stages) pass.
No render, controller, or hardware pass was performed; the standing N6/N7 and Player verification
checklists below are unchanged.

**API-key static audit completed:** [`docs/api-key-auth-static-audit.md`](docs/api-key-auth-static-audit.md)
records the no-network connect behavior and the live server response matrix. An API key/User ID
pair is only proven by the first crawl, art, and stream requests; live Jellyfin/Emby proof remains
owed.

**Roadmap repair:** the listed `SubsonicSource._password` cleanup had already shipped in
`afab0f0`; the current source stores only the derived `_token`. The duplicate roadmap row was
removed with no source change.

## OPEN: Home render feedback, 2026-08-15 (Noah, against a real render) — IMPLEMENTED, RENDER OWED

Noah reviewed a real render of Home (the one showing "Try something new" / Zenyatta Mondatta /
From your library / the bottom dock). All feedback is now implemented and build-clean, but it has
**not** been rendered with a live library or controller-tested.

1. **Shelf half-tile fixed; render owed.** The screenshot was not the documented 24-epx affordance:
   Home's two-column `ShelfWrapPanel` made each strip `(864 - 48) / 2 = 408` epx wide, so the
   shared 120-epx pitch exposed 48 epx—half—of the fourth 96-epx tile. The column gap is now 96,
   producing two 384-epx strips: 3 full slots (360) and the intended 24-epx fourth-tile peek.
   The full-width Search shelf is unchanged. Confirm against a real Home render.
2. **Visualizer preview pushed farther right; render owed.** The original right-edge correction
   remains, and the route's visual composition now shifts a further 18 epx into the ~24-epx slack
   visible in Noah's capture, retaining a narrow inset rather than visually floating left of the
   right card edge. Confirm both resting alignment and focus wash on a real render.
3. **Discoverability chevrons now face inward; transport controls stay conventional.** Noah
   clarified that he meant the Lyrics/Visualizer route chevrons, not the Previous/Next track
   controls. Lyrics therefore retains its right-facing `E76C` glyph and Visualizer now uses the
   left-facing `E76B` glyph; together they point toward the central transport cluster. The
   Previous/Next skip icons remain `E892`/`E893`. The glyphs now shift 18 epx inward themselves;
   their route labels, preview, target bounds, and focus graph do not move.
4. **Actual seek slider/times built; controller test owed.** The display-only `ProgressFill` is
   replaced with elapsed/remaining clocks and a focusable `Slider`. It follows Player's safe seek
   pattern: unknown duration dims but does not disable the target, and D-pad repeat accumulates
   from the slider rather than the lagging media-session position while rate-limiting seeks. Both
   Home and Player now use 4-epx horizontal slider padding — half the stock 8-epx thumb width —
   so their visible min/max endpoints have symmetric thumb gutters without reducing their hit
   targets or changing seek/focus behavior.
5. **The visible dashed line is removed; render owed.** It was not dock chrome: the Home ambient
   spectrum imposed a 2-epx minimum height on all 48 bars, which read as a horizontal dotted rule
   during silence immediately above the dock. Home alone now sets that floor to zero; Browse and
   Player retain their existing 2-epx minimum bars.
6. **Positive feedback, no action needed:** "I very much like the blurred background here" — the
   ambient art bed / blur treatment behind Home is landing well. Don't touch it.
7. **Feature card and dock are now a matched glass layer.** Noah clarified that "add opacity"
   meant **more transparent**. Both now use `HomeGlassSurfaceBrush` (`#A617261F`, ~65% opaque)
   with the same low-alpha `HomeGlassStrokeBrush` (`#2AEAF2ED`), letting the already-approved
   blurred ambient art show through while preserving a restrained glass edge. The edge now has
   matching outer/inner low-alpha layers too, producing a soft glass halo without adding another
   blur/rendering path.
8. **Remaining-time clearance added; controller test owed.** The `−0:00` label has a 16-epx
   right inset, which moves it clear of the seek track instead of letting a long duration read as
   a collision at the dock edge.

**Also unresolved from the same review**: the visualizer-alignment question Noah raised from an
even earlier real render was already flagged above as "not reproduced on this dev box at rest" —
still open, now joined by item 2 above which may be the same underlying issue restated.

## Active checkpoint: N7 / Player P3.6

**What it is.** Noah's wording is the contract: **"Press a shortcut once to jump, AND again to
activate."** X→Visualizer, Y→Lyrics, RT→Play/Pause. Album art became a single focus target that
opens the album; the whole metadata composition became a single focus target that opens a new
reusable Track Info destination; and the now-redundant Go to album ribbon slot became Go to artist.

**How it is built.** `Lanternfish.Player.Logic/Player/ShortcutActivation.cs` holds the entire
decision and is **deliberately stateless** — `Decide(surfaceAcceptsShortcuts, isFreshPress,
targetOwnsFocus)`. There is no armed flag and no double-click window, and that is the contract, not
an implementation detail: it is what makes directional arrival activate on the *first* shortcut
press, and what makes focus wandering between two presses re-jump rather than activate a hero the
user has left. `NowPlayingPage.ApplyShortcut` supplies the three live facts and owns no decision.
X still reaches it through the existing hold recognizer, so a fired 500 ms hold opens Visualizer
Config and cannot leak a release tap.

**Fixed during this session's audit** (the checkpoint was build-clean but not correct):

1. **The two new identity targets had no `Style`**, so they used the default SDK `Button` template —
   whose `PointerOver`/`Pressed` states paint theme brushes onto the template's own root border,
   which a local `Background="Transparent"` cannot override. That would have washed a system plate
   over the album art on hover. They now use a new `IdentityButtonStyle` that paints nothing but a
   focus ring, and deliberately omits `RibbonButtonStyle`'s 1.08 focus scale — these are 224–256 epx
   wide and growing them would push into their neighbours and out through the Viewbox.
2. **They had no `Tag`**, which is what `ActionButton_GotFocus` reads to drive the focus/status
   label — so focusing album art or the metadata block showed nothing at all. Tags now exist and
   track availability, so a track whose album cannot be resolved says so *before* the press rather
   than refusing after it.
3. **Track Info's facts list could not be scrolled on a controller.** A fully-specified local track
   supplies up to thirteen facts plus Available copies, which overflows the 250 epx viewport, and
   the page had no focusable element at all. The `ScrollViewer` is now a tab stop, focused on
   navigation.
4. **Playlist and Browse rows passed `TimeSpan.Zero`** into Track Info, hiding a duration the same
   row was displaying two columns to the left. `PersonalTrackRowViewModel` now exposes the raw
   `Duration`. (Zero on a Liked Songs row is honest — a stored like has no duration.)
5. **The portable tests were a tautology** — two assertions over a boolean identity. The decider now
   models suppression and press-freshness too, with 11 tests covering owned surfaces, autorepeat
   rejection, directional arrival, focus moving between presses, and the held-trigger case.

**Deviation, recorded not hidden:** Track Info shows an identity monogram, **not album art**. The
spec lists art among the facts, but the same paragraph forbids a fetch to fill the screen, and art
is the one listed fact not already on a `Track` — a cache-hit `Track` carries a null `ArtUri` by
design. Resolving this needs a product decision, and it is ROADMAP's Delegate-now #2, not an
implementer's call.

---

## Verification status — read the three labels as three different claims

| Claim | Status |
|---|---|
| **Build-clean** | ✅ 75/75 Personal, 140/140 Player Logic, Debug x64, and Release x64 `SideloadOnly` with both `Processing application code` and `Generating native code` in the ILC log |
| **Render-verified** | ❌ **Not performed this session, and not requested.** No `PrintWindow` capture was taken of N7, the Home dock, or the visualizer debug panel |
| **Hardware-verified** | ❌ **Not performed this session, and not requested.** No F5, no console deploy, no controller pass |

⚠ **Nothing in this session was seen running.** Everything above is reasoned from the code plus a
clean build. Per the 2026-08-15 cadence decision, that is an acceptable stopping point — but only
because the unverified list below is specific enough to be a checklist.

### Exactly what is unverified, by feature

- **The green neon and the album action row (2026-08-15, build-clean only)** — ⚠ **this is the
  batch most likely to be visually wrong, because all of it is layout and colour and none of it was
  rendered.** Specifically: (a) whether `#4CF24C` actually *reads* as Xbox green at ten feet on a
  TV rather than as a lime — it is hue-matched to `#107C10` by construction, which is an argument,
  not a look; (b) how the fixed green aura sits next to `TvAccentBrush` when the player's Xbox
  profile colour is **not** green — a blue or red profile puts a green glow around an accent-filled
  button on both Home and Album, and nobody has seen that combination; (c) the album action row's
  new geometry — it moved y 199 → 202 and the aura bleeds 3 epx up, and the clearance argument
  rests on the hero's source pills not overflowing its unclipped 168-epx box, which was **reasoned
  from the XAML, not measured**; (d) the three buttons' new widths, since `MinWidth` was dropped in
  favour of content sizing plus a glyph, so a long localised or long artist-bearing label is now
  the thing that sets the row's width; (e) every focus ring in the row. This is exactly the
  grid-tile-math shape — arithmetic that survives paper review and dies in thirty seconds of
  measuring pixels. **Render-check it before trusting any of it.**
- **Home's feedback-round changes (2026-08-15, build-clean only)** — the Resume-vs-Playing card
  fix (`FeatureCardViewModel`/`HomeViewModel`: a live queue that's actively playing now falls
  through to Discover instead of showing "Resume"; ⚠ its "is it playing" test was corrected the
  same day from `== Playing` to "not `Paused`/`None`", because the exact test flipped the card on
  every transient `Buffering` — **the fix is reasoned, the flash it prevents was never observed
  either**); the shelf default/filler rework (the 3-tile floor on Recently played, promoting up to
  two default-off shelves as filler, and the `IsFiller`/`_fillerSuppressed` path for "Hide this
  shelf" on a filler row — ⚠ `ApplyShelfVisibility` no longer exists, it was folded into
  `HomeViewModel.Rebuild` so the live set is decided before anything is reconciled; the
  **filler shelf's stability across a crawl is the specific untested claim**, since the whole point
  of that reordering was to stop a promoted filler shelf being emptied and refilled once a second);
  and the new RT/X/Y/LT gamepad shortcuts on Home (`HomePage.ApplyShortcut` -
  focus-then-activate onto the dock's Play/Now-Playing/Visualizer targets, plus LT→Settings).
  None of this has real library data to render against on the dev box used this session (no
  sources configured), so the filler mechanism, the 3-tile floor, and every shortcut's actual feel
  under a controller are reasoned-correct at best, not render-checked. The visualizer-alignment
  question Noah raised from a real render was NOT reproduced on this dev box at rest (screenshot
  in-session shows a normal margin) - whether it's stale from an older build or specific to an
  actively-playing state is still open.
- **Player as a fourth top-nav tab** (2026-08-15, Noah's call, build-clean only) — the tab row's
  worst-case width at 4 tabs (reasoned arithmetic in `TopNavControl.xaml`'s header, not measured),
  the tab's focus ring/selected-state visuals, XYFocus in both directions (Search↔Player, and Down
  out of the row on whichever page it's pressed from), and the new hover/focus wash + chevron on
  `HomePlayerDockControl`'s two Player entry points.
- **N7/P3.6** — every shortcut interaction (focus-then-activate in both directions, directional
  arrival, X hold vs. tap, suppression under each owned surface); the focus ring and hover
  behaviour on album art and the metadata block (**the item most likely to look wrong** — the style
  fix above is reasoned, and this repo's history says layout/visual-state bugs die in thirty seconds
  of looking and survive any amount of paper review); Track Info's scrolling and its whole render;
  Go to artist's refusal message.
- **N6 Home dock** — never rendered. Every dock action's focus routing, the Lyrics and Visualizer
  entry routes, the progress strip.
- **G1 glyphs** — Home and Player were render-verified in both modes in a non-16:9 window on an
  earlier pass; **wizard states, Settings → Input interaction, the `Ctrl+Shift+K`/`X` text-field and
  modal guards, and ten-foot legibility are not.**
- **V2 debug panel** — has **never been rendered at all**. **V2a** (`LS,RS,LS,RS` within 3 s) has
  never been pressed.
- **D5** — Noah reported an F5 pass after the fix, but the sustained-playback observations were not
  captured, so "does live audio keep reacting past the first seconds and across track/page changes"
  is still open.

The next hardware sitting has a bundled checklist in [`ROADMAP.md`](ROADMAP.md) — use it rather
than re-deriving one.

---

## Known risks

- **H5 (fast visualizer switching crashed the app)** is the fix most likely to be incomplete. The
  unbounded concurrent scene loads were definitely a bug and are definitely gone, but no dump or
  repro was ever captured, so that is a strong hypothesis, not a proven cause. If it still crashes
  with the switch rate capped at ~3/s, the next suspect is native: `XmpvSetScene` calls
  `CopyResource` from the flip-model back buffer, and `Present`'s HRESULT — including
  `DXGI_ERROR_DEVICE_REMOVED` — is discarded by both the native and managed layers.
- **C1's original throw was never reproduced.** Every `async void` in the add-source flow is now
  guarded, so a fault there produces a coded, readable error instead of killing the process. That
  makes the crash survivable and legible; **it does not prove the underlying fault is gone.** If
  Noah hits it again the message now names the exception, which is what a second report needs.
- **Quick Connect has never run end to end.** Treat it as unverified code, not as working code with
  an unverified UI.
- **Dev Mode memory numbers are not retail's.** A clean Device Portal graph does not prove the app
  is under the 128 MB background ceiling a retail console enforces.

---

## Session setup

Open `XboxMusicPlayer\Lanternfish.slnx` in Visual Studio and set **`XboxMusicPlayer`** — the
project containing `App.xaml` and `Package.appxmanifest` — as the startup project. Do not select
`TrivialiVisualizerEffect`; it is the helper WinRT component and has no launch-target dropdown, and
a missing Local/Remote dropdown is the symptom of having selected it. Use `Debug` + `x64` with
`Local Machine` for PC debugging, `Remote Machine` for Xbox. For command-line builds, use the app
csproj directly as documented in [`AGENTS.md`](AGENTS.md).

## Still uncommitted

Nothing. See `git log` for this session's commits.
