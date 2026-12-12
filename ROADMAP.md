# Lanternfish Roadmap — the single ordering authority

> **Created 2026-08-14**, rebuilt as a forward plan **2026-08-15**. It exists because eleven
> `design/` docs, ten `docs/` files, and three root planning documents could each answer "what is
> this?" and none could answer **"what is next?"** — so every session re-derived its own priorities
> from whichever doc it opened first.
>
> ⚠ **This file is a plan, not a diary.** Completed work collapses to a one-line pointer at
> [`CHANGELOG.md`](CHANGELOG.md); it does not keep its build narrative here. If you finish
> something, shrink its entry — don't append to it.

## How the docs relate — read this before adding another one

| Doc | Answers | Authority over |
|---|---|---|
| [`CLAUDE.md`](CLAUDE.md) | *How do I work in this repo?* | Conventions, locked architecture, traps. **Wins on any conflict.** |
| **`ROADMAP.md`** (this file) | *What is outstanding, in what order, and who does it?* | **Ordering, scope, and ownership.** |
| [`HANDOFF.md`](HANDOFF.md) | *What is the tree's state right now?* | Current status and owed verification. One banner, edited in place. |
| [`design/player-vnext-spec.md`](design/player-vnext-spec.md) | *What exactly does Player do?* | Player behavior contract. |
| [`PHILOSOPHY.md`](PHILOSOPHY.md) | *Why was this chosen?* | Architectural reasoning. |
| [`COMBINED-PLAN.md`](COMBINED-PLAN.md) | *Why is the library shaped this way?* | Historical Phase 0–F record + library/browse reasoning. **Not live sequencing.** |
| [`CHANGELOG.md`](CHANGELOG.md) | *What shipped, when?* | Shipped behavior. Append-only. |

**Rules:** a new work item goes **here first**, then its detail goes in the right spec — never the
reverse. **Do not create a fourth planning doc.** If this file and a design doc disagree on *scope
or order*, this file wins; on *behavior*, the design doc wins.

## Status legend

✅ Built · 🔨 Built, unverified · 📐 Decided, unbuilt · ❓ Open decision · 💤 Parked

## Ownership tags

- **[DELEGATE: Sonnet/Terra]** — bounded and independently executable: pure logic + tests, isolated
  refactors, static diff audits, doc extraction, low-risk navigation/menu wiring, scoped reviews.
  Each one below states its inputs, files, and acceptance criteria.
- **[DELEGATE: DeepSeek V4 Pro]** — self-contained implementation or investigation with explicit
  invariants and a small blast radius. Good fits are pure matcher logic, a static behavior audit,
  and a narrowly scoped guard. It must not make product decisions, change persisted formats or
  source contracts, or claim render/hardware evidence.
- **[COORDINATOR: Claude]** — cross-cutting architecture, merge/conflict resolution,
  security/privacy review, final integration, commit planning.
- **[HARDWARE]** — needs a real Xbox, a controller, a TV, or ears.
- **[BLOCKED/EXTERNAL]** — waiting on Noah's decision, his server, or his library.

---

## ▶ W1: a Windows/PC release

**Set by Noah 2026-08-17**, immediately after 0.7.0 Alpha went public on GitHub and the Store
package was handed to him: *"refocus on maybe building a release for windows too."*

**Channel 2 (sideloadable MSIX on GitHub Releases) is ✅ BUILT AND PUBLISHED, 2026-08-17.** Noah's
own framing going in was that some of his friends dislike the Store from its early-Windows-8
reputation, so this is deliberately in addition to the Store, not instead of it:

- Release x64, `SideloadOnly`, `.NET Native` AOT confirmed (`Processing application code` /
  `Generating native code` both present in the build log).
- Signed with a self-signed cert whose `Subject` exactly matches the manifest's
  `Identity/Publisher` (`CN=41F9992B-D619-4259-ABDD-EEA1ECB5A132`) — required for the MSIX to
  install at all; `signtool verify` confirms a valid signature chain (untrusted root is expected
  for a self-signed cert on a machine that hasn't installed it yet).
- Shipped as Microsoft's own standard `Add-AppDevPackage.ps1` sideload flow plus its
  `Dependencies/` folder (x86/x64/arm64 `.NET Native`+ VCLibs runtime appx, for a PC that doesn't
  already have them) — not a hand-rolled installer.
- Published: **https://github.com/TheTriviali/lanternfish/releases/tag/v0.7.0.0** (pre-release,
  tagged on `main` at `27c43d5`). Release notes carry a one-line power-user TL;DR
  (extract → right-click `Add-AppDevPackage.ps1` → Run with PowerShell) plus a pointer to the
  zip's `README.txt` for the fuller walkthrough, cert-trust explanation, and the cert's SHA1
  fingerprint for anyone who wants to verify before trusting it.
- ⚠ **Install-flow verification is not independently confirmed by any session.** Noah asked to
  publish after seeing the zip; no session has itself run `Add-AppDevPackage.ps1` end-to-end on a
  clean machine (Claude deliberately didn't — installing a cert into the trust store is a
  system-security change). Treat a real install as owed if anything about it is ever in question.

