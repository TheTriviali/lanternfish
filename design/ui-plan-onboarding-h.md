# Phase H — Onboarding / first run

**Status: APPROVED 2026-08-09, with §3 reversed.** Noah resolved all four questions in §7;
§3's "no persisted state" recommendation was **overturned on his call** and is rewritten
below — onboarding is first-install-only, and the add-then-remove case is handed to the
existing empty-state fallback instead. Building against this.

Design gate per CLAUDE.md's working-pattern rule and COMBINED-PLAN's Phase H
(*"Design gate required before any XAML."*).

**Why this gate is a written spec and not a pixel mockup** (the 7c/G form). Phase H adds
exactly two new screens, and both are re-skins of a layout that was already gated and
approved: `AddSourcePage`'s centered 700-wide column over the 960×540 canvas, plus the
standard bottom hint bar. Steps 2–4 of the flow are the *existing* add-source wizard,
unchanged. What is genuinely new — and therefore what this document is actually about — is
**flow control**: when onboarding triggers, what B does inside it, how the wizard knows it is
running inside onboarding, and what the back stack looks like on exit. None of that is
answerable by looking at art, and per CLAUDE.md's mockup rule the load-bearing parts of a
mockup have to be re-derived from code anyway. Sections 3 and 6 are the parts to read
adversarially.

---

## 1. What Phase H is answering

Noah's framing, preserved in COMBINED-PLAN:

> *the program should not be able to exist in a state where the library is navigable and
> there are no sources.*

Today it can. A brand-new user lands on Home, gets an empty state and an "Add source" button,
and is free to walk into Browse, Search, Settings and every subcategory of a library that
contains nothing. Every one of those screens then has to render a defensible empty state for
a condition that should never have been reachable. The muted "Add a source to get started"
line added 2026-08-08 is the **fallback for a user who escapes the flow**, not a substitute
for it.

**Exit condition:** a first launch cannot reach a browsable-but-sourceless app without a
deliberate skip, and adding a second source is offered once rather than requiring the user to
discover Settings.

## 2. The flow

Four steps. Steps 3 and 4 are existing pages, reached and behaving exactly as they do from
Settings today.

```
  [1] Welcome              new page      OnboardingPage
       │  A on "Add a source"
       ▼
  [3] Add a source         EXISTING      AddSourcePage      (kind picker)
       │
       ▼
  [4] Connect              EXISTING      ConnectSourcePage → QuickConnectPage
       │  source connects
       ▼
  [2] All set              new page      OnboardingDonePage
       │  "Done"                    │ "Add another source"
       ▼                            └──────► back to [3]
     HomePage, back stack cleared
```

Screen **[1] Welcome**

Inherits `AddSourcePage`'s geometry verbatim — vertically+horizontally centered 700-wide
`StackPanel`, 26px SemiBold title, 13px dim subtitle, 76-high cards at 16 gap, bottom hint
bar at `48,0,48,14`. Content:

- Title: **Welcome to Triviali's Xbox Music Player**
- Subtitle: *Add somewhere to play music from. You can add more later in Settings.*
- One card: **Add a source** — *USB drive, Jellyfin, Emby, or Subsonic*
- Second card: **Skip for now** — *the app will be empty until you add one* (§6.2)
- Hint bar: `A Select`

Deliberately **not** a kind picker. Merging step 1 into `AddSourcePage` was considered and
rejected: the welcome has to say what the app is and what a "source" means before offering
four proper nouns, and `AddSourcePage` is also reached from Settings by a user who needs
none of that.

Screen **[2] All set**

Same geometry again. Content:

- Title: **You're all set**
- Subtitle: names what was just added — *"Added Jellyfin (nas.local)."*
- Card: **Add another source** — *Connect a second server or a USB drive*
- Card: **Done** — *Go to Home. You can add more any time in Settings.*
- Hint bar: `A Select`

This is the one-time *"want to add more sources now?"* the plan asks for. It appears **only
inside onboarding** — reaching `AddSourcePage` from Settings still pops straight back to
Settings, as it does today.

## 3. Trigger — first install only

**Trigger:** `!OnboardingPolicy.HasRun && App.SourcesRestored && Library.Sources.Count == 0`.

