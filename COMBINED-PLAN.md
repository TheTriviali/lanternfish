# Combined Product & Delivery Plan

> **SEQUENCING MOVED — 2026-08-14:** ordering now lives in [`ROADMAP.md`](ROADMAP.md), which is
> the single place work is prioritized across Player, library, and polish. This file keeps the
> *design reasoning* for the library/browse half of the product — including the new
> 2026-08-14 section on surface depth and the Home/Recents split — and remains authoritative for
> why the library is shaped as it is. Do not sequence work from this file.

> **STATUS UPDATE — 2026-08-12:** this is now the historical Phase 0–F roadmap and design record,
> not live sequencing. Lanternfish is already distributed through the Microsoft Store as an alpha;
> the former “v1 ship line”/first-submission rush is retired. Use `HANDOFF.md`'s current top banner
> for the next action and `design/player-vnext-spec.md` for active Player delivery checkpoints.
> Phase F's hardware checklist remains valuable as recurring quality verification rather than a
> single gate before an initial Store release.

> Proposal synthesized from `HANDOFF.md` and `docs/outsider-insights.md`. It is a working
> decision document, not a replacement for either source document. No existing file was
> changed to create it. (`outsider-insights.md`/`RECONCILE-BRIEF.md` moved to `docs/`
> 2026-08-08, doc-sprawl cleanup — unchanged otherwise.)

## ✅ Approved as the roadmap — 2026-08-07 (reconciliation follow-up chat)

> ⚠️ **Phase 0 is PAUSED as of 2026-08-08** — Noah doesn't want another F5/controller pass
> until more major features are built. Decision 3 below ("up front") is superseded on
> *timing* only; the checklist itself is still correct for whenever it resumes. See
> HANDOFF.md's START HERE banner for the current next action.
>
> **Progress since this table was written**: Phases A (design gate), B (foundation store),
> C (Artists grid + jump bar + mode switch) and D (client playlists + Liked Songs + My Music
> + shuffle/repeat) are all done as of 2026-08-08 — see HANDOFF.md's START HERE banner and
> each phase's own section below. **Phase E (All Songs + its backing song-index contract) is
> next**, and unlike C and D it needs real architecture work before any UI. Phase 0 stays
> paused per the note above, not resumed as a default action — though the accumulated
> unverified surface is now large enough that it's worth Noah's explicit call rather than
> drifting further; see HANDOFF's START HERE.

Noah ruled on the four open decisions from `docs/RECONCILE-BRIEF.md`:

| # | Decision | Ruling |
|---|---|---|
| 1 | Liked Songs — real scope, or an insertion HANDOFF picked up without sign-off? | **Real scope, confirmed by Noah.** Ships as a full first-class collection (Decision 3 below), not scoped down to a minimal like/unlike-only version. |
| 2 | Phase B (foundation store + `TrackReference`/failover) vs. Phase C (Artists) — which first? | **Foundation store first**, as originally written (Phase B → Phase C). This reverses Noah's prior-session stance ("Artists first, I'll put off the F5 for a sec") — made knowingly this time, not silently overridden. |
| 3 | Controller verification — deferred to Phase C/F checkpoints, or done up front? | **Up front.** New **Phase 0** below, verifying the already-built-but-never-run stack (focus fix, Pause fix, transport controls, queue panel, context menu, gear/profile icon) on real hardware **before Phase A's design gate or any of Phase B**, not just before Artists. |
| 4 | Playlists — ahead of or behind Artists? | **Confirmed behind Artists**, matching what HANDOFF and this plan already agreed (Phase D after Phase C). |

**Resulting order: Phase 0 → Phase A → Phase B → Phase C → Phase D → Phase E → Phase F**,
i.e. the delivery sequence below is now current as written, with Phase 0 inserted ahead of
it. Everything below this line is the approved plan, not a proposal pending review.

## Product promise

> ### ⚠️ SCOPE RAISED — 2026-08-08 (Noah). This section supersedes the original promise below it.
>
> Verbatim: *"I'm not satisfied with just a simple albums view, we need a nice onboarding
> process and a beautiful stunning UI."* Plus, on the missing song surface: *"if someone wants
> to listen to a certain song they'll have to —"*, and on structure: *"maybe having separate
> pages was never the best outlook like a website, but we should think more about having more
> functionality per-screen."*
>
> **What the user should expect from the jump — this replaces "a dependable background player
> for a personal library" as the bar:**
>
> 1. **A first run that sets you up**, not a grid you have to decipher. Guided onboarding
>    ("Welcome — add your first source"), then a one-time "want to add more? you can always
>    add more later in Settings." Noah's own framing, and it is the architectural point:
>    *the program should not be able to exist in a state where the library is navigable and
>    there are no sources.*
> 2. **A Home screen worth landing on**, not an album grid. Today a cold launch drops you into
>    a 4,288-album grid — close to the worst possible starting point for the actual use case
>    (you are mid-game and want music in ten seconds). Home is shelves: Jump back in, Liked
>    Songs, your playlists, recently added.
> 3. **You can find a song.** Today `IMusicSource` exposes `SearchAlbumsAsync` and nothing
>    else — there is **no way to find a track by name anywhere in the app**. Song search and a
>    Songs browse surface are core, not Phase-E-someday.
> 4. **It looks genuinely good.** "Beautiful and stunning" is an explicit product goal now,
>    ranked alongside correctness — the visualizer was always the marketing hook, and the
>    surrounding UI has to earn the same reaction.
>
> The original promise below is still true and still binding; it is now the *floor*, not the
> ceiling. Reliability, background playback, and merged multi-source browsing do not get traded
> away for polish — but "it works" is no longer a sufficient definition of done.