**Still open:**
1. **Store, PC-visible** — Noah also intends to pursue this in parallel ("I think I might put it
   on MS store too"). Whether the *existing* submission already allows PC, or needs a fresh
   submission step, is unchecked — needs Partner Center, which no session has account access to.
   Ask Noah to check the device-family targeting on the current submission.
2. **`VisualizerDesktop` bundling** — untouched by this release; it did not ship in the sideload
   zip and remains a separate, not-yet-built artifact aimed at scene authors/contributors (see
   `CLAUDE.md`'s Visualizer scene section).
3. **Keyboard glyphs default-on for PC** — not flipped. `InputGlyphSettings` already supports the
   mode and Settings → Input already exposes it; this release shipped with the existing default
   unchanged.
4. **A real Win32/PC fork** — Noah's own follow-up once this shipped: *"a PC fork would be the
   thing to do in the future to serve PC properly."* Explicitly future work, not scoped here — a
   fork is a different app, not a packaging change, and shouldn't be started as a side effect of
   an adjacent task.

⚠ **Known trap for any further PC work:** confirm `XboxMusicPlayer.csproj.user`'s
`UapAppxPackageBuildMode` before building — it was `SideloadOnly` for this release, but toggles to
`StoreOnly` around Store submissions (as it was earlier on 2026-08-17) and back needs to happen
explicitly before a locally-runnable build.

## ▶ DELEGATE NOW

⚠ **This section is an ordered sequence, not a parallel pool.** Status as of 2026-08-16, reconciled
against HANDOFF's checkpoints: **R1–R7 are all built** (R1/R2/R6 verified per their rows; R3/R4/R5/R7
are build-clean only, unverified lists in their own rows). **Nothing is queued in this section right
now** — W1 above is the active item.

**Sequence set by Noah 2026-08-16**, after his own F5 pass on the Artist page: *"lets address the
background, then work e2 and some more pending work, then we can work on adding a scraper."* All
three blocks (background, E2/pending work, the scraper/R5) are now done.

`glm-work.md` held R1–R5's implementation packets (files, entry points, acceptance criteria,
per-task "do not" lists) and was deleted 2026-08-16 once R5, its last packet, shipped — its own
header said to. That detail now lives only in git history (`glm-work.md` at or before this commit)
and in each row's own summary below plus the matching CHANGELOG entry.

| # | Item | Owner | State |
|---|---|---|---|
| **R1** | ~~Artist page ambient background~~ ✅ **shipped 2026-08-16** — ambient bed on ArtistPage, render-verified on a non-16:9 dev-box window. Detail in [`CHANGELOG.md`](CHANGELOG.md). | — | ✅ done |
| **R2** | ~~E2 — All Songs~~ **✅ shipped 2026-08-16.** Answer: **All Songs is a `MusicLibrary` browse-layer projection, not an `IMusicSource` feature** — capability-gating it would leave Subsonic users' tab empty, which is not an honest degradation. Built: `ISongEnumerationSource` + the MediaBrowser and `LocalFileSource` fast-path implementations; `MusicLibrary.GetSongsAsync` (the correctness path — walks the merged album index, cached/invalidated from `ApplyMerged`); the Songs subcategory UI under Browse (tab, jump-bar, context menu); then a render-feedback round added incremental toast-style loading and LT/RT subcategory cycling. Detail in CHANGELOG's "R2's remainder" and "first real render/hardware feedback" entries. ⚠ **Deliberately still unwired:** `MusicLibrary.GetSongsAsync` never calls `ISongEnumerationSource` — every source, Subsonic included, is served by the album-index walk today. Combining per-source fast-path results into one globally-sorted, cross-source-deduped list is a real design question the packet didn't answer; tracked as a LATER item, not a gap in this row. Real-server correctness/scale verification is tracked as **D9** below, not here. | — | ✅ done |
| **R3** | **Artist identity. ✅ DECIDED and BUILT 2026-08-16.** Answer: new optional **`IArtistInfoSource`**, keyed on the artist's **name** (this app has no artist id, and inventing one would change the persisted index to serve a decorative panel). Implemented for **all three server families** — MediaBrowser via `MusicArtist` items, Subsonic via `search3` → `getArtistInfo2`. `LocalFileSource` deliberately does not implement it. `MusicLibrary.GetArtistInfoAsync` fans in over the artist's own sources in priority order, first useful answer wins, fails soft everywhere. ⚠ **Premise correction that drove this: server artist photos and bios never needed a scraper.** Local/USB is the only true scraper case. | — | 🔨 build-clean |
| **R4** | **Artist page top-right info panel. ✅ BUILT 2026-08-16.** Biography + genres in the previously-empty top-right (collapsed entirely when no source has anything), and a real artist photo layered over the hero album cover when one exists — monogram → cover → photo, last wins. **Unrendered.** | — | 🔨 build-clean |
| **R5** | **Lyrics external fallback (LRCLIB). ✅ BUILT 2026-08-16, build-clean only.** `LrcLibResponseParser` (portable, unit-tested), `LrcLibLyricsProvider` (the only file touching `HttpClient`), `ExternalLyricsSettings` toggle (Settings → Library, default on), `LyricsService.NotifyLyricsSurfaceVisible` as the trigger gate, a one-shot toast on a genuine external hit, privacy-policy disclosure. Absorbs the lyrics slice of the old **Phase K**; local album-identity/art and artist photo/bio-fallback scraping remain unscoped. Detail in CHANGELOG's 2026-08-16 R5 entry. **Unverified**: real LRCLIB network behavior/match quality against Noah's library, the toast's render/timing/focus, and whether the visibility-gated trigger feels prompt on hardware. | — | 🔨 build-clean |

| **R6** | ~~`ArtistAlbumsViewModel.ApplySortMode` calls `Clear()` on a bound `GridView` collection~~ **✅ fixed 2026-08-16.** The comment claiming it "reconciled in place" was false — `Clear()` raises a `Reset`, dropping every container and the gamepad focus riding on one, exactly the "distrust a comment that asserts a rule doesn't apply here" failure. Fixed by calling `AlbumTileReconciler.Reconcile` (the same Remove/Insert/Move algorithm `LibraryViewModel.ReconcileAlbums` uses for `BrowsePage`'s Albums grid — extracted specifically so this page could share it, per that file's own header) instead of `Clear()`+rebuild; the misleading comment is corrected in the same change. A sort-mode switch never changes album membership, only order, so in practice every tile — and its already-loaded art — survives as a `Move`. **Checked `BrowsePage`'s Albums grid per this row's own instruction: already correct** — `LibraryViewModel.OnSortModeChanged` → `Rebuild()` → `ReconcileAlbums`, never `Clear()`. | — | ✅ done |