Two conditions, doing two different jobs, and the split is the whole decision here (Noah,
2026-08-09):

- **`HasRun`** — a new `Core/OnboardingPolicy.cs`, the same `LocalSettings`-backed static
  shape as `AutoLocalSourcePolicy` / `QualityBadgeSettings` / `AmbientVisualizerSettings`.
  Missing key = never run. This is **not** a JSON store, so CLAUDE.md's persisted-schema
  version-range rule does not apply to it; do not invent a schema for one bool.
- **`Sources.Count == 0`** — evaluated *after* `TryAutoAddRemovableSourceAsync`, so a user
  who launches with a music USB in the console has a source already and **never sees
  onboarding at all**. Correct outcome, and it is why the USB case needs no onboarding step
  of its own.

**`HasRun` is set at the end of the first completed launch, unconditionally** — whether
onboarding was shown, skipped, or never triggered because a USB drive was found. It means
*"first run has happened,"* not *"the user completed the flow."* Setting it only on
completion would mean a user who onboarded via auto-detected USB, then pulled the stick, gets
the welcome flow on their *second* launch, which is not a first run by any honest reading.

**What happens to a user with zero sources after that** — the add-then-remove case, plus
pulling the only USB drive. This is deliberately **not** onboarding's problem; it is handled
by Home's empty state and its Add Source button (§5), which is exactly what that fallback
exists for. Two reasons this split is right rather than merely simpler:

1. Re-running a *welcome* flow at someone who has used the app for six months and just
   deleted a server is wrong on its face. They know what a source is; they need a button, not
   an introduction.
2. It makes the Add Source button stop moving. Noah's stated objection to the pre-H state was
   that the button relocates depending on how many sources exist; with onboarding pinned to
   first install, the empty state is the **only** place that button ever lives.

Note "zero sources" is narrower than it looks: a failed reconnect still **registers** the
source (see `SourceReconnect.TryBuildAndConnectAsync`), so a server that is merely down
leaves `Count > 0` and can never be mistaken for a fresh install. Reaching zero takes a
deliberate removal.

