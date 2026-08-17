# Player vNext — technical research and platform constraints

**Researched:** 2026-08-11  
**Product authority:** [`../design/player-vnext-spec.md`](../design/player-vnext-spec.md)

This note records the evidence and repository seams behind the Player vNext specification. It is not
a second requirements document. If wording here conflicts with the canonical spec, the spec wins;
update both when new evidence changes a decision.

---

## 1. Lyrics capability matrix

**Implementation status, 2026-08-14:** the portable `LyricDocument` model, LRC/ELRC parser,
metadata normalization/match scoring, deterministic cache-key input, OpenSubsonic/Jellyfin JSON
normalizers, versioned cache codec, and latest-request/prefetch policy are implemented and tested.
Production now has OpenSubsonic, Jellyfin, and local-sidecar adapters; Emby deliberately performs
no guessed lyric request until an official retrieval contract exists. The bounded
UWP cache; app-owned cancellation/current-track scheduling; and paint-only overlay binding. Live
server/sidecar verification is still owed. “Lyric scraper” in conversation means this provider
chain; it does not authorize arbitrary HTML crawling.

| Source | Available signal | Normalization target | Implementation rule |
|---|---|---|---|
| OpenSubsonic | `getLyricsBySongId`; structured lyrics may include `enhanced=true`, line timing, `cueLine`, and UTF-8 byte offsets for words/syllables | Unsynced, line, or word timing | First network provider for Subsonic/OpenSubsonic sources; preserve byte-offset semantics before converting to .NET character ranges |
| Jellyfin | Music sidecars include `.lrc`, `.elrc`, and `.txt`; recent server clients expose audio-lyrics endpoints | Unsynced, line, or word depending on content | Probe by server capability/version and fall through cleanly on 404; do not require remote-download mutation |
| Emby | Server documentation supports external/sidecar lyrics for music | Primarily unsynced/line; retain richer cues if returned | Use a source adapter only when the connected server contract exposes retrieval; do not guess endpoints or write to the server |
| Local/USB | Adjacent `.lrc`, `.elrc`, `.txt` under the granted storage item/tree | Unsynced, line, or word | Resolve through `StorageFile`/future-access permissions, not unrestricted path assumptions |
| External metadata lookup | Title/artist/album/duration response can contain synced and unsynced text | Unsynced or line timing unless richer cues exist | Requires provider-terms and privacy gate; metadata match must reject ambiguous versions |
| Web search | User-initiated browser search | No ingestion into lyric model | Deferred: the paint-only overlay cannot own its focus/back surface; requires a separately approved entry point |

Primary references:

