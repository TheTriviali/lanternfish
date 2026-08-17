# Phase E1 — Search as a multi-entity surface

**Status: APPROVED 2026-08-08, with one change.** Noah resolved all three open questions in
§9; §7 was **reversed** on his call (recently-played tracks are wanted, complexity accepted)
and is rewritten below. Building against this.
Design gate per CLAUDE.md's working-pattern rule. Noah's call, 2026-08-08: a gate is
warranted because §08 of the Phase G plan scopes E1 as a screen-shape change, not just
"also return songs."

---

## 1. What E1 is answering

Noah's framing, 2026-08-08, which is the requirement this document is built around:

> I want the user to have the search results presented to them multiple ways based on
> their intent rather than offering separate searches for different categories. For
> example the same search query of "Tool" should show an artists section with Tool the
> band, a song "Sharpest Tool" by Sabrina Carpenter, the album "Tool Muziq" by Pastor Troy.

And on ordering:

> if 40 entries match "Tool" as the artist but only 1 match is found in the others, the
> program should show Artists first with its closest match, then based on the retrieval
> data it can show the most likely result up top, or otherwise fall back to a basic layout
> like Songs first, then Artists, then Albums as I feel those are ordered most to least
> common.

So: one query, four sections, order driven by evidence, with a fixed fallback.

## 2. The constraint that shapes everything: three sections are free, one is not

Verified against the code, not assumed:

| Section | Where the data comes from | Latency | Can fail? |
|---|---|---|---|
| **Albums** | `MusicLibrary.Albums`, the crawled in-memory index (this is what `SearchPage.xaml.cs:191` already filters today) | instant | no |
| **Artists** | derived from the same index via `AlbumKey.ForArtist`, exactly as the Artists grid does | instant | no |
| **Playlists** | `PersonalLibraryService`, local | instant | no |
| **Songs** | **network, per source** — new `SearchTracksAsync` | 100ms–seconds | **yes, per source** |

Today's search is a pure local filter, so it is instant, offline-capable, and complete.
E1 is the first time this screen can be slow or partially wrong. Three quarters of it
stays free; the design should not pay network costs on the three that don't need it.

**Consequence:** the app must never issue a network call for albums or artists. Subsonic's
`search3.view` returns all three entity types in one call and we will parse the songs from
it, but the album/artist arrays stay discarded — the local index is more complete than any
server's capped result set, and it costs nothing.

## 3. Section ordering, and why it is computed once

**Score each section** by its single best match, tiered:

1. exact (case-insensitive equality with title/name)
2. prefix ("Tool" → "Tool Muziq")
3. word-prefix ("Tool" → "Sharpest Tool You Own")
4. substring anywhere

Section order = descending best tier. **Ties break to the fixed fallback: Songs, Artists,
Albums, Playlists** — Noah's most-to-least-common ordering. Result *count* is deliberately
not the primary key: 40 weak substring hits should not outrank one exact match, and the
"Tool" example only works if quality leads. Count is the second tiebreak within a tier.

### The stability rule (this is the load-bearing part)

Section order depends on song results, which arrive over the network, from several sources,
at different times. Ranking naively means the section the user is reaching for **moves under
their thumb** a second after it appears. That is the failure this rule exists to prevent.

**Proposal: render nothing until the first ranking is computable.**

- Debounce keystrokes 350ms.
- Fire all source track searches in parallel; local sections resolve immediately.
- Wait for all sources to answer **or 800ms, whichever is first**.
- Compute the ranking **once**, render the whole page in one shot.
- After first render, late results **append inside their existing section only**. Section
  order never changes again for this query. A new keystroke is a new query and a new cycle.

**Approved 2026-08-08, conditional on the wait feeling smooth.** Noah's question was how often
it actually happens. Precise answer: **every search waits for its slowest source; 800ms is the
ceiling, not the typical.** Local-only is ~0ms; a LAN server is 50–200ms and imperceptible;
remote servers over the internet are unknown for this project — the only measured latency is
3.2s per 200-album page against dember, a far larger response than a 25-row search, but enough
to say round trips there are not free.

**So it gets measured, not guessed.** Per-source search latency is logged on every query, so
the first run against real servers answers this with numbers. If a source proves to sit at the
ceiling routinely, the fix is to drop *that* source from the initial ranking and let it append
late — not to lengthen the wait.

