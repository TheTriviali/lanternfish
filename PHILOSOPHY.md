# Philosophy — architecture and UX reasoning

This is the *why* behind this app's architecture and UI. [`CLAUDE.md`](CLAUDE.md) has the
*what* (locked decisions, conventions, environment) for day-to-day orientation; come here
when a decision needs justifying, when touching duplicate culling, caching, the
visualizer, or auth, or when a new UI surface needs to fit the same rules the existing
screens follow. [`CHANGELOG.md`](CHANGELOG.md) has the history of how these decisions got
made and revised, if that ever matters.

---

## 1. The organizing principle: two regimes, not one

Everything below falls out of one observation the architecture has to model explicitly.

This app lives in **two completely different regimes**, and they have almost nothing in
common:

| | Foreground | Background |
|---|---|---|
| Memory ceiling | 1024 MB | **128 MB** |
| What the user is doing | browsing, choosing | playing a game |
| What the app must provide | instant response to a controller | audio + SMTC. **Nothing else.** |
| Library index | the whole point | dead weight |
| Visualizer | the marketing hook | invisible, and stealing frames from a game |

The library index and the visualizer render loop are *pure foreground concerns*. In the
background they are, at best, wasted; at worst they are the thing that gets the app
terminated at the 128 MB ceiling, or that costs the user frames in the game they're
actually playing.

That yields a three-tier model, and a hard rule.

**Tiers:**
1. **Disk** (`LocalCacheFolder`) — survives backgrounding, suspension, termination,
   reboot. This is what "instant" is actually made of.
2. **Memory** — the working index. Foreground only. Droppable at any instant, rebuilt
   from disk in milliseconds.
3. **Network** — *refresh only*. Never on the critical path of a browse.

**The rule: browsing never blocks on the network. Ever.** Not on launch, not on
navigation, not on scroll. The network's only job is to make the cache less stale,
asynchronously, while the user is already looking at data.

Everything that follows is an application of that rule.

---

## 2. UX principles (specific to this app, not generic)

**P1 — Instant browse is a hard requirement, not a nice-to-have.**
Three reasons, in order of force:
- *The premise demands it.* The interaction this app exists for is "I'm in a game, I want
  to change the music." That already costs a Guide press and an app switch. If the app
  then spins, the whole thing loses to picking up your phone. The competitive bar is not
  "better than silence," it's **"faster than reaching for your phone."**
- *Controller navigation multiplies latency.* A mouse user clicks once. A controller user
  presses D-pad fifteen times to cross a grid. Every one of those inputs is an
  opportunity to be swallowed by a fetch, and swallowed inputs on a gamepad read as
  *broken*, not as *slow*.
- *Home servers go down.* Noah runs a homelab. "The miniserver rebooted, so my music
  player is an empty screen" is a real Tuesday, and a cache turns it into a non-event.

**P2 — Staleness is visible; it is never blocking.**
A spinner is permitted in exactly one situation: a source that has *never* been indexed.
Everything else shows cached data immediately with a quiet freshness indicator. No
modal, no toast, no layout shift when fresh data lands.

**P3 — Merged by default; source is a filter, not a mode.** See §3.

**P4 — Duplicates are collapsed, never hidden.** A deduplicated album still knows it came
from three servers, still shows that, still lets you pick, and **fails over between them
at playback time**. See §4.

**P5 — Focus is sacred.** On a 10-foot controller UI, anything that can steal or trap
gamepad focus costs more than it gives. This is the deciding argument for the
mini-player (§7) and against in-app transport controls generally — read that section
before adding a focusable control to any persistent chrome.

**P6 — The visualizer is the product, but only when it's on screen.** Ambient behind
browsing, real on Now Playing, unchrome-d in full screen — and **completely stopped**
the moment the app backgrounds. See §6.

**P7 — Never make the user type on a controller if the server offers any alternative.**
This is the whole argument in §8, and it's worth a lot more than architectural tidiness.

---

## 3. Multi-library: merged by default

The library view is **All Music** by default — every configured source, merged and
deduplicated. This holds for two independent reasons: a per-source-only view would have
meant fanning out live network queries across every server on every screen (unacceptable
under P1) before a persistent index existed, and once each source's albums are sitting
in memory as a list, merging them is a cheap in-memory operation. Independently: cross-
library duplicate culling *requires* a merged view — you cannot deduplicate across two
libraries that are never displayed together.

