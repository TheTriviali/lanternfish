# Metadata enrichment and external providers — scoping brief

> Written **2026-08-16** at Noah's ask: *"work on adding a scraper that doesn't require login if
> possible… tell me what new opportunities arise if we have additional data able to be scraped…
> the biggest benefits are lyrics and USB music users."*
>
> This is a **reference brief**, not a plan — `ROADMAP.md` owns ordering and holds the items this
> feeds. It exists so the scoping reasoning isn't re-derived, and so the premise correction below
> isn't lost.

---

## 0. Premise correction — read this first

The ask assumed artist photos require a scraper. **For server sources they do not.** What the app
is missing is not the data, it's the *entity*.

| | Artist image | Artist bio | Reached how |
|---|---|---|---|
| **Jellyfin / Emby** | ✅ Real `MusicArtist` items with a `Primary` image tag | ✅ `Overview` field | `/Artists/{name}` or `/Items?IncludeItemTypes=MusicArtist` |
| **Subsonic / OpenSubsonic** | ✅ `getArtistInfo2` → `largeImageUrl` (plus `getArtist` → `coverArt`) | ✅ `getArtistInfo2` → `biography` | Existing authenticated session |
| **Local / USB** | ❌ Nothing. Tags carry no artist portrait | ❌ | **This is the only true scraper case** |

Why the app can't see any of it today: `IMusicSource` has **no artist member of any kind** — no id,
no lookup, no image. `ArtistAlbumsViewModel` synthesises artists by grouping albums on the
`Album.Artist` *string*, and the Artist page's hero art is literally the first album's cover. There
is no artist identity to hang a photo or a bio on.