Xbox Music Player should be the dependable background player for a personal library:
local files and self-hosted servers appear as one library, music keeps playing while the
user plays a game, and the visualizer makes choosing this player feel special. The product
does not need streaming-service parity; it needs reliable personal-library workflows at a
ten-foot, controller-first distance.

## Decisions made in this plan

### 1. Personal library data is client-owned

**Playlists, Likes, recently played history, and queue-resume state belong to the app, not
to a server integration.** This is the only model that works consistently across USB,
Subsonic, Jellyfin, and Emby, and it keeps a user’s library behavior consistent when one
source is offline.

v1 does not write or synchronize playlists, favorites, or history to servers. A later
single-source sync feature would be a distinct product decision, not a storage backend
swap.

### 2. A playlist entry stores identity and fallback candidates, never a stream URL

Persist a stable display snapshot plus ordered candidate track references:

```
PlaylistEntry
  entryId
  candidates: [{ sourceId, trackId }, ...]
  title / artist / album / duration snapshot
  addedAtUtc
```

Resolved stream URIs, tokens, and credentials must never be stored. On playback, resolve
the candidates in rank order. If the preferred source is unavailable, try an equivalent
copy; if none resolve, retain the entry and show it as unavailable. Duplicate entries are
valid in a playlist.

This makes playlist playback the first consumer of the existing ranked-track-candidate
work and requires track-level failover to be completed before playlists are called robust.

### 3. Likes are a first-class client collection, not five-star ratings

**Confirmed real scope by Noah, 2026-08-07** — not an unattributed insertion (see the
approval header above). Ship a simple Like/unlike action for tracks first. **Liked Songs** is an automatic,
shuffleable collection backed by the same stable track-reference model as playlists. Album
and artist likes may follow once the Artist identity model is settled. Ratings, server sync,
and recommendation logic are deferred.

### 4. Songs is a library surface, not a 200,000-row in-memory list

The planned Songs/My Music surface has these sections:

- **All Songs** — source-backed, paged, sorted, and virtualized.
- **Liked Songs** — client-owned references, resolved lazily.
- **Playlists** — client-owned playlist library and playlist detail screens.

Recently Added and Recently Played are credible later sections, but are not committed.
The UI must not fetch every album’s tracks or bind 200,000 rows at once. Before All Songs
is designed, introduce a deliberate lightweight song-index/query contract that can return
sorted pages and jump-bar ranges without requiring the current lazy `TrackListCache` to
become an eager global cache.

**Delivery decision:** All Songs must not block Artists, Liked Songs, or client playlists.
Ship those curated surfaces first, with no disabled or misleading All Songs placeholder;
add All Songs only once its index/query contract is proven at the intended scale.

### 5. Artists, Songs, and the jump bar share one design gate

Do not write XAML until a design answers:

- ✅ **RESOLVED 2026-08-07**: one Library page, one Library mode switch (Albums / Artists /
  My Music) — not separate pages. See `design/ui-plan-artists-songs-jumpbar.html` §01.
- ✅ **RESOLVED 2026-08-07**: the jump bar is reached primarily via **LB/RB**
  (previous/next letter), with a focusable rail as a secondary path. Not a header-width
  concern any more, either — the source-filter chip row that used to occupy header space
  is gone (next bullet), and LB/RB are free on this page now that they no longer cycle it.
- Artist matching, image/fallback text, and non-Latin-script-safe typography — see
  `design/ui-plan-artists-songs-jumpbar.html` §02/02a for the proposed answer (normalized-
  string artist-key grouping, `Viewbox`-based name-fallback typesetting).
- song paging, filtering, sorting, and unavailable-source behavior — still open, gated on
  Phase E's song-index contract for the paging half; unavailable-entry behavior is answered
  by Decision 2 (stays visible, resolved via `TrackFailoverResolver`, Phase B).
- ✅ **RESOLVED 2026-08-07, supersedes this bullet's original framing**: there is no more
  "source-filter" model for Songs sections to relate to. The 2026-08-07 design-gate review
  retired the live source-filter chip row entirely (didn't earn its header-width cost, and
  was the direct cause of two real header-overflow bugs) — Library/Artists/My Music now
  always show the merged view, full stop. Per-source enable/disable and priority order
  move to Settings only (new Settings capability — today it only supports full removal).
  This also supersedes CLAUDE.md's locked "source is a filter chip, not a mode" decision
  and PHILOSOPHY.md §3's matching bullet, both updated with a pointer back to HANDOFF's
  2026-08-07 design-gate-review entry.
- ⚠️ **which single collation the library sorts by.** Today `MusicLibrary.SortForDisplay`
  sorts `CurrentCultureIgnoreCase` and `LibraryViewModel.Rebuild` immediately re-sorts the
  same data `OrdinalIgnoreCase`. That's currently just wasted work — **a jump bar makes it
  a correctness bug**, since a letter rail is a promise about collation: if the two
  orderings disagree (accented names, punctuation, leading articles) "jump to S" lands in
  the wrong place. **Proposed: `OrdinalIgnoreCase` everywhere** — matches what the final
  displayed sort already uses, removes the double-sort rather than adding a third opinion.
  See HANDOFF's "Redundant culture-aware sort" and its §0 notes.

Artists can reuse the album-grid visual language. Songs and My Music need their own
row-oriented, virtualized treatment.

### 6. Visualizer quality is a product pillar, but not a blocker for the library foundation

Keep visualizer work focused: a curated scene picker, random/auto-rotate, favorite/locked
scenes, persistent choice, and reliable full-screen controller behavior. The `Time`
per-scene and `SmoothAudio` state contract debts should be cleaned up before scene authors
rely on them. Broader features such as lyrics, EQ, social features, casting, and online
recommendations are not part of this plan.

## Proposed user journeys