- [OpenSubsonic `getLyricsBySongId`](https://opensubsonic.netlify.app/docs/endpoints/getlyricsbysongid/)
- [Jellyfin music lyrics and sidecar formats](https://jellyfin.org/docs/general/server/media/music/)
- [Emby music lyrics](https://emby.media/support/articles/Music-Lyrics.html)
- [LRCLIB client API shape](https://lrclib.js.org/classes/Client.html) — useful implementation evidence,
  but not a substitute for a service-terms/licensing review before shipping.

### 1.1 OpenSubsonic offset trap

Enhanced OpenSubsonic cues identify positions with UTF-8 byte offsets, while .NET strings are indexed
in UTF-16 code units. Applying the provider offset directly to a C# string corrupts highlighting for
non-ASCII text and surrogate pairs.

The provider adapter must:

1. retain the original UTF-8 bytes;
2. validate that offsets land on code-point boundaries;
3. convert byte ranges to Unicode scalar/text-element boundaries;
4. then map to the UI representation used for highlighting;
5. reject or degrade malformed cue ranges to line timing rather than throwing.

Test accented Latin text, CJK, combining marks, emoji, malformed UTF-8, and cues that split a
multi-byte sequence.

### 1.2 LRC/ELRC parsing

The portable parser should cover:

- `[mm:ss.xx]`, `[mm:ss.xxx]`, and multiple timestamps on one line;
- global `[offset:+/-n]`;
- metadata tags such as `ar`, `al`, `ti`, `by`, and language extensions without treating them as
  visible lyric lines;
- BOM and UTF-8 input;
- duplicate/out-of-order timestamps;
- enhanced/word timing forms without inventing cues;
- empty, malformed, and mixed timed/untimed lines;
- safe sorting that preserves source order as a tie-breaker.

### 1.3 Matching and privacy

Source-native lookup uses the source's stable item id and is the highest-confidence network path.
External lookup necessarily discloses some combination of title, artist, album, and duration to a
third party. Before enabling an external provider in a Store build:

- review current API/service terms and redistribution/display rights;
- update the privacy policy with the exact fields, purpose, endpoint, and retention behavior;
- expose a clear Online lyric lookup setting/disclosure;
- rate-limit and identify requests as required by the provider;
- define a remote kill switch or clean provider-disable path;
- avoid storing or exporting lyrics beyond the app cache unless terms explicitly allow it.

Do not implement a “surefire crawler” as arbitrary HTML extraction. It is brittle, hostile to Xbox
WebView constraints, likely to break site terms, and creates copyright/Store-review risk. The
provider chain is the approved automatic-coverage mechanism; any explicit browser fallback now
requires a separate product decision outside the paint-only overlay.

### 1.4 P4 playback-resilience resource check — 2026-08-14

The repository does not currently have a source-aware playback download cache or an independent
“warm next playable item” operation. `PlaybackEngine.SetQueueAsync` resolves queue entries into
`MediaPlaybackItem`/`MediaSource` objects owned by `MediaPlaybackList`; network streams remain the
server URIs themselves. A second current-plus-next-two lyric pipeline would therefore spend the
same source/network/disk budget without any API that can prove audio preparation receives priority.

The conservative result is implemented, not merely proposed:

- wait until the current track is stable for five seconds;
- check memory and the bounded disk cache before provider I/O;
- request the current track only, concurrency one;
- cancel stale work on track/queue changes, background entry, and memory pressure;
- keep audio, input, the one renderer, and cached lyric paint ahead of lyric network work;
- do not place a song downloader or playback cache inside `LyricsService`.

Next-two lyric prefetch remains a measured P8 tuning option. Enabling it requires a real playback
preparation seam and Xbox/server traces showing no startup, transition, or background-audio cost.
This is a resource finding, not a claim that current-track lookup is hardware-verified.

---

## 2. Xbox WebView

Xbox requires the classic UWP [`Windows.UI.Xaml.Controls.WebView`](https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.webview?view=winrt-26100),
not a desktop WebView2 assumption. Microsoft also documents that most `KeyDown`/`KeyUp` events do
not bubble normally from the hosted web content.

Consequences:

- Keep B/back handling at the app/window shell and `IBackHandler` layer.
- Put Back, Forward, Expand, Open in browser, origin, loading, and failure UI in XAML outside the
  WebView.
- Do not require script injection for basic navigation or focus escape.
- Treat `ScriptNotify` as a narrowly scoped bridge only if a controlled page needs it; arbitrary
  Google/result pages cannot be trusted to cooperate.
- URL-encode every query term and navigate only HTTPS.
- Apply the existing URI launch allowlist/validation rules before handing off to the system browser.
- Dispose or navigate away from the WebView when its destination closes so hidden pages do not keep
  consuming memory/video resources.

The WebView may hide part or all of the visualizer when expanded. Playback is independent because it
remains on the application-lifetime player.

---

## 3. Microphone and audio processing

Relevant Microsoft references:

- [`AudioGraph`](https://learn.microsoft.com/en-us/uwp/api/windows.media.audio.audiograph?view=winrt-26100)
- [Xbox headset access](https://learn.microsoft.com/en-us/windows/uwp/gaming/headset)
- [UWP `microphone` device capability](https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/appxmanifestschema/element-devicecapability)
- [Windows audio signal-processing modes](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-signal-processing-modes)
- [UWP custom audio effects](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/custom-audio-effects)

These establish that UWP can request microphone access and build live audio graphs/effects. They do
**not** prove that a particular Xbox headset/speaker path supplies acceptable acoustic echo
cancellation, noise suppression, latency, or simultaneous game/music/capture routing. That remains
a real-console spike.

**Working product conclusion, 2026-08-12:** keep the core Karaoke destination microphone-free. A
bounded capture graph and short ring buffer are unlikely to be significant against the 1 GB
foreground allowance; memory is not the reason to defer this. Xbox routing, monitor latency,
disconnect/suspend cleanup, simultaneous game/music behavior, and especially TV-speaker feedback
are the unresolved risks. Any future spike should begin headset-mic-to-headphones only, fail closed
on unknown routing, and may legitimately end in a documented no-go.

### 3.1 Required spike matrix

Test on retail-mode/dev-mode Xbox as applicable:

- controller-connected wired headset;
- supported wireless headset;
- USB microphone if the platform exposes it;
- HDMI/TV speakers with microphone capture;
- device insertion/removal during monitoring;
- suspend/resume and account switch;
- Bluetooth/remote-control interactions if supported;
- 44.1/48 kHz and mono/stereo capture negotiation;
- end-to-end monitoring latency and dropout under a foreground game;
- feedback/echo with typical television volume and distance;
- privacy indicator/permission denial/revocation behavior.

The safe minimum product is headset monitoring. Speaker monitoring is a no-go unless the captured
route provides proven AEC/noise suppression or Lanternfish's tested processing produces stable,
low-latency results. A PC success is not evidence for Xbox.

### 3.2 Never-record invariant

Implementation must have no file output node, media encoding profile, recording command, clip
export, or durable sample store. A bounded in-memory buffer may exist only for live processing and is
cleared on exit/suspend/device loss. This should be enforceable by code review and a test seam, not
only UI copy.

---

## 4. Existing visualizer architecture

Repository audit:

- `Visualizer/ScenePresenter.cs` owns one `AudioPipeline` and one native `SceneRenderer` bridge.
- `Visualizer/AudioPipeline.cs` already computes 64 bands and higher-level shelf/loudness features,
  including `ShelfJump`, `ShelfAge`, `ShelfPos`, `ShelfLevel`, and `Loudness.Punch`.
- `native/XmpVisualizer/Renderer.cpp` owns one D3D11 device/swapchain, one active scene shader, and a
  feedback ping-pong pair.
- The current scene setter swaps immediately and clears feedback.
- `TrivialiVisualizerEffect/AudioTapEffect.cs` is the pass-through `IBasicAudioEffect`; `SampleBus`
  is the lock-free connection to analysis.

### 4.1 Single-renderer transition design

The least risky direct A→B transition extends the current renderer:

1. render scene A normally;
2. copy/freeze its final composited texture as the outgoing image;
3. load scene B and clear B's feedback pair;
4. render B through the same device/context/swapchain;
5. blend the outgoing texture with B using one compiled transition pixel shader for roughly 600 ms;
6. release the outgoing texture.

This preserves one swapchain and avoids running two full feedback simulations. A transition request
arriving mid-transition should snapshot the current composite and retarget, preventing a flash or
hard reset. Device-loss and background paths must release the extra texture.

Start with native resolution. A temporary 0.75/0.5 scale and optional outgoing blur are performance
tools only after real hardware data. They are not permission to add a second XAML or native
renderer.

### 4.2 Dynamic detector reuse

The detector should consume a low-frequency snapshot of existing analysis output. Adding another
FFT would duplicate GPU/CPU cost and may produce timing disagreement. A robust first detector can
combine:

- an exponentially smoothed multi-band energy vector;
- distance from a longer-term spectral centroid/shape baseline;
- sustained loudness regime change;
- the existing shelf jump/age signal;
- minimum consecutive-window confidence;
- startup/seek/pause/track-change suppression and dwell.

Capture traces from varied music before choosing thresholds. The detector belongs in a pure
netstandard assembly so a trace can be replayed deterministically.

---

## 5. Existing playback and effect-chain seam

`Playback/PlaybackEngine.cs` is an app singleton and already provides transport, queue, seek, playback
session, and visualizer-tap enablement. That singleton is what allows separate Player destination
pages while music continues without a second backend.

Current visualizer setup removes all effects and then adds `AudioTapEffect`. Adding EQ independently
would make one feature erase the other. The Player work therefore needs one idempotent
`ApplyAudioEffects()` owner that rebuilds the desired chain after source/player changes and effect
setting changes.

### 5.1 EQ implementation risks

- `IBasicAudioEffect.ProcessFrame` must not allocate, lock, perform I/O, or call UI code.
- Parameter changes should use a compact immutable snapshot or atomics read once per frame.
- Biquad state is per band and per channel; worst-case channel/rate formats multiply CPU cost.
- Coefficient changes need smoothing to avoid clicks.
- Positive boosts require headroom or limiting to avoid clipping.
- `effectOptional: true` can fail silently; installation must be verified rather than assumed.
- .NET Native Release and real Xbox load are mandatory gates.

A 15-band layout is product-approved, but exact Q/overlap and the number of active filter stages may
be tuned if the measured console budget requires it without changing the visible band contract.

---

## 6. UWP and repository constraints that affect the build

- The app uses a 960×540 canvas inside a `Viewbox`; `SwapChainPanel` and overlays remain outside it.
- A `Grid` does not clip overscaled children automatically. Non-16:9 rendering is an acceptance
  test, not optional polish.
- `XboxMusicPlayer.csproj` enumerates compile/content items explicitly. A file on disk can be absent
  from a green build.
- Debug is CoreCLR; Release is .NET Native. Both are required, with SideloadOnly used to execute the
  AOT pass locally.
- Reflection serializers are prohibited. Persisted JSON is handwritten with
  `Utf8JsonWriter`/`JsonDocument`.
- Bound collections reconcile in place; `Clear()` destroys list containers and controller focus.
- Singleton subscriptions must be disposed on page unload.
- B belongs in `IBackHandler`; handling page `KeyDown` alone can cause double navigation.
- Scene ids and error codes are stable persisted identifiers.
- Shader cbuffer layout is byte-matched by hand across managed, HLSL, and native code.
- Generated-asset steps must fail loudly if their compiler/tool is missing.

### 6.1 Portable logic assembly

The existing UWP project has no useful unit-test host. Player introduces enough pure behavior to
justify a small `netstandard2.0` assembly and test project:

- Player surface-state reducer/back transition rules;
- tap/hold timing decision core (platform event adapter remains UWP);
- visualizer settings normalization, eligibility, shuffle bag, and section detector;
- lyric models, LRC/ELRC parser, metadata normalization/matching, and cache-key construction.

Keep WinRT storage, HTTP, WebView, playback, XAML, and native interop in the UWP project. The main
project references the portable assembly explicitly and builds it when the csproj is built directly;
no `.sln` is required.

---

## 7. Release gates requiring fresh verification

The following are intentionally not treated as settled facts:

| Item | What is known | Gate before shipping |
|---|---|---|
| External lyrics provider | API-shaped services can return synced/unsynced text | Current terms, attribution, caching/display rights, rate limit, privacy copy, failure/disable path |
| Jellyfin/Emby endpoint coverage | Server ecosystems support music lyrics in some versions/configurations | Probe supported versions against actual servers; 404/capability fall-through; no server mutation |
| Speaker Karaoke monitoring | UWP offers capture and processing primitives | Real Xbox AEC/noise-suppression/latency/feedback test; otherwise headset-only or no mic phase |
| Crossfade cost | One-renderer snapshot/composite is architecturally compatible | GPU/memory/frame-time measurement on Xbox, including rapid transitions and feedback scenes |
| 15-band EQ cost | Custom audio effects can process PCM | Worst-case format, dropouts, allocation audit, .NET Native, foreground-game contention |
| Lyric prefetch | Low-priority sequential requests are straightforward | Confirm no impact on playback preparation, memory, suspend/background, or server rate limits |

Record each result as build-clean, render-verified, or hardware-verified. Do not promote an inference
from documentation or dev-box behavior to console verification.