**Consequence for sequencing:** "artist info in the top-right" and "artist photo from servers" are
one job — adding artist identity to the source contract — and it is an **architecture decision**
(CLAUDE.md's explicit carve-out from the no-design-gates rule), not frontend work. It is also the
*same class of decision as E2*: not every source can answer it equally, so it's a candidate for a
capability interface rather than an `IMusicSource` member. Deciding both together is cheaper than
deciding them apart.

The scraper then gets a much smaller, sharper job: **local files, and lyrics.**

---

## 1. What the app can and cannot get today

| Data | Servers | Local/USB | Notes |
|---|---|---|---|
| Album art | ✅ | ✅ embedded | Local's missing-art case is folder art we don't read |
| Track/album/artist names | ✅ | ⚠ tags only | `"(unknown album)"` is the live failure — `LocalFileSource.cs:691` |
| Year, genre, track no. | ✅ | ⚠ tags only | `MusicProperties` reads what's in the file |
| **Lyrics** | ⚠ OpenSubsonic structured + embedded only | ❌ | No external provider exists; `LyricsService` is source-only |
| **Artist photo / bio** | ✅ *unreached* (see §0) | ❌ | Needs artist identity first |
| Release type (album/EP/single) | ❌ | ❌ | Blocks true album-type grouping on the Artist page |
| Popularity / play counts | ❌ | ❌ | Why "top tracks" was rejected |
| Similar artists | ⚠ Subsonic only | ❌ | Why "similar albums" was rejected |
| Loudness (LUFS) | ⚠ inconsistent | ❌ | Why loudness levelling needs an in-house meter |

The right-hand column is the point: **a USB user's library is worse in every row.** That asymmetry
is the real argument for enrichment, and it's bigger than any single feature.

---

## 2. Candidate providers — no-login first

Ranked by whether they meet the "no login" bar.

### Tier 1 — no account, no key, redistributable

| Provider | Gives | Terms/limits | Fit |
|---|---|---|---|
| **MusicBrainz** (`musicbrainz.org/ws/2`) | Canonical release/recording/artist identity (MBIDs), release type, date, track lists, artist relationships | CC0 data. **Requires a descriptive `User-Agent` with contact info**; ~1 req/sec sustained | **The backbone.** Everything else keys off MBIDs |
| **Cover Art Archive** (`coverartarchive.org`) | Release cover art, keyed by MBID | No key, no rate limit stated; served via IA | Fixes local albums with no embedded art |
| **LRCLIB** (`lrclib.net/api`) | Plain **and synced** (LRC) lyrics, searchable by track/artist/album/duration | No key, explicitly built for music players, asks for a `User-Agent` | **The lyrics answer.** Purpose-built for exactly this |
| **Wikidata / Wikipedia REST** | Artist bio summary, formed/origin, images via Commons | No key; CC-BY-SA attribution required for text | Bio + a legitimately reusable artist photo |

### Tier 2 — free but needs a key (so: not now)
Last.fm (bio, similar, playcounts), fanart.tv (high-quality artist backgrounds — the *best* artist
imagery, and the one real loss from staying keyless), Discogs (token, strict rate limit),
TheAudioDB.

### Tier 3 — rejected
Genius (key + HTML scraping + hostile to it), anything requiring a login, and any provider whose
terms forbid caching — an offline-capable console player must be allowed to persist what it fetches.

**Recommendation: Tier 1 only.** MusicBrainz + Cover Art Archive + LRCLIB covers identity, art, and
lyrics with zero credentials and zero Settings UI. Wikidata is a cheap add for bios. A key-based
provider can be added later behind the same interface *if* Noah wants to enter a key.

---

## 3. What new capability each unlocks

This is the part worth arguing about — grouped by what the data makes *possible*, not by provider.

**From MusicBrainz identity (MBIDs):**
- **Fix `"(unknown album)"` on USB** — the live case, and the whole point. Match a folder of raw
  files by track count + durations (MusicBrainz supports duration-tolerant lookup) and you recover
  album, artist, year, track numbers and order without the user tagging anything.
- **Release type** → the Artist page's Albums/EPs/Singles grouping, currently blocked with no data.
- **A stable cross-source identity** → materially better duplicate culling than PHILOSOPHY §4's
  string-normalising dedup, which is the one algorithm in the app that fails on punctuation and
  edition suffixes.
- **Release date** → a "Recently Added" that means *released*, and a chronological artist discography.

**From Cover Art Archive:** art for local albums that have none — today they render as a monogram
tile, which is most of what a scraped USB library looks like.

**From LRCLIB:** lyrics for **local files and any server without lyrics**, which is currently every
Jellyfin/Emby library and every USB stick. Synced LRC also feeds the *already-built-but-unfed*
line-follow path, and the parsed-but-unrendered word cues (`LrcParser` handles enhanced LRC today).
This turns two half-built features into working ones without new UI.

> ⚠ **SUPERSEDED 2026-08-16, same day, after Q-ENRICH.** The manual-picker plan below is **not
> v1**. Noah, after the Q-ENRICH pass: *"I think it would be simple enough from my experience using
> lrcget that we can kind of hide the feature other than maybe giving a toast of `Lyrics fetched
> from lrclib`."* v1 is **silent auto-fetch of the single highest-confidence match, with a toast on
> success** — no results list, no preview step, no per-track Search-lyrics UI. This is kept
> below, not deleted, because the reasoning still stands as the fallback plan: if auto-fetch's
> confidence floor turns out to reject too much (or accept a wrong match) on real use, this is the
> shape to build next, and the persisted-per-track-choice storage location it calls out is still
> right if that day comes. **Not re-derived from scratch if picked back up.**
>
> Original plan (Noah, 2026-08-16, first pass): *"the lyrics search feature could resemble Emby's
> subtitle search feature — shows you matches and you can preview or download."* This was reasoned
> as **load-bearing for §4.7's matching problem**: LRCLIB routinely returns several candidates for
> one track (live versions, radio edits, a different pressing with a 4-second duration offset), and
> picking wrong gives lyrics that drift out of sync — the lyric equivalent of renaming someone's
> album. A picker puts a human at exactly the point where automatic confidence is weakest.
> **v1's answer to the same risk is narrower**: auto-fetch stays conservative (take the
> high-confidence match, otherwise take nothing and stay silent) rather than surfacing a picker —
> see §6's decided answers for why (minimum necessary, no bulk fetching, no picker UI to hide the
> feature behind).
>
> Implied UI for the *parked* picker, kept for whenever it's revisited:
> - A results list per track — provider, title/artist/album, **duration delta vs. the playing
>   track** (the single best correctness signal), synced-vs-plain badge, and an instrumental flag.
> - **Preview** before commit: render the candidate in the existing lyric overlay against the live
>   playing position, so a sync offset is *visible* rather than guessed. This is the feature's whole
>   value and it's cheap — the overlay and `LrcParser` already exist.
> - **Save** pins that choice for the track permanently, overriding auto-fetch and surviving a cache
>   clear. That is a persisted user decision, not a cache entry, and belongs with personal data
>   (likes/playlists), **not** in `LyricsCache` — which is bounded and evictable by design.
> - An **offset nudge** (±ms) on a saved choice would make a near-miss usable instead of discarded.
>   Cheap given `LyricDocument` already carries an `offset`. Worth having, not required for v1.
> - Reachable from the Player (Menu → *Search lyrics…*) and from Track Info, which is already the
>   per-track detail destination.
>
> Precedent is exact: Emby/Jellyfin subtitle search is a list of candidate files with metadata,
> a manual download, and a stored per-item choice. Same problem, same solution — just not v1's
> solution.

