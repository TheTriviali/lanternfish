# Verifying a layout against a real render on the dev box

Reference procedure, extracted from the Phase I session (2026-08-09). CLAUDE.md's *Running it
on the dev box* section is the summary; this is the working detail, including two things that
silently produce a **wrong** answer rather than an error.

Since design gates went off for frontend work, the render **is** the verification step — so it
has to be trustworthy. In the Phase I session it caught two bugs that survived writing and
re-reading the code (an overscaled ambient layer painting outside the canvas, and a bound
`ArtBitmap` that nothing ever assigned), plus the album grid's clipped second row.

---

## 0. Scope — what this is for, narrowed 2026-08-14 (Noah's call)

**Capture static layout. Do not drive multi-step interaction flows.**

Look at what the render check has actually caught here: the grid-tile slot math, the ambient-bed
overflow washing the letterbox bars, the clipped second-row captions, the duplicate right-side
visualizer. **Every one was static layout, visible in a single screenshot of a page at rest.**
That is the cheap part — launch, capture, measure — and it is the part that pays.

Driving *input* through the app (long injected key sequences to reach a state, needing a real
library and real playback to get there) is a different activity that shares the name. It has
never caught a bug on this project, it burns a lot of session budget guessing where focus
landed, and it needs real music and a real controller — which is Noah's setup, not the agent's.

So:

- ✅ Launch, screenshot a surface, measure it, check a non-16:9 window for bleed.
- ✅ Ask **Noah** to put the app in the state you need (e.g. "get a song playing on Player") and
  say so plainly, rather than trying to drive it there.
- ❌ Long `keybd_event` sequences to walk menus and destinations.
- ❌ Treating interaction behaviour as agent-verifiable on the dev box at all.

Behaviour that can only be confirmed by pressing buttons goes to Noah's hands-on pass or the real
hardware pass, and gets reported as **unverified** until then — never as "verified" on the
strength of the code reading. Reasoned review is still worth doing and finds real bugs; it just
has to be labelled as reasoning, not as a render result.

---

## 1. Build, expand, bump, register

`msbuild` does **not** refresh `bin\x64\Debug\AppX` — that loose layout comes from VS's *Deploy*,
and this csproj has no `Deploy` target. The built `.msix` **is** current; it's a zip.

```
1. Stop the running app first.        Get-Process Lanternfish | Stop-Process -Force
2. Delete and re-extract the layout.  (a stale file left behind is a stale file served)
3. Delete AppxSignature.p7x.
4. Bump Identity/@Version in the EXPANDED layout's AppxManifest.xml.
5. Add-AppxPackage -Register <layout>\AppxManifest.xml
6. CONFIRM: (Get-AppxPackage -Name <id>).InstallLocation and .Version
```

Use the loose-development registration form above exactly. Do **not** add
`-DisableDevelopmentMode`: that parameter selects re-registration of an already staged package,
and against the scratch loose layout it can fail with the misleading
`manifest is not in the package root` / `0x80073CF9` error before examining the app payload.

⚠ **Step 4 is not optional and step 6 is not paranoia.** Registering a *different folder* at the
*same version* returns exit code 0, prints nothing, and leaves the previous registration serving.
You then screenshot the old build and believe it. Bump the version in the expanded layout only —
never in the repo's `Package.appxmanifest`, so there is nothing to revert.

⚠ **Never `Remove-AppxPackage`** to force a refresh. It wipes `LocalState`: every configured
source and every saved credential.

⚠ **Identity name is `Triviali.Lanternfish`** (`PackageFamilyName`
`Triviali.Lanternfish_pz8syg63sy9d8`); launch with `shell:AppsFolder\<PackageFamilyName>!App`.

The older `91865b41-253a-41a9-a744-d0ca540a1b55` name in this doc was **stale** — the Store
association renamed the package Identity, and a pre-rename registration under the GUID name can
still be installed. That combination reproduces the silent-stale trap in its nastiest form:
`Add-AppxPackage -Register` reports success, `Get-AppxPackage -Name 91865b41-...` then shows the
OLD version at an OLD path, and it looks exactly like the registration failed. It did not — it
registered a *different package*. **Query the name that is actually in the layout's
`AppxManifest.xml`**, not a name remembered from a previous session (corrected 2026-08-14).

⚠ **A scratchpad-backed registration is temporary.** If the layout folder is cleaned up, the
installed app breaks. Re-register from a durable path if it needs to survive the session.

---

## 2. Capturing the window — use `PrintWindow`, not `CopyFromScreen`

CLAUDE.md records that screenshot verification "returned unrelated content instead of the
window's pixels once." That is reproducible and it has a cause and a fix.

- **`Graphics.CopyFromScreen` copies the SCREEN**, not the window. If anything is on top of the
  app — and `SetForegroundWindow` is *ignored* unless the calling thread already owns the
  foreground, so it usually is — you get a perfect screenshot of the wrong application. It fails
  silently and plausibly. This is what produced the "unrelated content" report.
