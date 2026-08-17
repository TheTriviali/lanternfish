# Control-surface audit — the repeatable pass for every interactable page

**Created 2026-08-15.** This is a *method*, not a plan. It is a design doc: it says how to decide
what controls a surface owes the user. [`ROADMAP.md`](../ROADMAP.md) still owns scope and order —
the output of a pass run here becomes rows in ROADMAP's "NEXT — surfaces that are functional but
thin" table, it does not become a second agenda. Do not let this file grow a priority list.

## Why it exists

Noah, 2026-08-15, after visiting the Album page:

> *"I noticed that controls like 'View Artist,' etc are not available. I plan to research what
> other controls are usually available on this page but aren't on the top of my head like View
> Artist is."*

The gap was found by **using the app and wanting something**. That is the only reliable detector,
and it does not scale by itself — you can only want the things you happen to think of while
standing on the page. The pass below turns one lucky noticing into a systematic sweep, and, more
importantly, gives a *rejection* rubric so the sweep doesn't just bolt every idea from every other
music player onto a ten-foot UI.

## The five steps

Run them in order. Steps 3–5 are the ones that do real work; step 2 is cheap and generates noise
on purpose.

### 1. Stand on the page and name what you wanted

Concrete verbs, from actual use, before any research. "I wanted to get to the artist." "I wanted
to know how long this album is before starting it." Write them down first so the external research
can't overwrite your own instincts about *this* app.

### 2. Gather precedent from deliberately different scopes

Not just Spotify. Each scope class contributes a different kind of idea:

| Scope class | Examples | What it is good for |
|---|---|---|
| Streaming giants | Spotify, Apple Music, YouTube Music | The baseline of what users assume exists. Also the worst source of ideas we can't feed. |
| Self-hosted clients | Jellyfin web/mobile, Finamp, Symfonium, Feishin, Sonixd | **The most valuable class** — they run on exactly our data, so anything they show, we can plausibly show. |
| Library/collector players | foobar2000, MusicBee, Plexamp, Roon | Fidelity, provenance, replay-gain, file facts, tagging depth. Our differentiators live here. |
| Console/TV media apps | Plex on Xbox, Kodi, Netflix, Apple TV app | Ten-foot ergonomics: how many on-screen actions, where the overflow lives, focus order. |
| Adjacent non-music | Steam's game page, a Blu-ray menu | Occasionally the best idea in the room, because they aren't copying music-app convention. |

Cast wide here; the next three steps are the filter.

### 3. Filter by data cost — the tier that decides *who* makes the call

Every candidate control is classified against what `Track`, `Album`, `IMusicSource`,
`PersonalLibraryService`, and `RecentPlayRecorder` **actually hold today**. Check the code, not
memory.

- **Tier 0 — data and destination both already exist.** Pure wiring; usually a few lines.
  *Example: View artist — `Album.Artist` is populated and `ArtistPage` exists.* Do these first,
  they are nearly free and they close real complaints.
- **Tier 1 — data in hand, needs computation or presentation.** *Total runtime (sum the track
  durations we already loaded), disc grouping, year, "album is 24-bit throughout" rolled up from
  the per-track quality fields.* Cheap, no contract change.
- **Tier 2 — one existing call away.** Needs a network round-trip through a method
  `IMusicSource` already has. Allowed, but must be justified against the browse layer's
  "album index is cheap" argument — never per tile in a grid.
- **Tier 3 — needs a new `IMusicSource` member or a capability interface.** **Stop. This is
  architecture, not design**, and it is decided up front per `CLAUDE.md`'s working-pattern
  carve-out. The bar is unchanged: add to `IMusicSource` when *every* source can honour it, use a
  capability interface when they genuinely can't, and update the locked-decisions table either way.
- **Tier 4 — data we will never have.** Editorial credits, "fans also like", popularity ranks,
  producer/engineer liner notes, curated radio. Do not fake these. Instead, go to step 4.

### 4. Substitute at Tier 4 — this is where the app becomes itself

A Tier-4 rejection is not the end of a candidate; it is a prompt. Ask *what need was that control
serving*, then ask whether **Lanternfish's own data answers the same need differently**. We hold
three kinds of data a streaming service structurally cannot:

- **Provenance.** `Album.Sources[]` knows this record exists on your Jellyfin *and* on the USB
  stick, and which copy won the merge and why. No commercial player can show this.
