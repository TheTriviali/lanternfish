# UX audit — pages (excluding Home & Player), 2026-08-15

Scope: every page except `HomePage` and `NowPlayingPage` (Player). Sources of truth were the
live `.xaml` + `.xaml.cs` for `BrowsePage`, `SearchPage`, `SettingsPage`, `AlbumPage`,
`ArtistPage`, `PlaylistPage`, `TrackInfoPage`, `AddSourcePage`, `ConnectSourcePage`,
`QuickConnectPage`, `OnboardingPage`, and `OnboardingDonePage`.

> ⚠ **This is reasoned code review, not a render-verified pass.** None of these pages was
> captured or controller-tested. Findings are static reads of layout and focus/input wiring
> (where this repo's real bugs have historically lived), but per the house rules they are
> labelled as reasoning, not as a render result. Items that touch pixel geometry or focus
> order carry a "render owed" note and should be confirmed against a real capture before
> being called fixed.

Findings are grouped by theme. Each entry states the finding, evidence (`file:line`),
recommended fix, and estimated scope. Severity is a judgement call, not a gate.

---

## A. Primary-action visual hierarchy is inconsistent

**A1 — PlaylistPage lags the AlbumPage button-tier rework.**
`PlaylistPage.xaml:51-64` renders `Play` and `Shuffle` as two identical transparent
chrome-stroke buttons with ink labels. This is precisely the problem fixed on AlbumPage on
2026-08-15 (`AlbumPage.xaml:68-92`), whose comment records that "the three were visually
IDENTICAL … so the screen's primary action was indistinguishable from a navigation link
sitting two buttons to its right." PlaylistPage's header has the same defect: its primary
action (Play) reads as a peer of Shuffle.

- **Recommended:** apply the same three-tier language — `Play` accent fill + neon aura
  (primary), `Shuffle` chrome stroke / ink (secondary) — to PlaylistPage's header row.
- **Scope:** small, single page. Focus visuals should follow the AlbumPage pairing
  (ink ring on the filled button, accent ring on the outlined one).
- **Render owed:** the aura's vertical bleed (−3 epx on AlbumPage vs −5 on Home's card) was
  tuned for AlbumPage's tight hero; verify it clears PlaylistPage's 56 epx header without
  crowding the entries list below.

**A2 — No shared "primary button" treatment.**
The tier language is re-derived per page. AlbumPage and PlaylistPage (after A1) would each
carry their own copy of the accent-fill + aura + focus-visual pairing.

- **Recommended:** extract a shared `Style`/`DataTemplate` in `Styles/` (alongside
  `SharedTemplates.xaml`) for the primary vs secondary vs tertiary button tiers, and point
  both detail pages at it.
- **Scope:** medium; touches the two pages above. Worth doing only if more primary-action
  rows are expected (the Player vNext ribbon may be the next consumer).

---

## B. The hint bar advertises inert or state-inaccurate actions

**B1 — Settings/Sources: `A = Open` is a no-op on every source row.**
The Sources pane's bottom-left hint is `A Open` (`SettingsPage.xaml:432`), but the handler
documents that "A on an existing source row … is deliberately a no-op rather than a dead-end
navigation" (`SettingsPage.xaml.cs:62-65`). On a gamepad the *first and most prominent* hint
does nothing for the primary content of the pane, which reads as broken hardware.

- **Recommended (two options):**
  1. Give A a real action — a per-source detail screen, or A opens the rename prompt /
     the Menu overflow. Larger effort, most honest.
  2. Cheapest honest fix: stop advertising `A Open` while the Sources pane is active
     (bind the hint's `Visibility` to `IsSourcesSelected` inversely, or replace the label
     with one that reflects a real action).
- **Scope:** small-to-medium depending on the option chosen.

**B2 — Search: `X = Clear query` shown when it does nothing.**
The bottom hint bar always shows `X Clear query` in the center zone
(`SearchPage.xaml:230`), but X only fires when the query is non-empty
(`SearchPage.xaml.cs:84`, `GamepadX && !string.IsNullOrEmpty(QueryBox.Text)`). The idle
empty-state *also* prints "Press X to clear a query" under the recent searches
(`SearchPage.xaml:185`) while the query is already empty — an instruction to do a thing that
is currently impossible.

