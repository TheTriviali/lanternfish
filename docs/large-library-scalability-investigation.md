# Large-library scalability investigation (2026-08-07) — CONFIRMED FIXED

> Extracted from HANDOFF.md 2026-08-08 during a doc-sprawl cleanup pass — this is now a
> **closed, confirmed investigation**, not live status. HANDOFF.md carries only a short
> summary and a pointer here. Kept in full because the reasoning (the wrong turns
> especially) is worth not re-deriving if a similar memory/freeze symptom shows up again.

## Bottom line

**Peak working set ~100MB** against the real 4,288-album `watch.dember.net` Emby
instance, down from a previously-measured 819–935MB peak — confirmed by Noah, on
hardware, not inferred. Target is **200,000 songs (~20,000 albums)**, and the fix scales
with what's on screen, not library size, so this should hold at target too (not yet
tested at that scale — dember is ~4,288 albums, ~5x below target).

## Three root causes found and fixed

All three defects made peak cost a function of *library size* rather than *what is on
screen*.

1. **Art loaded per album, not per visible tile.** `AlbumTileViewModel`'s constructor
   fired `LoadArtAsync`, and `ReconcileAlbums` builds one wrapper per album in the whole
   library. 20,000 albums ⇒ 20,000 downloads and up to 20,000 decoded 300px bitmaps ≈
   **7 GB**. Virtualization never helped — it bounds *containers*; nothing bounded
   view-models. Now driven by `ContainerContentChanging` (`EnsureArtLoaded` /
   `ReleaseArt`), with a generation counter so a load completing after its tile was
   recycled can't assign onto it. This is also what finally gives `ArtCache`'s memory cap
   real authority.
2. **`LibraryViewModel` rebuilt once per `CollectionChanged` event.** `ApplyMerged` emits
   one event per inserted row, so a 200-album page triggered ~200 full re-sorts and ~200
   full reconciliations per second on the UI thread. Now coalesced through a posted
   dispatcher callback into one rebuild per batch.
