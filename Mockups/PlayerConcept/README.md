# Lanternfish Player concept mockup

This is an isolated UWP app for reviewing the next Player design. It does not touch the shipping
`XboxMusicPlayer` project, playback engine, navigation, persistence, or provider contracts.

## Status

Second review pass, built from Noah's feature brief and the approved Figma form on 2026-08-11.
This is still a concept, not production code. Its represented behavior is now consolidated in the
canonical [`../../design/player-vnext-spec.md`](../../design/player-vnext-spec.md); use that spec for
implementation details and this scaffold for form/interaction review. It intentionally uses sample
tracks, one synthetic background visualizer, and illustrative lyric/browser content.

![Current non-16:9 render](player-concept-preview.png)

## Interaction represented

- A selects the focused control. The first direction enters the ribbon at Play; Left/Right then
  crosses all three groups, and Down moves to the seek bar.
- Tap X to focus Visualizers; hold X for 500 ms to open Visualizer Options. Tap Y to focus
  Karaoke; hold Y for 500 ms to enter Karaoke.
- B closes one temporary surface or destination and returns focus to its trigger. Full-screen B
  exits immediately even when its compact UI is hidden.
- Queue and Lyrics temporarily occupy the right side and are mutually exclusive. With neither
  open, that container disappears and the single full-background visualizer shows through. Focus
  enters the panel automatically; B returns to the corresponding ribbon button.
- Expanded Queue, Lyrics Focus, Karaoke, and the full-screen visualizer are separate, non-stacking
  destinations over uninterrupted simulated playback.
- Dynamic, Timed, and Off are the automatic visualizer modes. Manual previous/next/random remains
  available in every mode. Automation uses a no-repeat shuffle bag and a true opacity crossfade.
- Favoriting a disabled scene enables it. Disabling a favorite removes the favorite. If
  Favorites-only has no favorites, a quiet warning and a small curated fallback set are used.
- Volume occupies the former EQ position for this pass and opens a vertical slider. Fine Seek,
  quick-add playlist, delayed metadata marquee, expanded queue actions, and lyric web-search
  placeholders are also interactive.

## Deliberate boundaries

- Karaoke is lyric/visualizer-first. Microphone monitoring, suppression, and EQ are later phases;
  the concept never records or saves microphone audio.
- Browser content is a visual placeholder. Production should use the classic UWP `WebView` in the
  right square, with an expandable view and an explicit handoff to the system browser.
- Lyrics model server/LRC timing and show word-level behavior only when cue data exists. There is
  no automatic alignment or lyric editing in this pass.
- Scene thumbnails and synced settings are future work; settings represented here are local.

## Build

```powershell
& 'C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe' `
  'Mockups\PlayerConcept\Lanternfish.PlayerConcept.csproj' `
  /p:Configuration=Debug /p:Platform=x64 /v:m /nologo
```

Build Release as well with `/p:Configuration=Release /p:UapAppxPackageBuildMode=SideloadOnly`.
Release verification must include both `Processing application code` and `Generating native code`.
