# Reconciliation brief — merge HANDOFF / outsider-insights / COMBINED-PLAN

> ## ✅ RESOLVED 2026-08-07 (same day, follow-up chat) — see COMBINED-PLAN.md's header
>
> This brief did its job. Noah ruled on all four decisions below in a fresh chat the same
> day. **One correction found along the way**: Decision 1 (playlists) turned out to already
> be resolved by the time this brief was written — the same commit that added this file
> (`c304bff`) had also rewritten HANDOFF §5 from "wait on this" to "client-only playlists
> should ship," sequenced behind the Artists/Songs/jump-bar gate. This brief's framing of
> Decision 1 didn't catch that its own sibling edit had already answered it. Noah confirmed
> that reading rather than re-deciding it.
>
> **Outcomes** (full detail in COMBINED-PLAN.md's new header):
> 1. Liked Songs — **confirmed real scope**, not an unauthorized insertion.
> 2. Build order — **foundation store before Artists** (COMBINED-PLAN's original Phase
>    B→C order, which reverses Noah's earlier "Artists first, put off the F5" stance from
>    the prior session — his call, made knowingly this time).
> 3. Controller verification — **verify the already-built stack on hardware before
>    starting Artists at all** (a new Phase 0, ahead of the Phase A design gate too).
> 4. Playlist sequencing — **confirmed behind Artists**, matching what HANDOFF/
>    COMBINED-PLAN already agreed.
>
> This file is kept as the historical record of how the merge happened, per its own
> "delete nothing" suggested end state below. **Read COMBINED-PLAN.md for the live
> roadmap and HANDOFF.md for the live "start here."**
>
> ---

**Created 2026-08-07 at the end of a long session, for a fresh chat to pick up.**
Noah's instruction: *"hand me off to a new chat to reconcile everything from those 3
together with my input where needed."*

This is a **decision-and-merge task, not an implementation task.** Do not write app code
from this brief. Expect to ask Noah questions — several calls below are genuinely his.

---

## The three documents and why there are three

| File | Genre | Status |
|---|---|---|
| [`HANDOFF.md`](HANDOFF.md) | **State.** Where things actually are, what's verified vs. merely build-clean, operational landmines, measured numbers, dead ends already explored. | Live, ~90 KB, updated continuously. Read first in every session. |
| [`outsider-insights.md`](outsider-insights.md) | **External audit.** Evidence-backed findings from three outside reviewers (Haiku → 5.6 Luna → Terra). | New, untracked until this commit. Static snapshot. |
| [`COMBINED-PLAN.md`](COMBINED-PLAN.md) | **Proposed roadmap.** Synthesizes the other two into product decisions + a Phase A-F delivery sequence. | New, untracked until this commit. **Contains unapproved scope — see below.** |

They are **not redundant** — they answer different questions ("where are we?" vs. "what did
an outsider find?" vs. "what should we build next?"). The reconciliation goal is a coherent
set with clear roles, **not** collapsing three files into one.

---

## Fact-check already done (don't redo it)

`outsider-insights.md` is **credible**. Its four most actionable claims were verified
against the code on 2026-08-07:

- ✅ **Launch/foreground refresh asymmetry is real.** `App.xaml.cs:123` calls
  `RefreshAllAsync` after silent reconnect; the foreground path uses `RefreshStaleAsync`
  (`MusicLibrary.cs:821`) with a 30-minute freshness window. Undocumented policy difference.
- ✅ **No test project and no CI exist** anywhere in the repo.
- ✅ **No app-owned `MediaFailed` subscription** — the only matches are ILC-generated
  interop metadata, not real code.
- ✅ **Termination-state TODOs still present** (`App.xaml.cs:301`, `:373`).

Two of `COMBINED-PLAN`'s decisions **independently converged** with HANDOFF's own §0
(written the same day, without reference to it): that Songs cannot be a 200k-row list, and
that Artists/Songs/jump-bar need one shared design gate. Treat that agreement as a strong
signal those two points are right.

---

## ⚠️ Decisions Noah must make — COMBINED-PLAN changes settled scope

**This is the main reason this task exists.** COMBINED-PLAN reads as settled but silently
reverses/expands decisions already on record. **Get an explicit yes/no on each before any
of it becomes the roadmap.**

1. **Playlists were explicitly deferred — COMBINED-PLAN un-defers them.**
   HANDOFF "Next up §5" records Noah's call verbatim: *"Confirmed: wait on this, including
   the 'just local playlists' version."* COMBINED-PLAN Phase D makes client playlists a
   core delivery phase with a full `PlaylistEntry` persistence model.
   → **Ask: are playlists back on, and if so, ahead of or behind Artists?**

2. **Likes / "Liked Songs" is entirely new scope.** It appears nowhere in HANDOFF and has
   never been discussed with Noah. COMBINED-PLAN Decision 3 makes it a shipping feature.
   → **Ask: is this wanted at all?**

3. **COMBINED-PLAN puts foundation work ahead of what Noah said was next.**
   On 2026-08-07 Noah said Artists/Songs/jump-bar next, then the F5 pass — *"this is so
   fundamental to a music player that I will put off the F5 for a sec."* COMBINED-PLAN
   Phase B (versioned client store + `TrackReference`/candidate-resolution layer + track
   failover) lands **before** Artists in Phase C.
   → **Ask: build the store first, or ship Artists as the thin vertical slice first?**

4. **Controller verification gets deferred, and the risk ordering inverts.**
   `outsider-insights` ranks the real-controller journey **Priority 1**. COMBINED-PLAN
   pushes the first controller checkpoint to Phase C and full validation to Phase F.
   Meanwhile HANDOFF lists a large stack of code-complete-but-never-run work (queue panel,
   transport controls, Pause fix, context menu, gear/profile icon) **plus** this session's
   focus fix, which is diagnosed-but-unverified.
   → **Recommendation: verify before building more on top.** The focus fix in particular
   is cheap to test now that keyboard fallback exists, and if it *didn't* work that
   invalidates assumptions underneath everything else. But it's Noah's call.

---

## What must survive the merge (HANDOFF-only content)

COMBINED-PLAN is ~13 KB against HANDOFF's ~90 KB and **cannot absorb these**. If any
consolidation happens, these must not be dropped:

- **Operational landmines** — never `Remove-AppxPackage` (wipes `LocalState`; bit again
  2026-08-07), restart `RuntimeBroker` (hit 8.8 GB / crashed the box), build with VS
  `MSBuild.exe` not `dotnet build` (MSB4019 — `dotnet` only works from a Developer
  PowerShell), the dember server specifics.
- **"Wrong turns — don't repeat them"** — five documented dead ends, two of which were
  wrong by two orders of magnitude. Highest value-per-line content in the repo; nothing
  else records them.
- **The verified/unverified distinction.** HANDOFF is careful about "build-clean but never
  run" vs. "diagnosed by reading code" vs. "measured for real." COMBINED-PLAN flattens
  this; the focus fix doesn't appear in it at all.
- **The measured numbers** — 3.2 s/page, 23 serial round-trips, ~330 bytes/album,
  1,379.6 KB index, and the 819/931/935 MB → **~100 MB** progression. Every future estimate
  rests on these.
- **The three scalability root causes** (art-per-album not per-tile; a full rebuild per
  `CollectionChanged`; `ReconcileAlbums` O(n²) twice). Without these a regression is
  undiagnosable.
- **The visualizer thread** — 32 scenes, the contract-compliance sweep, 9 scenes over the
  raymarch budget, the chladni/gameoflife bug fixes and their math, the real-Iris-Xe
  finding, the FFT ballistics-rate fix, and the scene-authoring handoff to Noah's fiancée
  (a **parallel thread owned by someone else** — it does not block app work).
  COMBINED-PLAN compresses all of it to two sentences.
- **The keyboard map table** — this is now how the app gets tested without a controller.

### Also dropped from `outsider-insights` by COMBINED-PLAN

- **"No automated tests / no CI" as a distinct workstream** (its Priority 6, with a
  recommended headless scope: refresh success/failure, snapshot reload, merge ranking,
  reconciliation). COMBINED-PLAN only mentions unit tests inside a Phase B exit condition.
- **The "items removed or reframed from earlier drafts" section** — this is what stops
  already-rejected ideas from being re-raised next audit. Worth preserving somewhere.
- The **existing** `SourceRegistry.SaveAsync` swallow-errors finding. COMBINED-PLAN Phase B
  requires the *new* store to surface failures but drops the finding about the store that
  already ships.

---

## Suggested end state (a proposal, not a decision)

1. **`HANDOFF.md` stays the single "read me first" state document.** Unchanged role.
2. **`COMBINED-PLAN.md` becomes the approved roadmap** — after Noah rules on the four
   decisions above, and after a header records what he approved/rejected and when.
   Un-approved items move to an explicit "proposed, not accepted" section.
3. **`outsider-insights.md` stays a static audit record.** Add a status column so findings
   can be marked addressed/accepted/rejected over time rather than silently aging out.
4. **HANDOFF gains short pointers** to the other two so a cold start finds them, plus the
   verified audit findings folded into its own open-items list (the refresh asymmetry, the
   missing `MediaFailed` path, no-tests, the persistence-failure decision).
5. **Delete nothing.** Three roles, three files.

---

## Working notes for whoever picks this up

- Noah is technical (C#/Python/C++) — skip hand-holding, but Xbox-specific tooling is
  genuinely obscure and worth walking through carefully.
- **Ask rather than assume on the four decisions.** They're product calls with real
  consequences, and three of them reverse or extend something he already decided.
- Don't re-litigate the locked architecture decisions in CLAUDE.md's table without naming
  a concrete failure — `outsider-insights` explicitly (and correctly) declines to.
- Recommended model: **Opus 5**, high thinking. This is a judgement/merge task across three
  long documents with conflicting priorities, not mechanical execution.