**From Wikidata/Wikipedia:** the artist bio + photo for the Artist page's top-right, for local
libraries and as a fallback when a server has no artist image.

**Second-order, worth naming but not scoping yet:**
- Genre data good enough to make a genre browse cut *honest* (today local genres are whatever the
  tagger wrote).
- Artist relationships (members, aliases) → merges "Tool" and "TOOL" and credits variations.
- ⚠ **Not unlocked, don't hope for it:** popularity/top-tracks and loudness. MusicBrainz has no
  playcounts and no LUFS. Those rejections stand.

---

## 4. Constraints that must shape the design

Not optional, and each has bitten a project like this:

1. **Network calls are a privacy-policy and Store-disclosure change.** `docs/privacy-policy.html`
   currently describes an app that talks only to servers the user configured. Contacting a third
   party — even keyless, even anonymous — has to be disclosed, and should be **user-visible and
   switchable** in Settings. Default-on is defensible; silent is not.
2. **Offline must stay first-class.** A console with no internet, or a provider that's down, must
   degrade to exactly today's behavior. Enrichment is a *decoration* over the local index, never a
   dependency of it.
3. **Rate limits are a real design input, not a footnote.** MusicBrainz's ~1 req/sec against a
   3,000-album USB crawl is **50 minutes** if done naively per-album. Enrichment must be
   background, resumable, persisted, and de-duplicated — and must never block a crawl or playback.
4. **Hand-written JSON only.** Every provider response parses with `JsonDocument`/`Utf8JsonReader`,
   per CLAUDE.md's .NET Native rule. No `JsonSerializer`, no attributes, no generated DTOs.
5. **netstandard2.0 HTTP surface**, and a required descriptive `User-Agent` on MusicBrainz/LRCLIB —
   omitting it gets the app blocked, not throttled.
6. **Never overwrite user/server data silently.** Enriched values are a *separate layer* that fills
   gaps; a tag the user wrote wins. This is a persisted-format question (a new store, or fields on
   `LibraryIndex`) and therefore an architecture decision, not an implementation detail.
7. **Matching is the hard part, not fetching.** A wrong match is worse than no match — it renames
   the user's album to something else. The matcher needs a confidence floor and a
   "leave it alone if unsure" default, and it is the piece most worth unit-testing in the portable
   project (which is also what makes it delegable).

---

## 5. Suggested shape (for the decision pass, not a commitment)

⚠ **§5 as originally drafted assumed a background worker crawling the whole library.** Q-ENRICH's
answer (§6) rejects that shape outright — no bulk fetch, no proactive enrichment of a whole
library's worth of tracks. The bullets below are corrected in place, not left to contradict §6.

