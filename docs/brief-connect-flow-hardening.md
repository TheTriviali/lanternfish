# Brief — Add-source flow: prove the server before asking for credentials

**Status: ✅ C1–C4 ALL BUILT 2026-08-15. Written the same day from a hands-on report.**
What remains is **evidence, not build work**: Noah's hands-on pass on the reworked flow, and
Quick Connect end to end (§C4's warning — still never exercised). See CHANGELOG's two 2026-08-15
C-entries and [`ROADMAP.md`](../ROADMAP.md). Confirmed live from the dev box against
`192.168.1.20:8097`: `/System/Info/Public` → 200, `ProductName: "Jellyfin Server"` 10.11.11;
`/QuickConnect/Enabled` → `true`; a bad password on `/Users/AuthenticateByName` → clean 401;
the same host over `https` → TLS handshake failure.

Read [`CLAUDE.md`](../CLAUDE.md) first (every session does). Ordering authority is
[`ROADMAP.md`](../ROADMAP.md), where this is **C1–C4**. This brief is self-contained for the task.

---

## What happened

Noah tried to add his Jellyfin server (`192.168.1.20:8097`) and reported two things:

1. **"It's crashing when I try to add my Jellyfin server."** A debugger-visible
   `System.ArgumentNullException: 'Null strings may not be marshalled in Windows Runtime
   arguments.'`, with VS stopped on `ErrorText.Text = error;` in
   `ConnectSourcePage.PasswordConnectButton_Click`.
2. **"It's not showing the Quick Connect in the flow anymore."**

He then found the cause of his own symptom: **he typed `https` where the server speaks `http`.**

That single mistake produced both symptoms, and the flow gave him no way to know:

- The Quick Connect probe could not reach the server over TLS, so it returned `false`, so the
  card was hidden — indistinguishable from "this server has Quick Connect turned off."
- The wizard then let him walk forward into the password panel and type credentials for a server
  it had already failed to reach, and the eventual failure crashed instead of explaining.

> Noah's own framing, which is the design principle for this whole brief:
> *"if the quick connect button isn't coming up it must be an invalid server or non reachable
> right, so shouldn't we just throw an error in that instance rather than letting them continue to
> put credentials for a faulty server address? otherwise there's no reason to not make the whole
> login process just 1 page in the first place."*
>
> That is the correct test to hold this flow to. **A multi-step wizard only earns its extra steps
> if each step validates something.** A URL step that accepts anything and hands you to a
> credential step is worse than one page, because it costs a press and buys nothing.

⚠ **Quick Connect itself has never been tested end to end.** Noah flagged this separately. Do not
treat "the card appears" as proof the path works; see **C4**.

---

## C1 — The crash: never marshal a null string into a WinRT property

> ✅ **BUILT 2026-08-15. Do not rebuild — read this, then go to C2.**
> The brief's suspicion was right: the reported throw site is impossible, confirmed by reading
> every path into it. Rather than guess the real one, the whole `async void` class was closed —
> `ConnectSourcePage.Guarded`, `QuickConnectPage`'s fire-and-forget tail, `AddSourcePage`'s local
> path, plus the `?? string.Empty` sweep and codes `XMP-SRC02`–`SRC05`. See CHANGELOG's
> 2026-08-15 C1 entry. ⚠ **The original fault was never reproduced**, so the crash is survivable
> and legible, not proven gone — and **C2 is what actually prevents it being reached.**

**Severity: highest. It is a hard crash in onboarding, the first thing a new user does.**

`TextBlock.Text = null` throws `ArgumentNullException` ("Null strings may not be marshalled in
Windows Runtime arguments") — a plain C# null assignment that is fine in any non-WinRT codebase.

⚠ **Do not fix this from this brief's reading alone.** Reading the code, the reported null looks
impossible: `ConnectSourcePage.TryConnectAsync` returns a non-null message on all three of its
failure paths, and `ConnectMediaBrowserAsync` only ever returns `(false, error)` from that value.
So one of these is true and you need to know which:

- the exception is thrown somewhere else and the debugger surfaced the nearest user-code frame
  (very possible — this is an `async void` handler resuming after an `await`); or
- a path exists that the reading missed.

**First action: reproduce it and press "Show Call Stack" in that exception dialog** (or Debug →
Windows → Call Stack). Repro is exactly Noah's: enter `https://<a-host-that-only-speaks-http>`,
continue, choose password, sign in. Fix what the stack actually names.

Then do the cheap sweep regardless, because it is correct independent of the root cause:

- Every assignment to a `.Text` property from a `string?` gets a `?? string.Empty`. Start with
  `ConnectSourcePage` (`ErrorText`, `BusyText` — the latter is already guarded, copy its shape),
  then grep the other wizard pages: `AddSourcePage`, `QuickConnectPage`, `OnboardingPage`,
  `OnboardingDonePage`.
- ⚠ This is a general trap, not a ConnectSourcePage one. When it is understood, add it to
  `CLAUDE.md`'s coding conventions with the real mechanism, in one bullet.

**A user-visible failure needs an error code** (`Core/ErrorCodes.cs`, append-only — never
renumber, never derive). "Couldn't reach the server" from the add-source flow does not have one
today; add it and use it.

---

## C2 — Prove reachability at the URL step, and never advance past a server we could not reach

This is the substance of Noah's point. Today `ContinueButton_Click` parses the URL, fires a
Jellyfin-only Quick Connect probe whose result only controls one card's visibility, and advances
unconditionally.

**Required behaviour at Continue:**

| Outcome | What the user sees |
|---|---|
| Reachable, and it answers like the expected server kind | Advance to the method picker |
| Reachable, but does not look like Jellyfin/Emby | Stay. "Reached `<host>`, but it doesn't look like a Jellyfin server." |
| Not reachable | Stay. Say so, with the address, and offer the scheme retry (**C3**) |
| Timed out | Stay. Existing 15s `ConnectTimeout` wording, which is already good |

⚠ **Do not implement this by attempting a full `ConnectAsync`** — that needs credentials the user
has not given yet. Use an unauthenticated endpoint both server families expose (`/System/Info/Public`
is the usual one; verify against the real server rather than trusting this line). It also answers
"is this actually Jellyfin/Emby" for free, which is the second row of that table.

⚠ **Emby's `PathPrefix` participates in the probe.** A server behind `/emby` is unreachable
without it, so the probe must use the same base+prefix composition the real source would.

**Keep the wizard's shape.** Do not collapse to one page. Noah's sentence is a conditional — the
steps are fine *if they validate* — and step 1 becomes genuinely load-bearing here. If a later
session still wants one page, that is a separate design decision, not a consequence of this fix.

---

## C3 — The scheme retry: this is the fix for the actual thing that bit him

Someone who types `https://192.168.1.20:8097` at a plain-HTTP server should not have to guess.

- On an unreachable result where the user typed an **explicit `https://`**, retry once over
  `http://` and, if that succeeds, say so and offer it: *"Couldn't reach it over https. It answered
  over http — use `http://192.168.1.20:8097`?"* Accepting rewrites the field and continues.
- Do **not** silently downgrade. Quietly moving someone from TLS to plaintext without telling them
  is wrong, and this app stores a credential against that address.
- The reverse (typed `http`, only `https` answers) is worth the same treatment and is free once
  the first exists.
- ⚠ `TryParseUrl` already defaults a **scheme-less** entry to `http://`. That is unchanged and
  still right. This is only about an explicitly-typed scheme that fails.

---

## C4 — Quick Connect: make "unavailable" mean one thing, and then actually test it

`JellyfinSource.ProbeQuickConnectEnabledAsync` returns `false` for **four** different situations:
unreachable, not-a-Jellyfin-server, malformed response, and the server genuinely answering
`false`. Only the last one means "this server doesn't offer Quick Connect." That collapse is what
made a wrong URL look like a missing feature.

- Split the return into at least *available* / *declined by the server* / *could not ask*. Once
  **C2** lands, "could not ask" cannot reach the method picker at all — but the probe should still
  not lie about which it was.
- When the server declines, the method picker should **say** the server has Quick Connect turned
  off, rather than silently showing one fewer card. A card that is simply absent is
  indistinguishable from a bug, which is exactly the report that produced this brief.

⚠ **Then test the Quick Connect path end to end** — Noah has never exercised it, and it is the
one auth route with a second page, a polling loop with an up-to-5-minute wait, a cancellation
path, and a "sign in with a password instead" fallback that now also carries the source nickname
through `ConnectContext`. Treat it as unverified code, not as working code with an unverified UI.

---

## Definition of done

1. Debug **and** Release x64 `SideloadOnly` both build clean; Release logs `Processing application
   code` and `Generating native code`.
2. `dotnet test Lanternfish.Personal.Tests` and `Lanternfish.Player.Logic.Tests` still green
   (75 and 125 at time of writing).
3. **The original repro no longer crashes**: `https://` at a plain-HTTP server produces a readable
   error at the URL step and never reaches a credential panel.
4. A real add of Noah's Jellyfin server (LAN address, port 8097, his own credentials) succeeds,
   including Quick Connect if the server offers it.
5. Any deviation from this brief is recorded in `CHANGELOG.md`, per `CLAUDE.md`'s rule that the
   docs and the build must not silently disagree.

## Out of scope

The Subsonic panel's own flow beyond the null-string sweep; the source-naming work (shipped
2026-08-15); anything in the Player. If the fix seems to need one of those, say so rather than
widening.