| **R7** | **Bounded lazy queue preload. ✅ BUILT 2026-08-16, build-clean only.** The `MediaBinder` lead paid off — every entry lands in the queue up front (only `startIndex` resolves eagerly, everything else is a `MediaBinder`-backed item the platform resolves lazily via its own look-ahead), so shuffle/repeat/lockstep/queue-panel all keep describing the real full queue with no app-owned shuffle needed. See CHANGELOG's 2026-08-16 R7 entry for the shape and the one real API surprise (`MediaBindingEventArgs` has no `SetMediaSource`, only `SetStorageFile`/`SetUri`/etc). **Unverified**: gapless, shuffle-beyond-window, tap negotiation, SMTC-while-unresolved, and whether `MediaFailed` fires for a binder item that never got a source — all need ears/controller/real library, itemised in CHANGELOG. Re-opens D1 and part of D2. | — | 🔨 build-clean |

R2, R5, R6 and R7 shipped this session (R5 build-clean only, unverified list above).

---

## ❓ OPEN DECISIONS — Noah only

These block nothing else, but each is a locked convention or a product question that an agent must
not settle on its own.

| # | Question | Why it needs him |
|---|---|---|
| **Q-SHUF** | **"Play next" under shuffle.** Inserting at the next queue *index* is not "next" when shuffle is on, and the two readings give different behavior. Never decided; currently index-based. | Product semantics |
| **Q-SAVE** | **`SourceRegistry` save-failure policy.** Options and costs drafted and coordinator-verified at [`docs/source-registry-save-policy-options.md`](docs/source-registry-save-policy-options.md): retain / non-blocking notice / retry, plus an orthogonal atomic-write fix that removes the torn-write "all sources lost at once" case. Draft recommends **notice + atomic write**. ⚠ Not to be conflated with the personal-data store, whose failure-surfacing policy is already decided and different. | Product call on failure surfacing for source config; the draft's "no behavior changes" holds until he picks |
| **Q-EQTAP** | **Does the visualizer tap before or after EQ?** **Built as POST** (`PlaybackEngine.ApplyAudioEffects` adds EQ then tap), which is what spec §10.1 already specified — not a unilateral settle, but still owed a listen. Reversing it is swapping two adjacent lines. | Audible consequence |
| ~~**Q-ENRICH**~~ | **ANSWERED 2026-08-16** — full text in [`docs/enrichment-and-scrapers.md`](docs/enrichment-and-scrapers.md) §6. (a) **Default on, but just-in-time** — fetch only once a track is actually about to be viewed/heard (e.g. Player opening its lyrics overlay), never a proactive bulk pass. (b) **Server data always wins, and the app must not even call the provider once the source already has it** — stronger than "fill blanks only." (c) **No key-based providers**, and not just for v1 — keyless-only stands until real demand appears; Jellyfin/Emby's native experience stays the best path, external lookup is the local/USB fallback (mention this in the README once README work happens — tracked in the LATER table). **Also decided alongside it**: no manual lyric picker for v1 — silent auto-fetch of the single highest-confidence match plus a toast, not Emby-subtitle-style candidate browsing (the original picker plan is parked, not deleted, in the doc's §3 for if auto-fetch's confidence floor proves too weak on real use). | — |
| ~~**Q-EQVOL**~~ | **ANSWERED and BUILT 2026-08-16** — Noah: *"a master gain on the eq also being available would be fine so i guess theres our answer."* Master volume is now a row inside `EqualizerControl`, and the ribbon's Volume slot became the EQ button; `PlayerTransient.Volume` / `PlayerFocusTarget.Volume` were **deleted**, not orphaned. ⚠ The volume row drives `MediaPlayer.Volume`, **not** a DSP gain in `EqProcessor` — a DSP master gain would either end §15.6's bypass bit-transparency or make volume dead whenever EQ is off, and could not reflect SMTC/system-mixer writes. Hosting is UI; the signal path is unchanged. | — |

---

## ⚠ STANDING VERIFICATION DEBT — outranks new features

Evidence, not features. Nothing below gets pushed back by anything above.