- **`PrintWindow(hwnd, hdc, 2)` asks the window to render itself.** The `2` is
  `PW_RENDERFULLCONTENT` and is **required** — UWP windows render through DirectComposition and
  come back blank without it. Works while occluded.

The window is owned by `ApplicationFrameHost`, so find it by title, never by the
`Lanternfish` process (whose `MainWindowHandle` is 0):

```powershell
Get-Process ApplicationFrameHost | Where-Object MainWindowTitle -like '*Music Player*'
```

Match on `*Music Player*`, not the full name — it contains a typographic apostrophe.
Call `SetProcessDPIAware()` in the capture script or the window rect and screen coords disagree.

---

## 3. Driving it with the keyboard

To reach a screen that isn't the launch page, the app must genuinely be foreground. The
foreground lock is lifted by attaching the calling thread's input queue to the current
foreground thread:

```powershell
AttachThreadInput($me, $foregroundThread, $true)
ShowWindow($h, 9)            # SW_RESTORE
SetForegroundWindow($h)
AttachThreadInput($me, $foregroundThread, $false)
```

Then `SendKeys`. From Home's first focus (the feature card's primary button):
`{UP}` reaches the nav row, `{RIGHT}` steps a tab, and **space activates** — `{ENTER}` did not.
The same three keys then switch Browse subcategories.

⚠ Don't do this while Noah is using the machine without saying so; it steals focus and
`MinimizeAll()` hides his windows.

### Reaching a screen that only a gamepad button opens

Some destinations have **no keyboard equivalent at all** — the Player is reached only by
`VirtualKey.GamepadView` (`HomePage.xaml.cs`), and `SendKeys` cannot produce it. Don't add a
test-only key binding to get there; **inject the real gamepad virtual key** instead, so the
capture exercises the shipping code path:

```powershell
# Windows maps gamepad buttons to vkeys 0xC3-0xDF. GamepadView == 208.
[Kb]::keybd_event(208, 0, 0, [IntPtr]::Zero)   # down
[Kb]::keybd_event(208, 0, 2, [IntPtr]::Zero)   # up (KEYEVENTF_KEYUP)
```

Neighbours on that range, if another one is ever needed: `GamepadA` 195, `B` 196, `X` 197,
`Y` 198, `RightShoulder` 199, `LeftShoulder` 200, D-pad Up/Down/Left/Right 203-206,
`Menu` 207, `View` 208.

### Two timing traps that look like failures and aren't

- **The frame-host window exists with an EMPTY title for several seconds after launch.** A
  fixed `Start-Sleep` then a title match reports "window not found" against an app that is
  starting perfectly well. **Poll for the title**, don't sleep-and-hope.
- **The first launch after re-extracting the layout can die with
  `FileLoadException: ... Access is denied`** on the app's own exe (surfacing as a `0xe0434352`
  crash in the event log). It is a transient file-lock/ACL artifact of overwriting the layout,
  not a code fault — **just launch it again**. Seen twice in one session, cleared on relaunch
  both times. Check `Get-WinEvent -LogName Application` before concluding your change crashed
  the app.

### A swap chain DOES capture

`PrintWindow(hwnd, hdc, 2)` returns the live D3D11 swap-chain content, not a black hole —
confirmed 2026-08-09 against the GPU visualizer. So the render check is valid for the scene
layer too, which was not obvious in advance (independent flip-model swap chains are composited
by DWM and can come back empty in other capture paths).

---

## 4. Turning pixels into layout units

⚠ **Do not assume the window is the canvas.** Everything sits in a `Viewbox` over a 960×540
canvas, and the dev-box window is usually **not** 16:9 — so the canvas is letterboxed inside it
and the canvas origin is *not* the client origin. Getting this wrong shifts every measurement.

Calibrate from a known on-screen object instead. The bottom chrome panel is ideal: it is exactly
74 epx tall, at canvas y 442..516, on every browsing page.

```
scale   = panelHeightPx / 74
canvasY = panelTopPx - 442 * scale
epx     = (px - canvasY) / scale
```

Scan a vertical line for the panel's edges rather than eyeballing them — its raised fill is a
clean luminance step against the ground.

⚠ **A non-16:9 window is an asset, not a nuisance.** The letterbox bars are what made the
Phase I ambient-bed overflow visible at all: a UWP `Grid` does not clip its children (and neither
does a `Border` without a `CornerRadius`), so an overscaled child paints straight out through the
Viewbox. On a 16:9 window that bug is invisible. **Check a non-16:9 window on purpose.**

---

## 5. What this cannot tell you

- **Not a hardware pass.** Dev Mode's memory limits are not retail's, the GPU is not the
  console's, and gamepad focus behaviour on a real controller is untested by any of this.
- **Not a legibility check.** Ten feet from a TV is the only place that question gets answered;
  see HANDOFF's TV look-at.