- ~~**Source is a filter chip row**, not a navigation mode: `All | Miniserver | Subsonic |
  USB`. One button press to isolate a source. Nothing is lost relative to per-source
  browsing; it's strictly a superset.~~ **Superseded 2026-08-07** — the chip row didn't
  earn its header-width cost (it caused two real header-overflow bugs; see CLAUDE.md's
  locked-decisions table) and isolating a single source turned out to be rare enough not
  to need permanent, focus-reachable chrome. Per-source enable/disable and priority order
  now live in Settings only; Library/Artists/My Music always show the merged view. See
  [`design/ui-plan-artists-songs-jumpbar.html`](design/ui-plan-artists-songs-jumpbar.html)
  §01/07. The rest of this section — merged-by-default, search against the merged index,
  the global Merge duplicates toggle — is unchanged.
- Search runs against the merged index — which is also the only way search can honestly
  answer "do I have this album," since the answer might live on any server.
- A global **Merge duplicates** toggle, default **on**. Off, you see every copy from
  every source. This exists because dedup heuristics *will* be wrong sometimes, and
  there must always be a way to see the unedited truth.

---

## 4. Duplicate culling — the design

Reframe first, because it changes what "correct" means: **this is not duplicate
removal, it's edition consolidation with failover.** The same album on three servers is
not clutter to be thrown away — it's *redundancy*, and the right product behavior is to
show one tile, play the best copy, and silently fall back to another server when one is
down. That reframe turns a tidiness feature into the app's best reliability feature.

### 4.1 Matching keys

Three levels, each built from the one above:

```
artistKey = norm(artist)
albumKey  = norm(artist) + "|" + norm(albumTitle)
trackKey  = albumKey + "|" + norm(trackTitle) + "|" + durationBucket
```

The `|` separator is deliberate and must not be a space: normalization (§4.2) collapses
everything to spaces, so a space-joined key lets content cross field boundaries — artist
`the` + album `beatles abbey road` would collide with artist `the beatles` + album
`abbey road`. `|` survives normalization only because it's inserted *after* it.

### 4.2 Normalization pipeline (order matters)