| Journey | Expected behavior |
|---|---|
| **First run** *(added 2026-08-08)* | A welcome flow adds the first source before the library is ever shown. The user never reaches a browsable-but-empty library. |
| **Land and play** *(added 2026-08-08)* | Launching lands on Home, not a grid: jump back in, Liked Songs, playlists, recently added — music playing within a couple of presses. |
| **Find a specific song** *(added 2026-08-08)* | Search by song title (also artist, album, playlist) and play the result directly. Today this is impossible — `IMusicSource` can only search albums. |
| Start music quickly | Play an album, track, Liked Songs, or playlist; queue remains controllable from Now Playing. |
| Keep a mix | Add track/album to a client playlist, reorder it, and save the current queue as a playlist. |
| Browse a large collection | Switch Albums / Artists / Songs; use the jump bar without losing controller focus. |
| A source disappears | Cached browsing remains useful; playlist entries stay present; playback tries an equivalent source before reporting failure. |
| Return after a game | Playback continues through normal backgrounding; later, process-termination resume restores queue and position. |
| Use the visualizer | Pick or randomize a scene, lock favorites, and switch fullscreen without audio interruption. |

## Open decisions — RESOLVED 2026-08-09 (all four)

**Noah took all four recommendations.** Kept in full below because the reasoning is the record
of *why* v1 has the shape it does; the resolutions are stated here at the top.

> ### ▶ THE v1 SHIP LINE, decided 2026-08-09
>
> **v1 = Phase I → the F5/hardware pass → Store submission. E2 (All Songs) is CUT from v1** and
> is the first item after launch. Everything else in this document that is not I or F is
> post-v1 by definition. Noah's framing: *"I've thought of almost every major feature we really
> need to ship something fun to play with, anything else can reveal on F5."*
>
> **2. Split panes** — the lock is **narrowed, not kept**: a right-hand rail that is a real
> destination with deliberate D-pad entry/exit is allowed; navigation split panes and
> density-for-its-own-sake stay rejected. CLAUDE.md's table has a new `Split panes` row.
>
> **3. TV look-at** — **yes, and it happens BEFORE Phase I.** One hour, six photographs, no
> controller checklist. It is explicitly *not* the deferred F5 pass; splitting the two is the
> whole point, because perceptual work has no desk-monitor proxy.
>
> **4. HANDOFF's banners** — adopted; that file is edited in place now, and CHANGELOG carries
> superseded history.
>
> Also standing from the same day: **design gates are off for frontend work** (see CLAUDE.md's
> working-pattern section), with Home's second pass, persisted-format/`IMusicSource` contract
> changes, and locked-table decisions as the only carve-outs.

Original text of the four questions follows, unedited.

**1. There is no defined v1, and Store submission is not a phase.** Since 2026-08-08 the plan
gained E1, G, H, I, G2, K and live-population; nothing was removed. Submission appears once,
in HANDOFF's "Later: Phase 8." A plan with no ship line can be abandoned but not finished.
→ **Recommendation: cut E2 from v1.** Once E1 ships you can find any song by name without
knowing its album, which is the user story. All Songs additionally needs a new persisted
index, paged sorted queries, *and* a workaround for Subsonic having no sorted all-songs
enumeration or offset-for-letter answer — the most expensive architectural problem in the
plan, serving a completionist feature. Cutting it gives **H → I → F → ship**, with E2 first
after launch.

**2. The split-pane lock contradicts G2's right-hand rail.** CLAUDE.md's locked-decisions
table rejects "website-style split panes / more per screen" and says don't re-propose it. G2
(Noah, 2026-08-09) asks for *"a persistent right-hand rail of dense track rows running
alongside the feature area."* That is a split pane. The second ask is probably right — the
original rejection was really about *navigation* split panes and density for its own sake,
and a rail that is a destination with a deliberate D-pad entry/exit is a different animal —
but per this project's own rules it must be **decided and the table updated**, or a future
session reads the lock, believes it, and deletes the rail.

**3. Phase I is scheduled before any TV contact.** I's content is type scale, spacing, motion
and focus visuals — all perception-at-distance questions, on a canvas that exists *because*
the TV is a different medium. The F5 deferral was sound while the unverified surface was
functional (reasoning and tests can cover "does queue reorder work"); it does not transfer to
perceptual work, which has no desk-monitor proxy. → **Proposal: split the two.** Keep the
*verification pass* (Phase 0/F checklist) deferred. Add a one-hour **TV look-at** — sideload,
sit on the couch, photograph six screens — as a prerequisite for I. They have been treated as
one activity and are not.

**4. HANDOFF's stacked-banner convention.** 6,278 lines of prose against 18,756 lines of app
code, and HANDOFF reached 1,443 lines with three superseding banners, the newest having to
instruct readers to disbelieve the one below it. The docs earn their keep — the 2026-08-09
audit found six of seven conventions clean *because* they are written down — but superseded
status belongs in CHANGELOG, which is already the append-only history doc. → HANDOFF should be
current-state, edited in place.

## Delivery sequence

### Phase 0 — Verify the already-built stack on real hardware

Before any new design or foundation work: F5-pass everything code-complete, build-clean,
and never actually run on a controller. Per HANDOFF's "Needs an F5 pass to confirm" list —
this is the base the rest of the plan gets built on top of, so verify it first rather than
layering Phase B/C work on an unconfirmed foundation:

- The `FocusHelpers` focus fix (`Core/FocusHelpers.cs`) — confirm the grid takes focus
  once albums arrive, and that a context-menu close reliably reclaims focus even after a
  container has been recycled.
- The Now Playing Pause fix (page-level focus target) and the LB/RB + D-pad transport
  controls.
- The queue side panel — open/close via View/B, jump/remove/reorder, and specifically the
  `RemoveAt`/`Move` handling of the currently-playing row (reasoned from WinRT docs, not
  yet watched happen).