| # | Item | State | Detail |
|---|---|---|---|
| D1 | **Noah's hands-on pass on P3** — queue row menus, Move up/down, Play next, Remove, Clear upcoming, Fine Seek commit/cancel, quick-add tap vs hold. ⚠ The Volume popup is no longer on this list: it was deleted 2026-08-16 (Q-EQVOL) and its slot is the EQ workshop, which owes its own controller pass under A8. **Re-opened by R7** — the queue panel now shows a mix of eagerly- and lazily-resolved rows; confirm it still reads as one real queue, not just its old actions | 🔨 [HARDWARE] | Never exercised; the dev box has no playable library. Eight reasoned bug fixes ride on it unverified. |
| D2 | **Full Player hardware pass** — real Xbox + controller: background audio, suspend/resume, scene failure, crossfade retarget, 128 MB background ceiling, GPU frame budget. **R7 adds**: gapless across a `MediaBinder`-lazy boundary, shuffle reaching tracks beyond the eagerly-resolved start item, Repeat All wrapping the whole queue, and whether `MediaFailed` fires for a lazy item that never got a source (CHANGELOG's 2026-08-16 R7 entry) | 📐 [HARDWARE] | The largest standing risk in the project. [Draft performance PR #3](https://github.com/TheTriviali/lanternfish/pull/3) is an unmerged candidate for this debt: portable tests and headless catalog checks have run; mandatory Windows builds and real-console evidence remain owed. See HANDOFF for the exact verification state. |
| D3 | **Dynamic visualizer trace calibration** | 📐 [HARDWARE] then [DELEGATE] | Thresholds are synthetic, never tuned against captured real playback. `V2`'s debug panel is the instrument that makes this tunable. |
| D4 | **Visualizer quadrant + scene-picker reveal** | 🔨 [HARDWARE] | Both fixed in source, neither re-tested on console. |
| D5 | **Visualizer reacts briefly, then black under live playback** | 🔨 → **improved, per Noah 2026-08-16** | Noah's own prelim F5 testing: background reactivity, the debug panel, and the underlying data are now "working"/"good"/"ok" — a real signal, not a full hardware/render pass, so this is downgraded from open-risk but not marked verified. **The real remaining problem, per Noah, has moved**: correct reactive *data* is no longer the question — how the scenes *interpret* that data into something readable is. See the new item below. |
| D6 | ~~**Quick Connect end to end**~~ | ✅ **Verified 2026-08-16 (Noah)** | Noah: *"Quick connect can be recorded as tested working."* The second page, its 5-minute poll, and the resulting connect all ran for real against a real server. Moved out of standing debt; see CHANGELOG's 2026-08-16 render-feedback entry. Not claimed as a real-Xbox/console pass — this project's build-clean/render-verified/hardware-verified labels stay distinct (CLAUDE.md), and Noah's report doesn't say which environment this ran on. |
| D7 | **Emby against a real server** | 🔨 [BLOCKED/EXTERNAL] | Subclass of a twice-proven base with two isolated divergence points (`/emby` prefix, `UseUserIdAsQueryParam`). Low risk, just needs a server. |
| D8 | **Phase I ten-foot legibility** — four questions never measured at real viewing distance: caption/subtitle sizes, focus-ring contrast, dim-state readability, and hint-bar glyph size | 📐 [HARDWARE] | Needs any TV session; G1's glyph work added new artwork that inherits these questions. |
| D9 | **R2/All Songs correctness and scale** — never run against a real Subsonic/Navidrome server (the whole point of R2's design, per `ISongEnumerationSource`'s own header); the fallback resolves every album's tracks on first build after an invalidation, unmeasured against more than a handful of albums (`docs/large-library-scalability-investigation.md`'s "still genuinely unsolved" section applies directly); the Songs row's Menu context-menu actions (Play next/Add to queue/Like/Add to playlist/Go to album/Go to artist/Track information) have never been pressed on hardware, only reasoned as reusing Liked Songs/Search's existing handlers. | 📐 [HARDWARE] / [BLOCKED/EXTERNAL] | Needs a real Subsonic server and a real controller; everything here is reasoned from the code today. |

### Verification sittings, grouped by what each one NEEDS

Added 2026-08-16 after Noah asked for the backlog "in chunks… we're getting to the point where we
do need to be thorough." The D-table above is *what* is owed; this is *how to actually sit down and
do it* without bouncing between environments. Grouped by setup cost, cheapest first. ⚠ **Each
chunk's items are only worth listing if they are actually built** — the first version of this list
had three items that were unreachable as written (a debug panel whose only stated trigger was in a
later chunk, a Device Portal check filed under a PC sitting, and a blocked Emby row presented as
actionable). Check before adding.

- **Chunk 1 — look only (mouse, no controller).** Songs tab order + the toast/crawl-progress
  collision (force it by opening Songs during a crawl); the feature card's centering; Artist page
  R6 sort combo, R3/R4 panel against a long real biography, artist-photo crop; Track Info centering
  + "Streaming as" (⚠ the interesting case is a **Jellyfin Opus** track — anything else honestly
  reads "direct"); G1 glyphs in the wizards and Settings → Input; the V2 debug panel (⚠ reachable
  **without a controller** via Settings → Visualizer → "Show visualizer debug panel", then go to
  Player — it renders there). ⚠ **Do one pass in a deliberately non-16:9 window** (e.g. 900×900):
  a near-16:9 window has ~5 px of letterbox and the overscale-bleed bug class is invisible in it.
  ⚠ Traps that are *correct behavior*, not bugs: the R3/R4 panel collapses entirely when no source
  has anything, so a local-only artist showing no panel is right.
- **Chunk 2 — controller, still on the dev box.** ⚠ Prereq: **something actually playing**, or half
  of these are no-ops. R6's sort-focus fix; Browse LT/RT cycling + the LT hint; the now-playing
  highlight (⚠ deliberately **not** wired for Liked Songs/Playlists — absence there is expected);
  Home's RT badge; Player's X/Y/RT focus-then-activate incl. directional arrival, X hold, the
  album-art/metadata focus rings, Track Info scrolling, single-RT cold-entry pause; the EQ band
  strip **in both hosts**; D1's queue-row actions. V2a's `LS,RS,LS,RS` is **Player-only,
  controller-only, no keyboard alias**, and ⚠ it *toggles* the same preference the Settings switch
  sets — so it will turn the panel **off** if Chunk 1 already turned it on.
- **Chunk 3 — ears.** A8's preset curves/`DefaultQ`/night-mode constants/headroom feel; D5's
  sustained reactivity across track and page changes.
- **Chunk 4 — real server swap-in.** D9 in full (needs **Subsonic/Navidrome**, not Jellyfin); the
  Songs row Menu actions; R3/R4's two live parse paths. ⚠ **D7 (Emby) is NOT in this chunk** — it
  is `[BLOCKED/EXTERNAL]` until a server exists.