**Smoothing (required, not optional — this is the condition of approval):**

- Previous query's results stay visible and **dimmed** during the wait; the page never blanks.
- **No spinner below 250ms.** A spinner that appears and vanishes inside a quarter second
  reads as a glitch, not as progress. Past 250ms it fades in.
- Crossfade into the new layout rather than a hard swap.

Nothing is lost to the cap: a source answering after the gate still appends inside its own
section. It arrives late without moving the layout, which is the whole point.

**Alternative considered and rejected:** render local sections immediately, drop songs in
when they land. Rejected because Songs is the highest-priority section in the fallback
order, so it would be the one arriving late and shoving everything down.

### Top result

If the best match across all sections is **exact** *and* **unique** (exactly one item at
that tier, in exactly one section), promote it to a single hero row above the sections.
Otherwise no hero at all. "Tool" → the artist Tool is an exact unique match → hero.
Deliberately conservative: a low-confidence hero is worse than none, because it teaches the
user to distrust the top of the page.

## 4. Layout

Working within Phase G's constraints, which this page already carries and must not drop:
`TopNavControl` at `48,24,48,0`, `StatusRowControl` at `48,62,48,0`, query box at y 90,
content starts at **y 150**. Content region is therefore 864 wide × ~300 tall (to y 450,
above the mini-player strip and hint bar).

**Mixed treatments, by entity shape:**

- **Songs → vertical rows.** A song is identified by title + artist + album, which is text,
  which wants a row. Reuses the existing `PersonalTrackRow` template from Liked Songs /
  PlaylistPage — same row language, not a new one. **3 rows shown.**
- **Artists / Albums / Playlists → horizontal shelves.** Reuses `Controls/ShelfControl.xaml`
  and its 96px-art / 127-tall tile, i.e. Home's shelf language verbatim.

Vertical budget:

```
songs block  = 15 label + 5 + (3 x 32 rows)  = 116
shelf block  = 15 label + 5 + 127 + 16       = 163   (Home's existing math)
                                       total = 279   of 300 available
```

So **the top two sections are fully visible without scrolling**, whichever two rank highest,
and the remaining sections scroll. That is the honest ceiling on a 540-tall canvas; it is
not a compromise that more clever layout would fix.

**Per-section overflow (§08):** each section header carries a right-aligned `See all (N)`
when truncated. A-press opens that section's full results as a dedicated view. Sections
fetch 25 items; "see all" shows those 25, it does not re-query.

## 5. Focus model

Ordinary XYFocus geometry, no focus engagement, consistent with every other page:

- D-pad **down** from the query box enters the first section.
- Inside Songs, up/down moves between rows; down from the last row continues to the next
  section. Inside a shelf, left/right moves between tiles; down leaves to the next section.