3. **`ReconcileAlbums` was unconditionally O(n²), twice** — `ContainsId` walked the target
   list per existing row, and the placement probe scanned to the end to conclude "absent"
   for every new album (during a crawl, that's every album on the page). Both are hash-set
   lookups now; the linear probe survives only for genuinely reordered rows. `ApplyMerged`
   had the same absent-row scan and got the same fix.

Together, at 4,288 albums a published page goes from ~200 rebuilds × ~18M string
comparisons to **one rebuild at ~4k**. That combination — not slow I/O — is what "sat at
0 albums, then the whole program locked up" actually was for a friend's massive library.
Note the freeze and the memory spike had *different* causes (#2/#3 and #1 respectively),
which is why fixing either alone would have looked like a partial win and invited a wrong
conclusion.

## The central deduction (why it couldn't be the album data)

Peaks are peak-then-recover, not a leak — but on Xbox's ~1 GB ceiling a spike is fatal
regardless: you're terminated, not throttled.

**The album data cannot be the memory.** Persisted index: 1,379.6 KB for 4,288 albums
(~330 bytes/album). So the whole in-memory index is ~2–6 MB — `PublishPageAsync`'s union
allocation, the triple-hold at final publish, and `CrawlSourceAsync`'s accumulator are all
rounding error against 900 MB.

It had to be decoded bitmaps / XAML containers / composition surfaces. One 300×300 BGRA
bitmap is 360 KB; a thousand is 360 MB — right order of magnitude. The structural defect:
`ArtCache`'s 24 MB cap bounded only *its own dictionary*. Eviction dropped ArtCache's
reference, but a `BitmapImage` still assigned to a live `Image` element stayed alive.
ArtCache had no visibility into or control over the number that actually set the ceiling
— fixed by cause #1 above.

## Measurements (all real — carry these forward)

- One albums page (200 items, 147 KB): 3.2s curl, 4.1s PowerShell. Auth ~0.5s.
- Crawl is 23 serial round-trips (`PageSize = 200`, terminates on an empty page) ≈ 74s
  minimum of pure server time before any client work.
- Persisted index: 1,379.6 KB for 4,288 albums (~330 bytes/album).
- Working-set peaks across three pre-fix runs: 819 MB, 931 MB, 935 MB, each settling back
  to ~250 MB.
- Disk art cache hit 3,926 files against the 3,000 cap; 1,535 were 0-byte and were
  deleted. Fresh 0-byte files appeared again on the next run (before the `DownloadAsync`
  fix existed).
- Post-fix confirmed run: ~100 MB peak against the same 4,288-album server.

## What's still genuinely unsolved at 200k songs (not started)

- **Crawl duration.** 20,000 albums at `PageSize = 200` is 100 serial round-trips; at
  dember's measured 3.2s/page that's ~5.3 minutes of pure server time per full crawl, and
  every refresh is still a full crawl. This is now the single worst remaining number.
  Fixes, in rough order of value: incremental refresh (fetch-newest-first, stop on a known
  id — needs an `IMusicSource` decision, not a quiet signature edit), a larger `PageSize`
  for backends without Subsonic's 500 clamp, and possibly pipelining a few page requests.
- **Redundant culture-aware sort.** `MusicLibrary.SortForDisplay` sorts with
  `CurrentCultureIgnoreCase` (~286k culture-aware comparisons at 20k albums, per publish),
  and then `LibraryViewModel.Rebuild` re-sorts the same data with `OrdinalIgnoreCase`
  anyway. The first sort is mostly wasted work, and the two collations can disagree on
  accented names, which turns into needless `Move`s. Worth reconciling to one ordering —
  flagged rather than changed, because picking ordinal over culture-aware is a real
  behaviour decision about how non-English artist names sort. **This became a hard
  blocker, not just cleanup, once the Artists/Songs jump-bar design entered scope** — see
  HANDOFF.md's "Next up §0" for why.

## Locked decision that no longer needs raising

CLAUDE.md locks "no SQLite" on .NET Native fragility — sound, keep it. It quietly carried
in "load the whole index into RAM," which is a *different* choice, and at 40k albums the
JSON snapshot would need to be seekable, feeding `ISupportIncrementalLoading`. **This
turned out not to be the wall**: at ~330 bytes/album persisted, 20,000 albums is ~6.6 MB
on disk and roughly 15–25 MB as live objects. Track lists stay lazy per album
(`TrackListCache`), so 200k songs never load at once either. Keep the plain JSON
snapshot; the seekable rewrite would be solving a problem this app doesn't have. Revisit
only if album count (not song count) heads toward six figures.

## Wrong turns from that session — don't repeat them

1. "LibraryIndex isn't persisting" — no, it's in `LocalCache`, not `LocalState`.
2. "Viewbox defeats virtualization" — no, the inner `Grid` is a fixed 960×540, so the
   viewport is bounded.
3. "Art isn't server-downscaled" — no, `maxWidth`/`maxHeight` are always sent.
4. "Emby mints a new DeviceId per launch" — weak. The device list doesn't support it, and
   two of those entries were the session's own curl/PowerShell probes using copied
   `Client`/`Device`/`Version` headers. `DeviceIdProvider` itself reads correctly.
5. "`PublishPageAsync`'s union is the memory" — wrong by two orders of magnitude.

The "app frozen, then floods with queued input, B doesn't work" report **was** real
UI-thread starvation — B dispatches through `SystemNavigationManager` on the UI thread.

## Environment warning (still current advice)

Repeated build→install→launch→kill cycles inflate `RuntimeBroker` (hit 8.8 GB on a
12.7 GB machine once, starving the pagefile until MSBuild and the CLR itself couldn't
start). Restart `RuntimeBroker` periodically (safe — Windows recreates it) and batch
changes to minimize install cycles. Prefer one careful measured run over many quick ones.