- One `IEnrichmentProvider` abstraction, `Lanternfish.Personal`-side or a new portable project, so
  matcher logic is testable without UWP.
- A persisted enrichment layer keyed by the app's existing track/album identity, versioned with the
  `MinimumReadableSchemaVersion..CurrentSchemaVersion` range rule — this data is *expensive to
  refetch* (rate limits), so it must not self-invalidate on a bump like `LibraryIndex` does.
- ~~A background worker with a persisted work queue, resumable across launches, hard-capped request
  rate, that never blocks a crawl.~~ **Wrong shape, corrected 2026-08-16.** No standing work queue,
  no crawl-wide enrichment pass. Fetch is triggered **just-in-time, per track, the first time that
  track is actually about to be looked at** (concretely, for lyrics: when the Player is opening or
  about to show the lyrics overlay for a track with no server-provided lyrics) — never earlier,
  never for tracks nobody has looked at yet. A per-track in-flight/already-tried guard still applies
  (don't refire on every re-visit of the same track), but there is no library-wide backlog to walk.
  This is what keeps a 3,000-track USB library from silently hitting MusicBrainz/LRCLIB's rate
  limits — see §6.
- **Skip the network call entirely when it isn't needed**, not just prefer server data once both
  answers are back — check "does this source already have it" first and only call the provider on a
  genuine gap. Cheaper, and it's the whole reason the just-in-time trigger above works instead of
  needing a smarter throttle.
- Settings → a new **Metadata** category (or under Library): on/off and "what this contacts" (a
  manual "enrich now"/"clear enriched data" pair is optional now that there's no bulk pass to
  trigger or undo — revisit if a real need for one shows up).
- Order of arrival: **lyrics first** (self-contained, one provider, feeds two half-built features)
  → **local album identity/art** → **artist identity + photo/bio**.

---

## 6. Decided 2026-08-16 (Noah, Q-ENRICH)

1. **Default on or off? → On, but just-in-time, not preemptive.** *"external lookup default on (if
   the data ain't there from the server obviously and only once you are close to being able to
   even view the lyrics, don't need to be too pre-emptive)."* This is §5's just-in-time trigger,
   not a background enrichment pass — see the correction above. Still needs the plain-language
   disclosure in Settings and the privacy policy per constraint §4.1; on-by-default doesn't waive
   that.
2. **May enriched data change what's displayed, or only fill blanks? → Server lyrics always win,
   and skip the fetch entirely once we already have them.** *"server lyrics if available always
   take precedence to the point we don't try to fetch when we don't have to."* Stronger than the
   original "fill blanks only" recommendation: it's not just about not overwriting, it's about not
   *calling the provider at all* when the source already answered. The `DescribeStreamFormat`-style
   pattern applies — check what's already known before reaching for the network.
3. **Key-based providers? → No**, not now: *"no I don't want key based providers right now unless
   someday there is demand but I doubt it, it's more of a fallback since Jellyfin is gonna provide
   the best experience."* Keyless-only (§2's MusicBrainz/Cover Art Archive/LRCLIB stack) stands as
   the permanent answer, not just the v1 answer, until real demand appears. **README follow-up**:
   once the README exists/gets its next real pass, mention that a Jellyfin/Emby-connected library
   gets the best artist-photo/bio/lyrics experience natively, and external lookup is the local/USB
   and gap-filling fallback — tracked as a tiny doc item in `ROADMAP.md`'s LATER table so it isn't
   lost before README work happens.

**UX shape, decided the same pass** (not one of the original three Q-ENRICH questions, but
resolved alongside them): **no manual picker for v1** — auto-fetch the single highest-confidence
match silently, surface it with a toast (*"Lyrics fetched from LRCLIB"*), nothing more. See the
⚠ SUPERSEDED callout in §3 above for what this replaces and why the original picker plan is parked,
not deleted.