- **Fidelity.** `Format`/`BitDepth`/`SampleRate`/`Bitrate`/`SizeBytes` are real file facts about
  *your* copy, not a marketing tier badge.
- **Personal history.** `PersonalLibraryService` (likes, playlists) and `RecentPlayRecorder` are
  ours, local, and honest — no recommendation engine sits between the user and their own history.

So: Spotify's "popularity" bar → *your* play count and last-played. Apple's "Lossless" badge →
the actual bit depth and sample rate of the file that will stream. "Available on" →
which of your servers has it. This is the answer to "we can't copy 1:1 — nor would we want to."

⚠ The failure mode to avoid is a **thin imitation**: a control that mimics a streaming feature on
sparse data (a half-empty "Similar artists" row built from artist-name string matching) is worse
than not having it, because it advertises a capability the app can't honour.

### 5. Filter by input budget — decide the *placement tier*, not just yes/no

A control that survives steps 3–4 still has to be placed, and on a gamepad every on-screen control
costs a focus slot in a traversal that must stay predictable at ten feet. Placement is a decision,
not an afterthought:

1. **A focusable on-screen control** — for the one or two actions that define the page. Budget
   roughly **2–3 per surface**. Play and Shuffle on Album; the artist line becoming a real target.
2. **A row in the Menu overflow** (`Controls/ContextMenuControl.xaml`) — the default home for
   everything else. Cheap, discoverable via a convention the app already teaches, costs no focus
   slots.
3. **Presented information, not a control** — runtime, year, format roll-up, source pills. If the
   answer is "the user wanted to *know* something", the fix is usually a label, not a button.
4. **A gamepad shortcut** — only when the action is high-frequency *and* a button is genuinely
   free. The map in `CLAUDE.md` is nearly saturated; assume nothing is free until checked.
5. **Rejected** — say so, and say why, so the next session doesn't re-propose it.

Then check the hard input rules before building, because they have each bitten this repo already:
never `IsEnabled=false` on a control that is another control's `XYFocus*` target; a panel swap owes
its new panel an explicit `Focus()`; B goes through `IBackHandler`, never a page `KeyDown`; a menu
closure captured at build time can be stale by the time it is invoked.

## Reporting a pass — keep it short

Noah, 2026-08-15: *"i dont necessarily need all the details on the implementation, id like you to
present it as similarly simple as i presented my results to you."*

A finished pass is reported as a **short list of plain-language candidates**, each with its tier
and its placement, and nothing else. One line each. No implementation notes, no XAML, no
class names in the summary. The tiering and the reasoning happen in your head and land in
ROADMAP's table if they need to persist — they do not belong in the report.

Good: *"Jump to the artist — free, we already have the data. Put it on screen."*
Bad: a paragraph about `Album.Artist` being a non-focusable `TextBlock` inside the header grid.

## Settings needs an inverted pass — it has no object

Every other surface asks *"what can I do with the thing in front of me?"* Settings has no thing in
front of it, so that question returns nothing and the page stays thin forever. The correct question
is the inverse:

> **A setting exists because some other surface has a decision that shouldn't be made per-use.**

So **Settings is audited by walking the other surfaces, not by standing on Settings.** Run the
normal pass elsewhere; every candidate that comes out as *a preference rather than an action* lands
here. That is already visibly true of what's there today — merge-duplicate-albums came from Browse,
quality badges came from the tiles, smooth visualizer came from the Player.

That yields two distinct kinds of resident, and conflating them is why the page reads as a
junk drawer:

- **Preferences** — a decision extracted from another surface. Small, usually a toggle, belongs in
  a flat list. Everything in Settings today is one of these.
- **Workshops** — a real capability with its own UI that has nowhere else to live, and which the
  user visits *deliberately*. An equalizer is the clear example: presets, a custom curve, per-output
  behaviour. A workshop is not a row in the toggle list; it gets its own screen, and it usually
  earns a direct route in from wherever it takes effect (Player → EQ), because making someone
  traverse the whole app to change how the music sounds while it is playing is the wrong shape.

Settings today is **five preferences and zero workshops**, which is exactly why it feels thin: not
because it is missing toggles, but because it is missing the class of thing a user goes to Settings
*on purpose* for. Note the corollary — a workshop is a feature, so it gets tiered like any other
candidate, and most workshops will be Tier 3+. "It belongs in Settings" is not a shortcut past the
architecture question.

## Worked example — the audio pass (2026-08-15)

The first workshop candidate, run through the method. Reported in the short format above; the
reasoning is summarised, not reproduced.