- **Chunk 5 — real Xbox.** Everything below, plus **Device Portal memory while background-playing a
  WAV/hi-res file with EQ on** (Device Portal is the console's `:11443` service — it is not a PC
  check and does not belong in Chunk 3). ⚠ Deploy discipline: **Build → Deploy Solution**, not F5,
  and confirm `PackageFullName` before testing behavior.

The Chunk 5 detail, written so the pass is a checklist rather than a re-derivation:

- **N7/P3.6** — X/Y/RT focus-then-activate including directional arrival; X hold → Visualizer
  Config with no leaked release tap; album art → Album; metadata block → Track Info; Go to artist
  including its refusal message; Track Info's facts scrolling on a D-pad; the focus ring on album
  art and the metadata block (this is the P3.6 item most likely to look wrong).
- **G1** — wizard-state glyph capture, Settings → Input interaction, `Ctrl+Shift+K`/`X` standing
  down inside text fields and modals, ten-foot legibility of the new glyphs.
- **V2/V2a** — the debug panel has **never been rendered**; `LS, RS, LS, RS` within three seconds.
- **N6 Home dock** — the Figma dock's render, and every dock action's focus routing. Since
  extended (2026-08-15, Noah's first-render feedback, still build-clean only): the fourth
  **Player** top-nav tab and its width at 4 tabs; Home's new RT/X/Y/LT shortcuts (jump-or-activate
  onto Play/Now-Playing/Visualizer, straight jump to Settings) under a real controller; the
  shelf-default rework (Recently played's 3-tile floor, up to two shelves auto-promoted as
  filler) against a real library, since the dev box used that session had no configured source.
- **A8 (EQ)** — the biggest new block, and partly a *listening* session rather than a looking one:
  Settings → Audio compact and expanded renders; the fifteen-slider band strip under a real
  controller; preset curves / Q / night-mode knee by ear; two custom effects coexisting in one
  chain; bypass bit-transparency; the 8ch/192 kHz worst case under a foreground game; and Noah's own
  ask — **background-play a WAV with EQ on and watch Device Portal memory**. HANDOFF's banner has
  the itemised version.
- **D1/D4/D5/D6/D7** above, plus H1–H5 below.

---

## ✅ RECENTLY SHIPPED — one line each, detail in CHANGELOG

No narrative here. If you need the reasoning, the CHANGELOG entry has it.