1. Unicode `FormKD` normalize, strip combining marks → `café` == `cafe`. (`string.Normalize`
   and `CharUnicodeInfo` are both netstandard2.0-safe; smoke-test in Release anyway per
   [`CLAUDE.md`](CLAUDE.md)'s .NET Native traps.)
2. `ToLowerInvariant()`.
3. Strip a leading English article only: `the `, `a `, `an `. **Do not** extend to
   `die `/`les `/`los ` — too many real band names start with those and the
   false-positive cost is high.
4. Strip trailing edition noise from parentheses/brackets **by allowlist**:
   `remaster*`, `* remaster*`, `deluxe*`, `expanded*`, `*anniversary*`, `bonus track*`,
   `* edition`, `explicit`, `clean`, `mono`, `stereo`. **Blanket-stripping all
   parentheticals is wrong** and this is the most likely place to get it wrong: it would
   merge *Sailing (Reprise)* into *Sailing*, and destroy titles like *Untitled (Rise)*.
   Allowlist only, and keep the list in one place so it's editable.
5. Strip featured-artist credits **from track titles only**, and **only inside a
   paren/bracket**: `(feat. …)`, `(ft. …)`, `(featuring …)`. Not bare-word — real titles
   begin with "Featuring".
6. Collapse all non-alphanumerics to single spaces; trim.

### 4.3 The duration guard — the false-positive killer

Two tracks merge **only if their durations are within ±3 seconds**, or one reports
zero/unknown.

This one cheap check is what stops:
- a live version merging with the studio version,
- a radio edit merging with the album version,
- a 7" merging with the 12" mix,

while still tolerating the ~1s encoder-padding drift between two rips of the same
master. Duration is available and reliable from all three backends (Subsonic whole
seconds, Jellyfin `RunTimeTicks`, local `MusicProperties.Duration`).

### 4.4 Which copy wins — deterministic ranking

Evaluated in order; **must terminate**, so the last rule is a total order:

0. **Reachability gate.** A copy on an unplugged volume or an unreachable server is
   excluded from ranking entirely — not ranked-lower, *excluded*. See §4.6 for how this
   is answered without I/O.
1. **Lossless beats lossy.** `Flac | Alac | Wav` over everything else. The rule that
   does most of the work.
2. **Higher bit depth, then higher sample rate.**
3. **Higher bitrate**, falling back to larger `SizeBytes` as a proxy within a format.
4. **Source priority order** — an explicit, reorderable list in settings, **defaulting
   to local first**. Total order over sources, so every tie terminates here.

**Rules 2 and 3 skip on unknown, they do not lose on unknown.** If either side reports
`null`, the rule yields to the next one rather than ranking the unknown side lower. This
is not a detail — see §4.5 for why getting it backwards silently inverts the whole
feature.

**Local files rank first by default.** The audience for a FLAC-streaming Xbox
visualizer app is not people with 128kbps car-ripped MP3s — **assume the user knows
what they procured.** And local has a property no server can match — **zero network,
zero buffering, works when everything else is down.**

Note this is a *default ordering of the priority list*, not a special case in the
algorithm. Quality rules 1–3 still decide when they can measure a difference; local wins
whenever quality is equal or unmeasurable. A 192kbps MP3 on USB still loses to a FLAC on
Jellyfin, which is correct.

### 4.5 The local-metadata gap that inverts rules 2–3

`LocalFileSource.BuildTrack` populates **none** of `BitDepth`, `SampleRate`, or
`SizeBytes` from `MusicProperties` alone — the Windows property system has them, but
`MusicProperties` doesn't surface them. Jellyfin populates all three via
`MediaSources`/`MediaStreams`.

So under a naive "known value beats unknown" reading of rules 2–3, **every local file
would lose to every Jellyfin file, always** — the exact inversion of the intent above,
and it would be invisible in testing because it produces plausible-looking results. Two
things fix it, both load-bearing:

1. **Skip-on-unknown, per §4.4.** Structural, and it protects against every *other*
   metadata gap too — including legacy Subsonic, which reports neither field at all.
2. **Populate local metadata properly** via one
   `file.Properties.RetrievePropertiesAsync(new[] { ... })` call:

   | Property key | maps to |
   |---|---|
   | `System.Audio.SampleSize` | `Track.BitDepth` |
   | `System.Audio.SampleRate` | `Track.SampleRate` |
   | `System.Audio.EncodingBitrate` | bitrate (rule 3) |
   | `System.Size` | `Track.SizeBytes` |

   That's a third await per file in `LocalFileSource.BuildIndexAsync`, alongside
   `GetFileAsync` + `GetMusicPropertiesAsync` — acceptable because the local index lives
   in the persisted album snapshot (§5) and pays this cost once ever, not once per
   launch.

### 4.6 Is the USB actually plugged in? — answering it without I/O

Rule 0 above is worthless if answering it costs a thousand awaits.

**The reframe that makes it cheap: don't ask "is this file present," ask "is its
*volume* present."** A thousand tracks live on one or two volumes. That's one probe, not
a thousand.

- **Browsing never asks at all.** Local albums render from the snapshot
  unconditionally. If the drive is unplugged the tile is still there — that's correct,
  it's still your library, and it's how you discover you forgot to plug the drive in.
- **Ranking asks a `HashSet` lookup.** Zero I/O.
- **Playback is the real safety net.** `GetFileAsync` throws → fail over to the
  next-ranked source (§4.7's failover). Any staleness in the probe is caught here.

Mechanism: the snapshot stores each local track's `Path`; group by path root to get the
distinct volume set (typically one entry); probe **one** representative file per volume
with `GetFileAsync`; cache the result in `HashSet<string> _availableVolumes`; re-probe
on `LeavingBackground` (already hooked for the memory index anyway — §6.1), which
covers "the drive was plugged in while a game was running" for free.

**Deliberately no `DeviceWatcher`.** It would give push-based arrival/removal events, but
Xbox's external-storage model may not behave identically to PC's — that needs real-hardware
verification before it's worth adding. The probe-plus-`LeavingBackground` design needs no
watcher and is correct on its own; a watcher on top, if console verification ever shows it
works, would be a pure optimization.

⚠️ **The "no new manifest capability" half of this section is RETIRED (2026-08-08).** It
argued for a minimal capability posture; the first real Xbox run priced that posture and it
turned out to cost the feature. `FileOpenPicker` opened on an empty **Recent** with a
collapsed rail, and `PickerLocationId` has **no removable-devices value** — so there is no
code that can aim the picker at a plugged-in drive. The app now declares `removableStorage`
**plus** the file-type associations that scope it (the capability does nothing alone —
`KnownFolders.RemovableDevices` throws access-denied without at least one FTA), and
`LocalFileSource` walks the drive directly on every index build. Access is filtered to the
declared extensions, which is the whole reason this stays clear of Store Policy 10.13.4 —
`broadFileSystemAccess` is still rejected and that decision is unchanged.

Two consequences worth carrying forward:

- **Auto-discovered files are identified by PATH, not by a `FutureAccessList` token.** That
  list caps around 1000 entries — roughly 70 albums — which a real music drive exceeds
  immediately. `Core/LocalFileRef.cs` carries both forms; its encoding is append-only so
  every pre-2026-08-08 persisted track id still reads as a token.
- **"Is the USB plugged in" now has a second, cheaper answer for onboarding**: a probe that
  stops at the first audio file. Launch uses that to configure a local source with no user
  action at all, which is the friction this section's mechanism was never able to remove.

### 4.7 Non-negotiables

- **Merged entities keep their provenance.** A merged `Album` carries `Sources[]`. The
  grid tile shows a small "N sources" affordance; the detail page lets you choose the
  copy.
- **Playback fails over.** If the chosen copy fails to resolve or fails to start,
  transparently try the next-ranked source before surfacing an error. *This is the
  feature.* Server reboots mid-album, music keeps playing. (Album-level failover is
  built; track-level failover through `TrackListCache`'s ranked candidates is not yet
  wired into `PlaybackEngine` — see [`HANDOFF.md`](HANDOFF.md).)
- **Granularity: album-level for the grid, track-level lazily inside an opened album.**
  Never a global track-level merge — that would require every track resident, which is
  exactly the cost §5 is structured to avoid.
- **The queue never contains two copies of the same track.**

---

## 5. Caching architecture

### 5.1 Why not SQLite

A driver exists and is the officially documented UWP path
(`SQLitePCLRaw.bundle_winsqlite3` P/Invokes the system `winsqlite3.dll`, ships no native
binary) — "no driver" is not the real reason to avoid it. The real reasons:

1. **It has a documented history of breaking under the .NET Native toolchain
   specifically** — `NUTC303B` internal compiler errors, missing-method-implementation
   failures that appear in Release only, missing-`DllImport`-symbol warnings that become
   runtime throws, version-matching landmines between SQLitePCLRaw and
   `Microsoft.Data.Sqlite`. Precisely the Debug-passes/Release-dies-on-console failure
   shape [`CLAUDE.md`](CLAUDE.md)'s .NET Native section warns about, on a toolchain in
   maintenance mode.
2. **The dataset doesn't need it** — see §5.2, the argument that actually decides it.

### 5.2 The sizing argument — why albums and tracks get different treatment

Just arithmetic:

| | per-record | 5,000 albums / ~60k tracks | 20,000 albums |
|---|---|---|---|
| **Album** record | ~250 B | **~1.5 MB** JSON | ~6 MB JSON |
| **Track** record | ~300 B | **~18 MB** JSON | ~70 MB |

**Albums are one to two orders of magnitude smaller than tracks.** A full album index
for a large homelab library is one and a half megabytes — parsed with
`Utf8JsonReader` over a stream in tens of milliseconds, resident as objects in three or
four. Perfectly comfortable inside the 1024 MB foreground budget, and dropped entirely
on backgrounding.

Track lists are the thing that would justify a database — so **they don't go in the
snapshot at all.** They're cached lazily, one small file per album, written the first
time that album is opened.

**That asymmetry is the whole architecture.** Index albums eagerly, cache tracks lazily,
and the database never becomes necessary — at any library size a human actually owns.

### 5.3 Shape

- **Album index:** one snapshot file per source in `LocalCacheFolder`.
  `Utf8JsonWriter`/`Utf8JsonReader`, hand-rolled, **never `JsonSerializer`**. First field
  is a `schemaVersion` int: bump it and the cache self-invalidates instead of
  crash-looping on a shape change.
- **Track lists:** one file per album, keyed by `(sourceId, albumId)`, in a subfolder.
  Count-based LRU eviction (a few hundred albums is plenty). ~2–10 KB each.
- **Art:** two-tier (memory LRU + disk), disk tier keyed on `(SourceId, itemId, cap)` —
  **never the resolved URI**, which embeds per-session credentials (Subsonic's `s=`/`t=`
  salt, MediaBrowser's `api_key`) and would never hit across launches. Count-based LRU
  on the disk tier.
- **Source configuration** — which servers exist, their URLs, priority order, the merge
  toggle — lives in `LocalFolder`/`LocalSettings`, **not `LocalCacheFolder`.** That's
  configuration, not cache; losing it means the user reconfigures every server by hand.
  `LocalCacheFolder` is OS-reclaimable by design, which is correct for everything above
  it and wrong for this. Credentials stay in `PasswordVault`.

### 5.4 Why an aggregate above `IMusicSource`, not a caching decorator

A caching decorator wrapping each `IMusicSource` was considered and rejected, for four
reasons:

1. **The paging contract fights it.** `GetAlbumsAsync(offset, limit)` against
   `SortBy=SortName`. Caching "page 3" is caching a fact that isn't stable — one album
   added on the server shifts every page boundary after it.
2. **Half the interface must never be cached.** `ResolveStreamUriAsync` embeds live
   credentials; `ConnectAsync` is live by definition. A decorator would be a
   pass-through for three of six members.
3. **There's no eventing.** `Task<IReadOnlyList<Album>>` cannot express *"here's stale
   data now, fresher data in two seconds."* Stale-while-revalidate has to **push**, and
   the interface can't carry it. That push *is* the UX win — without it, P1 and P2 are
   unimplementable.
4. **Dedup is inherently cross-source.** A per-source decorator cannot see the other
   sources.

**Instead — `MusicLibrary`, an aggregate that sits *above* `IMusicSource`:**

```
        ┌─────────────────────────────────────────┐
        │  UI                                     │
        └────────────┬───────────────┬────────────┘
                     │ browse        │ transport
        ┌────────────▼────────────┐  │
        │  MusicLibrary           │  │
        │   • source registry     │  │
        │   • persisted index     │  │
        │   • merge + dedup       │  │
        │   • refresh state       │  │
        └────────────┬────────────┘  │
                     │      ┌────────▼─────────┐
                     │      │  PlaybackEngine  │
                     │      └────────┬─────────┘
        ┌────────────▼───────────────▼────────────┐
        │  IMusicSource  (UNCHANGED)               │
        │  Subsonic · Jellyfin · Emby · LocalFile  │
        └───────────────────────────────────────────┘
```

The load-bearing property: **`IMusicSource` does not change by a single line.**
`MusicLibrary` does its full crawl by calling the existing paged `GetAlbumsAsync` in a
loop until it gets an empty page (not a short one — see `MusicLibrary.CrawlSourceAsync`'s
own header for why that distinction matters) — the paged interface is perfectly fine
*for crawling*, it's only bad *for caching*, and the crawl runs in the background where
paging costs nothing.

Clean split: **`MusicLibrary` owns browse and metadata. `PlaybackEngine` owns the queue
and transport.** Both hold the same `IMusicSource` instances, and both live on `App` so
they survive page navigation.

### 5.5 Refresh policy

Explicitly modeled states, because **this is UI surface, not an implementation detail**:

| State | Meaning | UI |
|---|---|---|
| `Empty` | never indexed | the **only** place a spinner is allowed |
| `Ready` | serving cache, no crawl in flight | nothing |
| `Refreshing` | serving cache, crawl running (progressively — a first-ever crawl publishes pages as they arrive rather than all at once) | thin progress line/count; no layout shift |
| `Offline` | cache served, refresh failed | small persistent marker on that source's chip |

**When to refresh:**
- On launch — *after* the UI is up and interactive, never before.
- On explicit user action. A real **Refresh library** button, because homelab users add
  music and want to see it *now* rather than learn the app's TTL.
- On returning to foreground **only if** >30 min since the last successful crawl. Not on
  every transition — on a console you switch in and out of a game constantly.
- **Never** on navigating into a view.

**Incremental refresh** (worth doing, not yet built): both backends can answer "newest
first" — Jellyfin/Emby via `SortBy=DateCreated&SortOrder=Descending`, Subsonic via
`getAlbumList2?type=newest`. Fetch the newest ~100, stop early on the first known id.
That turns the common-case refresh into a single request. This needs its own decision
(a new optional `IMusicSource` member? a capability probe?) since it isn't expressible
through the existing paged interface — **the full crawl stays as the correctness
fallback** and as the explicit-refresh path regardless of whether this ever gets built.

---

## 6. The visualizer's role in navigation

**Three states, deliberately distinct:**

1. **Ambient** — behind browsing. Heavily dimmed, low amplitude, **30 fps by default**
   (a sticky 60 fps toggle exists — see §6.2). Sets mood without competing with focus
   visuals.
2. **Player** — the real thing. 60 fps, full amplitude, metadata, and focusable transport/tool
   controls designed as one controller-first surface.
3. **Full screen** — from Player, a compact transport/visualizer strip that auto-hides or can be
   hidden explicitly. The hidden state is visualizer-only except for a dim, always-discoverable B
   hint; B exits immediately without a reveal-first press. This remains the "put on an album, it's
   a party" mode and the marketing screenshot.

The detailed Player/full-screen behavior is owned by
[`design/player-vnext-spec.md`](design/player-vnext-spec.md). Its single-renderer rule is part of the
architecture: Queue, Lyrics, Web Lyrics, destinations, and scene crossfades never create a second
visualizer renderer or audio-analysis path.

**Full-screen mode has OLED protection**, since it's the mode most likely to sit on
someone's television for four hours: slow global drift (±5 epx, animated over 8s,
re-picked every 45s) plus an auto-dim to 35% opacity after ~10 minutes without input.

### 6.1 The render loop must be stopped explicitly on background

`Loaded`/`Unloaded` alone is not sufficient to stop a visualizer's render loop on
backgrounding — `Unloaded` does not fire when the whole app is backgrounded, only when a
page is actually swapped out by navigation. Relying on the compositor to simply stop
delivering `CompositionTarget.Rendering` to a non-visible window is not a good enough
basis for the one behavior that decides whether this app steals frames from the game
the user is actually playing.

The explicit fix: a static `AppForegroundState` signal, set by `App.xaml.cs`'s
`EnteredBackground`/`LeavingBackground` handlers, which every visualizer instance gates
its `CompositionTarget.Rendering` subscription on independently of its own
`Loaded`/`Unloaded`. `EnteredBackground` also drops the in-memory library index at the
same time. Don't rely on the compositor for either.

Note the risk here is **CPU/GPU contention, not memory** — the FFT is allocation-free.
On a console running a game in the foreground, contention is the more expensive of the
two, and is only truly verifiable on real hardware via the Xbox Device Portal (Phase 8
territory).

### 6.2 The 60 fps ambient toggle — and why "wastes power" is the wrong caveat

The ambient layer only ever runs in the foreground — it sits behind this app's own
browse screens, which means no game is running and nothing is competing for the GPU. So
the honest cost of a 60fps ambient toggle isn't contention (§6.1 forbids that outright
regardless of this toggle) and, on a wall-powered console, it isn't really power either.

**The real cost is fan noise** — a much stronger argument here than "power," because
this is a *music player*. Audible fan ramp during a quiet passage is a direct hit on the
actual product. Settings copy:

> **Smooth background visualizer (60 fps)** — Doubles the rendering rate behind the
> browse screens. Slightly smoother; makes the console work harder and can spin the fans
> up, which you'll hear during quiet passages. 30 fps is recommended for a dimmed
> background layer.

Two hard constraints on the toggle, neither of which is a user-facing preference:

- **It scopes to the ambient layer only.** Now Playing and full-screen are already 60
  fps and are unaffected by it.
- **It can never enable rendering while backgrounded.** §6.1 is an invariant, not a
  setting. No toggle may reach it.

**Sticky, not session-scoped** — persists across launches like any other setting.

---

## 7. Mini-player: a non-focusable strip, not a control bar

**A persistent, non-focusable Now Playing strip, on every browsing screen, plus one
dedicated button that jumps to the full Now Playing page.** Explicitly *not* a focusable
transport bar. Read this section before adding a focusable control to the strip, or
before making it collapsible via a focusable toggle — both would cut against the
reasoning below.

This rule is about the **browsing strip only**. The dedicated Player is expected to have real,
focusable transport and tool controls; its approved contract lives in
[`design/player-vnext-spec.md`](design/player-vnext-spec.md).

- **A focusable bar is a focus trap.** On a grid, pressing Down at the bottom row should
  move to the next row or do nothing — not drop into a control bar you then have to
  fight your way out of. Gamepad focus is spatial and unforgiving; every focusable
  element on screen is a tax on every navigation elsewhere (P5).
- **Transport is already solved, better, elsewhere.** SMTC and the Xbox Guide work
  today, and they work whether the app is in the foreground *or* the background. In-app
  transport buttons on the strip would be a redundant, strictly worse copy of a thing
  that already works — though see §6/[`HANDOFF.md`](HANDOFF.md) for why the *Now Playing
  screen itself* (not the strip) still needs its own real transport controls; SMTC
  covers system-level control, not the in-app screen's own affordances.
- **What you need while browsing is glanceability** — what's playing, how far in.
  That's a *display* problem, not a *control* problem, and display costs no focus.
- **The one control worth having in-app is "take me to Now Playing."** Bound to the
  **View** button, which is free everywhere in this app precisely because there's no
  nav pane for it to open otherwise (§9's no-nav-rail decision) — not **Y**, which is
  the established Xbox accelerator for search and shouldn't be fought.

Strip contents: small art thumbnail, title, artist, thin progress line. (A small
spectrum sliver tying the visualizer identity into every screen was considered — the
bands are already being computed, so it costs almost nothing — but isn't built yet.)

**Layout note for whoever docks/repositions the strip:** it needs to sit consistently
across every screen that hosts it and never collide with a screen's own content or hint
bar — the reconciliation each screen currently does (bottom scrim height, content bottom
padding) is hand-measured per screen rather than derived from one shared layout
constant, which is exactly the kind of thing that drifts out of sync across screens if
touched independently. See [`HANDOFF.md`](HANDOFF.md) for the current known-imperfect
state of this.

---

## 8. Auth-method picker: capability-probed, explicit, never silent

**Probe what the server actually supports, show only those methods, never attempt them
silently on first connect.**

Silent attempts in priority order is *incoherent* for two of Jellyfin's three methods:

- **Quick Connect requires interaction by design** — it prints a code the user approves
  from another device. There is no silent version of it.
- **API key requires the user to have generated one**, and needs a `userId` supplied
  alongside the key, because keys on both servers are server-wide rather than bound to
  a user.
- Only **password** can be "attempted," and it needs typed credentials first.

So on a *first* connect there is nothing to attempt silently. But on *subsequent*
launches there absolutely is, and it's the one that matters:

> **A saved token from `PasswordVault` is tried silently, every launch, always —
> falling through to the picker only on a failed reconnect.**

That gap matters more than the picker itself: it's the difference between "launch →
browsing" and "launch → log in again."

For the picker: probe `/QuickConnect/Enabled` first and **don't offer Quick Connect if
the server has it disabled** — offering a method that can't work is worse than not
offering it. When it *is* available, make it visually primary, because on a controller,
not typing is worth an enormous amount (P7).

The configured priority order (`MusicLibrary.SourcePriorityOrder`) is a **presentation
and ranking** order, not an attempt order — never read it as "try auth methods in
sequence."

---

## 9. UI specification

Visual reference: [`design/ui-plan.html`](design/ui-plan.html) (Library/Album/Now
Playing/Quick Connect) and [`design/ui-plan-7c-settings.html`](design/ui-plan-7c-settings.html)
(Settings/add-source wizard) — open either in a browser; both have live scale, safe-area
and focus-visual toggles. Every screen is drawn at **960 × 540 CSS pixels, where 1 CSS
px = 1 epx = 1 XAML unit**. The numbers in the stylesheet are the numbers that go in the
XAML — a spec, not a sketch. Any new screen (queue, playlist) should get the same
mockup-first treatment before code, per [`CLAUDE.md`](CLAUDE.md)'s working-pattern note.

### 9.1 The single-canvas fact, and why it matters

**UWP on Xbox always renders at 1920 × 1080 at 200% scale — a 960 × 540 effective-pixel
canvas — regardless of the television.** Resolution is the system's problem; a
720p–4K target range imposes no layout requirement at all. This is also why a
pixel-perfect mockup is achievable here and isn't on most platforms — there's exactly
one canvas to be perfect against.

⚠ **960 × 540 epx is small.** Microsoft's own framing is that a TV should carry about as
much information as a *phone*, not a desktop. Every instinct toward density is wrong.
Layouts that look sparse on a monitor read correctly at ten feet.

### 9.2 Platform constants (mandated, not preferences)

| Constant | Value | Consequence |
|---|---|---|
| Canvas | 960 × 540 epx | 1920×1080 @ 200% |
| Safe area — sides | **48 epx** | nothing essential outside |
| Safe area — top/bottom | **27 epx** | " |
| Min interactive height | 32 epx | UWP control default |
| Body / reading text | **15 epx min** | hard floor |
| Supplemental text | **12 epx min** | hard floor |
| Max clicks edge-to-edge | **6** | directly caps grid columns |
| Theme | dark | Xbox system default |
| Accent | fixed neon green (`#4CF24C`) | RE-DECIDED 2026-08-15 (Noah) — was `SystemAccentColor` (inherit, don't hardcode) until the profile color read as blue/cyan next to the new green neon aura and looked like two products' accents on one screen. See `Styles/Palette.xaml`'s `TvAccentBrush` for the full reasoning and what this gives up |

**Controller map:**

| Input | Action | Why |
|---|---|---|
| A | Open album / play track | universal select |
| B | Back | universal; never rebind |
| X | Play album now | skips the detail page |
| **Y** | **Search** | **platform convention** |
| LB / RB | Cycle source filter / reorder | console tab-switching convention |
| **View** | **Now Playing** | free — no nav pane to open |
| Menu | Settings / contextual overflow | standard |

### 9.3 Navigation topology: no nav rail

**The library *is* the home screen.** Content runs full-bleed to the safe area with the
ambient visualizer behind it; every other destination is a button surfaced by a
persistent hint bar. This app has four core destinations (library, search, now playing,
settings) — a permanent nav rail spends screen area on a problem four buttons already
solve, on a phone-sized canvas where album art is the entire point. The hint bar costs
20 epx instead of ~96.

### 9.4 Grid math, derived from the six-click rule

| Quantity | Value | Working |
|---|---|---|
| Safe content box | 864 × 486 epx | 960 − 48×2, 540 − 27×2 |
| Columns | **6** | the six-click ceiling, used exactly |
| Gutter | 16 epx | 5 gutters = 80 |
| Tile width | **131 epx** | (864 − 80) ÷ 6 |
| Tile height | **164 epx** | 131 art + 6 + 15 title + 12 artist |
| Rows visible | ≈ 2.3 | third row peeks — signals scrollability |

A 131 epx tile is 262 physical px at 200% — `ArtCache.GridDecodeCap` (300) lands right
above it with headroom, nothing to change.

### 9.5 Focus behaviour — the part a mockup can't show

This determines whether the app feels good and is invisible in a static image. All four
need explicit code; **none are XAML defaults**:

1. **Constrain XY navigation at every boundary.** Default XY focus does geometric
   guessing and gets edges wrong. Set `XYFocusUp/Down/Left/Right` explicitly on the
   grid, chips, and track rows.
2. **Keep the focused item off the screen edge.** Handle `BringIntoViewRequested` on the
   `ItemsWrapGrid` and re-issue with `VerticalAlignmentRatio = 0.5`, so focus rides the
   middle band instead of slamming into the top or bottom. (Still relies on platform
   defaults today — a real pass, not yet done.)
3. **Pad the grid into the safe area.** Positive margin on the `ItemsPresenter` —
   otherwise items scroll under the TV-unsafe edge while the focus rect is held inside
   it.
4. **Make the focus visual loud.** At ten feet a 2 px outline is invisible. Spec: 3 epx
   accent outline, 3 epx offset, soft glow, drop shadow, 4% scale-up. (Still relies on
   default focus visuals today — a real pass, not yet done.)

⚠ **Full-bleed has a cost.** `SetDesiredBoundsMode(ApplicationViewBoundsMode.UseCoreWindow)`
would let the ambient visualizer reach the literal screen edge, but disables the
platform's automatic safe-area protection **for the whole app** — from then on every
inset above is *your* responsibility. Deliberately not called; every page's own
hardcoded margins stay exactly as correct as they are, at the cost of the ambient layer
not quite reaching the true screen edge on TVs with real overscan.

### 9.6 Known scope decisions

- **Sort/grouping**: a toggle (Alphabetical-by-artist / Recently Added), shipped on the
  Library grid.
- **Format tag on grid tiles** (shown only for lossless/hi-res): ships on the tiles.
  Worth remembering it's the kind of chrome that can read stale if a source's reported
  quality later changes.
- ~~**Artists view**: deliberately absent. Every screen is album-first — correct for a
  FLAC library; revisit only if that stops being true of the target audience.~~
  **Superseded 2026-08-07** — Noah asked for an Artists view, a Songs/My Music view, and a
  jump bar; approved design in
  [`design/ui-plan-artists-songs-jumpbar.html`](design/ui-plan-artists-songs-jumpbar.html),
  building per COMBINED-PLAN.md's Phase C. Artist identity groups by
  `AlbumKey.ForArtist(album.Artist)` — same normalized-string exact-match policy as album
  merging, no new ranking machinery.