**What makes this worth doing at all:** the app already runs a custom audio effect in-process for
the visualizer, and it is a *pass-through tap* — it reads the frame and hands it straight on.
Turning that into an effect that also **writes** its output frame is the single piece of work that
unlocks the entire first group below. EQ is not one feature; it is a capability that carries four
others in with it. That is the argument for doing it, and it is also the argument for not doing any
of them piecemeal.

The app also already contains an **ITU-R BS.1770 loudness meter, implemented in-house from the
standard and MIT-clean**, sitting on the audio path for the visualizer. That is an unusual thing
for a hobby player to own, and it is what makes the loudness group answerable at all.

### Group 1 — Sound (the workshop)

- **Equalizer** — bands, built-in presets, custom presets. The headline. Needs the output-writing
  effect; everything else here is nearly free afterwards.
- **Preamp** — not optional. EQ boost clips without it.
- **Night mode** — squash the loud parts so music sits under a game without waking the house.
  Strongest fit with the whole premise of this app.
- **Mono / balance** — real accessibility value, trivial once the effect writes output.

⚠ Decide deliberately whether the visualizer taps **before or after** the EQ. Post is almost
certainly right — the bars should show what you hear — but it is a real ordering choice and the
effect chain applies in the order effects are added.

### Group 2 — Loudness