| Item | State | Verification reached |
|---|---|---|
| **A8 / P6 — the EQ workshop** (15 bands, presets, preamp+auto headroom, night mode, mono/balance) and `ApplyAudioEffects` chain ownership (2026-08-16) | 🔨 | build-clean + 184 Player Logic tests; **unrendered, uncontrollered, unlistened, no hardware**. See A8 below and HANDOFF's banner |
| **Track Info art + "Streaming as" fact + View→Player jump; Player single-RT-press pause** (2026-08-16) | 🔨 | build-clean + Personal/Player Logic tests green; art display and first centering pass render-confirmed by Noah directly, the rest (second centering pass, streaming-format fact, View jump, Player's new default focus) unrendered. See HANDOFF's latest checkpoint |
| **N7 / P3.6** — shortcut re-press, focusable album art + metadata, Go to artist, reusable Track Info destination | 🔨 | build-clean; render + controller owed |
| **Launch-refresh freshness** — 30-minute stale-aware reconnect at launch | 🔨 | build-clean; fresh cache skips a crawl; stale/uncached sources refresh; manual Settings refresh stays forced |
| **N6 Home player dock** (Figma replacement; Recents retired before implementation) + Player top-nav tab, Home RT/X/Y/LT shortcuts, shelf-default/filler rework | 🔨 | build-clean; render + controller owed (see hardware bundle below) |
| **G1** — switchable Xbox/Keyboard glyphs, Settings → Input, `Ctrl+Shift+K`/`X` | 🔨 | build-clean + Home/Player renders in both modes; wizards, Settings, hardware owed |
| **V2** — visualizer debug panel · **V2a** — `LS,RS,LS,RS` shortcut | 🔨 | build-clean; **never rendered** |
| **D5 fix** — `AudioBuffer.Length` bound + non-finite sample rejection | 🔨 | build-clean; sustained-playback retest owed |
| **A1–A7** — shared track verbs, Album depth, Search ten-foot fixes, Playlist depth, Settings Audio tab, remaining audit passes | 🔨 | build-clean + audited; static render owed |
| **C1–C4** — guarded `async void` in add-source, `ServerProbe` reachability gate, scheme retry, tri-state Quick Connect probe | 🔨 | build-clean; C1's original throw was **never reproduced**, so the crash is survivable and legible, not proven gone |
| **N1 / N1b / N2** — Player spacing, art/track-info centring, the solid three-star wand | ✅ | render-verified |
| **N3 / N4 / N5** — Lyrics as overlay, one docked Queue, Fullscreen replaced by two toggles | 🔨 | normal-state render verified; toggle/focus behavior owed. ⚠ **OLED protection moved with the deletion** — a long-running bare scene is the burn-in case and the ten-minute dimmer now owns it. Confirm it still fires. |
| **P4** — lyric providers, bounded cache, current-track scheduler | 🔨 | build-clean; live-provider verification owed. Emby retrieval stays gated on an official endpoint contract |
| **P5 / H3** — line follow and unsynced scroll inside the overlay | 🔨 | word-level follow is **not** built (cues are parsed and carried, nothing renders them) |
| **H1–H5** — overlay opacity, Jellyfin Now Playing art, lyric follow, source renaming, scene-switch crash bound | 🔨 | all five need Noah. ⚠ **H5 is the one most likely still incomplete**: unbounded concurrent scene loads were definitely a bug and are definitely gone, but no dump or repro was captured. If it still crashes with the switch rate capped at ~3/s, the next suspect is native — `XmpvSetScene` calls `CopyResource` from the flip-model back buffer, and `Present`'s HRESULT (including `DXGI_ERROR_DEVICE_REMOVED`) is discarded by both layers |

---

## NEXT — surfaces that are functional but thin

> *"any other part of the program that's super basic sort of like the album view, we need to have
> on our agenda to make them good and finished"*

Method: [`design/control-surface-audit.md`](design/control-surface-audit.md) — five steps per
surface: name what you wanted while using it, gather precedent from deliberately different scopes,
tier each candidate by data cost, substitute at the tier we can never feed, then place it against
the gamepad's input budget.

Cross-page polish findings from the 2026-08-15 pages audit (hint-bar accuracy, primary-action
hierarchy, bottom-chrome drift) are recorded in
[`docs/ux-audit-pages-2026-08-15.md`](docs/ux-audit-pages-2026-08-15.md) — feed its A–E items into
the per-surface work here rather than re-deriving them.

| Surface | Today | What "finished" still needs |
|---|---|---|
| **Artist** | ✅ **Noah's own F5 pass, 2026-08-16: approved in substance** — *"really liking the Artist page… has the controls we need."* R1's ambient bed shipped, then a real render of R3/R4's bio panel produced a **second feedback round the same day, also build-clean/unrendered**: the bio panel got its own card treatment (wider, vertically centered, matching a new card wrapping the subcategory+grid region); a new **Artist Info** page shows the full biography instead of a `MaxLines`-capped inline snippet; the header's Play button is now **Play All** (Noah chose relabeling over a second "resume" button — see decision log); and **X** now plays the highlighted album (mirroring BrowsePage's Albums grid) instead of the whole artist, freeing default focus to land on Play All instead of the grid. Detail in CHANGELOG's "Artist page: second render-feedback round" entry. Everything from the first round still stands as built: hero art + facts, an Albums/Tracks subcategory split (Tracks lazily aggregates every album via `MusicLibrary.ResolveTracksAsync`, grouped by album, full track context menu), and the same A-Z/Recently-Added sort Browse's Albums grid uses. "Top tracks" and "appears-on" are deliberately not built — no source reports popularity, and appears-on needs a whole-library track scan with no cheap index; true album-type grouping needs a `ReleaseType` field no source reports (an `IMusicSource`-contract question, not a frontend one). See `ArtistAlbumsViewModel`'s own header. |
| **Settings** | Sources, Library, Visualizer, Equalizer, Audio, Input (six categories as of 2026-08-16) | A8 is built and **rendered**. What it still owes is a controller pass and Noah's ears — see A8 |
| **Album · Playlist · Search · Home** | Passed | Nothing committed. Their remaining ideas are the *rejections* below, not backlog |

**Rejections — do not re-propose:**

- **Sorting an album's track list.** An album's order is the album's.
- **Sorting a playlist.** The order is the user's; a sort either destroys it or lies about it.
- **"Similar albums."** Tier 4, no data. The honest substitute is *More by this artist*, which the
  artist route already reaches. ⚠ **Conditionally reopenable by R3/R5, and only then** — Subsonic's
  `getArtistInfo2` returns *similar artists*, and MusicBrainz returns artist relationships. That is
  similar **artists**, not similar albums, and it exists on one source family out of three. Do not
  treat this as reopened until R3 lands and says what every source can actually answer.
  **"Top tracks" stays rejected outright** — no provider in R5's keyless stack reports popularity.
- **Output device, speaker layout, surround format, bitstream passthrough.** The console owns
  these; duplicating them creates a second place to be wrong.
- ~~**A master volume in Settings.**~~ **Retired 2026-08-16** — the justification was that one
  "already exists as a Player transient," and that transient is gone (Q-EQVOL). Master volume now
  lives in the EQ workshop, which Settings hosts, so Settings *does* reach it. Do not add a
  *second*, separate volume control to Settings; that is what stays rejected.
- **A prefetch-amount preference.** Playback resolves the whole queue eagerly, so the setting would
  not change the behavior it claimed to control. Needs a real bounded preload subsystem first — do
  not expose an inactive setting.

**Parked, not rejected:** fuzzy search matching as a fallback when exact matching returns nothing.
Real work, and it makes results feel random when done badly — decide it with Noah, don't ship it
from an unattended run.

**Parked, not rejected (2026-08-16):** Home's ambient background — `AmbientVisualizer`
(`SpectrumVisualizerControl` at 0.34 opacity, layered over `AmbientBed`'s blur) reads as unwanted
motion once real audio is actually flowing behind it; Noah's earlier "I like the blur" pass never
saw it animating. He wants something between the two — heavier blur, an abstract liquid/aero-glass
blend rather than literal bars, still lighter than a full GPU scene — but called the GPU-cost/visual
weight balance "a task in itself," not a quick tweak. Needs his own iteration pass, not a blind
implementation.

---

## A8 — the EQ workshop 🔨 BUILT 2026-08-16, ⏸ [HARDWARE]/ears

**Built, rendered, and complete in scope; nothing has been listened to.** Equalizer (15 bands,
5 presets, one custom curve), preamp with automatic headroom, night mode, mono/balance and
**master volume** all ship, in **both** intended hosts: Settings → Equalizer (its own category)
and the Player ribbon's EQ button, which replaced Volume.
`PlaybackEngine.ApplyAudioEffects()` is the single effect-chain owner.
Detail in [`CHANGELOG.md`](CHANGELOG.md) 2026-08-16; **the owed-verification checklist is in
[`HANDOFF.md`](HANDOFF.md)'s top banner** and is long, because correctness here is audible and 184
passing unit tests say nothing about whether it sounds right.

What is left, in order:

1. **Noah's ears** — preset curves and names, `EqBand.DefaultQ`, night mode's four constants,
   whether automatic headroom feels right. Every one of these is a single named constant.
2. **A controller pass on the band strip.** Fifteen vertical sliders; a focused vertical slider eats
   Up/Down, so the strip exits sideways only. Most likely thing to need redesigning.
3. **Real hardware.** Two custom effects in one `MediaPlayer` chain has never run on an Xbox, and
   the 8ch/192 kHz worst case (~23M filter steps/sec under a foreground game) is the measurement
   spec §10.2 requires before the phase is hardware-verified.
4. ~~**Q-EQVOL, then the Player-ribbon host.**~~ **Both done 2026-08-16.** Note for the controller
   pass: the Player host is the *harder* of the two to get right, and its two render-caught bugs
   (the card overflowing 540 epx, and a translucent surface letting the lit ribbon through fifteen
   band sliders) were both invisible in the Settings host, which had solved them incidentally.
   Assume the same asymmetry for anything else the two hosts share.

⚠ **Do not "finish" this by tuning it from an unattended run.** An agent cannot tell a good filter
from a bad one; that is the whole reason A8 was never delegable, and it did not stop being true
when the code compiled.

**Still not in scope.** Loudness *levelling* remains a separate idea, not part of A8 — the app's
in-house ITU-R BS.1770 meter is what would make it answerable (servers report a track's loudness
and USB files cannot, so we measure live), but none of it is built.

⚠ **True crossfade stays rejected**: one `MediaPlayer` cannot overlap two items, so it means a
second player and a mixer, which breaks the single-tap/SMTC model. The cheap version — fade out,
fade in, no overlap — is a volume ramp and is genuinely easy. Offer that; don't call it crossfade.

The Audio tab's remaining arrow-key awkwardness (the streaming radio group) is still accepted as
temporary; don't spend a separate polish pass on it unless it prevents reaching a choice.

---

## LATER — specified, not scheduled

| Item | Owner | Note |
|---|---|---|
| **Visualizer section/structure detection** (2026-08-16, Noah) | ❓ needs scoping, then [HARDWARE]/ears to tune | Real DSP work, not a quick add: detect song structure (his example — try changing scene every 16-32 bars) and surface it, possibly as roman numerals identifying the detected section. Noah's framing: with reactive data now "working," the actual gap is that scenes are "pretty hard to interpret" — this is aimed at that, not at D3/D5's signal-correctness questions above. Needs a real design pass (what "section" even means without beat-grid/tempo detection existing yet) before any build |
| **Visualizer scene audit** (2026-08-16, Noah) | 🔨 numbered reference built, cull pending | [`docs/visualizer-scene-audit.md`](../docs/visualizer-scene-audit.md) — a stable numbered list of all 74 scenes (app's own catalog order), built instead of literally renaming the `.hlsl` files as first asked: the scene id IS the filename stem and is a **permanent persisted registry key** per the Scenes folder's own `CLAUDE.md`, and a numeric prefix on a `debug-*` file would break the string-prefix check that hides diagnostic scenes from release. Next step is Noah's own pass giving a list of numbers to delete. |
| ~~**E2 — All Songs**~~ | — | **Shipped as R2** (2026-08-16, see DELEGATE NOW table above and CHANGELOG) |
| **Combine per-source All Songs fast paths** | ❓ needs scoping | `ISongEnumerationSource` is built (`LocalFileSource` + the MediaBrowser family) but `MusicLibrary.GetSongsAsync` never calls it — every source, Subsonic included, is still served by walking the album index. Turning the fast path on means deciding how per-source sorted pages combine into one globally-sorted, cross-source-deduped list, which R2's build deliberately left unanswered. See `ISongEnumerationSource`'s own header in `IMusicSource.cs`. Pure optimization, not a correctness gap — see D9 for what's actually unverified today |
| ~~**Phase K**~~ — metadata enrichment | — | **Absorbed into R5** (2026-08-16), which is the same idea with a provider inventory, a privacy/rate-limit constraint list, and Noah's lyrics/USB priorities attached. Detail in [`docs/enrichment-and-scrapers.md`](docs/enrichment-and-scrapers.md) |
| **Scene display names** | [BLOCKED/EXTERNAL] | 74 scenes, all mechanically derived, zero curation. ⚠ Scene ids are **persisted registry keys** and permanent — curate the *display name*, never the id |
| **Browse's `X · Play` hint is not category-gated** (found 2026-08-16 on Noah's render) | [DELEGATE] | `BrowsePage.xaml:486`'s `InputHint Button="X" Label="Play"` is unconditional, but `BrowsePage_KeyDown`'s `GamepadX` case deliberately stopped dispatching on Songs the same day — it marks the key handled and does nothing. So the Songs tab advertises an action that is a no-op. Small; gate the hint on the category the way the other per-category chrome already is. Part of the hint-bar-accuracy family in [`docs/ux-audit-pages-2026-08-15.md`](docs/ux-audit-pages-2026-08-15.md) |
| **Incremental refresh** (fetch-newest-first, stop on a known id) | [DELEGATE] | Every refresh is still a full crawl. Correctness fallback either way; PHILOSOPHY.md §5.5 |
| **"Add to queue" may self-start playback** — unconfirmed | [DELEGATE: DeepSeek V4 Pro] to prove and, if needed, guard | Static trace: `PlaybackEngine`'s `AutoPlay = true` vs. `InsertTracksAsync`'s "does NOT call `Play()`". If an empty queue can open/play from an Add action, add the smallest explicit guard; **never flip `AutoPlay`**, which is load-bearing for the visualizer tap. Report the untestable UWP/runtime portion instead of claiming it exercised |
| **Word-level lyric follow** | [DELEGATE] | Cues are already parsed and carried; nothing renders them. ⚠ Currently **unfed** as well as unrendered — no configured source supplies word cues in practice, so R5's LRCLIB enhanced-LRC path is what would actually give this something to draw |
| **GitHub Windows release / standalone visualizer exe** | 💤 | Speculative, captured in COMBINED-PLAN's future-features section |
| **README: mention Jellyfin/Emby gives the best metadata experience** (decided alongside Q-ENRICH, 2026-08-16) | [DELEGATE], trivial, but only once README work happens | Noah: external providers are "more of a fallback since Jellyfin is gonna provide the best experience." Once the README gets its own real pass, add a line that a connected Jellyfin/Emby server gives the best artist-photo/bio/lyrics experience natively, and external lookup (R5) is the local/USB and gap-filling fallback, not the primary path. No README exists to edit yet as of this entry — don't create one just for this line. |
| ~~**Focus-box parity audit**~~ | — | **Scan complete 2026-08-16.** Project-wide pass across every `.xaml` under `XboxMusicPlayer/` found no new confirmed bugs beyond the pre-existing `BackButton` fix; `HideUiButton` remains flagged-unverified (needs a render, not confirmable from XAML alone). See [`docs/focus-box-parity-audit.md`](docs/focus-box-parity-audit.md)'s findings ledger for the full per-control breakdown. Re-run the method (not the whole doc) whenever new button markup is added — it's a repeatable procedure, not a one-time sweep. |

---

## 💤 Parked, on purpose

- **Karaoke / microphone** — **cut** 2026-08-14, not deferred. A mic experience needs the mic, the
  audio routing, *and* correctly-fetched timed lyric data to all line up. Do not reintroduce
  without re-deciding.
- **V1 — Home/Browse GPU scenes** — **cut** 2026-08-15, not deferred. Full scenes stay exclusive to
  Player; Home and Browse keep `SpectrumVisualizerControl`. Do not split the native renderer into
  app-lifetime device/per-panel pieces or add ambient swap-chain panels without an explicit
  re-decision here.
- **Recents as a fourth tab** — retired before implementation, superseded by the Figma Home dock.
  Three top-level tabs, and Home's LB/RB stay fixed Browse/Search destinations, never a cycle.
- **Shelf auto-sort on Home** — wanted, but reordering under focus is the documented
  focus-destroying bug class. Re-decide as a separate Home data behavior.
- **Viewbox screen-fill slider** — Noah raised and withdrew it himself on performance grounds.
- **Web Lyrics** — the overlay is paint-only with no destination, focus mode, or B behavior. The
  older Web Lyrics proposal needs its own product re-decision, not a hidden P4 exception.
  ⚠ Note `PlayerRightPanel.WebLyrics` **still exists** in the enum — it is the parked fallback, and
  is not the deleted `PlayerRightPanel.Lyrics` panel.

---

## Decision log — answered, do not reopen

- **Q-ARTPLAY (2026-08-16) — does Artist need a "smart resume" Play button alongside Play All?**
  → **No.** Noah's own framing floated it as an open question ("maybe we should have both?");
  asked directly, he picked relabeling the existing button **Play All** over adding a "resume the
  existing queue if there is one" concept, which doesn't exist anywhere else in the app and would
  raise the identical question on Album/Playlist. If a resume concept is ever wanted, decide it
  once, app-wide — not per-page.
- **Q1 (N3) — lyrics vs. track info for the right column.** → **Track info shrinks under the album
  art**, reusing the `TrackInfoCompact` composition the Queue case already uses, so lyrics-on and
  queue-open produce the same left side.
- **Q2 (N4) — how the docked queue "takes precedence".** → **It overlays, and the ribbon stays
  live.** The queue owns D-pad up/down; precedence is visual and list-navigational, not total input
  capture.
- **Q3 — where Recents lived.** → Superseded entirely; there is no Recents tab.
- **Q4 (N5) — art/metadata toggle vs. Fullscreen.** → **Replace Fullscreen**, plus a separate Hide
  UI toggle in a shrunken top-right cluster.
- **Q-X — Search's X binding.** → **X clears a nonempty query and returns focus to the query
  field.** Search's primary object is the query, not a result row; this is its one explicit
  carve-out from the general X = play-now/primary-action convention.
- **Launch-refresh freshness.** → **Use `RefreshStaleAsync` at launch.** `EnsureLoadedAsync`
  restores the disk snapshot and its last-successful-crawl timestamp before reconnect refresh
  starts, so a fresh cache gets the same stale-while-revalidate treatment at launch and foreground
  return. Stale and uncached sources still crawl; Settings' manual source refresh is the explicit
  force-sync route.
- **"Ghost" `(unknown)` rows in All Songs** (2026-08-16) → **keep showing them.** They are real
  items Noah's Jellyfin server reported — `MediaBrowserSourceBase` renders `Name` as the title
  while `AlbumArtist`/`Artists`/`Album` and `RunTimeTicks` are absent, so its own `?? "(unknown)"`
  fallbacks show — most likely loose untagged files the server never identified, and presumably
  playable. Hiding them would make All Songs silently drop real music, which is the same honesty
  argument that made All Songs a `MusicLibrary` projection rather than a capability-gated feature
  (R2). ⚠ They were **not** the cause of the crash or the stall reported alongside them: the crash
  was R7's off-thread `PropertyChanged` bug (fires on any track change) and the stall is R7's
  eager whole-queue resolution. Do not "fix" this by filtering the projection. The real remedy is
  tagging them server-side.
- **Design gates for frontend work** → **off** since 2026-08-09. Build it and show him. The gates
  were not what caught bugs here; renders were.
- **`IMusicSource` is not frozen** (retired 2026-08-08). Add to it when every source can honour the
  member; use a capability interface when they genuinely can't; update CLAUDE.md's table either way.