- **Recommended:** gate the `X Clear query` hint on a non-empty query, and remove the
  "Press X to clear a query" line from the empty/idle prompt (or only show it while a query
  is present).
- **Scope:** tiny. `X` itself stays correct; only the advertising changes.

**B3 — ConnectSourcePage: `A = Select` is wrong on the form panels.**
The bottom hint bar reads `A Select` / `B Back` (`ConnectSourcePage.xaml:205-206`),
inherited from AddSourcePage. That label is correct only on the auth-method *picker* panel.
On the URL / password / API-key panels, A activates the Connect/Continue button — a
different verb.

- **Recommended:** make the A hint context-aware per visible panel (e.g. `A Continue` /
  `A Connect` on form panels, `A Select` on the method picker).
- **Scope:** small; the page already swaps panels in code-behind, so the hint can follow
  the same switch.

---

## C. Bottom-chrome layout drift

**C1 — AlbumPage is the only browsing page with a single left-anchored hint stack.**
`AlbumPage.xaml:198-205` uses one `StackPanel` of five hints (`A Play track`, `X Play album`,
`Menu Options`, `View Player`, `B Back`), while every other browsing page uses the shared
3-zone left/center/right `Grid`. `B Back` therefore sits left-of-center instead of
right-aligned, and `View Player` is not in the center zone — breaking muscle memory and the
app's own documented convention (CLAUDE.md: "hint bars / bottom chrome should use real
left/center/right zones").

- **Recommended:** convert to the same 3-column grid (A/X left, View+Menu center, B right).
- **Scope:** trivial, cosmetic-only.

**C2 — QuickConnectPage uses a margin-as-spacer for the "password instead" link.**
`QuickConnectPage.xaml:40` positions the link with `Margin="240,0,0,0"` inside a horizontal
stack with the `B Cancel` hint — the hand-tuned margin-as-spacer pattern the repo explicitly
warns against (it breaks when an entry is added/removed).

- **Recommended:** move the link into a proper right-zone (e.g. the same 3-zone grid used
  elsewhere), so it doesn't collide with the hint label at other scale factors.
- **Scope:** trivial. Flag-only; lowest priority in this list.

---

## D. Settings action discoverability (known trade-off — re-confirm, not change)

Enable/disable, refresh, rename, reorder, and remove are all reachable on a gamepad only via
Menu's contextual overflow; the row's `ToggleSwitch` and refresh glyph are
`IsTabStop=False` and mouse/pointer-only (documented at `SettingsPage.xaml:34-46` and
`SettingsPage.xaml.cs:67-73`). This is a deliberate, documented button-budget decision
(X/LB/RB are taken, Y is reserved, B is back).

- **Assessment:** acceptable and defensible. The row's state dot + label make the current
  state scannable without the toggle being focusable. This is flagged so the decision is
  re-confirmed rather than silently re-litigated; no change recommended unless B1's
  "give A a real action" work lands, which would be the natural moment to revisit it.

---

## E. Miscellaneous polish (opportunistic)

- **E1 — Settings shows the reorder hint twice.** The inline `SOURCES` header row shows
  `LB/RB Reorder priority` (`SettingsPage.xaml:268-269`) and the bottom bar repeats
  `LB/RB Reorder` (`SettingsPage.xaml:435-437`). Redundant but harmless; consider dropping
  the inline copy since the bottom bar is the conventional home for controller hints.
- **E2 — TrackInfoPage has no `A` hint and a single-purpose scroll hint.** The facts
  scroller is the page's only focusable element (correct — documented at
  `TrackInfoPage.xaml:18-23`), and the hint bar shows `DPadDown Scroll` / `Menu Options` /
  `B Back`. Accurate as-is; no action unless a quick-win is wanted.

---

## Suggested order

1. **A1** (PlaylistPage primary button) — most visible, small, closes a just-introduced
   inconsistency.
2. **B1 + B2** (inert `A Open` in Settings, dead `X Clear query` in Search) — the hint bar
   is the gamepad on-ramp; these are the "trust the hints" fixes.
3. **C1** (AlbumPage hint grid) — trivial consistency.
4. **A2, B3, C2, E1** — opportunistic.

Each fix should follow the existing conventions in CLAUDE.md (reconcile in place, no
`IsEnabled=false` on XYFocus targets, `Focus()` return checked, `IBackHandler` for B).
Items A1 and C1 need a real render before being called done.
