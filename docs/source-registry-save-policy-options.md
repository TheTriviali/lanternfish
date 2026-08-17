# SourceRegistry.SaveAsync — failure-policy options

> ROADMAP "Delegate Now" item 2 (owner: DeepSeek V4 Pro, options only). **No behavior changes
> proposed below have been made** — this note drafts the choice for Noah + the coordinator.
>
> ✅ **Coordinator-verified 2026-08-16 (Claude):** every `file:line` claim below was re-checked
> against the current tree — the eleven writers, both swallow sites, the `ReplaceExisting`
> torn-write sequence, the `Task<bool>` precedent, CFG03 as the next free code, and the
> COMBINED-PLAN Phase B quote. All accurate as written. The decision itself is tracked as
> ROADMAP **Q-SAVE** and remains Noah's.
>
> ⚠ This is about **source configuration only** (`SourceRegistry`, `LocalFolder`). The
> personal-data store (`PersonalLibraryStore` → `PersistResult`) already has its own,
> separately-decided, more thorough failure-surfacing policy (COMBINED-PLAN Phase B:
> "personal listening data should not inherit the silent best-effort behavior used by source
> configuration"). The two must not be conflated; nothing here proposes importing the
> `PersistResult` pipeline into source config.

## The decision space, as posed

> "the product decision (retain / retry / non-blocking 'couldn't save' notice) was never made."

Three named options, plus one orthogonal robustness fix that pairs with any of them:

1. **Retain** — keep `SaveAsync` silent best-effort (status quo).
2. **Retry** — retry the write on failure.
3. **Non-blocking notice** — surface a transient "couldn't save" message.

## Where the failure lives today

Two persistence entry points, both funnel into the same swallow site:

- **`SourceRegistry.SaveAsync`** (`Core/Library/SourceRegistry.cs:205-240`) — returns `Task`
  (void), wraps the whole write in `catch { }` (`:236`). All failures are dropped here.
- **`SourceReconnect.UpsertSourceConfigAsync`** / **`RenameSourceConfigAsync`**
  (`Core/Library/SourceReconnect.cs:59-115`) — both funnel into `SaveAsync` (Rename via
  Upsert, `:104`) and therefore inherit the swallow. `UpsertSourceConfigAsync` is the
  add/connect flow's writer; `RenameSourceConfigAsync` is the onboarding rename path.

### Writers / callers, and their current failure visibility

| # | Writer (who triggers a save) | Path | Mutation | Failure visible today? |
|---|---|---|---|---|
| 1 | `SettingsViewModel.MergeDuplicates` setter | `_ = PersistRegistryAsync()` (`SettingsViewModel.cs:270`) | merge toggle | **No** — fire-and-forget, never awaited |
| 2 | `SettingsViewModel.MoveAsync` | `await PersistRegistryAsync()` (`:310`) | reorder priority | No — awaited, but `SaveAsync` is void |
| 3 | `SettingsViewModel.RemoveSourceAsync` | `await PersistRegistryAsync()` (`:328`) | remove source | No |
| 4 | `SettingsViewModel.SetSourceEnabledAsync` | `await PersistRegistryAsync()` (`:357`) | enable/disable | No |
| 5 | `SettingsViewModel.RenameSourceAsync` | `await PersistRegistryAsync()` (`:391`) | rename | No |
| 6 | `AddSourcePage` (local add) | `await UpsertSourceConfigAsync(...)` (`AddSourcePage.xaml.cs:105`) | add source | No |
| 7 | `ConnectSourcePage` (Subsonic) | `await UpsertSourceConfigAsync(...)` (`ConnectSourcePage.xaml.cs:210`) | add source | No |
| 8 | `ConnectSourcePage` (Jellyfin/Emby) | `await UpsertSourceConfigAsync(...)` (`ConnectSourcePage.xaml.cs:574`) | add source | No |
| 9 | `QuickConnectPage` | `await UpsertSourceConfigAsync(...)` (`QuickConnectPage.xaml.cs:105`) | add source | No |
| 10 | `App.TryAutoAddRemovableSourceAsync` (auto-USB) | `await UpsertSourceConfigAsync(...)` (`App.xaml.cs:294`) | add local source | No |
| 11 | `OnboardingDonePage` (rename just-added) | `await RenameSourceConfigAsync(...)` (`OnboardingDonePage.xaml.cs:217`) | rename | No |

All eleven are silent. Note that callers 2–5, 6–11 *do* `await` — but the awaited method
returns `void`/`Task` with no success flag, so the await buys no observability. Caller 1
doesn't even await.

## Failure consequences (blast radius)

- **A lost mutation reverts silently on next launch.** `LoadAsync` (`SourceRegistry.cs:144-198`)
  reads the file; if the write failed, the old content is what survives. So a source the user
  just added vanishes (back to onboarding), a removed source reappears and reconnects from its
  stale credential, a reorder reverts, the merge toggle reverts, an enable/disable or rename
  reverts — each with no explanation.
- **The write is not atomic, so a crash/error can lose *everything*, not just the last edit.**
  `SaveAsync` calls `CreateFileAsync(FileName, ReplaceExisting)` (`:216`) *before*
  `WriteBytesAsync` (`:234`). `ReplaceExisting` truncates the prior file immediately, so a
  process kill or failure between the two leaves a truncated/corrupt `SourceRegistry.json`.
  On next launch `LoadAsync`'s parse fails and returns null ("never configured"), which drops
  the app into the sourceless/onboarding state — **all sources gone at once**, not just the
  one being changed. This is the single most consequential risk and it is not visible from the
  roadmap's wording.

## Options

### Option 1 — Retain (status quo)
Keep `SaveAsync` swallowing. Zero cost; keeps the documented "source config is rebuildable"
tradeoff. Accepts both consequences above, including the all-sources-lost torn-write case.

### Option 2 — Non-blocking notice (recommended)
Change `SaveAsync` to return `Task<bool>` (in-repo precedent already exists:
`VisualizerSettingsStore.SaveAsync` returns `Task<bool>`, `Visualizer/VisualizerSettingsStore.cs:61`).
- **Settings:** `PersistRegistryAsync` returns the bool; on failure show a transient coded
  line on the Sources pane (`XMP-CFG03` is the next free CFG code — `Core/ErrorCodes.cs:216`).
  The merge-toggle fire-and-forget (`:270`) becomes observed.
- **Connect flows:** `UpsertSourceConfigAsync` returns `bool`; callers that already own an
  `ErrorText` surface (`ConnectSourcePage`, `AddSourcePage`, `QuickConnectPage`) show it.
- **Auto-USB (`App.xaml.cs:294`):** keep silently best-effort — it is a convenience with no
  user-facing surface, and surfacing there would be noise on launch.
- Cost: small–medium. One signature change rippling to ~8 call sites, plus one Settings status
  line. No retry, no persisted-format change, no new store.
- Does **not** import `PersistResult`; a bool + a transient line is the whole mechanism.

### Option 3 — Retry
Retry the write a bounded number of times (or on the next mutation). Cost medium, value low:
most `LocalFolder` write failures are persistent (disk full, permissions), so retry rarely
recovers — and without Option 2 the user is still blind to the failure. Not recommended on
its own; at most a thin add-on if Option 2 is chosen.

### Option 4 — Atomic write (orthogonal, recommended regardless)
Write to a temp file (`SourceRegistry.json.tmp`) then move/rename into place, so a crash can
never truncate the last good registry. Self-contained in `SourceRegistry.cs`, no UI, no
signature change, no product decision. This is the only change that addresses the
all-sources-lost blast radius, and it is worth doing even if the surfacing decision lands on
"Retain."

## Recommendation

**Option 2 (non-blocking notice) + Option 4 (atomic write).** Option 2 restores the app's
"a save failure is observable" ethos for source config without importing the heavier
personal-data pipeline; Option 4 removes the torn-write regression regardless of what
surfacing is chosen. Option 3 adds little on its own.

## Housekeeping note for the coordinator

The roadmap item cites "COMBINED-PLAN Decision 5" as an input. Decision 5 in that file is the
Artists/Songs/jump-bar design gate (`COMBINED-PLAN.md:148`); the "personal data must not
inherit silent best-effort" principle the item is contrasting against is actually **Phase B**
(`COMBINED-PLAN.md:309-314`). Worth correcting the pointer when this lands.