**Timing / no-flash.** Home is still the first navigation and still the back-stack root
(App.xaml.cs's existing comment). Onboarding is pushed on top once `SourcesRestoredChanged`
fires and the predicate holds. Home's empty state and its Add Source button are *already*
gated on `SourcesRestored`, so nothing onboarding-shaped paints before the push — the user
sees Home's neutral loading state for the length of the reconnect and then Welcome. No new
suppression logic is needed, but this must be **verified against a real render**, not
assumed, because a visible Home-then-Welcome flicker is precisely the layout shift
PHILOSOPHY.md P2 argues against.

**Timing / no-flash.** Home is still the first navigation and still the back-stack root
(App.xaml.cs's existing comment). Onboarding is pushed on top once `SourcesRestoredChanged`
fires with zero sources. Home's empty state and its Add Source button are *already* gated on
`SourcesRestored`, so nothing onboarding-shaped paints before the push — the user sees Home's
neutral loading state for the length of the reconnect and then Welcome. No new suppression
logic is needed, but this must be **verified against a real render**, not assumed, because a
visible Home-then-Welcome flicker is precisely the layout shift PHILOSOPHY.md P2 argues
against.

## 4. How the existing wizard learns it is inside onboarding

`AddSourcePage` and `ConnectSourcePage`/`QuickConnectPage` currently finish by unwinding to
the frame root (`while (Frame.CanGoBack) Frame.GoBack();`). Inside onboarding they must
finish on **[2] All set** instead.

**Mechanism: one app-level flag, `App.IsOnboarding`,** set when Welcome pushes the wizard and
cleared on Done/skip. The three existing pages branch on it at their single existing exit
point.

Rejected alternative: threading an onboarding flag through the navigation parameters. Those
parameters are already typed and load-bearing (`SourceKind`, `ConnectContext`), so this means
widening two payload types and touching four navigation call sites to carry a value that is
really a property of the *session*, not of the step. The flag has one owner and one lifetime;
the parameter version has four places to forget.

⚠ The flag is app state that changes what a page does on exit — it must be cleared in the
failure paths too (skip, and B out of the wizard per §6.1), not only on the happy path.

## 5. What this retires

- **`BrowsePage`'s "+ Add source" header button** is deleted. It is onboarding-only chrome by
  its own comment, it is the surviving member of the header-overflow bug class that the
  locked-decisions table already blames for two real bugs, and after H it is unreachable in
  normal use.
- **`HomePage`'s empty-state Add Source button stays.** It is the §1 fallback for a user who
  escaped the flow, it sits inside an empty state rather than in contested header width, and
  it is the destination Noah specifically asked for on 2026-08-08 in preference to naming
  Settings. Keeping one of the two and deleting the other is the whole point.

## 6. Focus, back, and the edges

**6.1 — B inside onboarding.** `OnboardingPage` implements `Core/IBackHandler` and
**consumes** B, doing nothing. Welcome is the first thing a new user sees; there is nothing
behind it but an empty Home, and letting B expose that is the exact state H exists to
prevent. B is *not* rebound and not handled in `KeyDown` — it goes through `App.HandleBack`
asking the page, per the rule added 2026-08-08.

Inside the wizard (steps 3–4) B keeps its current meaning — step back — and stepping back off
`AddSourcePage` lands on Welcome, not on Home. Because Welcome consumes B, that is the floor.

`OnboardingDonePage` also consumes B: the source is already added, and there is no coherent
"back" from it.

**6.2 — Skip.** "Skip for now" clears `IsOnboarding`, pops to Home, and leaves the user in
today's behaviour exactly: Home's empty state with its Add Source button. Because `HasRun` is
already set (§3), skipping is permanent — the flow does not re-offer on the next launch.

Noah's read, 2026-08-09, and it is correct: with onboarding pinned to first install, Skip has
almost no scenario left. A fresh install genuinely has no sources, and the USB case never
reaches this screen. It is kept anyway, cheaply, as the escape hatch for a user who wants to
look around before typing a server address — a first-run flow with no exit at all is a worse
failure than the one press it costs. It is deliberately the *second*, plainer card, not a
peer of "Add a source."

**6.3 — Exit to Home clears the back stack.** Both Done and Skip must
`Navigate(typeof(HomePage))` **and clear `rootFrame.BackStack`**, per App.xaml.cs's existing
inherited-constraint comment. Without the clear, B on Home walks a brand-new user back into
the welcome flow.

**6.4 — Initial focus** is the first card, set programmatically on load, matching
`AddSourcePage`.

**6.5 — The connect step can fail**, and already renders its own error inline. Onboarding
changes nothing there; a failed connect leaves the user on `ConnectSourcePage` with B back to
Welcome, and `IsOnboarding` still set. Only a *successful* connect advances to [2].

**6.6 — A USB drive appearing mid-onboarding.** `TryAutoAddRemovableSourceAsync` runs once at
launch, before the trigger, so it cannot fire underneath a live onboarding session. Nothing
to do; recorded so it is not re-discovered as a suspected race.

**6.7 — Error codes.** Both new pages carry `XMP-` codes from `Core/ErrorCodes.cs` for any
user-visible failure, assigned by hand per the append-only rule. No new failure mode is
expected on Welcome/Done, so this is likely zero new codes — stated so that "none" is a
finding rather than an omission.

## 7. Resolved (Noah, 2026-08-09)

1. **Onboarding is first-install-only**, via a persisted `HasRun` flag — §3 rewritten. The
   original recommendation (live predicate, no persisted state) is overturned. The
   zero-sources-later case goes to the Home empty state instead of re-running a welcome.
2. **`App.IsOnboarding` flag**, not threaded navigation parameters — §4 stands as written.
3. **`BrowsePage`'s header "+ Add source" button is deleted**, Home's empty-state button
   stays — §5 stands. Noah's reason is worth recording because it is stronger than the
   header-overflow one already in the doc: *he does not want the Add Source button to move.*
   With H in place it lives in exactly one location, permanently.
4. **B consumed via `IBackHandler`** — §6.1 stands. Noah: keyboard and controller B must
   behave identically, which is what routing through `App.HandleBack` guarantees.

**The tension in the old §7 Q2 dissolved rather than being decided.** It only existed because
onboarding was proposed as the answer to *every* zero-sources state; once it answers only the
first-install one, "must not be escapable" and "must have an exit" stop contradicting each
other.
