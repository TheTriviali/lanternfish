using System;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.ViewManagement;
using TrivialiVisualizerEffect; // SampleBus - see AudioTapEffect.cs's header for the project shape
using Lanternfish.Playback;

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// Drives a <see cref="SceneRenderer"/> against a <see cref="SwapChainPanel"/>: owns the
    /// render loop, the swap-chain sizing, and the per-frame constants the scenes read.
    ///
    /// RENDER-LOOP LIFECYCLE mirrors SpectrumVisualizerControl's, and for the same reason
    /// (see that control's header): backgrounding the whole app does NOT fire Unloaded, so
    /// Unloaded alone would leave this rendering behind a game. Both signals gate the loop -
    /// AppForegroundState for app-level visibility, Unloaded for page navigation. Here it
    /// matters more than it does for the XAML bars: this one is holding a GPU device, and the
    /// entire product thesis is that a game runs in the foreground while we keep playing.
    ///
    /// THREADING: UI thread only. CompositionTarget.Rendering already guarantees that.
    /// </summary>
    internal sealed class ScenePresenter : IDisposable
    {
        private readonly SwapChainPanel _panel;
        private readonly AudioPipeline _audio = new AudioPipeline();
        private readonly float[] _bandsForGpu = new float[SceneRenderer.SpectrumBands];

        /// <summary>
        /// Drain buffer for SampleBus. 4096 mono samples is ~85ms at 48kHz, comfortably more
        /// than one frame's worth (~800), so the drain loop below almost always completes in a
        /// single pass.
        /// </summary>
        private readonly float[] _drain = new float[4096];

        /// <summary>Our position in SampleBus's stream; see PumpAudio.</summary>
        private long _audioCursor;

        /// <summary>Seconds since the tap last delivered a sample - see PumpAudio's silence note.</summary>
        private double _starvedSeconds;

        /// <summary>
        /// How long the tap may go quiet before we start feeding the pipeline real silence.
        /// Long enough to absorb ordinary buffer jitter and a track transition's gap, short
        /// enough that pausing visibly settles rather than freezing.
        /// </summary>
        private const double StarvedGraceSeconds = 0.15;

        private SceneRenderer _renderer;
        private SceneConstants _constants;
        private bool _rendering;
        private bool _disposed;
        private int _sceneLoadGeneration;
        private DateTimeOffset _startedUtc = DateTimeOffset.UtcNow;
        private DateTimeOffset _lastFrameUtc;

        // --- debug-panel instrumentation. Counters only; no work is done unless someone asks
        // for a snapshot, so this stays on in Release rather than being a #if DEBUG island that
        // rots. The frame rate is measured over a window rather than from one dt because a
        // single-frame reciprocal is far too noisy to read at ten feet.
        private long _presentedFrames;
        private int _fpsWindowFrames;
        private DateTimeOffset _fpsWindowStart = DateTimeOffset.UtcNow;
        private double _fps;
        private float _lastDeltaSeconds;
        private int _samplesLastFrame;

        /// <summary>Non-null once something has gone wrong badly enough that the user should be told.</summary>
        public string FailureDetail { get; private set; }

        /// <summary>The Core.ErrorCodes constant matching <see cref="FailureDetail"/> - see SceneRenderer.FailureCode for why the kind is carried separately from the prose.</summary>
        public string FailureCode { get; private set; }

        public string? CurrentSceneId { get; private set; }

        public ScenePresenter(SwapChainPanel panel)
        {
            _panel = panel ?? throw new ArgumentNullException(nameof(panel));
            _panel.SizeChanged += OnPanelSizeChanged;
            _panel.CompositionScaleChanged += OnCompositionScaleChanged;
            AppForegroundState.Changed += OnForegroundChanged;
        }

        /// <summary>
        /// Creates the device and loads the initial scene. Must be called after the panel is
        /// loaded - a SwapChainPanel has no backing composition surface before that, and
        /// SetSwapChain fails against one that isn't in the tree yet.
        /// </summary>
        public async Task StartAsync(string sceneId)
        {
            if (_disposed || !AppForegroundState.IsForeground) return;

            GetRenderTargetSize(out int w, out int h);
            _renderer = new SceneRenderer(_panel, w, h);
            if (!_renderer.IsAlive)
            {
                FailureDetail = _renderer.FailureDetail;
                FailureCode = _renderer.FailureCode;
                return;
            }

            await LoadSceneAsync(sceneId).ConfigureAwait(true);
            if (_disposed || !AppForegroundState.IsForeground) return;

            // Re-check once layout has certainly settled. The device is created from whatever
            // effective XAML size the panel measured at Start, and Xbox can finish that layout
            // after Loaded. If the matching SizeChanged/CompositionScaleChanged already fired
            // before this class subscribed, nothing else would ever correct the buffer.
            ApplySize();

            if (AppForegroundState.IsForeground) StartLoop();
        }

        /// <summary>
        /// Loads a compiled scene by id and makes it current. Ids are the .hlsl filename
        /// without extension, and are permanent per the scene contract - they become saved
        /// registry keys, so they are never renamed.
        /// </summary>
        public async Task<bool> LoadSceneAsync(string sceneId)
        {
            if (_disposed || !AppForegroundState.IsForeground ||
                _renderer == null || !_renderer.IsAlive || string.IsNullOrEmpty(sceneId)) return false;

            int generation = ++_sceneLoadGeneration;

            try
            {
                var uri = new Uri("ms-appx:///Scenes/" + sceneId + ".cso");
                var file = await StorageFile.GetFileFromApplicationUriAsync(uri);
                if (_disposed || !AppForegroundState.IsForeground || generation != _sceneLoadGeneration) return false;
                var buffer = await FileIO.ReadBufferAsync(file);
                if (_disposed || !AppForegroundState.IsForeground || generation != _sceneLoadGeneration) return false;

                var bytes = new byte[buffer.Length];
                using (var reader = DataReader.FromBuffer(buffer))
                {
                    reader.ReadBytes(bytes);
                }

                // A newer request wins even if this package read completed later. Without
                // this guard rapid LB/RB or list selections can end on a stale scene.
                if (generation != _sceneLoadGeneration || _disposed || !AppForegroundState.IsForeground) return false;
                _renderer.SetTransitionsEnabled(new UISettings().AnimationsEnabled);
                bool loaded = _renderer.SetScene(bytes);
                if (loaded) CurrentSceneId = sceneId;
                return loaded;
            }
            catch (Exception)
            {
                // A missing .cso means that scene failed to compile at build time (the build
                // warns and continues rather than failing). The previous scene keeps
                // rendering; this is not a crash.
                return false;
            }
        }

        private void OnForegroundChanged(bool isForeground)
        {
            if (_disposed) return;
            if (isForeground) StartLoop();
            else
            {
                StopLoop();
                _renderer?.ReleaseTransitionResources();
            }
        }

        public bool TryGetFeatureSample(
            out Lanternfish.Player.Logic.Visualizer.SectionFeatureSample sample)
        {
            var shelf = _audio.Shelf;
            var loudness = _audio.Loudness;
            sample = new Lanternfish.Player.Logic.Visualizer.SectionFeatureSample(
                _audio.Bass,
                _audio.Mid,
                _audio.Treble,
                _audio.Level,
                shelf.ShelfPos,
                shelf.ShelfLevel,
                shelf.ShelfIndex,
                shelf.ShelfAge,
                shelf.ShelfJump,
                loudness.Punch);
            return _audio.SampleRate > 0;
        }

        private void StartLoop()
        {
            if (_rendering || _disposed || _renderer == null || !_renderer.IsAlive) return;
            _rendering = true;
            _lastFrameUtc = DateTimeOffset.UtcNow;
            CompositionTarget.Rendering += OnRendering;
        }

        private void StopLoop()
        {
            if (!_rendering) return;
            _rendering = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        private void OnPanelSizeChanged(object sender, SizeChangedEventArgs e) => ApplySize();
        private void OnCompositionScaleChanged(SwapChainPanel sender, object args) => ApplySize();

        private void ApplySize()
        {
            if (_disposed || !AppForegroundState.IsForeground || _renderer == null || !_renderer.IsAlive) return;
            GetRenderTargetSize(out int w, out int h);
            _renderer.Resize(w, h);
        }

        /// <summary>
        /// The effective XAML size of the panel, which is also the swap chain size that Xbox
        /// expects. The panel is outside the Viewbox so this is the full showcase surface,
        /// but it is still expressed in Xbox's 960x540 effective-pixel coordinate space.
        ///
        /// <para>
        /// Do NOT multiply by CompositionScale here. CompositionScale is a transform XAML
        /// applies while compositing the swap chain; on Xbox it can represent the console's
        /// physical-output upscaler rather than a request for a larger back buffer. Allocating
        /// a 4K swap chain for a 960x540 panel makes the compositor show only its top-left
        /// quadrant--the exact hardware bug reported for the scene layer--and wastes enough
        /// GPU work to make the visualizer lag.
        /// </para>
        ///
        /// <para>
        /// We still listen for CompositionScaleChanged because it can arrive with the panel's
        /// final layout. Re-evaluating this effective size is harmless when only the transform
        /// changed, and resizes if the layout size changed with it.
        /// </para>
        /// </summary>
        private void GetRenderTargetSize(out int width, out int height)
        {
            width = (int)Math.Round(_panel.ActualWidth);
            height = (int)Math.Round(_panel.ActualHeight);
        }

        private void OnRendering(object sender, object e)
        {
            if (_renderer == null || !_renderer.IsAlive) return;

            var now = DateTimeOffset.UtcNow;
            float dt = (float)(now - _lastFrameUtc).TotalSeconds;
            _lastFrameUtc = now;
            // A long stall (page hidden, GC pause) must not hand the scene a huge DeltaTime -
            // anything integrating it would jump. Clamp to roughly two frames.
            if (dt > 0.05f) dt = 0.05f;
            if (dt < 0f) dt = 0f;

            PumpAudio(dt);
            _audio.Update(dt);

            Array.Copy(_audio.Bands, _bandsForGpu, SceneRenderer.SpectrumBands);

            // FROM THE RENDERER, NEVER RECOMPUTED HERE. The constants must describe the exact
            // buffer that native code allocated, including while a resize is pending or failed.
            _constants.ResolutionX = _renderer.BufferWidth;
            _constants.ResolutionY = _renderer.BufferHeight;
            _constants.Time = (float)(now - _startedUtc).TotalSeconds;
            _constants.DeltaTime = dt;

            _constants.Bass = _audio.Bass;
            _constants.Mid = _audio.Mid;
            _constants.Treble = _audio.Treble;
            _constants.Level = _audio.Level;

            // Beat/BeatTime are reserved and always 0 - onset detection isn't built, and the
            // contract requires every scene to look correct with Beat permanently 0.
            _constants.Beat = 0f;
            _constants.BeatTime = 0f;

            var shelf = _audio.Shelf;
            _constants.ShelfPos = shelf.ShelfPos;
            _constants.ShelfLevel = shelf.ShelfLevel;
            _constants.ShelfIndex = shelf.ShelfIndex;
            _constants.ShelfAge = shelf.ShelfAge;
            _constants.ShelfJump = shelf.ShelfJump;
            _constants.Headroom = shelf.Headroom;

            var loudness = _audio.Loudness;
            _constants.LoudnessMomentary = loudness.Momentary;
            _constants.LoudnessShort = loudness.ShortTerm;
            _constants.Punch = loudness.Punch;

            _renderer.Render(ref _constants, _bandsForGpu);

            _lastDeltaSeconds = dt;
            _presentedFrames++;
            _fpsWindowFrames++;
            double windowSeconds = (now - _fpsWindowStart).TotalSeconds;
            if (windowSeconds >= 0.5)
            {
                _fps = _fpsWindowFrames / windowSeconds;
                _fpsWindowFrames = 0;
                _fpsWindowStart = now;
            }
        }

        /// <summary>
        /// A consistent read of everything that fed the frame just presented. Safe to call at
        /// any cadence - it only copies already-computed values, so a panel polling at 10Hz
        /// costs nothing and still shows numbers that genuinely reached the GPU.
        /// </summary>
        public VisualizerDebugSnapshot GetDebugSnapshot()
        {
            var shelf = _audio.Shelf;
            var loudness = _audio.Loudness;
            return new VisualizerDebugSnapshot
            {
                Fps = _fps,
                DeltaMs = _lastDeltaSeconds * 1000f,
                // The constants carry these as float for HLSL; they are whole pixels.
                ResolutionX = (int)_constants.ResolutionX,
                ResolutionY = (int)_constants.ResolutionY,
                SceneId = CurrentSceneId ?? "(none)",
                PresentedFrames = _presentedFrames,

                TapSampleRateHz = SampleBus.SampleRateHz,
                TapChannelCount = SampleBus.ChannelCount,
                TapNegotiations = SampleBus.NegotiationCount,
                TapLastError = SampleBus.LastError,
                StarvedSeconds = _starvedSeconds,
                SamplesLastFrame = _samplesLastFrame,

                Bass = _audio.Bass,
                Mid = _audio.Mid,
                Treble = _audio.Treble,
                Level = _audio.Level,

                MomentaryLufs = loudness.MomentaryLufs,
                ShortTermLufs = loudness.ShortTermLufs,
                Punch = loudness.Punch,

                ShelfLevel = shelf.ShelfLevel,
                ShelfPos = shelf.ShelfPos,
                ShelfIndex = shelf.ShelfIndex,
                ShelfAge = shelf.ShelfAge,
                ShelfJump = shelf.ShelfJump,
                Headroom = shelf.Headroom,
            };
        }

        /// <summary>
        /// Moves this frame's audio out of the tap's ring and into the pipeline.
        ///
        /// ⚠ This deliberately does NOT use SampleBus.FillLatest, which every other consumer in
        /// the app uses. FillLatest returns "the newest 2048 samples" on every call, so
        /// consecutive calls overlap heavily and skip whatever fell between them - fine for an
        /// FFT, meaningless for AudioPipeline's BS.1770 meter, whose biquads carry state and
        /// whose 400ms/3s windows are defined over the continuous signal. So we hold a cursor
        /// and consume the stream exactly once, in order.
        ///
        /// The silence path exists because the app's tap is not WASAPI loopback: when playback
        /// pauses the samples simply stop arriving, where loopback would keep delivering zeros.
        /// Without this, every envelope would freeze at whatever the last audible frame held and
        /// a paused player would look identical to a hung one.
        /// </summary>
        private void PumpAudio(float dt)
        {
            int rate = SampleBus.SampleRateHz;

            if (rate > 0 && rate != _audio.SampleRate)
            {
                // First tap, or a track whose format differs from the last one's.
                _audio.Configure(rate);
                _audioCursor = SampleBus.WriteCursor;
                _starvedSeconds = 0;
                return;
            }

            if (_audio.SampleRate <= 0) return; // never had a tap: pipeline is already all zeros

            int received = 0;
            while (rate > 0)
            {
                int n = SampleBus.ReadFrom(_audioCursor, _drain);
                if (n < 0)
                {
                    // Lapped or torn. Skip to the live edge rather than feeding the meter a
                    // discontinuity it would read as a transient.
                    _audioCursor = SampleBus.WriteCursor;
                    break;
                }
                if (n == 0) break;

                _audio.PushSamples(_drain, n);
                _audioCursor += n;
                received += n;
                if (n < _drain.Length) break;
            }

            _samplesLastFrame = received;
            if (received > 0)
            {
                _starvedSeconds = 0;
                return;
            }

            _starvedSeconds += dt;
            if (_starvedSeconds < StarvedGraceSeconds) return;

            // Feed exactly the elapsed time's worth of zeros, so the decay looks the same as it
            // would against a genuinely silent track.
            int silence = (int)(dt * _audio.SampleRate);
            if (silence > 0) _audio.PushSilence(silence);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            StopLoop();
            AppForegroundState.Changed -= OnForegroundChanged;
            _panel.SizeChanged -= OnPanelSizeChanged;
            _panel.CompositionScaleChanged -= OnCompositionScaleChanged;

            _renderer?.Dispose();
            _renderer = null;
        }
    }
}