- The album/track context menu (`ContextMenuControl.xaml`) on Library/Search/Album, the
  Settings gear icon, and the cosmetic profile monogram (real gamertag fetch on a signed-in
  console profile).
- Keyboard-as-controller-substitute (`Core/GamepadKeyboardMap.cs`) can be used for this
  pass in place of a physical gamepad per HANDOFF, except the gamepad-specific LB/RB/D-pad
  items, which need the real controller.

**Exit condition:** each item above is either confirmed working, or has a diagnosed,
scoped fix recorded in HANDOFF — before Phase A's design gate begins. A regression found
here is real information; per HANDOFF's own "wrong turns" history, several past fixes in
this codebase looked right on paper and failed only on first real contact.

### Phase A — Approve the combined navigation and data design

Create a mockup and written controller map for Albums, Artists, Songs/My Music, jump bar,
Liked Songs, playlist library, and playlist detail. Confirm all jump-bar and context-menu
focus transitions on paper before implementation.

**Exit condition:** an approved design answers the questions in Decision 5 and gives
Playlists a clear home within Songs/My Music.

### Phase B — Build the durable personal-library foundation

Add a versioned client store, separate from source configuration, for playlist metadata,
playlist entries, Likes, and later history/resume state. It must expose persistence failure
to the caller so the UI can warn or retry; personal listening data should not inherit the
silent best-effort behavior used by source configuration.

Add a shared `TrackReference`/candidate-resolution layer. Complete track-level failover for
both URI-resolution failures and failures that occur after an item has entered playback.
Note the mid-playback half needs an app-owned `MediaPlayer.MediaFailed` subscription —
there is none today (verified 2026-08-07), so this is new wiring, not a handler edit.

⚠️ **Two constraints this phase inherits, easy to miss from this document alone:**

- **The `PlaylistEntry` shape in Decision 2 is a schema sketch, not a serializable model.**
  Persist it hand-written with `Utf8JsonWriter` / `JsonDocument`, exactly like
  `LibraryIndex`, `TrackListCache`, and `SourceRegistry` already do. **Never
  `JsonSerializer`** — reflection-based serialization compiles fine in Debug and dies under
  .NET Native in Release. This is CLAUDE.md's first-listed trap and it has bitten this
  project before; a schema block in a planning doc is exactly how it gets reintroduced.
- **The exit condition below assumes a test project that does not exist.** There is no test
  project, test framework reference, or CI anywhere in the repo (verified 2026-08-07). On
  classic .NET Native UWP this is not a `dotnet new xunit` away — the seams worth testing
  (`MusicLibrary`'s `IUiScheduler`/`ILibrarySnapshotStore`, `AlbumMerger`, the reconcile
  logic) currently live inside the UWP project. **Standing up the test host is unscoped
  prerequisite work for this phase**, and probably means deciding whether those pieces move
  to a netstandard2.0 library first. Scope it deliberately rather than discovering it.

**Exit condition:** unit tests cover serialization, unavailable entries, duplicate playlist
entries, candidate ordering, and fallback selection.

### Phase C — Ship Artists as the first new browse vertical slice ✅ done 2026-08-08

Implement the approved Artist grid and Artist-to-Album navigation, including the agreed
fallback when no artist art exists. It reuses the proven tile/virtualization discipline and
proves the new mode/page navigation, jump-bar focus behavior, and back-navigation contract
without waiting for a global song index.