- The whole section stack lives in one `ScrollViewer`; focus movement scrolls it.
- **B** returns to the query box before it exits the page (one extra press, but "back to
  editing my query" is the overwhelmingly likely intent on a search screen).
- **Y is deliberately still omitted from the hint bar** on this page only, per §08 — an
  instruction to go where you already are.

## 6. States

| State | Treatment |
|---|---|
| Empty query | Today's centered prompt, unchanged |
| Searching | Centered spinner in the content region, up to the 800ms gate |
| No results anywhere | Centered "No results for '<query>'" |
| A section is empty | Section omitted entirely — never an empty labelled shelf |
| **One source's song search failed** | Other sources' songs still show; a muted line under the Songs header: "Couldn't search <source name>. (XMP-SRC01)" |
| All song searches failed | Songs section omitted, one muted line with the code |

Per-source failure must never fail the whole search — the local sections are still correct
and useful, and a dead NAS should not blank the page.

**New error code, appended:** `XMP-SRC01` — a source's track search failed. First user of
the reserved `SRC` area. Next free after this: `PER07`, `LIB03`, `SRC02`.

## 7. Playing a search result

Per Phase G §05, Recently-played history is **per container** (album, playlist, artist).
A bare track is not a container.

**REVERSED BY NOAH, 2026-08-08:** *"ideally I want recently played to actually show the most
recently played tracks, even if it adds complexity, we still have wiggle room."*

So track-level history is wanted. ⚠ **The reason it was originally ruled out is a persistence
constraint, not a UX preference, and it survives the reversal** — `RecentEntry.cs`'s own header:

> RECORDED PER CONTAINER, NEVER PER TRACK … `PersonalLibraryStore` rewrites the ENTIRE
> document on every mutation, so hanging this off a per-track playback event would rewrite
> the whole playlists-and-likes file once per song, forever.

Recording tracks into `PersonalLibrary.json` as it stands would rewrite every playlist and
every like once per song played. That is the real cost, and it is not paid by adding a field.

**Plan: a separate store.** Track history goes in its own `RecentTracks.json` with its own
schema version, written independently of the playlists-and-likes document. This:

- decouples a per-song write rate from the file that holds the data users would actually
  mourn losing;
- avoids bumping `PersonalLibrarySerializer.CurrentSchemaVersion` at all, which HANDOFF flags
  as dangerous and which an additive change would otherwise force;
- keeps the blast radius of a corrupt history file to "history is empty", not "playlists gone".

**Open sub-decision: what stops the shelf flooding.** Playing one 12-track album would push 12
track entries and bury everything else. Two candidate rules:

- **(a) Standalone plays only** — a track is recorded when it is played *as a track* (from
  search, or a single-track action), not when it arrives as part of a container. Playing an
  album records the album, as today. Simple, and the play path already knows which it is.
- **(b) Record everything, collapse on display** — every track is recorded, but the shelf
  collapses consecutive entries from the same album into one tile.

**Recommendation: (a).** It preserves what the shelf is for — resuming a listening intent —
and (b) reintroduces the flooding at the data layer where it costs writes rather than pixels.

**SCOPE: this is not E1.** The Search screen ships without it; a search play records nothing
until this lands. It is a small, well-bounded follow-on immediately after, and deliberately
not smuggled into a phase whose exit condition is "find and play a song by title."

## 8. Interface change

Exactly one new member on `IMusicSource`:

```csharp
Task<IReadOnlyList<Track>> SearchTracksAsync(string query, CancellationToken ct = default);
```

Signature mirrors `SearchAlbumsAsync` deliberately — no limit parameter, sources cap
internally at 25, same as albums do today.

**No `SearchArtistsAsync`, no `SearchPlaylistsAsync`** — §2 explains why those never hit
the network. The interface grows by one method, not four.

This breaks the Phase 6.5 item-13 lock on `IMusicSource`. Noah approved adding the member
rather than a second capability interface (the `IVolumeAwareSource` pattern), on the grounds
that all three sources can do it, so an "optional" capability everyone implements is ceremony
with no payoff. **CLAUDE.md's locked-decisions table is updated in the same commit** so the
doc and the code don't silently disagree.

Per-source implementation, verified by reading each file:

- **Subsonic** (`SubsonicSource.cs:191`) — `search3.view` is already being called with
  `songCount=0`. Raise it to 25, parse the `song` array through the **existing `MapSong`**
  used by `GetAlbumTracksAsync`. No new parsing code.
- **Jellyfin/Emby** (`MediaBrowserSourceBase.cs:130`) — the existing Items query with
  `IncludeItemTypes=Audio` + `SearchTerm`, parsed through the **existing `MapTrack`**.
- **Local** (`LocalFileSource.cs:195`) — filter the in-memory index one level down from the
  album filter it already does.

## 9. Open questions — ALL RESOLVED 2026-08-08

1. **§7 — recently-played tracks.** ✅ **Noah wants them, complexity accepted.** Recommendation
   was reversed. See §7 for the persistence constraint that survives the reversal and the
   separate-store plan. **Not E1 scope** — it follows immediately after.
2. **§3 — the 800ms gate.** ✅ Approved, *conditional on the wait being smooth*. Smoothing
   requirements and the latency-measurement plan are now part of §3.
3. **§4 — `See all`.** ✅ Expanded in place. No new `Frame` destination; B collapses it.

**One sub-decision still open** (§7): whether track history records standalone plays only, or
records everything and collapses on display. Recommendation is standalone-only. Proceeding on
that unless Noah says otherwise — it is cheap to change before the store is written.