- **Track-to-track leveling** — the gain is trivial; *knowing* the gain is the problem. Servers can
  report it, USB files cannot (UWP won't surface ReplayGain tags), and leveling that works on half
  a library is worse than none.
- **Our answer instead: measure it ourselves, live.** We already have the meter. A slow adaptive
  level needs no metadata, works identically on every source, and is a thing the commercial players
  don't do. This is the Tier-4 substitution move applied to audio.

### Group 3 — Streaming & quality

Cheapest group here, and the one most likely to be *felt* — these are already decisions the code
makes silently today, hardcoded.

- **Direct stream vs transcode**, and a **bitrate cap for remote playback** — matters the moment
  someone plays from outside their LAN.
- **Which copy wins** when an album exists on more than one source — prefer local, or prefer
  highest quality. The merge already ranks by quality; this exposes the preference.
- **Prefetch amount** — deferred: playback resolves the whole queue eagerly today, so it first
  needs a bounded deferred-queue/preload subsystem. Exposing a control before that would be a
  placebo setting.

### Rejected, on purpose

- **Output device, speaker layout, surround format, bitstream passthrough** — **the console owns
  these.** Duplicating them creates a second place to be wrong. Say no permanently.
- **Master volume in Settings** — already a Player transient; a second copy is a second source of
  truth.
- **Playback speed** — the platform gives it free, and it is still a podcast feature. Not this app.
- **True crossfade (overlapping two tracks)** — expensive and architecturally invasive: one
  `MediaPlayer` cannot overlap two items, so it would mean a second player and a mixer, which
  breaks the single-tap/SMTC model. **The cheap version — fade out, fade in, no overlap — is a
  volume ramp and is genuinely easy.** Offer that; don't quietly ship it as "crossfade."

### The two entry points (Noah, revised 2026-08-15)

> *"expandable if accessed just by going thru settings but would be expanded by default if jumped
> to from the player eq, 'advanced eq settings'"*

**One compact screen, not two screens.** Reached through Settings or from the Player it opens in
the same compact state; Player's compact EQ replaces the current Volume ribbon action. Advanced
controls remain an explicit action inside that workshop instead of a Player-specific default. Do
not let the two entry points fork into implementations that drift.

⚠ The compact state must still show **which preset is currently active**. A collapsed section that
shows nothing is a door with no label, and the user has to expand it just to learn the state — at
which point compact bought nothing.

## Worked example — Playlist and Search (2026-08-15)

Both pages are in better shape than "thin" implied, and neither has a structural problem. Note
what is **already handled**, so a later session doesn't re-propose it: per-row unavailability is
real (`IsUnavailable` dims the row and shows a badge, and it re-evaluates live as a server
reconnects), Search already delays its spinner past 250 ms, expands sections in place rather than
navigating, and survives one source failing without blanking the page.

### The cross-cutting finding — the same row offers different verbs on different pages

This is the most valuable thing either pass turned up, and it is invisible unless you audit two
surfaces back to back. A track row's Menu currently offers:

| Surface | Verbs |
|---|---|
| Album | Play now · Play next · Add to queue · Like · Add to playlist |
| Search (song row) | Play now · Play next · Add to queue |
| Playlist (entry) | Play from here · Move to top · Remove from playlist |

Three surfaces, three different answers for the same object. Playlist's set is defensible — those
are *playlist* verbs — but it **replaces** the track verbs instead of extending them, so you cannot
like a song from a playlist, or queue one, or get to its album. Search's set is simply short.

The fix is not "add items to two menus." It is **one shared builder that produces the verbs a
track always deserves, which each surface then extends with its own** (playlist ordering verbs,
album verbs). Otherwise this drifts again the next time a verb is added. Cheap, and it removes a
whole class of "why can't I do that here" moments.

Missing from all three, and worth adding at the same time: **Go to album** and **Go to artist** —
the same navigation gap N5a identified on the Album page, showing up again one level down.

### Playlist

- **No artwork at all** — the header is text only, so playlists are the one collection in the app
  with no visual identity. A mosaic of the first four covers is free: the entries and the art cache
  are both already there. Biggest visual return of anything in this pass.
- **No Play next / Add to queue for the whole playlist** — Play and Shuffle exist, the queueing
  verbs don't. Menu row, not a button.
- **No duplicate warning** when adding a song already in the playlist. Cheap, and the kind of small
  correctness people notice.
- Minor: a header roll-up of unavailable entries ("3 of 24 unavailable") — the per-row state
  already exists, this is just summing it.
- **Rejected: sorting.** A playlist's order is the user's; offering a sort either destroys it or
  lies about it. Shuffle already covers the real need.

### Search

- **No recent searches.** The strongest finding here, because it is a *ten-foot* finding rather
  than a feature gap: text entry on a gamepad is genuinely expensive, and the empty state is
  currently a dead line of instructional text on an otherwise blank screen. Recent queries turn a
  dozen D-pad keystrokes into one press. Local data, no new contract.
- **No clear-the-query affordance.** Same reasoning — deleting a query character by character is
  the worst thing a D-pad does. X is unbound on this page.
- **Menu does nothing on artist and playlist tiles** — the handler builds items for song rows and
  album tiles only. An inert button is worse than an absent one.
- **Typo tolerance is worth considering, carefully.** Matching is exact-substring; at ten feet
  typos are frequent and expensive to fix. This is real work and it can make results feel random if
  done badly — so it is a candidate, not a recommendation, and it should be scoped as "fall back to
  fuzzy only when exact yields nothing."
- **Rejected: filter-by-type controls.** The sections already are the filter.
- **Rejected: search scoped to one source.** Needs contract work to do properly and answers a
  question almost nobody asks; the merged library is the point.

## Applying it to the whole app

Every surface the user can interact with gets a pass. Wizards get an **inverted** pass: for
`AddSource`/`Connect`/`QuickConnect`/`Onboarding` the question is not "what is missing" but "what
is in the way" — the right number of controls there is the smallest number that still explains
itself when it fails.

| Surface | Pass status |
|---|---|
| `AlbumPage` | ✅ passed 2026-08-15 — findings in ROADMAP's NEXT table + N5a |
| `ArtistPage` | ✅ passed 2026-08-15 — compact playback/navigation is usable; depth findings in ROADMAP's NEXT table |
| `PlaylistPage` | ✅ passed 2026-08-15 |
| `SearchPage` | ✅ passed 2026-08-15 |
| `BrowsePage` (Albums / Artists / Liked / Playlists) | ✅ passed 2026-08-15 — Artist Menu now has a real Play artist action; no inert affordance remains |
| `HomePage` | ⏸ deferred to N6 — Noah wants picture concepts first, not a control audit |
| Player (`NowPlayingPage`) | ⏸ deferred — mid-revision under `player-vnext-spec.md` |
| `SettingsPage` | ◐ inverted pass — see the section above; fills up as the other surfaces are passed |
| Wizards (Add Source / Connect / Quick Connect / Onboarding ×2) | ✅ passed 2026-08-15 — inverted pass: cancellation and failure paths are explicit without adding controls |

Record each completed pass as rows in ROADMAP's NEXT table, and tick the surface here. A pass that
finds nothing is still a pass — tick it, so nobody re-runs it.

The three passes run on 2026-08-15 became ROADMAP's **A-batch** (A1–A8). The remaining passes —
`ArtistPage`, `BrowsePage`, and the wizards — completed as **A7** the same day: findings went into
ROADMAP, the table is ticked here, and the reasoning stays in this file.
