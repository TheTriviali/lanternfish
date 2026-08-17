# Outsider Insights — Evidence-Based Review

## Status (updated 2026-08-07, reconciliation follow-up)

This document stays a **static audit record** — findings below are not edited in place.
This table tracks disposition against `COMBINED-PLAN.md` (the approved roadmap) so a
finding can be marked addressed/accepted/rejected without aging out silently.

| # | Finding | Status |
|---|---|---|
| 1 | No automated tests/CI | **Open, narrower than proposed.** Not absorbed as its own workstream — COMBINED-PLAN only requires unit tests as Phase B's exit condition (serialization, unavailable entries, duplicates, candidate ordering, fallback selection). The broader headless suite this finding recommends (refresh success/failure, snapshot reload, merge ranking, reconciliation) has no owner yet. Worth raising again once Phase B lands. |
| 2 | Large-library measurement not yet at target scale | **Scheduled — Phase F.** "Repeat the measured 4,288-album memory run, then make a 20,000-album decision from evidence." |
| 3 | Track-level failover has no consumer | **Scheduled — Phase B**, ahead of Artists per Noah's 2026-08-07 build-order ruling. Phase B explicitly covers both failure phases (pre-queue resolution and mid-playback), closing this finding's "operational half" note too. |
| 4 | Progressive loading vs. incremental refresh conflation | **Partially scheduled.** Newest-first early-stop refresh has no phase yet — folded into Phase F's "launch-refresh policy" decision below. |
| 5 | Backgrounding vs. termination distinction | **Scheduled — Future features table**, "Queue and position resume," after Phase D. |
| 6 | Real-controller focus/queue journey | **Scheduled — new Phase 0**, moved ahead of the Phase A design gate per Noah's 2026-08-07 ruling (this audit's own Priority 1, taken as-is rather than deferred to Phase C/F as the original COMBINED-PLAN draft had it). |
| 7 | Integration matrix (Quick Connect, API-key auth, Emby) | **Scheduled — Phase F.** |
| 8 | Visualizer harness contract debts (`Time` reset, `SmoothAudio` alpha hack) | **Partially done.** The FFT ballistics-rate mismatch this finding didn't originally flag was found and fixed 2026-08-07 (`a77e052`). `Time`-per-scene and the `SmoothAudio`→cbuffer move are still open, tracked in HANDOFF's visualizer section, not in COMBINED-PLAN (correctly — it's a parallel thread, not app scope). |
| 9 | Source-config persistence is silently best-effort | **Open, no ruling yet.** COMBINED-PLAN's Phase B requires the *new* personal-data store to surface failures, but doesn't revisit the *existing* `SourceRegistry.SaveAsync` swallow — this finding's original subject. Still an explicit open decision (retain/retry/notify), not yet made. |

**Priority table below is now superseded by the phase ordering in COMBINED-PLAN's header**
(Phase 0 moved real-controller verification ahead of everything else, matching this
document's own Priority 1) — kept below unedited as the original evidence record.

## Terra — second audit (code-focused)

This pass inspected the current startup, playback, source-persistence, and media-event paths. It adds three specific findings and refines the priorities below.

### Playback only reports failures while constructing the queue

`PlaybackEngine` returns a per-track error when it cannot resolve a source URI or build a `MediaPlaybackItem`, and Library/Search/Album pages render those returned errors. Once an item has been queued, however, there is no application-owned subscription to `MediaPlayer.MediaFailed` or an equivalent playback-failure event. A server that fails after item construction therefore has no central app path for a user-facing error or a retry through the ranked candidate list.

This is the operational half of the existing track-level failover finding. The eventual solution should cover both failure phases: candidate selection/URI resolution and a stream that fails during playback.

### Launch freshness is more aggressive than foreground freshness

After reconnecting saved sources, `App.SilentReconnectAsync` unconditionally calls `MusicLibrary.RefreshAllAsync`. By contrast, the normal foreground path uses `RefreshStaleAsync` and honors the 30-minute freshness interval. This is not necessarily wrong — a fresh launch may be intended to check every server — but it is an explicit policy difference, not an incidental detail.

At the measured library size this may be harmless. At the stated 20,000-album target, it means opening the app can initiate a full crawl even when the cached snapshot is fresh. Decide and document whether that is the intended launch behavior before investing in newest-first early stopping.

### Configuration persistence failures have no user-visible consequence

`SourceRegistry.SaveAsync` intentionally catches write errors, and several settings changes invoke persistence without awaiting an observable result. If a source registry write fails, the current session continues normally but source configuration, source order, or merge preference can revert after restart without an explanation.

This is a deliberate best-effort tradeoff, not a data-corruption claim. It deserves a small product decision: retain the behavior, add a retry, or surface a non-blocking “settings could not be saved” message.

## Review history

This document has had three outside contributors:

- **Haiku** produced the original wide-ranging audit and surfaced the questions worth checking.
- **5.6 Luna** reorganized that audit into decision tracks and a proposed verification order.
- **Terra** performed the final evidence pass: checking the current code, `HANDOFF.md`, `CHANGELOG.md`, `CLAUDE.md`, and `PHILOSOPHY.md`; removing speculation; and correcting claims that were no longer true or were stated too strongly.

The contributors own the review prose, not the project code. “Verified” below means supported by the repository or its recorded test notes; it does not substitute for a new Xbox hardware run.

## Executive view

The application is not short on architecture. It has clear ownership boundaries for source access, cached library state, playback, art, and visualization, with unusually useful documentation beside the code. The remaining uncertainty is concentrated at the runtime boundary: gamepad navigation, real-server variants, Xbox lifecycle behavior, and scale beyond the measured library.

The practical release question is therefore not “what major subsystem is missing?” It is “which existing promises need target-hardware evidence, and which small gaps would make failure behavior clearer?”

## Evidence-backed findings

### 1. The core library pipeline is testable, but has no automated coverage

No test project, test framework reference, or CI configuration is present in the repository. This matters because `MusicLibrary` already exposes deliberate seams — `IUiScheduler` and `ILibrarySnapshotStore` — that allow its refresh, publish, persistence, and offline-state behavior to be tested without UWP packaging. `AlbumMerger` and the collection reconciliation logic also have mostly pure inputs and outputs.

This is an engineering-risk finding, not a claim that the current implementation is incorrect. The code and recorded F5 work have caught real defects; targeted tests would make regressions in the most stateful paths cheaper to detect.

**Recommended scope:** a small headless suite for refresh success/failure, snapshot reload, merge ranking, and in-place collection reconciliation. Do not attempt to emulate Xbox input or media playback in the first test pass.

### 2. Large-library work has a real measurement, but not the final target measurement

The handoff records a real peak of about 100 MB for a 4,288-album Emby library after fixing art lifetime, rebuild coalescing, and reconciliation behavior. That is meaningful evidence and should replace the older audit’s implication that performance was only theoretical.

The stated planning target remains roughly 20,000 albums / 200,000 songs. The repository does not contain a measurement at that scale, so the 4,288-album result is encouraging rather than a guarantee. A repeat run at the known dataset — recording peak and steady-state memory — should precede any extrapolation. A larger synthetic or real dataset can follow if the product decision needs it.

### 3. Track-level playback failover remains an implemented data path without a consumer

`TrackListCache` produces a `TrackMergeResult` containing the ranked candidate tracks, and its own comments state that `PlaybackEngine` does not yet consume those candidates. Playback currently resolves the selected track once; if that resolution fails, it reports/skips the individual track within queue construction rather than trying the next equivalent source. It also has no app-level failure path for a stream that fails after the item has been queued.

This is a genuine resilience gap, especially because the project’s multi-source model is designed around equivalent editions and source outages. It is not a launch blocker if the current failure message is acceptable, but it is the clearest next reliability improvement because the ranking work already exists.

### 4. Two different “incremental” concepts were conflated in the prior audit

**Already implemented:** `MusicLibrary` publishes pages during a full crawl, unions them with served content, and reports crawl progress. The add-source flow no longer waits for the complete crawl before returning to the UI.

**Not implemented:** refreshes still crawl the full source. The proposed optimization — request newest items first and stop after encountering a known item — needs a deliberate `IMusicSource` capability/design decision. It should not be described as a missing progressive-loading feature.

The launch path currently initiates a full refresh after reconnecting sources, while foreground return only refreshes stale sources. Decide whether that difference is intentional before optimizing it. The full crawl remains the correctness fallback.

### 5. Backgrounding and process termination are distinct

The earlier claim that backgrounding itself loses the queue is not supported by the code. On `EnteredBackground`, the app drops the in-memory library index and stops visualizer rendering; `backgroundMediaPlayback` keeps playback alive. On return, it reloads the persisted library index and refreshes stale sources without blocking the foreground transition.

There is, however, no queue serialization or restore path, and `App.OnLaunchedCore` still has a termination-state TODO. Thus a process termination can lose queue and position. That is a bounded product decision — whether restart resume is needed for v1 or later — not evidence that ordinary backgrounding is broken.

### 6. Xbox interaction paths still need the appropriate hardware pass

The focus/reconciliation fixes, queue row removal/reorder behavior, and some Now Playing interactions are documented as build-clean but not yet hardware-verified. Their code is intentional: focus helpers account for stale containers, collection changes avoid a destructive `Clear()`, and the queue handles removal of the active track explicitly. The unresolved question is whether those choices behave as expected with a real controller and UWP focus engine.

This is a verification gap, not a reason to redesign the input system. Test the existing journey first: initial library load, context-menu close, queue-panel open/close, queue mutation, back navigation, and focus after an incremental publish.

### 7. Integration coverage is incomplete, with clearly bounded cases

The recorded state is specific:

- Jellyfin password authentication and local-file playback have real end-to-end evidence.
- Quick Connect needs its human approval leg exercised.
- `ApiKeyAuthStrategy` lacks a live-server check.
- Emby is untested, although its implementation is a small specialization of the shared MediaBrowser source base.

These are compatibility checks, not proof of architectural defects. Keep them in a test matrix rather than inflating them into high-severity product risks.

### 8. The visualizer harness has two real contract debts

The development harness’s documented `Time` contract says time is per scene, but the harness currently accumulates process time and does not reset it in `ChangeScene()`. That makes scene-start timing nondeterministic across scene switches. It is low-risk for perpetual animations, but it should be fixed before authoring scenes that depend on a clean intro or elapsed-scene schedule.

`SmoothAudio` also uses feedback-buffer alpha as scratch storage. The scene-facing API is intentionally stable, so this is a contained host-contract cleanup rather than a demand to rewrite scenes. Move the state to a constant buffer before more scenes are authored against the implementation detail.

### 9. Source configuration persistence is intentionally best-effort

Source registry writes catch their own failures, and some UI callers persist changes without waiting for a result. A failed save does not break the current session, but it can make a source, priority order, or merge preference disappear on the next launch. The tradeoff is documented in the code, so it should be treated as a product/reliability decision rather than an undiscovered defect.

For a player whose sources may take time to configure, a non-blocking save-failure notice or a retry mechanism would provide a more recoverable experience. If the current behavior is retained, document it as intentional.

## Priority and evidence plan

| Priority | Work | Completion evidence |
|---|---|---|
| 1 | Real-controller focus and queue journey | Short Xbox test note covering load, menus, queue, back navigation, and refresh/reconcile |
| 2 | Repeat the known large-library measurement | Peak and steady-state memory for the 4,288-album server; note run count and environment |
| 3 | Playback failure policy and track-level failover | Both pre-queue resolution and an in-progress stream failure try the next candidate or show a clear final error |
| 4 | Launch-refresh policy | Explicit decision on full launch crawl versus stale-only refresh, backed by a measured 20,000-album estimate if needed |
| 5 | Source compatibility matrix | Quick Connect approval, API-key auth, and one real Emby server outcome |
| 6 | Focused headless tests | Automated cases for library state transitions, merge ranking, and reconciliation |
| 7 | Visualizer contract cleanup | `Time` resets per scene and `SmoothAudio` state no longer depends on display alpha |
| 8 | Restart-resume and configuration-persistence decisions | Document termination resume; decide whether failed registry saves need retry or user feedback |

The order puts proof ahead of new surfaces. It also keeps a distinction between user-visible reliability work (failover), low-cost regression protection (tests), and planned product scope (restart resume).

## Items removed or reframed from earlier drafts

The following were removed because they were feature ideas, generic cautions, stale statements, or not supported strongly enough to present as current issues:

- Artist, genre, ratings, lyrics, history, smart suggestions, toast placement, and similar product ideas. They may be worthwhile, but they are not findings from this audit.
- Generic warnings about resource dictionaries, hard-coded template dimensions, LRU stalls, dictionary allocation cost, and other patterns without a live failing instance.
- The claim that progressive publishing/incremental loading was absent. Page-by-page publishing exists; newest-first early-stop refresh does not.
- The claim that ordinary backgrounding loses playback or the queue. The remaining gap is only restart-after-termination persistence.
- The earlier framing of per-profile `ApplicationData` and `PasswordVault` isolation as a likely defect. The project deliberately relies on OS account scoping and rejects simultaneous multi-user playback; a real multi-profile check is optional confidence work, not a blocker.
- Broad concern about harness environment migration and screenshot tooling. Those are workflow limitations, not application defects.

## Scope boundary

This review does not recommend changing the project’s core constraints without new evidence. The no-database choice, persisted library snapshots, visible-tile art loading, source abstraction, and design-before-XAML practice each have project-specific reasoning behind them. Future changes should name the concrete failure they address and state how they will be verified.

**Bottom line:** the app’s main remaining risk is validation of existing behavior on the intended platform, plus a small number of clearly identified reliability and integration gaps. The document is intentionally narrower than the original audit so that it can guide work rather than merely enumerate possibilities.