**What shipped**: `MainPage`'s static "Library" title became an Albums/Artists mode switch
(My Music deliberately not a third pill yet — see below); the live source-filter chip row
and persistent "+ Add source" button are gone per the design gate's revision, replaced by
Settings-only per-source management (not yet built — see HANDOFF) and an onboarding-only
Add Source button. New Artists grid (`LibraryViewModel.DisplayedArtists`, grouped by
`AlbumKey.ForArtist`) reuses the Albums grid's exact 131/144/6-column/864-box tile math;
new `ArtistTileTemplate` typesets the full artist name via a `Viewbox` (no per-script/
character-width code, per Noah's ask). New jump bar (`Controls/JumpBarControl.xaml` +
`LibraryViewModel`'s `JumpBarEntries`/`StepLetter`/`JumpToEntry`) — LB/RB steps
previous/next non-empty letter from anywhere on the page (the source-filter row's old LB/RB
meaning, now free); the rail itself is reachable via ordinary XYFocus geometry. New
`ArtistPage` (artist → its albums → back), `X` plays the whole artist via a new shared
`ArtistPlaybackHelper`. Builds clean Debug + Release (full `ilc` AOT pass).

**Deliberately deferred, not silently dropped**: the My Music mode pill (Phase D's own
scope — shipping an empty pill would be the same "disabled/misleading placeholder" the
design doc argues against for All Songs, generalized); Settings-side per-source
enable/disable (scoped in HANDOFF, not built); the Artists-grid context menu (no
artist-scoped actions exist yet).

Run a focused Xbox-controller checkpoint on the **new** surface specifically: Artist/Album
navigation, jump-bar entry/exit, and back navigation. (The base focus/queue/context-menu
stack was already verified in Phase 0 — this checkpoint is scoped to what Artists adds,
not a re-run of Phase 0.) **Not yet run** — build-clean and reasoned from code only, same
honesty standard as everything else pending a hands-on pass; Phase 0 stays paused so this
doesn't get bundled into it by default.

**Exit condition:** controller focus remains intentional through the complete Artist
journey, and the design has not introduced a second layout language for the library. Both
hold on paper/build; **hardware-unconfirmed**.

### Phase D — Ship client playlists and Liked Songs as My Music ✅ done 2026-08-08

Implement playlist create/rename/delete, track/album add, reorder/remove, play/shuffle,
and save-queue-as-playlist. Add Like/unlike from the same context menus and expose Liked
Songs plus Playlists as the first My Music sections. Expose visible shuffle and repeat
controls in Now Playing as part of the playlist listening flow.

**All of the above shipped** — see CHANGELOG.md's 2026-08-08 Phase D entry for the full
list. Shape worth recording here: the pure playlist-edit transforms went into the portable
`Lanternfish.Personal` assembly (`PersonalLibraryEdits`) rather than the UWP project
specifically so they could be unit-tested, since the UWP side still has no test host — 11
new tests, 26 total, all green. Shuffle/repeat are reached through Now Playing's **Menu**
overflow with a persistent state line rather than dedicated buttons: every other gamepad
button on that page is bound, Y is reserved app-wide for Search, and PHILOSOPHY.md §7
rules out focusable transport chrome there.

**Deliberately deferred:** All Songs stays absent (Phase E, per Decision 4's "no disabled
or misleading placeholder"), and Settings-side per-source enable/disable is still unbuilt
scope carried over from Phase C.

**Exit condition:** a mixed-source playlist plays correctly when its preferred source is
offline, controller navigation works across playlist edit and playback, and a save failure
is observable rather than silently discarding a user change.

**Status against that exit condition, honestly:** the third clause is *structurally* met —
every mutation returns a `PersistResult`, every call site routes it to a visible line, and
the in-memory model rolls back on failure. The first two are **reasoned, not verified**: the
offline-source path exercises exactly the Phase B failover machinery whose live behaviour
was already flagged as un-verifiable without a real multi-source dropout, and controller
navigation across playlist edit needs a hands-on pass. Both build clean; neither has been
watched happen.

> ### ⚠️ SEQUENCE CHANGED — 2026-08-08 (Noah). Phase E is split, and G/H/I are new.
>
> Two calls, same conversation. **(a) Phase 0/F hardware verification is deferred again** —
> *"since so much is changing, I will defer F5 until further notice."* Reversing his own
> "F5 pass is back on" call from earlier the same day, and correctly: validating navigation
> that is about to be replaced wastes the pass. **The verification debt is real and still
> growing** — Phases 0/B/C/D remain code-complete and never run on hardware — so this is a
> deliberate deferral, not a resolution. Do not let it disappear.
> **(b) Phase E splits**, because searching for a song and browsing every song are not the
> same problem and were wrongly priced as one.
>
> **New order: E1 → G → H → I → E2 → F.** Rationale: E1 is days of work that closes the app's
> single biggest functional hole; G and H are what Noah actually asked for; E2 is the genuinely
> expensive one and should follow the surfaces that reveal what it needs to answer.

### Phase E1 — Song search *(new 2026-08-08; the cheap, high-value half of old Phase E)*

Add `SearchTracksAsync` to `IMusicSource`, plus artist/playlist search, and rebuild Search as
a real multi-entity surface. **No persistent index is required** — the server does the
searching and returns tens of rows, so none of E2's scale problem applies.

Per-source cost, verified by reading each implementation:
- **Subsonic** — `SearchAlbumsAsync` *already calls* `search3.view` and explicitly passes
  `songCount = "0"`, discarding the songs and artists that call already returns. Flip the
  parameter and parse the `song` array.
- **Jellyfin/Emby** — `GetAlbumsAsync`'s existing paged Items query with
  `IncludeItemTypes=Audio`; that item type is already parsed elsewhere in the same file.
- **Local** — filter the in-memory index it already builds.

**Exit condition:** a user can find and play a track by title across every configured source
without knowing which album it is on, and search results distinguish songs, albums, artists,
and playlists.

### Phase G — Home screen *(new 2026-08-08)*

Replace "cold launch lands in the album grid" with a Home surface built from horizontal
shelves: Jump back in / Liked Songs / Your playlists / Recently added. Shelves are the
ten-foot convention because they map exactly onto a D-pad and give density without competing
for the 960×540 canvas — which is the honest answer to Noah's "more functionality per-screen"
question, as opposed to split panes, which fight focus management and text size at distance.

Needs **Recently Played**, which does not exist yet — new persisted state, shaped like the
existing personal-library store (see Future features, now pulled forward as a G dependency).

**Design gate required before any XAML** (see the working-pattern rule in CLAUDE.md).

**Exit condition:** a cold launch reaches "music playing" in a couple of presses without the
user choosing a browse mode first, and every shelf is reachable and playable on a controller.

### Phase H — Onboarding / first-run *(new 2026-08-08)*

Guided first run: **Welcome — add your first source**, then a one-time *"want to add more
sources now? you can always add more later in Settings."* Retires the onboarding-only
"+ Add Source" header button and makes the no-sources empty state unreachable in normal use.

Noah's architectural framing, worth preserving: *the program should not be able to exist in a
state where the library is navigable and there are no sources.* The muted "Add a source above
to get started" line added 2026-08-08 is the **fallback for a user who escapes the flow**, not
a substitute for it.

**Design gate required before any XAML.**

### Phase I — Visual design pass *(new 2026-08-08)*

"Beautiful and stunning" as an explicit, gated deliverable rather than an accumulation of
per-screen judgement calls: a coherent type scale, spacing system, motion/transition language,
focus-visual treatment, and empty/loading/error states applied across every screen. Should
also absorb the ad-hoc palette additions made during Phases C/D.

**Design gate required.** This is the phase where a mockup is genuinely mandatory rather than
merely preferred.

---

## Added 2026-08-09 — Noah's first-controller-session asks

Three items requested after the first real hardware session, recorded here so they don't
evaporate. **Not yet sequenced against E2/F/H/I** — that ordering is Noah's call, and the
recommendation at the end of each is a recommendation, not a decision.

### Phase G2 — Home, second pass: a dashboard, not a stack of identical shelves

> *"i also want to redesign home to have more variation, like a dashboard or main interfaces
> that have varied elements, take a look at the apple music stuff and other design language
> like that for inspiration"* — Noah, with five Apple Music desktop reference shots.

Phase G shipped Home as N horizontal shelves of one tile shape. It works and it's honest, but
every row reads the same, so the page has no focal point and nothing signals *"start here."*
What the Apple Music references actually vary — worth naming precisely, because "more
variation" is not a spec:

- **A hero/feature block** with real artwork bleed and artist copy, not a tile (the Kangding
  Ray and Sunni Colón shots are the same page shape at two scales).
- **Mixed row shapes in one column**: a numbered "Top 5 Songs" list sits directly above a
  square-art "Similar artists" grid. Different item geometry, same scroll.
- **A persistent right-hand rail** of dense track rows running alongside the feature area,
  rather than everything being full-width.
- **Editorial density**: counts, durations, badges, and a lot of small type carrying real
  information — the opposite of this app's current tile captions.

⚠ Straight ports are traps at ten feet: the reference is a mouse UI at desktop density on a
960×540 canvas equivalent, and a right-hand rail of 20 track rows is unreachable by D-pad
without a focus plan. **Design gate is mandatory** (the Phase 7c/G pattern: written spec plus
a pixel-checked mockup, approved before XAML), and per CLAUDE.md's mockup rule the
implementer must re-derive anything load-bearing — focus order, row heights against real font
sizes — rather than copying the art.

**Recommendation:** fold this into **Phase I** rather than running it separately. I is already
the mandatory design-gate phase for type scale, spacing and focus visuals, and Home's variation
problem is a symptom of not having those. Doing G2 first would mean designing Home twice.

### Live library population — watching a big library arrive

> *"one of the higher level things the project has lacked is - when that huge library is added
> i kind of wish i could see it populate Home and Browse in real time, like most apps like this
> do."*

Half of this already exists and half is a deliberate decision to revisit:

- **Browse already reconciles in place** as the crawl publishes (`ReconcileAlbums`), so the
  grid genuinely does fill live. If it doesn't *look* live, that's the ~200-album page size
  (`MusicLibrary.PageSize`) landing in visible chunks, plus a counter that jumps by 200 —
  already logged as a known nit, with "tween the displayed number" as the fix rather than
  shrinking the page (the 200 is deliberately under Subsonic's 500 clamp).
- **Home deliberately does NOT**, and this is the real ask. `HomeViewModel`'s "From your
  library" sample is *frozen* until the library settles, on purpose: §04's rule that "a sample
  over 1,240 of an eventual 4,288 albums is worse than none," and because re-sampling would
  reshuffle tiles under the player's thumb about once a second and destroy the focused
  container each time.

So this is a **genuine design tension, not a bug**: live population and stable focus are in
direct conflict on Home. Worth solving, and the shape that probably resolves it is *append-only*
growth — a shelf that only ever gains tiles at the end never moves what's focused — plus a
visible "still finding your music" affordance so the page reads as filling rather than as done.
Needs a decision, not just an implementation.

**Recommendation:** decide it as part of G2/I, since it's the same surface.

### Phase K — Metadata and lyrics enrichment ("scrapers")

> *"i also really want scrapers on the program end for missing metadata and lyrics, i know that
> might be a big task but please add to the planning"*

Confirmed real need, not a nice-to-have: the auto-discovered USB test drive produced three
albums all titled **"(unknown album)"** because the files carry an artist tag and nothing else.
That is exactly the case this phase exists for, and it will be the common case for local files.

Two separable halves, and they should stay separable:

1. **Missing metadata.** Fill album/title/year/art where tags are absent. Requires an
   identity strategy before any network call — filename parsing, folder structure, and
   duration/acoustic matching are three different levels of ambition — plus a rule that
   scraped values are stored *alongside* tags and never overwrite them, so a bad match is
   reversible. Where the enrichment lives matters: a per-source scraper duplicates work
   across sources, so this probably belongs above `IMusicSource`, next to `MusicLibrary`.
2. **Lyrics.** Already in Future features below as an optional capability separate from
   `IMusicSource` — that entry stands and should absorb this ask: embedded tags, sidecar
   `.lrc` files, and each server's own API are separate adapters, fetched on demand, cached
   by stable track reference, with timed LRC as a later enhancement.

⚠ **Three things to settle before any code**, since they're policy, not implementation: which
provider(s) (licensing and rate limits differ wildly, and lyrics providers are stricter than
metadata ones), whether enrichment is opt-in (it means outbound requests about the user's
library — a privacy statement, not a toggle), and the .NET Native constraint that every parsed
response must be hand-parsed with `Utf8JsonReader`, never `JsonSerializer`.

**Recommendation:** metadata enrichment earns its place well before lyrics — it fixes a
first-run impression on the app's own local-files path. Lyrics is a Now Playing feature and can
follow the visual work.

---

## Added 2026-08-14 — Noah's browse-depth and Home asks

Two asks from the same session as the Player restructure. Sequenced in
[`ROADMAP.md`](ROADMAP.md), specified here.

### Surface depth — "super basic" is now a tracked defect class

> *"need to enhance album and artist views to be more featureful at some point"* … *"any other
> part of the program that's super basic sort of like the album view, we need to have on our
> agenda to make them good and finished"*

This is the 2026-08-08 scope raise ("I'm not satisfied with just a simple albums view… we need a
beautiful stunning UI") applied to the surfaces that shipped *before* that raise and never got
revisited. Audited against the current code this session, not from memory:

**`AlbumPage`** — 168² art, title, artist, subtitle, source pills, and a flat track list of
number/title/quality/duration. Concretely missing:

- **A route to the artist.** The artist is a plain non-focusable `TextBlock`. This is the actual
  break in Noah's "Player → Album → Artist" complaint — see the next subsection.
- On-screen Play / Shuffle actions. Today "X Play album" exists only as hint-bar text, so the
  page's primary action is invisible until you already know it.
- Disc grouping for multi-disc releases, year/genre, total runtime, and any "more by this artist"
  affordance.

**`ArtistPage`** — artist name, album count, album grid. That is the whole page. Missing artist
artwork, top tracks, play/shuffle-all, appears-on, sort/filter, and album-type grouping
(album vs. single vs. live) — the grouping matters most for the self-hosted libraries this app
targets, where a discography arrives unsorted.

**`PlaylistPage` / `SearchPage` / `SettingsPage`** — not audited. Audit before promising anything;
listing them as thin without looking would be the "prose asserting compliance, never checked
against the code" failure `CLAUDE.md` warns about.

⚠ Both pages are also the natural home for the **Phase K metadata enrichment** payoff — an album
view is where "(unknown album)" is most visible, so depth work and enrichment should at least know
about each other, even if they ship separately.

### Player → Album → Artist

> *"partially because we can't jump from Player to Album to Artist rn, which isn't ideal"*

Stated precisely, because half of it already works: **Player → Album exists** — `GoToAlbumButton`
landed 2026-08-14 in the ribbon slot the compact-lyrics toggle vacated, reusing the same
`NavigateToAlbum` the Menu overflow already had. **Album → Artist does not.** The chain breaks at
the second hop.

Making `AlbumPage`'s artist line a real focusable target is a small change that completes the
journey, and it is worth doing **ahead of** the broader depth work above rather than waiting for
it — it removes the reported complaint for a fraction of the cost. `ArtistPage` and the
`NavigateToArtist` path both already exist; only the entry point is missing.

### Home re-think + a Recents destination — superseded before build (2026-08-15)

> **Historical decision, replaced:** Noah supplied a Home sketch that explicitly replaces this
> proposal. The product retains `Home · Browse · Search`; do not build Recents or a fourth tab from
> the reasoning below. The live replacement is recorded in `ROADMAP.md` N6 and `HANDOFF.md`'s top
> banner: preserve Home's established feature/shelf content and add the interactive Home-only
> player dock from Noah's Figma, with direct Lyrics and Visualizer routes into the existing Player.

> *"home screen needs another re-think. Considering simplifying and adding a separate recents tab
> so home is what helps you find something new and recents helps you get back to what you've
> listened to lately if you forgot to like etc."*

The split names a conflict that is already visible in the shipped code: Home tries to be both
*resume* and *discover*, and Phase I's feature card had to grow a two-state corner button
(`↻ Try something new` / `↩ Where you left off`) precisely because one card was serving two
intentions. Splitting them gives each surface one job.

It also **dissolves a design tension recorded above** rather than solving it. The "live library
population" problem in the previous section exists because `HomeViewModel`'s sample must stay
frozen mid-crawl to protect gamepad focus — a resume surface must be stable. A discovery-only Home
has a much weaker claim on stability, and a Recents surface is naturally append-only, which is the
shape that was already identified as the resolution. Worth checking that reasoning holds before
relying on it, but it points the right way.

✅ **DECIDED 2026-08-14: Recents is a fourth top-level tab** — `Home · Browse · Search · Recents`.
This re-decides `CLAUDE.md`'s locked three-tab Navigation IA, and that section was updated in the
same change rather than left to disagree with the build, per its own rule.

⚠ **What stays locked**: two nav levels are only safe because each is owned by a different
mechanism — the `Frame` for level 1, a single `BrowseCategory` enum on `LibraryViewModel` for
level 2. Recents is a fourth `Frame` page, so it is structurally free. **It must not add a second
field deciding what Browse shows** — that is the real hazard, and the tab count never was.

⚠ **Two consequences to design, not discover**: `TopNavControl` now carries four tabs in a header
that was laid out for three (this repo has already shipped two header-overflow bugs from exactly
that kind of growth — check the worst-case string widths, not the first one that fits), and Home's
LB/RB are currently **fixed destinations** pointing at Browse and Search rather than a cycle,
deliberately so the shoulders can't grow the back stack. A fourth tab means re-deciding what they
point at; letting them become a cycle would undo that.

⚠ **Phase G2's analysis below is not superseded — it is the input to this.** Its account of what
the Apple Music references actually vary (a hero block with artwork bleed, mixed row shapes in one
column, a right-hand rail of dense rows, editorial density) remains the most precise statement in
the repo of what "more variation" means, and its warning still stands: straight ports are traps at
ten feet, and a rail of 20 track rows is unreachable by D-pad without a focus plan. Note the
right-hand rail is now *allowed* — the blanket split-pane rejection was narrowed 2026-08-09 for
exactly this case.

> Per `CLAUDE.md`'s working-pattern carve-outs, **Home is the one surface where Noah wants picture
> concepts before any build.** Design gates are off everywhere else; they are on here.

---

### Phase E2 — Browse All Songs with its backing contract *(was Phase E)*

Add the source-level song index/query contract, persist the lightweight index, and make the
All Songs UI request sorted pages plus jump-bar ranges. The index stores only the fields
needed for a song row and lookup; it does not replace the lazy detailed-track cache or keep
every row alive in a XAML collection.

**Known blocker to design around, found 2026-08-08:** Jellyfin/Emby give sorted paging
natively (`SortBy` + `StartIndex` + `Limit`), but **Subsonic has no clean sorted
all-songs enumeration** — `search3`/`getRandomSongs`/`getStarred` do not provide it. A jump
bar additionally needs "what offset does M start at," which Subsonic cannot answer without a
locally built index. That asymmetry — not raw row count — is the actual architectural problem
this phase exists to solve.

**Exit condition:** no view creates or retains all 200,000 song rows, paging/cancellation
is correct during source refresh, and the jump bar remains responsive under the target
scale model.

### Phase F — Validate and harden on target hardware

Run the full real-controller journey: initial library load, Artist and playlist navigation,
queue mutation, incremental library publish, source outage, and All Songs paging. Repeat
the measured 4,288-album memory run, then make a 20,000-album decision from evidence.

Complete the integration matrix: Quick Connect approval, API-key authentication, and a
real Emby server. Decide whether launch should always issue a full refresh or follow the
same freshness policy as foreground return.

## Future features — after the planned core

These are worthwhile extensions, but each depends on the client-owned personal-library
foundation, reliable playback events, or the All Songs index. None should delay Artists,
playlists, Likes, or the target-hardware validation phases above.

| Feature | Basic implementation | Earliest sensible point |
|---|---|---|
| Queue and position resume | Persist a compact queue snapshot, current candidate, position, repeat/shuffle state, and selected visualizer. Save with the suspension deferral and restore only after sources reconnect; if resolution fails, preserve the queue and mark affected entries unavailable. | After Phase D’s personal store and playback failover |
| Recently Played | Append a history event only after a track has meaningfully played; retain stable references plus a display snapshot. Build the UI as a paged newest-first list and provide a clear-history action. | After queue resume and real playback-event handling |
| Recently Added | Derive it from a source index’s creation/addition metadata where trustworthy; otherwise omit it for that source rather than inventing an order. Merge and sort source rows lazily. | With or after Phase E’s song index |
| Sleep timer | Add a lifecycle-aware timer service owned by `PlaybackEngine`; support a duration, end-of-track, and end-of-album mode. Persist only the active deadline, then pause rather than clear the queue. | After Phase D; small, self-contained quality feature |
| Ratings | Extend the Like store to a client-only 0–5 rating record and provide rating filters/smart collections. Do not write server ratings until a separate sync decision exists. | After Likes have proven useful |
| Lyrics | Introduce an optional lyrics capability separate from `IMusicSource`; fetch only when the user opens lyrics, cache plain text by stable track reference, and treat timed LRC parsing as a later enhancement. Embedded tags, sidecar files, and each server API remain separate adapters. | After All Songs and playback UI are stable |
| Scrobbling | Add an opt-in `IScrobbleService`, keep credentials in `PasswordVault`, and enqueue eligible playback events locally for retry. The service must be best-effort and never delay playback; privacy and retry limits need an explicit policy. | After playback events and Recently Played |
| Audio polish | Verify gapless behavior first. Crossfade requires overlapping players/streams and careful queue ownership; loudness leveling requires trusted loudness metadata or offline analysis. Treat both as separate technical projects, not transport-bar toggles. | After playback reliability and hardware profiling |
| Advanced visualizer experience | Port a small curated scene set into the app, add scene metadata/favorites/rotation, then measure GPU and background lifecycle on Xbox. Scene thumbnails should be generated or curated offline, never compiled on the UI thread. | After the visualizer host-contract cleanup and Phase F hardware evidence |
| Remote downloads | Build an explicit offline-download store with a byte quota, eviction, progress/cancel state, and per-source availability rules. Do not conflate art caching with playable-media storage. | Only after core library scale and background-memory behavior are proven |
| Casting / remote control | Define a separate player-session abstraction, discovery/auth flow, and remote queue ownership. This is a different product mode from local Xbox background playback. | Only if a real device-control use case appears |
| Server playlist sync | Add source-specific adapters only for a playlist whose entries all belong to one server. Cross-source playlists remain client-only; conflict resolution and offline edits require a separate design. | After client playlists are stable and there is demand |
| Smart mixes | Use client-held Likes, history, ratings, and the All Songs index to create transparent rules such as “unplayed favorites” or “recently added.” Avoid opaque recommendation systems until there is enough local signal. | After ratings, history, and All Songs |

### A GitHub Windows release and a standalone visualizer executable — captured 2026-08-07, not started

Noah's stated plan, recorded here so it survives; **nothing has been built and nothing depends on
it.** Alongside the Store UWP package, ship a Windows build through GitHub releases, and possibly a
standalone visualizer executable.

Two constraints that make this a real project rather than a packaging flag, and that are the reason
it is parked rather than scheduled:

- **UWP portability.** The app is deliberately classic .NET Native UWP because that is what Xbox
  supports (see `CLAUDE.md`'s locked-decisions table). A desktop distribution is therefore either a
  sideloadable MSIX with its own signing story, or a genuine second host — not a build
  configuration.
- **Input glyph provider.** A desktop build needs keyboard hints as a first-class set rather than a
  fallback. G1 (2026-08-15) already built exactly that — switchable Xbox/Keyboard glyphs driven by
  `Core/GamepadKeyboardMap.cs` — so this constraint is now substantially retired, which is worth
  knowing before anyone re-scopes the idea.

## Explicitly deferred

- Social sharing and online recommendation systems
- Remote downloads until core scale and memory behavior are proven
- Casting / remote control until a real device-control use case appears
- Server playlist sync until client playlists are stable and there is demand

## Success criteria

> **Raised 2026-08-08** alongside the Product promise above. The original bar below still
> holds; these are added, not substituted:
>
> - A new user is **set up before they ever see the library**, and never lands on a browsable
>   empty state.
> - A cold launch lands somewhere **worth landing** and reaches playing music in a couple of
>   presses.
> - A user can **find a song by name**, without knowing its album.
> - Someone who does not care about self-hosted music **still thinks it looks good.**

The plan is successful when a user can build a mixed-source playlist, save and resume their
listening intent, browse their personal music without scale-related stalls, and treat the
visualizer as a polished destination rather than a fragile add-on.
