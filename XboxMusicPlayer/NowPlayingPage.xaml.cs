using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Navigation;
using Lanternfish.Core.Models;
using Lanternfish.Playback;
using Lanternfish.Player;
using Lanternfish.Player.Logic.Player;
using Lanternfish.ViewModels;
using PlayerVisualizer = Lanternfish.Player.Logic.Visualizer;

namespace Lanternfish
{
    /// <summary>One-shot source-specific presentation requests for a new Player page.</summary>
    public enum PlayerEntryIntent
    {
        Lyrics,
    }

    /// <summary>
    /// Player vNext P1 production shell. One ScenePresenter owns the only native renderer,
    /// analysis pipeline, swap chain, and frame loop on this page. Queue, Lyrics, modal, and
    /// destination surfaces are XAML overlays over that same presenter.
    /// </summary>
    public sealed partial class NowPlayingPage : Page, Core.IBackHandler
    {
        private static readonly TimeSpan FocusLabelVisibleDuration = TimeSpan.FromSeconds(1.4);
        private static readonly TimeSpan IdleDimDelay = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan PrimarySeekRepeatInterval = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan PrimarySeekUiHold = TimeSpan.FromMilliseconds(500);

        private readonly DispatcherTimer _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly DispatcherTimer _xHoldTimer = new DispatcherTimer { Interval = HoldGestureRecognizer.DefaultThreshold };
        private readonly DispatcherTimer _addHoldTimer = new DispatcherTimer { Interval = HoldGestureRecognizer.DefaultThreshold };
        private readonly DispatcherTimer _focusLabelTimer = new DispatcherTimer { Interval = FocusLabelVisibleDuration };
        private readonly DispatcherTimer _idleCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        private readonly HoldGestureRecognizer _xGesture;
        private readonly HoldGestureRecognizer _addGesture;
        private readonly StopwatchClock _playerClock;
        private readonly PlayerViewModel _viewModel;

        private Visualizer.ScenePresenter? _scenePresenter;
        private PlayerVisualizer.VisualizerSelectionService? _visualizerSelection;
        private CancellationTokenSource? _artCancellation;
        private Storyboard? _focusLabelFadeStoryboard;
        private Control _lastRibbonFocus;
        private DateTimeOffset _lastInputUtc = DateTimeOffset.UtcNow;
        private DateTimeOffset _lastPrimarySeekAt = DateTimeOffset.MinValue;
        private DateTimeOffset _seekUiHoldUntil = DateTimeOffset.MinValue;
        private bool _isLoaded;
        private int _presentationGeneration;
        private bool CanPresent => _isLoaded && AppForegroundState.IsForeground;
        private bool _isUpdatingSeek;
        private bool _hasDirectionalEntry;
        private bool _modalStatePushed;

        /// <summary>
        /// Which modal owns the live <see cref="Core.ModalOverlayState"/> push. Needed since a
        /// second modal (the EQ workshop) joined VisualizerConfig: the close path runs one
        /// visualizer-specific side effect, and it must not run for the other one.
        /// </summary>
        private PlayerModal _pushedModal = PlayerModal.None;
        private bool _isUiHiddenApplied;
        private bool _isDimmed;
        private bool _advancedVisualizerSettingsOpen;
        private bool _lastDynamicFallbackState;
        private FineSeekModel? _fineSeek;
        private Control _lastVisualizerGroupFocus = null!;
        private Control _lastToolsGroupFocus = null!;

        // The visualizer diagnostics panel is a plain LS toggle (2026-08-17, Noah's call). It was
        // a four-press LS/RS sequence guarded by PressSequenceRecognizer; RS became the Hide UI
        // toggle the same day, and the sequence's whole justification had been that "stick clicks
        // are otherwise unbound, so consuming even a partial sequence cannot disturb playback" -
        // a premise that dies the moment either stick is bound.
        //
        // A single press is discoverable by accident, and that is now handled by SAYING SO: the
        // panel carries a "Hidden feature - LS to hide" line, so stumbling onto it is
        // self-explanatory and self-undoing rather than a mystery overlay with no way out. That is
        // a better answer than a secret handshake nobody can remember either.
        //
        // ⚠ LS only. Do not add RS back without re-deciding Hide UI - HandleDebugPanelShortcut
        // swallows every stick click it is offered, so an RS binding here makes Hide UI
        // unreachable rather than merely conflicting with it.

        private PlaybackEngine Engine => _viewModel.Engine;

        public NowPlayingPage()
        {
            InitializeComponent();

            _playerClock = new StopwatchClock();
            _xGesture = new HoldGestureRecognizer(_playerClock);
            _addGesture = new HoldGestureRecognizer(_playerClock);
            var app = (App)Application.Current;
            _viewModel = new PlayerViewModel(
                app.PlaybackEngine,
                app.PersonalLibrary,
                app.LyricsService ?? throw new InvalidOperationException("LyricsService must be initialized before Player navigation."),
                Dispatcher);
            DataContext = _viewModel;
            _lastRibbonFocus = PlayButton;
            _lastVisualizerGroupFocus = VisualizerButton;
            _lastToolsGroupFocus = LyricsButton;

            IsTabStop = true;
            UseSystemFocusVisuals = false;
            KeyDown += Page_KeyDown;
            KeyUp += Page_KeyUp;
            PointerMoved += OnPointerMoved;

            _progressTimer.Tick += ProgressTimer_Tick;
            _xHoldTimer.Tick += XHoldTimer_Tick;
            _addHoldTimer.Tick += AddHoldTimer_Tick;
            _focusLabelTimer.Tick += FocusLabelTimer_Tick;
            _idleCheckTimer.Tick += IdleCheckTimer_Tick;

            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
            _viewModel.SurfaceStateChanged += ViewModel_SurfaceStateChanged;
            _viewModel.CurrentTrackPresentationChanged += ViewModel_CurrentTrackPresentationChanged;
            _viewModel.PlaybackFailureRaised += ViewModel_PlaybackFailureRaised;
            _viewModel.LikeStateChanged += ViewModel_LikeStateChanged;
            _viewModel.ActiveLyricLineChanged += ViewModel_ActiveLyricLineChanged;
            _viewModel.ExternalLyricsFetched += ViewModel_ExternalLyricsFetched;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            // Navigation creates a fresh Player view-model, whose state is Main. Apply this
            // exactly once at the page boundary instead of synthesizing a Y/A press from Home;
            // that keeps Lyrics' ordinary reducer path and its "never takes focus" invariant.
            if (e.Parameter is PlayerEntryIntent.Lyrics && !_viewModel.SurfaceState.LyricsVisible)
                _viewModel.Dispatch(PlayerSurfaceAction.ToggleLyricsVisible());
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = true;
            Window.Current.CoreWindow.Activated += CoreWindow_Activated;
            AppForegroundState.Changed += OnForegroundChanged;
            _viewModel.RefreshPlaybackSnapshot();
            ApplySurfaceState();
            RefreshPlaybackControls();
            RefreshQueueDockChrome();
            RefreshLikeVisual();
            RefreshGoToArtistVisual();
            UpdateSceneNames();
            RefreshArtwork();
            RefreshLyricsChrome();
            ShowPendingPlaybackFailure();
            if (CanPresent)
            {
                _progressTimer.Start();
                StartSceneVisualizer();
            }

            await Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
            {
                if (!CanPresent) return;
                // Noah, 2026-08-16: RT must be a single press away from pausing on EVERY
                // Player entry, not two. ShortcutActivationDecider's first press only FOCUSES
                // a target that doesn't already own focus (see its own "press once to jump,
                // again to activate" header) - so landing with nothing focused meant "quickly
                // pause to hear someone" cost two RT presses if RT was the very first input.
                // Focusing PlayButton directly makes RT's targetOwnsFocus true from the start,
                // so the first press activates. RibbonButton_GotFocus (wired on PlayButton's
                // GotFocus) already does the rest of what the old neutral-entry branch did by
                // hand - sets _hasDirectionalEntry/_lastRibbonFocus and shows the focus label
                // via PlayButton's own Tag ("Play"/"Pause") - so this replaces both the old
                // Focus(this) call and the manual "Use a direction to enter controls" hint,
                // which no longer applies once entry already lands on a real, ready control.
                PlayButton.Focus(FocusState.Programmatic);
            });
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = false;
            Window.Current.CoreWindow.Activated -= CoreWindow_Activated;
            AppForegroundState.Changed -= OnForegroundChanged;
            _presentationGeneration++;
            _progressTimer.Stop();
            _focusLabelTimer.Stop();
            _focusLabelFadeStoryboard?.Stop();
            _focusLabelFadeStoryboard = null;
            _idleCheckTimer.Stop();
            CancelShortcutRecognition();

            _artCancellation?.Cancel();
            _artCancellation?.Dispose();
            _artCancellation = null;

            if (_modalStatePushed)
            {
                Core.ModalOverlayState.Pop();
                _modalStatePushed = false;
            }

            _scenePresenter?.Dispose();
            _scenePresenter = null;
            // Anything queued or mid-flight is abandoned with the presenter it targeted.
            _pendingSceneRequest = null;
            FallbackVisualizerHost.Children.Clear();

            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _viewModel.SurfaceStateChanged -= ViewModel_SurfaceStateChanged;
            _viewModel.CurrentTrackPresentationChanged -= ViewModel_CurrentTrackPresentationChanged;
            _viewModel.PlaybackFailureRaised -= ViewModel_PlaybackFailureRaised;
            _viewModel.LikeStateChanged -= ViewModel_LikeStateChanged;
            _viewModel.ActiveLyricLineChanged -= ViewModel_ActiveLyricLineChanged;
            _viewModel.ExternalLyricsFetched -= ViewModel_ExternalLyricsFetched;
            _viewModel.Dispose();
        }

        private void OnForegroundChanged(bool foreground)
        {
            if (!_isLoaded) return;
            if (!foreground)
            {
                _presentationGeneration++;
                _progressTimer.Stop();
                _idleCheckTimer.Stop();
                _focusLabelTimer.Stop();
                _focusLabelFadeStoryboard?.Stop();
                _focusLabelFadeStoryboard = null;
                CancelShortcutRecognition();
                _viewModel.SuspendPresentation();
                _artCancellation?.Cancel();
                _artCancellation?.Dispose();
                _artCancellation = null;
                ArtImage.Source = null;
                ArtImage.Visibility = Visibility.Collapsed;

                // Retire the captured renderer, not whichever renderer happens
                // to exist when an asynchronous scene read eventually completes.
                _pendingSceneRequest = null;
                var retired = _scenePresenter;
                _scenePresenter = null;
                retired?.Dispose();
                FallbackVisualizerHost.Children.Clear();
                SceneScrim.Visibility = Visibility.Collapsed;
                return;
            }

            _viewModel.ResumePresentation();
            RefreshPlaybackControls();
            RefreshQueueDockChrome();
            RefreshLikeVisual();
            RefreshGoToArtistVisual();
            RefreshLyricsChrome();
            ShowPendingPlaybackFailure();
            _progressTimer.Start();
            if (_viewModel.SurfaceState.UiHidden)
            {
                _lastInputUtc = DateTimeOffset.UtcNow;
                _idleCheckTimer.Start();
            }
            StartSceneVisualizer();
        }

        private void WindowRoot_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            double availableWidth = e.NewSize.Width;
            double availableHeight = e.NewSize.Height;
            if (availableWidth <= 0 || availableHeight <= 0) return;

            double width = availableWidth;
            double height = width * 9.0 / 16.0;
            if (height > availableHeight)
            {
                height = availableHeight;
                width = height * 16.0 / 9.0;
            }

            PlayerSurfaceHost.Width = width;
            PlayerSurfaceHost.Height = height;
            PlayerSurfaceHost.Clip = new RectangleGeometry
            {
                Rect = new Windows.Foundation.Rect(0, 0, width, height),
            };
            LayoutPlayerOverlays(width, height);
        }

        /// <summary>
        /// Queue and lyrics sit above the swap chain rather than inside the Viewbox. Convert the
        /// agreed 960x540 layout coordinates once at the letterboxed host boundary so neither
        /// overlay can bleed into a non-16:9 window.
        /// </summary>
        private void LayoutPlayerOverlays(double width, double height)
        {
            double scale = width / 960.0;
            PlayerOverlayLayer.Width = width;
            PlayerOverlayLayer.Height = height;

            LyricsOverlayLayer.Width = 654 * scale;
            LyricsOverlayLayer.Height = 336 * scale;
            Canvas.SetLeft(LyricsOverlayLayer, 294 * scale);
            Canvas.SetTop(LyricsOverlayLayer, 70 * scale);

            QueueDockLayer.Width = 320 * scale;
            QueueDockLayer.Height = 344 * scale;
            Canvas.SetLeft(QueueDockLayer, 618 * scale);
            Canvas.SetTop(QueueDockLayer, 66 * scale);

            // Its own size is content-driven, so it scales by transform instead of being sized.
            VisualizerDebugScale.ScaleX = scale;
            VisualizerDebugScale.ScaleY = scale;
            Canvas.SetLeft(VisualizerDebugPanel, 8 * scale);
            Canvas.SetTop(VisualizerDebugPanel, 66 * scale);
        }

        // --- presentation adapter -------------------------------------------------------

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!CanPresent) return;
            if (e.PropertyName == nameof(PlayerViewModel.IsPlaying) ||
                e.PropertyName == nameof(PlayerViewModel.Position) ||
                e.PropertyName == nameof(PlayerViewModel.Duration) ||
                e.PropertyName == nameof(PlayerViewModel.CanSeek) ||
                e.PropertyName == nameof(PlayerViewModel.Shuffle) ||
                e.PropertyName == nameof(PlayerViewModel.Repeat) ||
                e.PropertyName == nameof(PlayerViewModel.QueueCountText))
            {
                RefreshPlaybackControls();
            }

            if (e.PropertyName == nameof(PlayerViewModel.QueueCountText))
                RefreshQueueDockChrome();

            // Volume's UI moved into EqualizerControl (Q-EQVOL), which subscribes to
            // MediaPlayer.VolumeChanged directly for the same reason this hook existed: SMTC and
            // the system mixer write volume from outside the app.

            if (e.PropertyName == nameof(PlayerViewModel.CanLike) ||
                e.PropertyName == nameof(PlayerViewModel.IsCurrentTrackLiked))
            {
                RefreshLikeVisual();
            }

            if (e.PropertyName == nameof(PlayerViewModel.LyricsOverlayText) ||
                e.PropertyName == nameof(PlayerViewModel.HasLyricLines) ||
                e.PropertyName == nameof(PlayerViewModel.LyricsAreSynced))
            {
                RefreshLyricsChrome();
            }
        }

        // --- lyric overlay (P5) -----------------------------------------------------------
        //
        // ⚠ Everything here scrolls a ScrollViewer the user can never focus. That is the whole
        // point: spec §8.5 says the lyrics overlay must never take focus or consume B, and the
        // moment it does it is a mode again rather than a boolean. Right-stick input is read by
        // this page's own key handler and turned into a programmatic scroll, so the overlay
        // stays paint-only while still being scrollable.

        /// <summary>How long a manual right-stick scroll suspends follow-the-song. Long enough to read ahead a verse, short enough that letting go returns you to the song.</summary>
        private static readonly TimeSpan LyricsManualScrollHold = TimeSpan.FromSeconds(8);

        /// <summary>Right stick autorepeats far faster than a scroll animation completes - same rate-limit reasoning as the D-pad seek above.</summary>
        private static readonly TimeSpan LyricsScrollRepeatInterval = TimeSpan.FromMilliseconds(70);

        private const double LyricsScrollStep = 46.0;

        private DateTimeOffset _lastLyricsScrollAt = DateTimeOffset.MinValue;
        private DateTimeOffset _lyricsManualScrollUntil = DateTimeOffset.MinValue;

        private bool LyricsScrollActive =>
            _viewModel.SurfaceState.Mode == PlayerMode.Main &&
            _viewModel.SurfaceState.LyricsVisible &&
            !_viewModel.SurfaceState.UiHidden;

        private void ViewModel_ActiveLyricLineChanged(object sender, EventArgs e)
        {
            if (!LyricsScrollActive) return;
            if (DateTimeOffset.UtcNow < _lyricsManualScrollUntil) return;
            ScrollActiveLyricLineIntoView();
        }

        /// <summary>
        /// R5's toast (glm-work.md §4.3) - surfaces only the surprising case (a genuine LRCLIB
        /// network fetch), never a routine source-native hit. Reuses the existing FocusLabelText
        /// transient idiom rather than starting a second toast subsystem; it neither takes focus
        /// nor consumes B, same as everything else on this page's transient-text row.
        /// </summary>
        private void ViewModel_ExternalLyricsFetched(object sender, EventArgs e)
            => ShowFocusLabel("Lyrics found online · LRCLIB");

        /// <summary>
        /// Centres the followed line in the column. The offset is measured from the realized
        /// container rather than computed as index × row height: a lyric line wraps, so rows
        /// are not a uniform height and the arithmetic would drift further down every verse.
        /// </summary>
        private void ScrollActiveLyricLineIntoView()
        {
            int index = _viewModel.ActiveLyricLineIndex;
            if (index < 0) return;

            var container = LyricsLineHost.ContainerFromIndex(index) as FrameworkElement;
            if (container == null) return;

            try
            {
                var origin = container
                    .TransformToVisual(LyricsScroller.Content as UIElement)
                    .TransformPoint(new Windows.Foundation.Point(0, 0));
                double target = origin.Y - (LyricsScroller.ViewportHeight - container.ActualHeight) / 2.0;
                if (target < 0) target = 0;
                LyricsScroller.ChangeView(null, target, null);
            }
            catch (Exception)
            {
                // TransformToVisual throws while the container is between layout passes -
                // the next line change scrolls correctly, and a missed scroll is not worth
                // taking the Player down for.
            }
        }

        private void ScrollLyricsBy(int direction)
        {
            var now = DateTimeOffset.UtcNow;
            if (now - _lastLyricsScrollAt < LyricsScrollRepeatInterval) return;
            _lastLyricsScrollAt = now;
            _lyricsManualScrollUntil = now + LyricsManualScrollHold;

            double target = LyricsScroller.VerticalOffset + direction * LyricsScrollStep;
            if (target < 0) target = 0;
            if (target > LyricsScroller.ScrollableHeight) target = LyricsScroller.ScrollableHeight;
            LyricsScroller.ChangeView(null, target, null);
        }

        /// <summary>
        /// The status line under the column. It carries the load/absence message when there is
        /// nothing to show, and the scroll affordance once there is - one row rather than two,
        /// because they are never both true.
        /// </summary>
        private void RefreshLyricsChrome()
        {
            string status = _viewModel.LyricsOverlayText;
            if (status.Length == 0)
            {
                status = _viewModel.LyricsAreSynced
                    ? "FOLLOWING PLAYBACK   ·   RIGHT STICK  SCROLL"
                    : "NOT TIMED   ·   RIGHT STICK  SCROLL";
            }

            LyricsStatusText.Text = status;
        }

        private void ViewModel_SurfaceStateChanged(object sender, EventArgs e)
            => ApplySurfaceState();

        private void ViewModel_CurrentTrackPresentationChanged(object sender, EventArgs e)
        {
            RefreshArtwork();
            RefreshGoToArtistVisual();
        }

        /// <summary>
        /// Presents availability without touching IsEnabled — QueueButton aims XYFocusRight
        /// at this control, so disabling it would dead-end the ribbon chain rather than skip
        /// past it. See the same reasoning on Like.
        /// </summary>
        private void RefreshGoToArtistVisual()
        {
            bool canGo = _viewModel.CurrentTrack != null && ResolveArtist(_viewModel.CurrentTrack) != null;
            GoToArtistButton.Opacity = canGo ? 1.0 : 0.45;
            GoToArtistButton.Tag = canGo ? "Go to artist" : "Go to artist · unavailable";
            AutomationProperties.SetName(
                GoToArtistButton,
                canGo ? "Go to artist" : "Go to artist, unavailable for this track");

            // The two identity targets refuse the same way rather than disabling, so their status
            // strings have to say so too - ActionButton_GotFocus reads Tag, and a focus label that
            // promises "open album" on a track whose album cannot be resolved is a worse failure
            // than a dim control, because the refusal only appears after the press.
            var track = _viewModel.CurrentTrack;
            bool canOpenAlbum = track != null && ResolveAlbum(track) != null;
            AlbumArtButton.Tag = canOpenAlbum ? "Album art · open album" : "Album art · album unavailable";
            AlbumArtButton.Opacity = canOpenAlbum ? 1.0 : 0.75;
            AutomationProperties.SetName(
                AlbumArtButton,
                canOpenAlbum ? "Album artwork, open album" : "Album artwork, album unavailable for this track");

            string infoTag = track != null ? "Track info · open details" : "Track info · nothing playing";
            TrackInfoRight.Tag = infoTag;
            TrackInfoCompact.Tag = infoTag;
        }

        private void ViewModel_PlaybackFailureRaised(object sender, string message)
        {
            PlaybackErrorText.Text = Core.ErrorCodes.Annotate(message, Core.ErrorCodes.TrackOpenFailed);
        }

        private void ProgressTimer_Tick(object sender, object e)
        {
            if (!CanPresent) return;
            _viewModel.RefreshPlaybackSnapshot();
            EvaluateVisualizerAutomation();
        }

        private void RefreshPlaybackControls()
        {
            string playGlyph = _viewModel.IsPlaying ? "\uE769" : "\uE768";
            string playName = _viewModel.IsPlaying ? "Pause" : "Play";
            PlayButtonGlyphText.Text = playGlyph;
            PlayButton.Tag = playName;
            AutomationProperties.SetName(PlayButton, playName);

            string repeat = _viewModel.Repeat == RepeatMode.Off
                ? "Repeat: off"
                : _viewModel.Repeat == RepeatMode.All ? "Repeat: all" : "Repeat: one";
            RepeatModeBadgeText.Text = _viewModel.Repeat == RepeatMode.Off
                ? "×"
                : _viewModel.Repeat == RepeatMode.All ? "∞" : "1";
            RepeatModeBadge.Opacity = _viewModel.Repeat == RepeatMode.Off ? 0.48 : 1.0;
            RepeatButton.Tag = repeat;
            AutomationProperties.SetName(RepeatButton, repeat);
            string shuffle = _viewModel.Shuffle ? "Shuffle: on" : "Shuffle: off";
            ShuffleButton.Tag = shuffle;
            AutomationProperties.SetName(ShuffleButton, shuffle);
            QueueButton.Tag = "Queue · " + _viewModel.QueueCountText;
            AutomationProperties.SetName(QueueButton, "Queue, " + _viewModel.QueueCountText);

            // The slider stays focusable when seeking is unavailable (it is every ribbon
            // control's XYFocusDown target), so it reports availability visually instead.
            SeekSlider.Opacity = _viewModel.CanSeek ? 1.0 : 0.4;
            AutomationProperties.SetName(
                SeekSlider,
                _viewModel.CanSeek ? "Playback position" : "Playback position, seeking unavailable");

            _isUpdatingSeek = true;
            try
            {
                double maximum = Math.Max(1, _viewModel.Duration.TotalSeconds);
                SeekSlider.Maximum = maximum;
                // Avoid fighting an active scrub with the media session's deliberately
                // lagging Position getter. A focused slider resumes following playback as
                // soon as pointer/gamepad input has settled.
                if (DateTimeOffset.UtcNow >= _seekUiHoldUntil)
                    SeekSlider.Value = Math.Max(0, Math.Min(maximum, _viewModel.Position.TotalSeconds));
            }
            finally
            {
                _isUpdatingSeek = false;
            }

            if (FocusLabelText.Opacity > 0 &&
                FocusManager.GetFocusedElement() is Button focused && focused.Tag is string status)
                FocusLabelText.Text = status;
        }

        private async void RefreshArtwork()
        {
            if (!CanPresent) return;
            _artCancellation?.Cancel();
            _artCancellation?.Dispose();
            _artCancellation = new CancellationTokenSource();
            var token = _artCancellation.Token;
            var track = _viewModel.CurrentTrack;

            ArtImage.Source = null;
            ArtImage.Visibility = Visibility.Collapsed;
            if (track == null) return;

            try
            {
                var uri = await ResolveNowPlayingArtUriAsync(track);
                if (token.IsCancellationRequested || !CanPresent) return;
                var bitmap = await ((App)Application.Current).ArtCache.GetAsync(
                    uri,
                    Core.ArtCache.NowPlayingDecodeCap,
                    track.SourceId,
                    track.Id,
                    token);
                if (!token.IsCancellationRequested && CanPresent &&
                    ReferenceEquals(track, _viewModel.CurrentTrack) && bitmap != null)
                {
                    ArtImage.Source = bitmap;
                    ArtImage.Visibility = Visibility.Visible;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                // The monogram already provides the production fallback.
            }
        }

        /// <summary>
        /// Asks the owning source for art at the now-playing cap, rather than reusing
        /// <see cref="Track.ArtUri"/>.
        ///
        /// ⚠ Two separate reasons, both of which produced the "art shows in the library but
        /// not on Now Playing" report (2026-08-15):
        /// <list type="bullet">
        ///   <item>A Track that came back from <see cref="Core.Library.TrackListCache"/> has
        ///   ArtUri NULL by design - that class deliberately does not persist a URI with a
        ///   session token in it, and its own header flags this exact hazard for "whoever
        ///   wires a cache-hit Track into an art-displaying view". Now Playing was that view.</item>
        ///   <item>Even when populated, ArtUri is baked at the 300px grid cap, so the 1080px
        ///   decode was upscaling a thumbnail.</item>
        /// </list>
        /// Falls back to the track's own ArtUri when the source is not registered right now,
        /// which is what a local file that has already resolved its thumbnail relies on.
        /// </summary>
        private async Task<Uri?> ResolveNowPlayingArtUriAsync(Track track)
        {
            var source = ((App)Application.Current).Library?.TryGetSource(track.SourceId);
            if (source == null) return track.ArtUri;

            try
            {
                return await source.ResolveArtUriAsync(track, Core.ArtCache.NowPlayingDecodeCap)
                       ?? track.ArtUri;
            }
            catch
            {
                return track.ArtUri;
            }
        }

        private void ShowPendingPlaybackFailure()
        {
            if (!string.IsNullOrEmpty(PlaybackErrorText.Text)) return;
            string? failure = Engine.LastMediaFailure;
            if (string.IsNullOrEmpty(failure)) return;
            PlaybackErrorText.Text = Core.ErrorCodes.Annotate(
                "Last playback failure: " + failure + ".",
                Core.ErrorCodes.TrackOpenFailed);
        }

        // --- one renderer / scene stepping ----------------------------------------------

        private async void StartSceneVisualizer()
        {
            if (!CanPresent || _scenePresenter != null) return;
            int generation = _presentationGeneration;
            PlayerVisualizer.VisualizerSelectionService selection;
            try
            {
                selection = await ((App)Application.Current).GetVisualizerSelectionServiceAsync();
            }
            catch (Exception ex)
            {
                if (!CanPresent || generation != _presentationGeneration) return;
                ShowVisualizerFallback(
                    "visualizer catalogue unavailable — " + ex.Message,
                    Core.ErrorCodes.SceneStartFailed);
                return;
            }

            if (!CanPresent || generation != _presentationGeneration || _scenePresenter != null) return;
            _visualizerSelection = selection;
            RefreshVisualizerUi();

            var presenter = new Visualizer.ScenePresenter(ScenePanel);
            _scenePresenter = presenter;

            // Read the field, not the captured local: a later restart swaps _scenePresenter and
            // this provider outlives that swap. Returning null while it is being rebuilt just
            // parks the panel on its last values, which is what the control expects.
            VisualizerDebugPanel.SnapshotProvider = () => _scenePresenter?.GetDebugSnapshot();
            VisualizerDebugPanel.Visibility = Visualizer.VisualizerPreference.DebugPanelEnabled
                ? Visibility.Visible
                : Visibility.Collapsed;
            string initialSceneId = selection.CurrentSceneId ?? string.Empty;
            try
            {
                await presenter.StartAsync(initialSceneId);
            }
            catch (Exception ex)
            {
                if (CanPresent && generation == _presentationGeneration && ReferenceEquals(_scenePresenter, presenter))
                    ShowVisualizerFallback(ex.GetType().Name, Core.ErrorCodes.SceneStartFailed);
                else presenter.Dispose();
                return;
            }

            if (!CanPresent || generation != _presentationGeneration || !ReferenceEquals(_scenePresenter, presenter))
            {
                presenter.Dispose();
                return;
            }

            bool sceneRunning = presenter.FailureDetail == null &&
                                !string.IsNullOrEmpty(presenter.CurrentSceneId);
            if (!sceneRunning && presenter.FailureDetail == null)
            {
                // A single missing/rejected CSO must not black-screen the Player. Walk the
                // stable eligible list and record the failed preference through VIS04.
                foreach (var scene in selection.ManualScenes)
                {
                    if (string.Equals(scene.SceneId, initialSceneId, StringComparison.Ordinal)) continue;
                    bool loaded = await presenter.LoadSceneAsync(scene.SceneId);
                    if (!CanPresent || generation != _presentationGeneration ||
                        !ReferenceEquals(_scenePresenter, presenter)) return;
                    if (!loaded) continue;
                    var repair = selection.EligibilityRepair(scene.SceneId);
                    if (repair != null)
                    {
                        selection.NotifySceneApplied(repair, _playerClock.GetTimestamp());
                        Visualizer.VisualizerPreference.Set(scene.SceneId);
                    }
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate(
                        "Visualizer “" + FormatSceneName(initialSceneId) + "” could not load; showing " +
                        scene.DisplayName + ".",
                        Core.ErrorCodes.SceneChangeFailed);
                    sceneRunning = true;
                    break;
                }
            }

            SceneScrim.Visibility = sceneRunning ? Visibility.Visible : Visibility.Collapsed;
            if (!sceneRunning)
            {
                ShowVisualizerFallback(
                    presenter.FailureDetail ?? "no packaged scene could be loaded",
                    presenter.FailureCode ?? Core.ErrorCodes.SceneStartFailed);
                return;
            }

            var initialRequest = selection.EligibilityRepair(presenter.CurrentSceneId!);
            if (initialRequest != null)
                selection.NotifySceneApplied(initialRequest, _playerClock.GetTimestamp());
            UpdateSceneNames();
            RefreshVisualizerUi();
        }

        private void ShowVisualizerFallback(string detail, string code)
        {
            _scenePresenter?.Dispose();
            _scenePresenter = null;
            SceneScrim.Visibility = Visibility.Collapsed;
            if (FallbackVisualizerHost.Children.Count == 0)
            {
                FallbackVisualizerHost.Children.Add(new Controls.SpectrumVisualizerControl
                {
                    Amplitude = 1.0,
                    IsHighFrameRate = true,
                });
            }

            if (string.IsNullOrEmpty(PlaybackErrorText.Text))
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate(
                    "Visualizer scenes unavailable — " + detail + ". Showing fallback bars.",
                    code);
            }
        }

        /// <summary>
        /// The floor on how often a scene may actually be swapped. The native crossfade runs
        /// 0.6s; this is deliberately shorter than that (a switch during a fade retargets
        /// cleanly against the frozen composite) but long enough that a burst of presses
        /// cannot turn into a burst of scene loads.
        /// </summary>
        private static readonly TimeSpan MinimumSceneSwitchInterval = TimeSpan.FromMilliseconds(320);

        /// <summary>
        /// The scene we are heading to: set when a switch is requested, cleared when one is
        /// applied. Non-null means a switch is queued or in flight.
        /// </summary>
        private PlayerVisualizer.VisualizerSceneRequest? _pendingSceneRequest;
        private bool _sceneSwitchPumpRunning;
        private DateTimeOffset _lastSceneAppliedAt = DateTimeOffset.MinValue;

        /// <summary>
        /// Queues a scene switch. At most ONE runs at a time and the newest request wins.
        ///
        /// ⚠ This used to start a switch per call, with only a generation counter to discard
        /// the stale results. That is not the same thing as not doing the work: every call
        /// still opened the package file, read the .cso, created a pixel shader, and started a
        /// crossfade, so pressing RB quickly ran an unbounded number of those concurrently —
        /// Noah's "trying to change visualizers too fast crashed the app" (2026-08-15). The
        /// bumpers already ignore autorepeat (KeyStatus.WasKeyDown), so this is specifically
        /// about fast repeated presses and list selections, which nothing bounded.
        ///
        /// Note the renderer was never rendering two scenes at once — the crossfade blends
        /// against a single frozen snapshot of the previous composite, not a second live
        /// scene. The cost being bounded here is the load-and-swap, not the drawing.
        /// </summary>
        private async Task RequestSceneAsync(PlayerVisualizer.VisualizerSceneRequest? request)
        {
            if (request == null || !CanPresent) return;
            _pendingSceneRequest = request;

            if (_sceneSwitchPumpRunning) return;
            _sceneSwitchPumpRunning = true;
            try
            {
                await PumpSceneSwitchesAsync();
            }
            finally
            {
                _sceneSwitchPumpRunning = false;
            }
        }

        private async Task PumpSceneSwitchesAsync()
        {
            while (_pendingSceneRequest != null)
            {
                var request = _pendingSceneRequest;
                var selection = _visualizerSelection;
                var presenter = _scenePresenter;
                if (selection == null || presenter == null || !CanPresent)
                {
                    _pendingSceneRequest = null;
                    return;
                }

                var wait = MinimumSceneSwitchInterval - (DateTimeOffset.UtcNow - _lastSceneAppliedAt);
                if (wait > TimeSpan.Zero) await Task.Delay(wait);

                // Re-read rather than trusting the captured request: presses that arrived
                // during the wait supersede it, and skipping the intermediate scenes entirely
                // is the point.
                if (!ReferenceEquals(request, _pendingSceneRequest)) continue;
                if (!CanPresent) return;

                bool loaded = await presenter.LoadSceneAsync(request.SceneId);

                if (!CanPresent ||
                    !ReferenceEquals(selection, _visualizerSelection) ||
                    !ReferenceEquals(presenter, _scenePresenter))
                {
                    // A newer presenter may already have a pending request.
                    if (ReferenceEquals(request, _pendingSceneRequest)) _pendingSceneRequest = null;
                    continue;
                }
                if (!ReferenceEquals(request, _pendingSceneRequest)) continue;

                _pendingSceneRequest = null;
                _lastSceneAppliedAt = DateTimeOffset.UtcNow;

                if (!loaded)
                {
                    selection.NotifySceneFailed(request);
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate(
                        "Visualizer “" + FormatSceneName(request.SceneId) + "” could not load; trying the next eligible scene.",
                        Core.ErrorCodes.SceneChangeFailed);
                    // Loop rather than recurse - a chain of failing scenes must not grow a
                    // stack, and it must go through the same interval gate as everything else.
                    _pendingSceneRequest = selection.NextAfterFailure(request);
                    continue;
                }

                selection.NotifySceneApplied(request, _playerClock.GetTimestamp());
                if (request.PersistPreference) Visualizer.VisualizerPreference.Set(request.SceneId);
                UpdateSceneNames();
                RefreshVisualizerUi();
                ShowFocusLabel(SelectionStatus(request));
            }
        }

        /// <summary>
        /// Steps from the scene we are heading to, not the one on screen — otherwise a second
        /// press during an in-flight switch recomputes the same target and the two presses
        /// only move one step.
        /// </summary>
        private async Task CycleVisualizerSceneAsync(int direction)
        {
            if (_visualizerSelection == null) return;
            await RequestSceneAsync(
                _visualizerSelection.NextManual(direction, _pendingSceneRequest?.SceneId));
        }

        private static string FormatSceneName(string sceneId)
        {
            return string.Join(" ", (sceneId ?? string.Empty).Split('-')
                .Where(part => part.Length > 0)
                .Select(part => char.ToUpperInvariant(part[0]) + part.Substring(1)));
        }

        private void UpdateSceneNames()
        {
            string sceneId = _visualizerSelection?.CurrentSceneId ?? Visualizer.VisualizerPreference.Get();
            string name = SceneDisplayName(sceneId);
            VisualizerNameText.Text = name;
            ModalSceneNameText.Text = name;
        }

        private string SceneDisplayName(string sceneId)
        {
            if (_visualizerSelection != null)
            {
                foreach (var scene in _visualizerSelection.Catalog)
                {
                    if (string.Equals(scene.SceneId, sceneId, StringComparison.Ordinal)) return scene.DisplayName;
                }
            }
            return FormatSceneName(sceneId);
        }

        private static string SelectionStatus(PlayerVisualizer.VisualizerSceneRequest request)
        {
            return request.Reason == PlayerVisualizer.VisualizerSelectionReason.Dynamic
                ? "Dynamic visualizer change"
                : request.Reason == PlayerVisualizer.VisualizerSelectionReason.Timed
                    ? "Timed visualizer change"
                    : request.Reason == PlayerVisualizer.VisualizerSelectionReason.Random
                        ? "Random visualizer"
                        : "Visualizer selected";
        }

        private void EvaluateVisualizerAutomation()
        {
            var selection = _visualizerSelection;
            var presenter = _scenePresenter;
            if (selection == null || presenter == null ||
                _viewModel.SurfaceState.Modal == PlayerModal.VisualizerConfig)
            {
                return;
            }

            bool hasFeatures = presenter.TryGetFeatureSample(out var features);
            var track = _viewModel.CurrentTrack;
            string? trackKey = track == null ? null : track.SourceId + "\n" + track.Id;
            var request = selection.TryGetAutomaticCandidate(new PlayerVisualizer.VisualizerAutomationSample(
                _playerClock.GetTimestamp(),
                trackKey,
                _viewModel.Position,
                _viewModel.IsPlaying,
                hasFeatures,
                features));

            if (_lastDynamicFallbackState != selection.IsDynamicFallbackActive)
            {
                _lastDynamicFallbackState = selection.IsDynamicFallbackActive;
                RefreshVisualizerUi();
            }

            if (request != null) _ = RequestSceneAsync(request);
        }

        private void RefreshVisualizerUi()
        {
            var selection = _visualizerSelection;
            if (selection == null) return;
            var settings = selection.Settings;
            string mode = settings.Mode == PlayerVisualizer.VisualizerChangeMode.Dynamic
                ? "Dynamic"
                : settings.Mode == PlayerVisualizer.VisualizerChangeMode.Timed ? "Timed" : "Off";
            string badge = settings.Mode == PlayerVisualizer.VisualizerChangeMode.Dynamic
                ? "⚡"
                : settings.Mode == PlayerVisualizer.VisualizerChangeMode.Timed ? "◷" : "OFF";
            VisualizerModeBadgeText.Text = badge;
            VisualizerModeBadgeText.FontSize = settings.Mode == PlayerVisualizer.VisualizerChangeMode.Off ? 5.7 : 8;
            VisualizerModeButton.Tag = "Visualizer change: " + mode;
            AutomationProperties.SetName(VisualizerModeButton, "Visualizer change mode, " + mode);

            FavoritesOnlyStateBadgeText.Text = settings.FavoritesOnly ? "★" : "ALL";
            FavoritesOnlyStateBadgeText.FontSize = settings.FavoritesOnly ? 8 : 6.5;
            FavoritesOnlyButton.Tag = "Favorites only: " + (settings.FavoritesOnly ? "on" : "off");
            AutomationProperties.SetName(
                FavoritesOnlyButton,
                "Favorites-only visualizers, " + (settings.FavoritesOnly ? "on" : "off"));
            SetSelected(FavoritesOnlyButton, settings.FavoritesOnly);

            SetConfigSelected(DynamicModeButton, settings.Mode == PlayerVisualizer.VisualizerChangeMode.Dynamic);
            SetConfigSelected(TimedModeButton, settings.Mode == PlayerVisualizer.VisualizerChangeMode.Timed);
            SetConfigSelected(OffModeButton, settings.Mode == PlayerVisualizer.VisualizerChangeMode.Off);
            ConfigFavoritesOnlyButton.Content = "Favorites only  ·  " + (settings.FavoritesOnly ? "On" : "Off");
            AutomationProperties.SetName(
                ConfigFavoritesOnlyButton,
                "Favorites only, " + (settings.FavoritesOnly ? "on" : "off"));
            // Unavailability is presented, never enforced through IsEnabled: this button is
            // ConfigFavoritesOnlyButton's XYFocusDown target, and UWP will not move focus to a
            // disabled element — it dead-ends rather than skipping. Dim it and let the click
            // refuse instead.
            bool timedInterval = settings.Mode == PlayerVisualizer.VisualizerChangeMode.Timed;
            TimedIntervalButton.Content = "Timed interval  ·  " + FormatSeconds(settings.TimedSeconds) +
                                          (timedInterval ? string.Empty : "   (Timed mode only)");
            TimedIntervalButton.Opacity = timedInterval ? 1.0 : 0.45;
            AutomationProperties.SetName(
                TimedIntervalButton,
                timedInterval
                    ? "Timed interval, " + FormatSeconds(settings.TimedSeconds)
                    : "Timed interval, unavailable outside Timed mode");
            MinimumDwellButton.Content = "Minimum dwell  ·  " + FormatSeconds(settings.MinimumDwellSeconds);
            SensitivityButton.Content = "Sensitivity  ·  " + settings.Sensitivity;
            AdvancedPanel.Visibility = _advancedVisualizerSettingsOpen
                ? Visibility.Visible
                : Visibility.Collapsed;
            AdvancedButton.Content = _advancedVisualizerSettingsOpen ? "Advanced  ⌃" : "Advanced  ⌄";
            AdvancedButton.XYFocusDown = _advancedVisualizerSettingsOpen
                ? MinimumDwellButton
                : VisualizerModalCloseButton;
            VisualizerModalCloseButton.XYFocusUp = _advancedVisualizerSettingsOpen
                ? SensitivityButton
                : AdvancedButton;

            var pool = selection.AutomaticPool;
            if (selection.IsDynamicFallbackActive)
            {
                VisualizerWarningText.Text = "Audio analysis is unavailable. Dynamic is quietly using the saved timed interval.";
            }
            else if (pool.Warning == PlayerVisualizer.VisualizerEligibilityWarning.FavoritesOnlyHasNoFavorites)
            {
                VisualizerWarningText.Text = "No favorites yet. Automatic changes are using the curated safe set.";
            }
            else if (pool.Warning == PlayerVisualizer.VisualizerEligibilityWarning.CuratedFallbackMetadataMissing)
            {
                VisualizerWarningText.Text = "No favorites or curated fallback metadata. Using the first enabled visualizers.";
            }
            else
            {
                VisualizerWarningText.Text = string.Empty;
            }

            int releaseCount = selection.Catalog.Count(scene => scene.IsReleaseEligible);
            SceneListHeaderText.Text = selection.ManualScenes.Count + " ENABLED / " + releaseCount;
            ReconcileVisualizerRows(pool);
            UpdateSceneNames();
        }

        private void ReconcileVisualizerRows(PlayerVisualizer.VisualizerEligibilityResult automaticPool)
        {
            var selection = _visualizerSelection;
            if (selection == null) return;
            var fallbackIds = new HashSet<string>(StringComparer.Ordinal);
            if (automaticPool.PoolKind == PlayerVisualizer.VisualizerPoolKind.CuratedFallback ||
                automaticPool.PoolKind == PlayerVisualizer.VisualizerPoolKind.StableCatalogFallback)
            {
                foreach (var scene in automaticPool.Scenes) fallbackIds.Add(scene.SceneId);
            }

            var ordered = PlayerVisualizer.VisualizerSceneOrder.Manual(
                selection.Catalog.Where(scene => scene.IsReleaseEligible));
            var target = new List<VisualizerSceneRowViewModel>(ordered.Count);
            foreach (var scene in ordered)
            {
                var row = _viewModel.VisualizerSceneRows.FirstOrDefault(
                    candidate => string.Equals(candidate.SceneId, scene.SceneId, StringComparison.Ordinal)) ??
                    new VisualizerSceneRowViewModel(scene);
                row.Update(
                    string.Equals(selection.CurrentSceneId, scene.SceneId, StringComparison.Ordinal),
                    selection.IsFavorite(scene.SceneId),
                    selection.IsEnabled(scene.SceneId),
                    fallbackIds.Contains(scene.SceneId));
                target.Add(row);
            }

            for (int i = _viewModel.VisualizerSceneRows.Count - 1; i >= 0; i--)
            {
                if (!target.Contains(_viewModel.VisualizerSceneRows[i]))
                    _viewModel.VisualizerSceneRows.RemoveAt(i);
            }
            for (int i = 0; i < target.Count; i++)
            {
                if (i < _viewModel.VisualizerSceneRows.Count &&
                    ReferenceEquals(_viewModel.VisualizerSceneRows[i], target[i]))
                {
                    continue;
                }
                int existing = _viewModel.VisualizerSceneRows.IndexOf(target[i]);
                if (existing >= 0) _viewModel.VisualizerSceneRows.Move(existing, i);
                else _viewModel.VisualizerSceneRows.Insert(i, target[i]);
            }
        }

        private static string FormatSeconds(int seconds)
            => seconds >= 60 && seconds % 60 == 0
                ? (seconds / 60) + ((seconds / 60) == 1 ? " minute" : " minutes")
                : seconds + " seconds";

        private async Task PersistVisualizerSettingsAsync()
        {
            var selection = _visualizerSelection;
            if (selection == null) return;
            if (await Visualizer.VisualizerSettingsStore.SaveAsync(selection.Settings)) return;
            PlaybackErrorText.Text = Core.ErrorCodes.Annotate(
                "Visualizer settings could not be saved; this session still uses the change.",
                Core.ErrorCodes.VisualizerSettingsSaveFailed);
        }

        private void FocusCurrentVisualizerRow()
        {
            int index = 0;
            string? current = _visualizerSelection?.CurrentSceneId;
            for (int i = 0; i < _viewModel.VisualizerSceneRows.Count; i++)
            {
                if (!string.Equals(_viewModel.VisualizerSceneRows[i].SceneId, current, StringComparison.Ordinal))
                    continue;
                index = i;
                break;
            }

            if (_viewModel.VisualizerSceneRows.Count == 0)
            {
                _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low,
                    () => DynamicModeButton.Focus(FocusState.Programmatic));
                return;
            }

            VisualizerSceneList.SelectedIndex = index;
            Core.FocusHelpers.FocusItemWhenRealized(VisualizerSceneList, () => index);
        }

        private void FocusSelectedVisualizerRow()
        {
            if (_viewModel.VisualizerSceneRows.Count == 0)
            {
                DynamicModeButton.Focus(FocusState.Programmatic);
                return;
            }

            int index = VisualizerSceneList.SelectedIndex;
            if (index < 0 || index >= _viewModel.VisualizerSceneRows.Count)
            {
                FocusCurrentVisualizerRow();
                return;
            }

            Core.FocusHelpers.FocusItemWhenRealized(VisualizerSceneList, () => index);
        }

        private bool IsVisualizerInspectorLeftEdge(DependencyObject? focused)
            => Core.FocusHelpers.IsWithin(focused, DynamicModeButton) ||
               Core.FocusHelpers.IsWithin(focused, ConfigFavoritesOnlyButton) ||
               Core.FocusHelpers.IsWithin(focused, TimedIntervalButton) ||
               Core.FocusHelpers.IsWithin(focused, AdvancedButton) ||
               Core.FocusHelpers.IsWithin(focused, MinimumDwellButton) ||
               Core.FocusHelpers.IsWithin(focused, SensitivityButton) ||
               Core.FocusHelpers.IsWithin(focused, VisualizerModalCloseButton);

        private bool MoveVisualizerInspectorFocus(VirtualKey key, DependencyObject? focused)
        {
            bool up = key == VirtualKey.Up || key == VirtualKey.GamepadDPadUp;
            bool down = key == VirtualKey.Down || key == VirtualKey.GamepadDPadDown;
            if (!up && !down) return false;

            Control? target = null;
            if (Core.FocusHelpers.IsWithin(focused, DynamicModeButton))
                target = up ? DynamicModeButton : ConfigFavoritesOnlyButton;
            else if (Core.FocusHelpers.IsWithin(focused, TimedModeButton))
                target = up ? TimedModeButton : ConfigFavoritesOnlyButton;
            else if (Core.FocusHelpers.IsWithin(focused, OffModeButton))
                target = up ? OffModeButton : ConfigFavoritesOnlyButton;
            else if (Core.FocusHelpers.IsWithin(focused, ConfigFavoritesOnlyButton))
                target = up
                    ? ActiveVisualizerModeButton()
                    : TimedIntervalButton.IsEnabled ? TimedIntervalButton : AdvancedButton;
            else if (Core.FocusHelpers.IsWithin(focused, TimedIntervalButton))
                target = up ? ConfigFavoritesOnlyButton : AdvancedButton;
            else if (Core.FocusHelpers.IsWithin(focused, AdvancedButton))
                target = up
                    ? TimedIntervalButton.IsEnabled ? TimedIntervalButton : ConfigFavoritesOnlyButton
                    : _advancedVisualizerSettingsOpen ? MinimumDwellButton : VisualizerModalCloseButton;
            else if (Core.FocusHelpers.IsWithin(focused, MinimumDwellButton))
                target = up ? AdvancedButton : SensitivityButton;
            else if (Core.FocusHelpers.IsWithin(focused, SensitivityButton))
                target = up ? MinimumDwellButton : VisualizerModalCloseButton;
            else if (Core.FocusHelpers.IsWithin(focused, VisualizerModalCloseButton))
                target = up
                    ? _advancedVisualizerSettingsOpen ? SensitivityButton : AdvancedButton
                    : VisualizerModalCloseButton;

            if (target == null) return false;
            target.Focus(FocusState.Keyboard);
            return true;
        }

        private Button ActiveVisualizerModeButton()
            => _visualizerSelection?.Settings.Mode == PlayerVisualizer.VisualizerChangeMode.Timed
                ? TimedModeButton
                : _visualizerSelection?.Settings.Mode == PlayerVisualizer.VisualizerChangeMode.Off
                    ? OffModeButton
                    : DynamicModeButton;

        private VisualizerSceneRowViewModel? FocusedVisualizerRow()
        {
            DependencyObject? current = FocusManager.GetFocusedElement() as DependencyObject;
            if (!Core.FocusHelpers.IsWithin(current, VisualizerSceneList)) return null;
            while (current != null && !ReferenceEquals(current, VisualizerSceneList))
            {
                if (current is ListViewItem item && item.Content is VisualizerSceneRowViewModel row)
                    return row;
                current = VisualTreeHelper.GetParent(current);
            }
            return VisualizerSceneList.SelectedItem as VisualizerSceneRowViewModel;
        }

        // --- reducer-driven surface and back behavior -----------------------------------

        private void ApplySurfaceState()
        {
            var state = _viewModel.SurfaceState;
            bool main = state.Mode == PlayerMode.Main;
            bool queue = main && state.RightPanel == PlayerRightPanel.Queue;
            bool lyrics = main && state.LyricsVisible;
            bool artInfoHidden = state.ArtInfoHidden;

            MainLayer.Visibility = main ? Visibility.Visible : Visibility.Collapsed;
            AlbumArtHost.Visibility = main && !artInfoHidden ? Visibility.Visible : Visibility.Collapsed;
            TrackInfoRight.Visibility = main && !artInfoHidden && !queue && !lyrics
                ? Visibility.Visible : Visibility.Collapsed;
            TrackInfoCompact.Visibility = main && !artInfoHidden && (queue || lyrics)
                ? Visibility.Visible : Visibility.Collapsed;
            QueueDockLayer.Visibility = main && queue && !state.UiHidden
                ? Visibility.Visible : Visibility.Collapsed;
            bool lyricsShowing = main && lyrics && !state.UiHidden;
            if (lyricsShowing && LyricsOverlayLayer.Visibility != Visibility.Visible)
            {
                // Opening the overlay always starts on the song, never wherever a previous
                // manual scroll left the column.
                _lyricsManualScrollUntil = DateTimeOffset.MinValue;
                RefreshLyricsChrome();
                // The column has no realized containers until this becomes visible and lays
                // out, so the scroll has to wait a beat rather than run on this pass.
                var _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
                {
                    if (LyricsScrollActive) ScrollActiveLyricLineIntoView();
                });
            }

            LyricsOverlayLayer.Visibility = lyricsShowing ? Visibility.Visible : Visibility.Collapsed;
            ApplyIdentityFocusGraph(main && !artInfoHidden, queue || lyrics);
            SetSelected(QueueButton, queue);
            // LyricsButton is a HERO (HeroButtonStyle), not a plain ribbon button - see SetSelected's
            // comment. TvInkBrush/TvAccentBrush live in Palette.xaml (App scope), so this must go
            // through Application.Current.Resources, not the bare page indexer (CLAUDE.md's
            // NowPlayingPage crash note).
            SetSelected(LyricsButton, lyrics,
                (Brush)Application.Current.Resources["TvAccentBrush"],
                (Brush)Application.Current.Resources["TvInkBrush"]);
            SetSelected(ArtInfoButton, artInfoHidden);

            bool fineSeek = main && state.Transient == PlayerTransient.FineSeek;
            FineSeekTransientLayer.Visibility = fineSeek ? Visibility.Visible : Visibility.Collapsed;
            SetSelected(FineSeekButton, fineSeek);
            if (!fineSeek) _fineSeek = null;

            bool equalizer = main && state.Modal == PlayerModal.Equalizer;
            EqualizerModalLayer.Visibility = equalizer ? Visibility.Visible : Visibility.Collapsed;
            SetSelected(EqButton, equalizer);

            // ⚠ Both modals share ONE ModalOverlayState push below, so the flag has to track
            // "some modal is open", not "the visualizer modal is open" - pushing per modal would
            // leak a push the moment a second one existed, which is now.
            bool visualizerModal = main && state.Modal == PlayerModal.VisualizerConfig;
            bool modal = visualizerModal || equalizer;
            VisualizerConfigLayer.Visibility = visualizerModal ? Visibility.Visible : Visibility.Collapsed;
            if (modal && !_modalStatePushed)
            {
                Core.ModalOverlayState.Push();
                _modalStatePushed = true;
            }
            else if (!modal && _modalStatePushed)
            {
                Core.ModalOverlayState.Pop();
                _modalStatePushed = false;
                // ⚠ Scoped to the visualizer modal by _pushedModal, not fired on every close.
                // Automation reset is a consequence of leaving the SCENE picker; running it when
                // the EQ workshop closes would silently restart scene automation for an unrelated
                // reason.
                if (_pushedModal == PlayerModal.VisualizerConfig)
                    _visualizerSelection?.ResetAutomation(_playerClock.GetTimestamp());
            }
            if (modal) _pushedModal = state.Modal;

            if (!state.IsPlainMain) CancelShortcutRecognition();
            ApplyUiHiddenLifecycle(state.UiHidden);
        }

        private void ApplyIdentityFocusGraph(bool identitiesVisible, bool compact)
        {
            // Assign only visible controls. Explicit XYFocus treats a collapsed target as a
            // dead end, so this wiring belongs beside the visibility state rather than XAML.
            Control[] visualizerGroup = { FavoritesOnlyButton, VisualizerModeButton, VisualizerButton, RandomButton, ArtInfoButton };
            Control[] playbackGroup = { RepeatButton, ShuffleButton, PreviousButton, PlayButton, NextButton, LikeButton, AddButton };
            Control[] toolsGroup = { EqButton, FineSeekButton, LyricsButton, QueueButton, GoToArtistButton };
            foreach (var control in visualizerGroup) control.XYFocusUp = identitiesVisible ? AlbumArtButton : control;
            foreach (var control in playbackGroup) control.XYFocusUp = control;
            foreach (var control in toolsGroup) control.XYFocusUp = identitiesVisible && !compact ? TrackInfoRight : control;

            if (!identitiesVisible) return;
            if (!compact)
            {
                AlbumArtButton.XYFocusLeft = AlbumArtButton;
                AlbumArtButton.XYFocusRight = TrackInfoRight;
                AlbumArtButton.XYFocusDown = _lastVisualizerGroupFocus;
                TrackInfoRight.XYFocusLeft = AlbumArtButton;
                TrackInfoRight.XYFocusRight = TrackInfoRight;
                TrackInfoRight.XYFocusDown = _lastToolsGroupFocus;
            }
            else
            {
                AlbumArtButton.XYFocusLeft = AlbumArtButton;
                AlbumArtButton.XYFocusRight = AlbumArtButton;
                AlbumArtButton.XYFocusDown = TrackInfoCompact;
                TrackInfoCompact.XYFocusUp = AlbumArtButton;
                TrackInfoCompact.XYFocusLeft = TrackInfoCompact;
                TrackInfoCompact.XYFocusRight = TrackInfoCompact;
                TrackInfoCompact.XYFocusDown = _lastVisualizerGroupFocus;
            }
        }

        private bool TryConsumeBack()
        {
            // Captured BEFORE reducing: the reducer returns the next state, so by the time it
            // answers, the transient that is being closed is gone. Fine Seek's B must cancel
            // (restore the entry position) rather than merely close, and that needs to know
            // which transient it was.
            var closingTransient = _viewModel.SurfaceState.Transient;

            // P3 adds the first real platform overlays on this page. The reducer's own first
            // back priority handles them, so the menu/prompt must be declared to it rather
            // than checked separately - otherwise two owners would race for one press.
            bool hasPlatformOverlay = PlayerContextMenu.IsOpen || PlayerNamePrompt.IsOpen;

            var result = _viewModel.ReduceBack(new PlayerBackContext(hasPlatformOverlay));
            switch (result.Action)
            {
                case PlayerBackAction.DelegateToFrame:
                    return false;

                case PlayerBackAction.ClosePlatformOverlay:
                    if (PlayerNamePrompt.IsOpen) PlayerNamePrompt.HandleBack();
                    else PlayerContextMenu.HandleBack();
                    return true;

                case PlayerBackAction.NavigateWebHistory:
                    // P3 still creates no WebView. Keeping this as an explicit no-op makes the
                    // adapter execute the reducer's one action once.
                    return true;

                case PlayerBackAction.CloseTransient:
                    if (closingTransient == PlayerTransient.FineSeek) CancelFineSeek();
                    if (result.FocusTarget != PlayerFocusTarget.None)
                        RestoreFocus(result.FocusTarget);
                    return true;

                default:
                    if (result.FocusTarget != PlayerFocusTarget.None)
                        RestoreFocus(result.FocusTarget);
                    return true;
            }
        }

        public bool HandleBack() => TryConsumeBack();

        protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
        {
            base.OnNavigatingFrom(e);
            if (e.NavigationMode == NavigationMode.Back && TryConsumeBack()) e.Cancel = true;
        }

        private void RestoreFocus(PlayerFocusTarget target)
        {
            Control control = target switch
            {
                PlayerFocusTarget.Visualizer => VisualizerButton,
                PlayerFocusTarget.Queue => QueueButton,
                PlayerFocusTarget.Lyrics => LyricsButton,
                PlayerFocusTarget.Equalizer => EqButton,
                PlayerFocusTarget.FineSeek => FineSeekButton,
                PlayerFocusTarget.Add => AddButton,
                _ => PlayButton,
            };
            _lastRibbonFocus = control;
            _hasDirectionalEntry = true;
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => control.Focus(FocusState.Programmatic));
        }

        private void OpenVisualizerConfig()
        {
            _viewModel.Dispatch(PlayerSurfaceAction.OpenModal(PlayerModal.VisualizerConfig, PlayerFocusTarget.Visualizer));
            _visualizerSelection?.ResetAutomation(_playerClock.GetTimestamp());
            RefreshVisualizerUi();
            FocusCurrentVisualizerRow();
        }

        private void ToggleQueueDock()
        {
            if (_viewModel.SurfaceState.RightPanel == PlayerRightPanel.Queue)
            {
                var result = _viewModel.ReduceBack();
                RestoreFocus(result.FocusTarget);
                return;
            }

            _viewModel.Dispatch(PlayerSurfaceAction.OpenRightPanel(
                PlayerRightPanel.Queue,
                PlayerFocusTarget.Queue));
            FocusQueueDock();
        }

        private void FocusQueueDock()
        {
            if (_viewModel.QueueRows.Count > 0)
            {
                Core.FocusHelpers.FocusItemWhenRealized(QueueDockList, PreferredQueueIndex);
                return;
            }

            // Empty Queue has no actionable row, so keep focus on its still-visible ribbon
            // trigger rather than inventing a dead button inside the dock.
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low,
                () => QueueButton.Focus(FocusState.Programmatic));
        }

        private int PreferredQueueIndex()
        {
            for (int i = 0; i < _viewModel.QueueRows.Count; i++)
            {
                if (_viewModel.QueueRows[i].IsNowPlaying) return i;
            }
            return _viewModel.QueueRows.Count > 0 ? 0 : -1;
        }

        // --- tap/hold and focus input ----------------------------------------------------

        private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            VirtualKey key = Core.GamepadKeyboardMap.Normalize(e.Key);

            // V2a: a side-effect-free controller route to the persisted diagnostics panel.
            // Do this before surface routing so LS remains usable while the Player chrome is
            // hidden, but never lets its stick click reach an underlying surface.
            if (HandleDebugPanelShortcut(key, e.KeyStatus.WasKeyDown))
            {
                e.Handled = true;
                return;
            }

            // RS toggles Hide UI from anywhere on the Player (2026-08-17). Placed HERE, above the
            // UiHidden branch below, so the same press that hides the chrome also brings it back -
            // that branch swallows everything except B and A precisely so invisible controls
            // cannot be activated, and RS has to be let through before it.
            if (key == VirtualKey.GamepadRightThumbstickButton)
            {
                if (!e.KeyStatus.WasKeyDown) ToggleUiHidden();
                e.Handled = true;
                return;
            }

            // Hide UI is a real toggle rather than the old fullscreen mode. B stays on the
            // ordinary back path; A invokes the same control that hid the canvas, while every
            // other input is swallowed so invisible controls cannot activate underneath it.
            if (_viewModel.SurfaceState.UiHidden)
            {
                if (IsBackKey(key)) return;
                if (key == VirtualKey.GamepadA && !e.KeyStatus.WasKeyDown)
                    ToggleUiHidden();
                e.Handled = true;
                return;
            }

            NoteInput();

            // A platform overlay owns input while it is up. B still reaches it through
            // IBackHandler; everything else is the control's own native list/text handling,
            // so this returns WITHOUT marking the event handled and without running any of
            // Player's own routing beneath.
            if (PlayerContextMenu.IsOpen || PlayerNamePrompt.IsOpen)
            {
                if (PlayerContextMenu.IsOpen) PlayerContextMenu.EnsureFocusInside();
                return;
            }

            // The config modal is a real focus scope. Spatial navigation alone is insufficient:
            // when Timed Interval is disabled, UWP skips it by geometry and can choose a closer
            // ribbon control behind the modal. Keep cross-column and vertical travel explicit so
            // focus cannot leak through the scrim, while leaving A/ListView activation native.
            // Same containment contract for the EQ workshop, and it needs one for a sharper reason
            // than the config modal does: EqualizerControl's outward XYFocus wiring is designed for
            // the Settings host, where a category rail sits to its left and is a legitimate target.
            // In this host there is no rail - just the ribbon behind the scrim - so the strip's left
            // edge and the card's own edges would otherwise hand focus straight through. B is not
            // intercepted here: it belongs to IBackHandler, which closes the modal (CLAUDE.md - a
            // handled KeyDown does not suppress the shell's back, it doubles it).
            if (_viewModel.SurfaceState.Modal == PlayerModal.Equalizer)
            {
                var eqFocused = FocusManager.GetFocusedElement() as DependencyObject;
                if (!Core.FocusHelpers.IsWithin(eqFocused, EqualizerModalLayer))
                {
                    if (!PlayerEqWorkshop.FocusFirstControl()) EqButton.Focus(FocusState.Programmatic);
                    e.Handled = true;
                }
                return;
            }

            if (_viewModel.SurfaceState.Modal == PlayerModal.VisualizerConfig)
            {
                var focused = FocusManager.GetFocusedElement() as DependencyObject;
                if (!Core.FocusHelpers.IsWithin(focused, VisualizerConfigLayer))
                {
                    FocusSelectedVisualizerRow();
                    e.Handled = true;
                    return;
                }

                if (key == VirtualKey.GamepadX || key == VirtualKey.GamepadY)
                {
                    if (!e.KeyStatus.WasKeyDown)
                        _ = ToggleFocusedVisualizerRowAsync(key == VirtualKey.GamepadX);
                    e.Handled = true;
                    return;
                }

                if (key == VirtualKey.GamepadDPadRight &&
                    Core.FocusHelpers.IsWithin(focused, VisualizerSceneList))
                {
                    DynamicModeButton.Focus(FocusState.Programmatic);
                    e.Handled = true;
                    return;
                }

                if (key == VirtualKey.GamepadDPadLeft &&
                    IsVisualizerInspectorLeftEdge(focused))
                {
                    FocusSelectedVisualizerRow();
                    e.Handled = true;
                    return;
                }

                if (MoveVisualizerInspectorFocus(key, focused))
                {
                    e.Handled = true;
                    return;
                }
            }

            // The dock owns queue row actions. Its ListView is the only focus scope Menu may
            // target, so a press on the live ribbon cannot mutate a row hidden behind the dock.
            if (key == VirtualKey.GamepadMenu &&
                _viewModel.SurfaceState.RightPanel == PlayerRightPanel.Queue &&
                Core.FocusHelpers.IsWithin(FocusManager.GetFocusedElement() as DependencyObject, QueueDockList) &&
                !PlayerContextMenu.IsOpen &&
                !PlayerNamePrompt.IsOpen)
            {
                ShowQueueMenu();
                e.Handled = true;
                return;
            }

            // P3 transients own input while they are up. This block sits ABOVE the RT, LB/RB,
            // and X/Y branches deliberately: Fine Seek needs LB/RB for its ±5s step, and if
            // the scene-stepping branch were reached first the bumpers would change the
            // visualizer out from under an open seek preview.
            if (_viewModel.SurfaceState.Transient != PlayerTransient.None &&
                HandleTransientKey(key, e))
            {
                e.Handled = true;
                return;
            }

            if (key == VirtualKey.GamepadRightTrigger)
            {
                ApplyShortcut(!e.KeyStatus.WasKeyDown, PlayButton, TogglePlayback);
                e.Handled = true;
                return;
            }

            if ((key == VirtualKey.GamepadLeftShoulder || key == VirtualKey.GamepadRightShoulder) &&
                _viewModel.SurfaceState.IsPlainMain)
            {
                if (!e.KeyStatus.WasKeyDown)
                {
                    bool previous = key == VirtualKey.GamepadLeftShoulder;
                    _ = CycleVisualizerSceneAsync(previous ? -1 : 1);
                    ShowFocusLabel(previous ? "LB · Previous visualizer" : "RB · Next visualizer");
                }
                e.Handled = true;
                return;
            }

            if (key == VirtualKey.GamepadX)
            {
                BeginShortcut(_xGesture, _xHoldTimer);
                e.Handled = true;
                return;
            }
            if (key == VirtualKey.GamepadY)
            {
                ApplyShortcut(!e.KeyStatus.WasKeyDown, LyricsButton, ToggleLyricsOverlay);
                e.Handled = true;
                return;
            }

            // Right stick scrolls the lyric column. Deliberately NOT gated on WasKeyDown -
            // unlike the bumpers, a held stick SHOULD repeat here; ScrollLyricsBy rate-limits
            // instead. Nothing in the overlay is focusable, so this is the only way to reach
            // an unsynced lyric sheet longer than the panel, and it is also how you read ahead
            // of a synced one.
            if ((key == VirtualKey.GamepadRightThumbstickUp ||
                 key == VirtualKey.GamepadRightThumbstickDown) &&
                LyricsScrollActive)
            {
                ScrollLyricsBy(key == VirtualKey.GamepadRightThumbstickUp ? -1 : 1);
                e.Handled = true;
                return;
            }

            // A on Add is a tap/hold gesture rather than a plain activation, so it has to be
            // intercepted before the Button's native click. Every other control keeps A as a
            // straight activation (spec §4.1).
            if (key == VirtualKey.GamepadA &&
                _viewModel.SurfaceState.IsPlainMain &&
                Core.FocusHelpers.IsWithin(
                    FocusManager.GetFocusedElement() as DependencyObject,
                    AddButton))
            {
                BeginShortcut(_addGesture, _addHoldTimer);
                e.Handled = true;
                return;
            }

            if ((key == VirtualKey.Left || key == VirtualKey.GamepadDPadLeft ||
                 key == VirtualKey.Right || key == VirtualKey.GamepadDPadRight) &&
                Core.FocusHelpers.IsWithin(
                    FocusManager.GetFocusedElement() as DependencyObject,
                    SeekSlider))
            {
                // The slider is focusable even when seeking is unavailable, so refuse rather
                // than seek against a duration the engine has not reported yet. Still handled,
                // so left/right cannot fall through to spatial navigation off the slider.
                if (!_viewModel.CanSeek)
                {
                    e.Handled = true;
                    return;
                }

                // Gamepad D-pad keys otherwise run XAML spatial navigation and leave the
                // Slider at its bounds. Keep the primary seek gesture on the control and
                // accumulate from its visible value rather than the platform session's
                // deliberately lagging Position getter.
                var now = DateTimeOffset.UtcNow;
                if (now - _lastPrimarySeekAt >= PrimarySeekRepeatInterval)
                {
                    _lastPrimarySeekAt = now;
                    double seconds = key == VirtualKey.Left || key == VirtualKey.GamepadDPadLeft
                        ? -SeekSlider.SmallChange
                        : SeekSlider.SmallChange;
                    double target = Math.Max(
                        SeekSlider.Minimum,
                        Math.Min(SeekSlider.Maximum, SeekSlider.Value + seconds));
                    _isUpdatingSeek = true;
                    try
                    {
                        SeekSlider.Value = target;
                    }
                    finally
                    {
                        _isUpdatingSeek = false;
                    }
                    _seekUiHoldUntil = now + PrimarySeekUiHold;
                    Engine.SeekTo(TimeSpan.FromSeconds(target));
                    _viewModel.RefreshPlaybackSnapshot();
                }
                e.Handled = true;
                return;
            }

            if (!_hasDirectionalEntry && IsDirectionalKey(key))
            {
                _hasDirectionalEntry = true;
                _lastRibbonFocus = PlayButton;
                PlayButton.Focus(FocusState.Keyboard);
                e.Handled = true;
                return;
            }

            if ((key == VirtualKey.Up || key == VirtualKey.GamepadDPadUp) &&
                Core.FocusHelpers.IsWithin(FocusManager.GetFocusedElement() as DependencyObject, SeekSlider))
            {
                (_lastRibbonFocus ?? PlayButton).Focus(FocusState.Keyboard);
                e.Handled = true;
            }
        }

        /// <summary>
        /// Routes one key while a transient owns Player input. Returns true when the key was
        /// consumed — including keys that are deliberately swallowed rather than acted on, so
        /// a shortcut cannot fire on the surface underneath.
        /// </summary>
        private bool HandleTransientKey(VirtualKey key, KeyRoutedEventArgs e)
        {
            var transient = _viewModel.SurfaceState.Transient;

            // B is never handled here. It runs through IBackHandler/App.HandleBack so one
            // press performs exactly one action; handling KeyDown would not suppress the
            // shell's own back and the layer would close twice.
            if (IsBackKey(key)) return false;

            // X, Y, and RT are quick-focus shortcuts scoped to plain Main. Swallow them so
            // they cannot move focus behind the open layer.
            if (key == VirtualKey.GamepadX ||
                key == VirtualKey.GamepadY ||
                key == VirtualKey.GamepadRightTrigger)
            {
                return true;
            }

            if (transient == PlayerTransient.FineSeek)
            {
                bool repeat = e.KeyStatus.WasKeyDown;
                switch (key)
                {
                    case VirtualKey.Left:
                    case VirtualKey.GamepadDPadLeft:
                        NudgeFineSeek(-FineSeekModel.FineStep);
                        return true;
                    case VirtualKey.Right:
                    case VirtualKey.GamepadDPadRight:
                        NudgeFineSeek(FineSeekModel.FineStep);
                        return true;
                    case VirtualKey.GamepadLeftShoulder:
                        NudgeFineSeek(-FineSeekModel.CoarseStep);
                        return true;
                    case VirtualKey.GamepadRightShoulder:
                        NudgeFineSeek(FineSeekModel.CoarseStep);
                        return true;
                    case VirtualKey.GamepadA:
                        // Guard the repeat: a held A would otherwise commit, close, and then
                        // land its repeats on whatever the restored focus is.
                        if (!repeat) CommitFineSeek();
                        return true;
                    case VirtualKey.Up:
                    case VirtualKey.GamepadDPadUp:
                    case VirtualKey.Down:
                    case VirtualKey.GamepadDPadDown:
                        // Vertical travel would leave the overlay; the commit button is the
                        // only focusable thing in it.
                        return true;
                }
                return false;
            }

            // The Volume transient's key trap lived here until 2026-08-16. It is gone with the
            // transient: the EQ workshop that replaced it is a modal whose controls are meant to
            // be walked in every direction, so swallowing Left/Right would break the band strip.
            return false;
        }

        private void Page_KeyUp(object sender, KeyRoutedEventArgs e)
        {
            VirtualKey key = Core.GamepadKeyboardMap.Normalize(e.Key);
            if (key == VirtualKey.GamepadX)
            {
                _xHoldTimer.Stop();
                ProcessShortcutSignal(_xGesture.Release());
                e.Handled = true;
            }
            else if (key == VirtualKey.GamepadA && _addGesture.IsPressed)
            {
                _addHoldTimer.Stop();
                ProcessAddSignal(_addGesture.Release());
                e.Handled = true;
            }
        }

        private void BeginShortcut(HoldGestureRecognizer recognizer, DispatcherTimer timer)
        {
            if (!_viewModel.SurfaceState.IsPlainMain)
            {
                recognizer.Cancel();
                timer.Stop();
                return;
            }

            if (recognizer.IsPressed) return;
            recognizer.Press();
            timer.Start();
        }

        private void XHoldTimer_Tick(object sender, object e)
        {
            var signal = _xGesture.Poll();
            if (signal == HoldGestureSignal.Hold) _xHoldTimer.Stop();
            ProcessShortcutSignal(signal);
        }

        private void AddHoldTimer_Tick(object sender, object e)
        {
            var signal = _addGesture.Poll();
            if (signal == HoldGestureSignal.Hold) _addHoldTimer.Stop();
            ProcessAddSignal(signal);
        }

        /// <summary>
        /// A on the focused Add control (spec §5.4): tap opens the quick-add submenu, hold
        /// bypasses it and opens the standard picker. Because A is intercepted for this
        /// control, the Button's own Click never fires for a gamepad press — the tap branch
        /// is what stands in for it.
        /// </summary>
        private void ProcessAddSignal(HoldGestureSignal signal)
        {
            if (signal == HoldGestureSignal.None || !_viewModel.SurfaceState.IsPlainMain) return;

            if (signal == HoldGestureSignal.Hold)
            {
                OpenPlaylistPickerDirectly();
                return;
            }

            _ = ShowQuickAddMenuAsync();
        }

        private void ProcessShortcutSignal(HoldGestureSignal signal)
        {
            if (signal == HoldGestureSignal.None || !_viewModel.SurfaceState.IsPlainMain) return;

            if (signal == HoldGestureSignal.Hold)
            {
                OpenVisualizerConfig();
                return;
            }

            // The recognizer has already established freshness: it emits Tap on RELEASE, and only
            // when the 500 ms hold did not fire, so a fired hold cannot leak a release tap and a
            // repeat cannot reach here at all.
            ApplyShortcut(isFreshPress: true, VisualizerButton, OpenVisualizerConfig);
        }

        /// <summary>
        /// Spec §4.3's focus-or-activate rule. The decision itself is portable and tested
        /// (<see cref="ShortcutActivationDecider"/>); this method only supplies the three live
        /// facts it needs. Focus is read here, at press time, rather than remembered - that is
        /// what makes directional arrival activate on the first press and a wandering focus
        /// re-jump rather than activate a hero the user has left.
        /// </summary>
        private void ApplyShortcut(bool isFreshPress, Control target, Action activate)
        {
            bool ownsFocus = Core.FocusHelpers.IsWithin(FocusManager.GetFocusedElement() as DependencyObject, target);
            switch (ShortcutActivationDecider.Decide(_viewModel.SurfaceState.IsPlainMain, isFreshPress, ownsFocus))
            {
                case ShortcutActivation.ActivateTarget:
                    activate();
                    break;
                case ShortcutActivation.FocusTarget:
                    FocusRibbonShortcut(target);
                    break;
            }
        }

        private void FocusRibbonShortcut(Control target)
        {
            _lastRibbonFocus = target;
            _hasDirectionalEntry = true;
            target.Focus(FocusState.Keyboard);
        }

        private void CancelShortcutRecognition()
        {
            _xHoldTimer.Stop();
            _addHoldTimer.Stop();
            _xGesture.Cancel();
            _addGesture.Cancel();
            // No debug-panel state to cancel since 2026-08-17: it is a single LS press, not a
            // timed sequence, so there is no partial recognition to invalidate.
        }

        /// <summary>
        /// Toggles the visualizer diagnostics panel on a single LS click. Autorepeat is consumed
        /// but does not re-toggle, so holding the stick in cannot strobe the panel. Returns true
        /// only for LS, so every other key - RS included - routes on to its normal Player
        /// behavior.
        /// </summary>
        private bool HandleDebugPanelShortcut(VirtualKey key, bool isRepeat)
        {
            if (key != VirtualKey.GamepadLeftThumbstickButton) return false;
            if (isRepeat) return true;

            bool enabled = !Visualizer.VisualizerPreference.DebugPanelEnabled;
            Visualizer.VisualizerPreference.DebugPanelEnabled = enabled;
            VisualizerDebugPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            return true;
        }

        private void CoreWindow_Activated(CoreWindow sender, WindowActivatedEventArgs args)
        {
            if (args.WindowActivationState == CoreWindowActivationState.Deactivated)
                CancelShortcutRecognition();
        }

        private static bool IsDirectionalKey(VirtualKey key)
            => key == VirtualKey.GamepadDPadLeft || key == VirtualKey.GamepadDPadRight ||
               key == VirtualKey.GamepadDPadUp || key == VirtualKey.GamepadDPadDown ||
               key == VirtualKey.Left || key == VirtualKey.Right || key == VirtualKey.Up || key == VirtualKey.Down;

        private static bool IsBackKey(VirtualKey key)
            => key == VirtualKey.GamepadB || key == VirtualKey.GoBack || key == VirtualKey.Escape;

        private void RibbonButton_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is Control control)
            {
                _lastRibbonFocus = control;
                _hasDirectionalEntry = true;
                if (control == FavoritesOnlyButton || control == VisualizerModeButton || control == VisualizerButton || control == RandomButton || control == ArtInfoButton)
                    _lastVisualizerGroupFocus = control;
                else if (control == EqButton || control == FineSeekButton || control == LyricsButton || control == QueueButton || control == GoToArtistButton)
                    _lastToolsGroupFocus = control;
            }
            ActionButton_GotFocus(sender, e);
        }

        private void IdentityTarget_GotFocus(object sender, RoutedEventArgs e)
        {
            ApplyIdentityFocusGraph(
                _viewModel.SurfaceState.Mode == PlayerMode.Main && !_viewModel.SurfaceState.ArtInfoHidden,
                _viewModel.SurfaceState.RightPanel == PlayerRightPanel.Queue || _viewModel.SurfaceState.LyricsVisible);
            ActionButton_GotFocus(sender, e);
        }

        private void ActionButton_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is string status)
                ShowFocusLabel(status);
        }

        private void SeekSlider_GotFocus(object sender, RoutedEventArgs e)
        {
            _hasDirectionalEntry = true;
            ShowFocusLabel(_viewModel.CanSeek
                ? "Seek · left/right adjusts playback position"
                : "Seek unavailable · duration unknown");
        }

        private void ShowFocusLabel(string text)
        {
            _focusLabelTimer.Stop();
            _focusLabelFadeStoryboard?.Stop();
            FocusLabelText.Text = text;
            FocusLabelText.Opacity = 1;
            _focusLabelTimer.Start();
        }

        private void FocusLabelTimer_Tick(object sender, object e)
        {
            _focusLabelTimer.Stop();
            var animation = new DoubleAnimation
            {
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(320)),
                EnableDependentAnimation = true,
            };
            Storyboard.SetTarget(animation, FocusLabelText);
            Storyboard.SetTargetProperty(animation, "Opacity");
            var storyboard = new Storyboard();
            storyboard.Children.Add(animation);
            _focusLabelFadeStoryboard = storyboard;
            storyboard.Begin();
        }

        private void SeekSlider_ValueChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_isUpdatingSeek || !_isLoaded || !_viewModel.CanSeek || SeekSlider.FocusState == FocusState.Unfocused)
                return;
            _seekUiHoldUntil = DateTimeOffset.UtcNow + PrimarySeekUiHold;
            Engine.SeekTo(TimeSpan.FromSeconds(e.NewValue));
            _viewModel.RefreshPlaybackSnapshot();
        }

        // --- button actions --------------------------------------------------------------

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (!HandleBack() && Frame?.CanGoBack == true) Frame.GoBack();
        }

        private void PlayButton_Click(object sender, RoutedEventArgs e) => TogglePlayback();

        private void TogglePlayback()
        {
            if (_viewModel.IsPlaying) Engine.Pause();
            else Engine.Play();
            _viewModel.RefreshPlaybackSnapshot();
            ShowFocusLabel(_viewModel.IsPlaying ? "Pause" : "Play");
        }

        private void PreviousButton_Click(object sender, RoutedEventArgs e)
        {
            Engine.Previous();
            _viewModel.RefreshPlaybackSnapshot();
        }

        private void NextButton_Click(object sender, RoutedEventArgs e)
        {
            Engine.Next();
            _viewModel.RefreshPlaybackSnapshot();
        }

        private void RepeatButton_Click(object sender, RoutedEventArgs e)
        {
            Engine.CycleRepeat();
            RefreshPlaybackControls();
        }

        private void ShuffleButton_Click(object sender, RoutedEventArgs e)
        {
            Engine.Shuffle = !Engine.Shuffle;
            RefreshPlaybackControls();
        }

        private async void FavoritesOnlyButton_Click(object sender, RoutedEventArgs e)
        {
            var selection = _visualizerSelection;
            if (selection == null) return;
            selection.SetFavoritesOnly(!selection.Settings.FavoritesOnly);
            selection.ResetAutomation(_playerClock.GetTimestamp());
            RefreshVisualizerUi();
            await PersistVisualizerSettingsAsync();
            ShowFocusLabel((string)FavoritesOnlyButton.Tag);
        }

        private async void VisualizerModeButton_Click(object sender, RoutedEventArgs e)
        {
            var selection = _visualizerSelection;
            if (selection == null) return;
            selection.CycleMode();
            selection.ResetAutomation(_playerClock.GetTimestamp());
            RefreshVisualizerUi();
            await PersistVisualizerSettingsAsync();
            ShowFocusLabel((string)VisualizerModeButton.Tag);
        }

        private void RandomButton_Click(object sender, RoutedEventArgs e)
        {
            if (_visualizerSelection != null)
                _ = RequestSceneAsync(_visualizerSelection.NextRandom());
        }

        // --- P3 like ---------------------------------------------------------------------

        private void ViewModel_LikeStateChanged(object sender, EventArgs e) => RefreshLikeVisual();

        private void RefreshLikeVisual()
        {
            bool liked = _viewModel.IsCurrentTrackLiked;
            LikeGlyphPath.Fill = liked
                ? (Brush)Application.Current.Resources["TvAccentBrush"]
                : new SolidColorBrush(Windows.UI.Colors.Transparent);
            LikeGlyphPath.Stroke = liked
                ? (Brush)Application.Current.Resources["TvAccentBrush"]
                : (Brush)Application.Current.Resources["TvInkBrush"];

            // ⚠ Deliberately NOT `LikeButton.IsEnabled = CanLike`. The ribbon's horizontal chain
            // is wired with explicit XYFocus neighbours, and UWP will not move focus to a
            // DISABLED target - so disabling Like with nothing playing does not "skip" it, it
            // dead-ends Right from Next and breaks the traversal contract that says all 17
            // ribbon controls are reachable. Availability is reported through the status label
            // and accessible name instead; pressing it with nothing playing says so.
            bool canLike = _viewModel.CanLike;
            LikeButton.Opacity = canLike ? 1.0 : 0.45;
            LikeButton.Tag = canLike ? (liked ? "Unlike" : "Like") : "Like · nothing playing";
            AutomationProperties.SetName(
                LikeButton,
                !canLike ? "Like track, unavailable, nothing playing"
                         : liked ? "Unlike track" : "Like track");
        }

        private async void LikeButton_Click(object sender, RoutedEventArgs e)
        {
            var entry = _viewModel.BuildCurrentLikeEntry();
            if (entry == null)
            {
                ShowFocusLabel("Nothing playing to like");
                return;
            }

            var (isLiked, persist) = await ((App)Application.Current).PersonalLibrary.ToggleLikeAsync(entry);
            if (!_isLoaded) return;

            // The personal library raises Changed, which refreshes the visual; this only
            // reports the outcome.
            ShowFocusLabel(persist.Succeeded
                ? (isLiked ? "Liked" : "Removed from Liked Songs")
                : Core.Library.PersonalLibraryService.Annotate(
                    "Couldn't save your change", Core.ErrorCodes.LikeSaveFailed));
        }

        // --- EQ workshop (Q-EQVOL, 2026-08-16) ---------------------------------------------
        // Replaced the P3 volume transient. Master volume did not disappear with it - it is a row
        // inside EqualizerControl, which this modal hosts, so the ribbon slot now opens a superset
        // of what it used to. PlayerViewModel.Volume is untouched and still the SMTC-facing path.

        private void EqButton_Click(object sender, RoutedEventArgs e) => OpenEqualizer();

        private void OpenEqualizer()
        {
            _viewModel.Dispatch(PlayerSurfaceAction.OpenModal(
                PlayerModal.Equalizer, PlayerFocusTarget.Equalizer));

            // ⚠ A panel swap owes its new panel an explicit focus call, and Focus() returns false
            // rather than throwing - an unchecked call here would leave the page with nothing
            // focused, which costs every gamepad accelerator on it (CLAUDE.md's routed-KeyDown
            // trap). Low priority so the layer is realized before we aim at something inside it.
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
            {
                // Fallback is the button we came from: it is still focusable behind the scrim, so
                // the page keeps focus (and therefore B) even if the workshop refuses it.
                if (!PlayerEqWorkshop.FocusFirstControl()) EqButton.Focus(FocusState.Programmatic);
            });
        }

        // --- P3 fine seek ----------------------------------------------------------------

        private void FineSeekButton_Click(object sender, RoutedEventArgs e) => OpenFineSeek();

        private void OpenFineSeek()
        {
            if (!_viewModel.CanSeek)
            {
                // Spec §5.2: disable rather than open something inert when the duration is
                // live or unknown. There is no safe preview to show.
                ShowFocusLabel("Fine seek unavailable · position is live or unknown");
                return;
            }

            _fineSeek = new FineSeekModel(_viewModel.Position, _viewModel.Duration);
            _viewModel.Dispatch(PlayerSurfaceAction.OpenTransient(
                PlayerTransient.FineSeek, PlayerFocusTarget.FineSeek));
            RefreshFineSeekText();
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low,
                () => FineSeekCommitButton.Focus(FocusState.Programmatic));
        }

        private void RefreshFineSeekText()
        {
            if (_fineSeek == null) return;

            var preview = _fineSeek.PreviewPosition;
            FineSeekPreviewText.Text = FormatClock(preview);

            var delta = preview - _fineSeek.EntryPosition;
            FineSeekDeltaText.Text = delta == TimeSpan.Zero
                ? string.Empty
                : (delta > TimeSpan.Zero ? "+" : "-") +
                  Math.Abs(delta.TotalSeconds).ToString("0.0") + "s";

            AutomationProperties.SetName(
                FineSeekCommitButton,
                "Seek to " + FormatClock(preview));
        }

        private bool NudgeFineSeek(TimeSpan delta)
        {
            if (_fineSeek == null) return false;
            if (!_fineSeek.Nudge(delta)) return false;
            RefreshFineSeekText();
            return true;
        }

        private void FineSeekCommitButton_Click(object sender, RoutedEventArgs e) => CommitFineSeek();

        private void CommitFineSeek()
        {
            var model = _fineSeek;
            if (model == null) return;

            // The single seek for the whole gesture. Every nudge before this moved only the
            // preview, which is what keeps a held direction from issuing one seek per repeat.
            var target = model.Commit();
            _fineSeek = null;

            Engine.SeekTo(target);
            _seekUiHoldUntil = DateTimeOffset.UtcNow + PrimarySeekUiHold;
            _viewModel.RefreshPlaybackSnapshot();

            var result = _viewModel.ReduceBack(new PlayerBackContext());
            RestoreFocus(result.FocusTarget);
            ShowFocusLabel("Seeked to " + FormatClock(target));
        }

        private void CancelFineSeek()
        {
            // Nothing to undo in the engine: the preview never issued a seek. Dropping the
            // model IS the cancel.
            _fineSeek = null;
        }

        private static string FormatClock(TimeSpan value)
        {
            if (value < TimeSpan.Zero) value = TimeSpan.Zero;
            return $"{(int)value.TotalMinutes}:{value.Seconds:D2}";
        }

        // --- P3 add to playlist / quick-add ------------------------------------------------

        private Core.Library.PersonalLibraryService Personal
            => ((App)Application.Current).PersonalLibrary;

        private System.Collections.Generic.IReadOnlyList<QuickAddPlaylist> AvailableQuickAddPlaylists()
        {
            var playlists = new System.Collections.Generic.List<QuickAddPlaylist>();
            foreach (var playlist in Personal.Playlists)
                playlists.Add(new QuickAddPlaylist(playlist.PlaylistId, playlist.Name));
            return playlists;
        }

        private void AddButton_Click(object sender, RoutedEventArgs e) => _ = ShowQuickAddMenuAsync();

        /// <summary>
        /// A tap on Add. Resolves the remembered target first, because a target that no longer
        /// exists changes the menu's shape rather than producing an error (spec §5.4).
        /// </summary>
        private async Task ShowQuickAddMenuAsync()
        {
            var entry = BuildCurrentPlaylistEntry();
            if (entry == null)
            {
                ShowFocusLabel("Nothing playing to add");
                return;
            }

            string? savedId = await QuickAddStore.LoadPlaylistIdAsync();
            if (!_isLoaded) return;

            var resolved = QuickAddResolver.Resolve(savedId, AvailableQuickAddPlaylists());

            // The remembered playlist is gone. Clear it silently — the user sees the
            // no-target menu, which is indistinguishable from never having set one.
            if (resolved == null && !string.IsNullOrEmpty(savedId))
                await QuickAddStore.SavePlaylistIdAsync(null);
            if (!_isLoaded) return;

            var items = new System.Collections.Generic.List<ViewModels.ContextMenuItem>();
            foreach (var item in QuickAddResolver.Plan(resolved))
            {
                switch (item)
                {
                    case QuickAddMenuItem.QuickAddToTarget:
                        var target = resolved!;
                        items.Add(new ViewModels.ContextMenuItem(
                            "Quick-add to " + target.Name,
                            () => _ = AddEntryToPlaylistAsync(target.PlaylistId, entry, target.Name)));
                        break;

                    case QuickAddMenuItem.ChoosePlaylist:
                        items.Add(new ViewModels.ContextMenuItem(
                            "Choose playlist…",
                            () => ShowPlaylistPicker(entry)));
                        break;

                    case QuickAddMenuItem.SetQuickAddTarget:
                        items.Add(new ViewModels.ContextMenuItem(
                            "Set quick-add playlist…",
                            () => ShowSetQuickAddTargetPicker(entry)));
                        break;
                }
            }

            ShowPlayerMenu("Add to playlist", _viewModel.TitleText, items);
        }

        /// <summary>Hold-A on Add: always the standard picker, never the submenu (spec §5.4).</summary>
        private void OpenPlaylistPickerDirectly()
        {
            var entry = BuildCurrentPlaylistEntry();
            if (entry == null)
            {
                ShowFocusLabel("Nothing playing to add");
                return;
            }
            ShowPlaylistPicker(entry);
        }

        private void ShowPlaylistPicker(Lanternfish.Personal.PlaylistEntry entry)
        {
            var items = new System.Collections.Generic.List<ViewModels.ContextMenuItem>
            {
                new ViewModels.ContextMenuItem(
                    "New playlist…",
                    () => PlayerNamePrompt.Show(
                        "New playlist",
                        string.Empty,
                        name => _ = CreatePlaylistWithEntryAsync(name, entry))),
            };

            foreach (var playlist in Personal.Playlists)
            {
                string id = playlist.PlaylistId;
                string name = playlist.Name;
                items.Add(new ViewModels.ContextMenuItem(
                    name,
                    () => _ = AddEntryToPlaylistAsync(id, entry, name)));
            }

            ShowPlayerMenu("Add to playlist", _viewModel.TitleText, items);
        }

        /// <summary>
        /// Chooses the remembered quick-add destination. Deliberately does NOT also add the
        /// current track: "Set quick-add playlist…" only appears when no target exists, and
        /// silently performing an add as a side effect of a settings choice would be a
        /// surprise the label does not promise.
        /// </summary>
        private void ShowSetQuickAddTargetPicker(Lanternfish.Personal.PlaylistEntry entry)
        {
            var items = new System.Collections.Generic.List<ViewModels.ContextMenuItem>();
            foreach (var playlist in Personal.Playlists)
            {
                string id = playlist.PlaylistId;
                string name = playlist.Name;
                items.Add(new ViewModels.ContextMenuItem(
                    name,
                    () => _ = SetQuickAddTargetAsync(id, name)));
            }

            if (items.Count == 0)
            {
                items.Add(new ViewModels.ContextMenuItem(
                    "New playlist…",
                    () => PlayerNamePrompt.Show(
                        "New playlist",
                        string.Empty,
                        name => _ = CreatePlaylistWithEntryAsync(name, entry, alsoSetQuickAdd: true))));
            }

            ShowPlayerMenu("Set quick-add playlist", "Used by Quick-add on this Player", items);
        }

        private async Task SetQuickAddTargetAsync(string playlistId, string name)
        {
            bool saved = await QuickAddStore.SavePlaylistIdAsync(playlistId);
            if (!_isLoaded) return;
            ShowFocusLabel(saved
                ? "Quick-add set to " + name
                : Core.ErrorCodes.Annotate("Couldn't save your quick-add playlist", Core.ErrorCodes.QuickAddTargetSaveFailed));
        }

        private async Task AddEntryToPlaylistAsync(
            string playlistId,
            Lanternfish.Personal.PlaylistEntry entry,
            string playlistName)
        {
            bool duplicate = Personal.ContainsTrack(playlistId, entry);
            var result = await Personal.AddEntriesAsync(playlistId, new[] { entry });
            if (!_isLoaded) return;
            ShowFocusLabel(result.Succeeded
                ? (duplicate ? playlistName + " already had this track; added another copy." : "Added to " + playlistName)
                : Core.Library.PersonalLibraryService.Annotate(
                    "Couldn't save your change", Core.ErrorCodes.PlaylistSaveFailed));
        }

        private async Task CreatePlaylistWithEntryAsync(
            string name,
            Lanternfish.Personal.PlaylistEntry entry,
            bool alsoSetQuickAdd = false)
        {
            var (playlist, result) = await Personal.CreatePlaylistAsync(name, new[] { entry });
            if (!_isLoaded) return;

            if (!result.Succeeded)
            {
                ShowFocusLabel(Core.Library.PersonalLibraryService.Annotate(
                    "Couldn't save your change", Core.ErrorCodes.PlaylistSaveFailed));
                return;
            }

            if (alsoSetQuickAdd && playlist != null)
            {
                await QuickAddStore.SavePlaylistIdAsync(playlist.PlaylistId);
                if (!_isLoaded) return;
            }

            ShowFocusLabel("Added to " + name);
        }

        /// <summary>
        /// The current row as a persistable playlist entry, candidates included so the row
        /// survives losing whichever source happens to be resolving it today.
        /// </summary>
        private Lanternfish.Personal.PlaylistEntry? BuildCurrentPlaylistEntry()
        {
            var candidates = _viewModel.CurrentCandidates;
            var track = _viewModel.CurrentTrack;
            if (candidates.Count == 0 || track == null) return null;

            var references = new System.Collections.Generic.List<Lanternfish.Personal.TrackReference>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                references.Add(new Lanternfish.Personal.TrackReference
                {
                    SourceId = candidates[i].SourceId,
                    TrackId = candidates[i].Id,
                });
            }

            return Core.Library.PersonalLibraryService.BuildEntry(
                references, track.Title, track.Artist, track.Album, track.Duration);
        }

        // --- shared platform-overlay plumbing ---------------------------------------------

        private Control? _menuReturnFocus;

        /// <summary>
        /// Opens the Player's one context menu, recording where focus should return. The menu
        /// is a platform overlay above every Player layer; the reducer's first back priority
        /// closes it, so it must not also handle B itself.
        /// </summary>
        private void ShowPlayerMenu(
            string title,
            string subtitle,
            System.Collections.Generic.IReadOnlyList<ViewModels.ContextMenuItem> items)
        {
            // A menu whose every row is a caption or disabled has nothing focus can land on,
            // so it would open inert - navigable only by B. Refuse to open it and say why.
            bool anyInvokable = false;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].IsInvokable) { anyInvokable = true; break; }
            }
            if (!anyInvokable)
            {
                ShowFocusLabel("Nothing available here yet");
                return;
            }

            // ⚠ Only capture on the FIRST menu of a chain. Selecting "Choose playlist…" closes
            // this menu (raising Closed) and immediately opens another, so re-capturing here
            // would record whatever held focus in the gap between the two - which is not the
            // ribbon control the user started from. RestoreMenuFocus clears it once the chain
            // actually ends.
            if (_menuReturnFocus == null)
                _menuReturnFocus = FocusManager.GetFocusedElement() as Control ?? _lastRibbonFocus;

            PlayerContextMenu.Show(title, subtitle, items);
        }

        private void PlayerContextMenu_Closed(object sender, EventArgs e) => RestoreMenuFocus();

        private void PlayerNamePrompt_Closed(object sender, EventArgs e) => RestoreMenuFocus();

        private void RestoreMenuFocus()
        {
            // A prompt opened FROM the menu closes the menu first, so both closures land here;
            // restoring to a still-valid recorded control is idempotent. Focus() fails
            // silently rather than throwing, so fall back rather than trusting it.
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
            {
                if (!_isLoaded) return;

                // The chain continued (this menu closed only to open the next one). Keep the
                // recorded origin for whenever it really ends.
                if (PlayerNamePrompt.IsOpen || PlayerContextMenu.IsOpen) return;

                var target = _menuReturnFocus;
                _menuReturnFocus = null;
                // Focus() fails silently rather than throwing, so its result has to be checked.
                if (target != null && target.Focus(FocusState.Programmatic)) return;
                (_lastRibbonFocus ?? PlayButton).Focus(FocusState.Programmatic);
            });
        }

        private void VisualizerButton_Click(object sender, RoutedEventArgs e) => OpenVisualizerConfig();

        private void ArtInfoButton_Click(object sender, RoutedEventArgs e)
            => _viewModel.Dispatch(PlayerSurfaceAction.ToggleArtInfoHidden());

        private void HideUiButton_Click(object sender, RoutedEventArgs e)
            => ToggleUiHidden();

        private void ToggleUiHidden()
            => _viewModel.Dispatch(PlayerSurfaceAction.ToggleUiHidden());

        private void QueueButton_Click(object sender, RoutedEventArgs e)
            => ToggleQueueDock();

        private void LyricsButton_Click(object sender, RoutedEventArgs e)
            => ToggleLyricsOverlay();

        private void ToggleLyricsOverlay()
            => _viewModel.Dispatch(PlayerSurfaceAction.ToggleLyricsVisible());

        /// <summary>
        /// Took the ribbon slot the compact-lyrics toggle vacated when Lyrics moved to the
        /// hero. Refuses rather than being disabled — QueueButton aims XYFocusRight here, and
        /// a disabled element is a focus dead end, not a skipped one.
        /// </summary>
        private void GoToArtistButton_Click(object sender, RoutedEventArgs e)
        {
            var track = _viewModel.CurrentTrack;
            if (track == null || ResolveArtist(track) == null)
            {
                ShowFocusLabel("Artist unavailable for this track");
                return;
            }
            NavigateToArtist(track);
        }

        private void AlbumArtButton_Click(object sender, RoutedEventArgs e)
        {
            var track = _viewModel.CurrentTrack;
            if (track == null || ResolveAlbum(track) == null) { ShowFocusLabel("Album unavailable for this track"); return; }
            NavigateToAlbum(track);
        }

        private void TrackInfoButton_Click(object sender, RoutedEventArgs e)
        {
            var track = _viewModel.CurrentTrack;
            if (track == null) { ShowFocusLabel("Nothing playing"); return; }
            Frame.Navigate(typeof(TrackInfoPage), new TrackInfoRequest(track, _viewModel.CurrentCandidates));
        }

        private void VisualizerModalCloseButton_Click(object sender, RoutedEventArgs e) => HandleBack();
        private void PreviousSceneButton_Click(object sender, RoutedEventArgs e) => _ = CycleVisualizerSceneAsync(-1);
        private void NextSceneButton_Click(object sender, RoutedEventArgs e) => _ = CycleVisualizerSceneAsync(1);

        private void QueueList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not QueueRowViewModel row) return;
            int index = _viewModel.QueueRows.IndexOf(row);
            if (index >= 0) Engine.JumpTo(index);
        }

        // --- P3.5 docked queue --------------------------------------------------------------

        private void RefreshQueueDockChrome()
        {
            int count = _viewModel.QueueRows.Count;
            QueueDockCountText.Text = (count == 1 ? "1 TRACK" : count + " TRACKS");
            QueueDockEmptyText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            QueueDockList.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>The Queue dock row the Menu press applies to, or -1.</summary>
        private int FocusedQueueIndex()
        {
            var focused = FocusManager.GetFocusedElement() as DependencyObject;
            if (!Core.FocusHelpers.IsWithin(focused, QueueDockList)) return -1;

            // ⚠ Resolve through the container, not e.ClickedItem-style identity: this repo has
            // shipped two consecutive bugs from assuming a clicked/focused object is the data
            // item (see BrowsePage.Subcategory_ItemClick). Walking up to the container and
            // asking the ListView for its item is the form that actually holds.
            var element = focused as DependencyObject;
            while (element != null && element is not ListViewItem)
                element = VisualTreeHelper.GetParent(element);

            if (element is not ListViewItem container) return -1;
            int index = QueueDockList.IndexFromContainer(container);
            return index >= 0 && index < _viewModel.QueueRows.Count ? index : -1;
        }

        private void ShowQueueMenu()
        {
            int index = FocusedQueueIndex();
            int count = _viewModel.QueueRows.Count;
            int currentIndex = Engine.CurrentIndex;

            var items = new System.Collections.Generic.List<ViewModels.ContextMenuItem>();
            string title = "Queue";
            string subtitle = count == 1 ? "1 track" : count + " tracks";

            if (index >= 0)
            {
                var row = _viewModel.QueueRows[index];
                var track = row.Track;
                // Resolvability, not merely "the field is non-empty" - the destination pages
                // take real objects, so a name with no matching index entry is not navigable.
                bool hasArtist = ResolveArtist(track) != null;
                bool hasAlbum = ResolveAlbum(track) != null;
                var actions = QueueActionAvailability.ForRow(index, count, currentIndex, hasArtist, hasAlbum);

                title = track.Title;
                subtitle = track.Artist;

                items.Add(new ViewModels.ContextMenuItem(
                    index == currentIndex ? "Play now" : "Jump to this track",
                    () => Engine.JumpTo(index),
                    actions.CanPlayNow));
                items.Add(new ViewModels.ContextMenuItem(
                    "Play next",
                    // The target is computed at INVOKE time, not at menu-build time: playback
                    // keeps advancing while the menu is open, so a currentIndex captured when
                    // it opened would land the row after whichever track was current a few
                    // seconds ago. Availability is still decided from the open-time snapshot,
                    // which is what the user is looking at.
                    () => MoveQueueRow(index, QueueActionAvailability.PlayNextTargetIndex(index, Engine.CurrentIndex)),
                    actions.CanPlayNext));
                items.Add(new ViewModels.ContextMenuItem(
                    "Move up", () => MoveQueueRow(index, index - 1), actions.CanMoveUp));
                items.Add(new ViewModels.ContextMenuItem(
                    "Move down", () => MoveQueueRow(index, index + 1), actions.CanMoveDown));
                items.Add(new ViewModels.ContextMenuItem(
                    "Remove from queue", () => RemoveQueueRow(index), actions.CanRemove));
                items.Add(new ViewModels.ContextMenuItem(
                    "Go to artist", () => NavigateToArtist(track), actions.CanGoToArtist));
                items.Add(new ViewModels.ContextMenuItem(
                    "Go to album", () => NavigateToAlbum(track), actions.CanGoToAlbum));
                items.Add(new ViewModels.ContextMenuItem(
                    "Track information", () => Frame.Navigate(typeof(TrackInfoPage), new TrackInfoRequest(track, Engine.CandidatesAt(index)))));
                items.Add(new ViewModels.ContextMenuItem(
                    "Add to playlist…",
                    () => ShowPlaylistPickerFor(index),
                    actions.CanAddToPlaylist));
            }

            // The Phase G one-press shape: the focused row's actions, then a section with the
            // container's own. One Menu press, no mode toggle.
            items.Add(ViewModels.ContextMenuItem.Section("Queue ▸"));
            items.Add(new ViewModels.ContextMenuItem(
                "Save queue as playlist…",
                () => PlayerNamePrompt.Show("Save queue as playlist", string.Empty,
                    name => _ = SaveQueueAsPlaylistAsync(name)),
                QueueActionAvailability.CanSaveQueueAsPlaylist(count)));
            items.Add(new ViewModels.ContextMenuItem(
                "Clear upcoming…",
                ConfirmClearUpcoming,
                QueueActionAvailability.CanClearUpcoming(count, currentIndex)));

            ShowPlayerMenu(title, subtitle, items);
        }

        private void MoveQueueRow(int fromIndex, int toIndex)
        {
            if (toIndex < 0) return;
            if (!Engine.Move(fromIndex, toIndex)) return;

            // The queue rebuilt in place, so the row that moved still exists - follow it, or
            // gamepad focus is left on whatever row slid into the old position.
            RefreshQueueDockChrome();
            Core.FocusHelpers.FocusItemWhenRealized(QueueDockList, () => toIndex);
            ShowFocusLabel("Moved");
        }

        private void RemoveQueueRow(int index)
        {
            if (!Engine.RemoveAt(index)) return;
            RefreshQueueDockChrome();

            int count = _viewModel.QueueRows.Count;
            if (count == 0)
            {
                _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low,
                    () => QueueButton.Focus(FocusState.Programmatic));
                ShowFocusLabel("Removed · queue is empty");
                return;
            }

            // Focus the row that took the removed one's place, falling back to the new last
            // row when the removed one was at the end.
            int target = index < count ? index : count - 1;
            Core.FocusHelpers.FocusItemWhenRealized(QueueDockList, () => target);
            ShowFocusLabel("Removed from queue");
        }

        private void ShowPlaylistPickerFor(int index)
        {
            if (index < 0 || index >= _viewModel.QueueRows.Count) return;
            var entry = BuildPlaylistEntryForQueueIndex(index);
            if (entry == null) return;
            ShowPlaylistPicker(entry);
        }

        private Lanternfish.Personal.PlaylistEntry? BuildPlaylistEntryForQueueIndex(int index)
        {
            if (index < 0 || index >= _viewModel.QueueRows.Count) return null;
            var track = _viewModel.QueueRows[index].Track;

            var candidates = Engine.CandidatesAt(index);
            var references = new System.Collections.Generic.List<Lanternfish.Personal.TrackReference>();
            if (candidates.Count > 0)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    references.Add(new Lanternfish.Personal.TrackReference
                    {
                        SourceId = candidates[i].SourceId,
                        TrackId = candidates[i].Id,
                    });
                }
            }
            else
            {
                references.Add(new Lanternfish.Personal.TrackReference
                {
                    SourceId = track.SourceId,
                    TrackId = track.Id,
                });
            }

            return Core.Library.PersonalLibraryService.BuildEntry(
                references, track.Title, track.Artist, track.Album, track.Duration);
        }

        private async Task SaveQueueAsPlaylistAsync(string name)
        {
            var entries = new System.Collections.Generic.List<Lanternfish.Personal.PlaylistEntry>();
            for (int i = 0; i < _viewModel.QueueRows.Count; i++)
            {
                var entry = BuildPlaylistEntryForQueueIndex(i);
                if (entry != null) entries.Add(entry);
            }

            if (entries.Count == 0)
            {
                ShowFocusLabel("Nothing to save");
                return;
            }

            var (_, result) = await Personal.CreatePlaylistAsync(name, entries);
            if (!_isLoaded) return;
            ShowFocusLabel(result.Succeeded
                ? "Saved " + entries.Count + (entries.Count == 1 ? " track to " : " tracks to ") + name
                : Core.Library.PersonalLibraryService.Annotate(
                    "Couldn't save your change", Core.ErrorCodes.PlaylistSaveFailed));
        }

        /// <summary>
        /// §7.2 requires confirmation for Clear upcoming, because it is the one queue action
        /// that destroys several rows at once and has no undo.
        /// </summary>
        private void ConfirmClearUpcoming()
        {
            int currentIndex = Engine.CurrentIndex;
            int count = _viewModel.QueueRows.Count;
            if (!QueueActionAvailability.CanClearUpcoming(count, currentIndex)) return;

            int removing = count - currentIndex - 1;
            ShowPlayerMenu(
                "Clear upcoming?",
                removing == 1
                    ? "Removes 1 track after the current one"
                    : "Removes " + removing + " tracks after the current one",
                new System.Collections.Generic.List<ViewModels.ContextMenuItem>
                {
                    new ViewModels.ContextMenuItem("Clear upcoming", ClearUpcoming),
                    new ViewModels.ContextMenuItem("Keep them", () => { }),
                });
        }

        private void ClearUpcoming()
        {
            int currentIndex = Engine.CurrentIndex;
            if (currentIndex < 0) return;

            // Back to front: removing from the end keeps every remaining index stable, so the
            // loop cannot walk off a queue that is shrinking under it.
            int removed = 0;
            for (int i = _viewModel.QueueRows.Count - 1; i > currentIndex; i--)
            {
                if (Engine.RemoveAt(i)) removed++;
            }

            RefreshQueueDockChrome();
            Core.FocusHelpers.FocusItemWhenRealized(QueueDockList, () => Engine.CurrentIndex);
            ShowFocusLabel(removed == 1 ? "Cleared 1 upcoming track" : "Cleared " + removed + " upcoming tracks");
        }

        /// <summary>
        /// §7.2's "when the source can resolve it" is literal: both destination pages take a
        /// real object (ArtistPage an ArtistSummary, AlbumPage an Album), not a name, so a
        /// track whose artist/album is not in the merged index genuinely cannot be navigated
        /// to and the menu row is disabled rather than dead.
        ///
        /// Resolution goes through AlbumKey/ArtistGrouping rather than string equality on
        /// purpose - those are the same normalized keys Browse, Home, and ArtistPage use, and
        /// ArtistGrouping's header specifically warns that a second hand-rolled grouping that
        /// drifts by one normalization step shows up as "some artists randomly unavailable".
        /// </summary>
        private Album? ResolveAlbum(Track track)
        {
            var library = ((App)Application.Current).Library;
            if (library == null || string.IsNullOrEmpty(track.Album)) return null;

            string key = Core.Library.AlbumKey.ForAlbum(track.Artist, track.Album);
            foreach (var album in library.Albums)
            {
                if (Core.Library.AlbumKey.ForAlbum(album.Artist, album.Title) == key) return album;
            }
            return null;
        }

        private ViewModels.ArtistSummary? ResolveArtist(Track track)
        {
            var library = ((App)Application.Current).Library;
            if (library == null || string.IsNullOrEmpty(track.Artist)) return null;

            var byKey = ViewModels.ArtistGrouping.BuildAll(library.Albums);
            return byKey.TryGetValue(Core.Library.AlbumKey.ForArtist(track.Artist), out var summary)
                ? summary
                : null;
        }

        private void NavigateToArtist(Track track)
        {
            var artist = ResolveArtist(track);
            if (artist != null) Frame.Navigate(typeof(ArtistPage), artist);
        }

        private void NavigateToAlbum(Track track)
        {
            var album = ResolveAlbum(track);
            if (album != null) Frame.Navigate(typeof(AlbumPage), album);
        }

        private async void DynamicModeButton_Click(object sender, RoutedEventArgs e)
            => await SetVisualizerModeAsync(PlayerVisualizer.VisualizerChangeMode.Dynamic);

        private async void TimedModeButton_Click(object sender, RoutedEventArgs e)
            => await SetVisualizerModeAsync(PlayerVisualizer.VisualizerChangeMode.Timed);

        private async void OffModeButton_Click(object sender, RoutedEventArgs e)
            => await SetVisualizerModeAsync(PlayerVisualizer.VisualizerChangeMode.Off);

        private async Task SetVisualizerModeAsync(PlayerVisualizer.VisualizerChangeMode mode)
        {
            var selection = _visualizerSelection;
            if (selection == null) return;
            selection.SetMode(mode);
            selection.ResetAutomation(_playerClock.GetTimestamp());
            RefreshVisualizerUi();
            await PersistVisualizerSettingsAsync();
        }

        private async void ConfigFavoritesOnlyButton_Click(object sender, RoutedEventArgs e)
        {
            var selection = _visualizerSelection;
            if (selection == null) return;
            selection.SetFavoritesOnly(!selection.Settings.FavoritesOnly);
            selection.ResetAutomation(_playerClock.GetTimestamp());
            RefreshVisualizerUi();
            await PersistVisualizerSettingsAsync();
        }

        private async void TimedIntervalButton_Click(object sender, RoutedEventArgs e)
        {
            var selection = _visualizerSelection;
            if (selection == null) return;
            // Refuses instead of being disabled — see RefreshVisualizerUi.
            if (selection.Settings.Mode != PlayerVisualizer.VisualizerChangeMode.Timed) return;
            int[] intervals = { 15, 30, 60, 120, 300 };
            int index = Array.IndexOf(intervals, selection.Settings.TimedSeconds);
            selection.SetTimedSeconds(intervals[(index + 1 + intervals.Length) % intervals.Length]);
            selection.ResetAutomation(_playerClock.GetTimestamp());
            RefreshVisualizerUi();
            await PersistVisualizerSettingsAsync();
        }

        private void AdvancedButton_Click(object sender, RoutedEventArgs e)
        {
            _advancedVisualizerSettingsOpen = !_advancedVisualizerSettingsOpen;
            RefreshVisualizerUi();
            _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
                (_advancedVisualizerSettingsOpen ? MinimumDwellButton : AdvancedButton)
                    .Focus(FocusState.Programmatic));
        }

        private async void MinimumDwellButton_Click(object sender, RoutedEventArgs e)
        {
            var selection = _visualizerSelection;
            if (selection == null) return;
            int[] dwell = { 10, 20, 30, 60 };
            int index = Array.IndexOf(dwell, selection.Settings.MinimumDwellSeconds);
            selection.SetMinimumDwellSeconds(dwell[(index + 1 + dwell.Length) % dwell.Length]);
            selection.ResetAutomation(_playerClock.GetTimestamp());
            RefreshVisualizerUi();
            await PersistVisualizerSettingsAsync();
        }

        private async void SensitivityButton_Click(object sender, RoutedEventArgs e)
        {
            var selection = _visualizerSelection;
            if (selection == null) return;
            var current = selection.Settings.Sensitivity;
            var next = current == PlayerVisualizer.VisualizerSensitivity.Conservative
                ? PlayerVisualizer.VisualizerSensitivity.Normal
                : current == PlayerVisualizer.VisualizerSensitivity.Normal
                    ? PlayerVisualizer.VisualizerSensitivity.Eager
                    : PlayerVisualizer.VisualizerSensitivity.Conservative;
            selection.SetSensitivity(next);
            selection.ResetAutomation(_playerClock.GetTimestamp());
            RefreshVisualizerUi();
            await PersistVisualizerSettingsAsync();
        }

        private void VisualizerSceneList_GotFocus(object sender, RoutedEventArgs e)
        {
            if (VisualizerSceneList.SelectedIndex < 0 && _viewModel.VisualizerSceneRows.Count > 0)
                FocusCurrentVisualizerRow();
        }

        private void VisualizerSceneList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not VisualizerSceneRowViewModel row || _visualizerSelection == null) return;
            VisualizerSceneList.SelectedItem = row;
            if (!_visualizerSelection.IsEnabled(row.SceneId))
            {
                VisualizerWarningText.Text = "This visualizer is disabled. Press Y to enable it first.";
                return;
            }
            _ = RequestSceneAsync(_visualizerSelection.SelectManual(row.SceneId));
        }

        private async Task ToggleFocusedVisualizerRowAsync(bool favorite)
        {
            var selection = _visualizerSelection;
            var row = FocusedVisualizerRow();
            if (selection == null || row == null) return;

            if (favorite)
            {
                selection.SetFavorite(row.SceneId, !selection.IsFavorite(row.SceneId));
                selection.ResetAutomation(_playerClock.GetTimestamp());
                RefreshVisualizerUi();
                await PersistVisualizerSettingsAsync();
                ShowFocusLabel(selection.IsFavorite(row.SceneId)
                    ? row.DisplayName + " · favorite"
                    : row.DisplayName + " · favorite removed");
                return;
            }

            var result = selection.SetEnabled(row.SceneId, !selection.IsEnabled(row.SceneId));
            if (result.Status == PlayerVisualizer.VisualizerEditStatus.BlockedLastEnabled)
            {
                RefreshVisualizerUi();
                VisualizerWarningText.Text = "One visualizer must remain enabled.";
                return;
            }
            if (result.Status == PlayerVisualizer.VisualizerEditStatus.SceneUnavailable) return;

            selection.ResetAutomation(_playerClock.GetTimestamp());
            RefreshVisualizerUi();
            await PersistVisualizerSettingsAsync();
            if (result.CurrentSceneChanged && !string.IsNullOrEmpty(result.State.CurrentSceneId))
                await RequestSceneAsync(selection.EligibilityRepair(result.State.CurrentSceneId!));
            else
                ShowFocusLabel(selection.IsEnabled(row.SceneId)
                    ? row.DisplayName + " · enabled"
                    : row.DisplayName + " · disabled");
        }

        // Default selected/unselected pair matches every non-hero caller (Queue/Volume/FineSeek),
        // whose RibbonButtonStyle background genuinely is Transparent when unselected. The Lyrics
        // hero is NOT one of those - HeroButtonStyle paints a white plate via a Style setter, and
        // a local Background value (this method) always beats a Style setter, so writing the same
        // Transparent default here would permanently erase that hero's white circle the first time
        // this runs (N1, 2026-08-14). Its own call passes an explicit pair instead: TvInkBrush
        // unselected (the plate HeroButtonStyle would have painted) and TvAccentBrush selected -
        // both light enough to keep HeroButtonStyle's fixed dark TvBackgroundBrush glyph legible,
        // the same accent-background/dark-glyph pairing already used by the ribbon's state badges.
        private void SetSelected(Button button, bool selected, Brush? selectedBrush = null, Brush? unselectedBrush = null)
        {
            button.Background = selected
                ? selectedBrush ?? (Brush)Resources["PlayerRibbonHoverBrush"]
                : unselectedBrush ?? new SolidColorBrush(Windows.UI.Colors.Transparent);
        }

        private void SetConfigSelected(Button button, bool selected)
        {
            // Unselected must stay a readable plate, not Transparent: the config panel is
            // translucent over the live visualizer, so a transparent segment puts its label
            // straight onto moving shader output.
            button.Background = selected
                ? (Brush)Resources["ConfigSelectedBrush"]
                : (Brush)Resources["ConfigPlateBrush"];
        }

        // --- clean-scene toggle and OLED protection --------------------------------------

        private void ApplyUiHiddenLifecycle(bool uiHidden)
        {
            if (_isUiHiddenApplied == uiHidden) return;
            _isUiHiddenApplied = uiHidden;

            if (uiHidden)
            {
                _lastInputUtc = DateTimeOffset.UtcNow;
                if (CanPresent) _idleCheckTimer.Start();
            }
            else
            {
                _idleCheckTimer.Stop();
                SetDimmed(false);
            }

            // Keep the visual tree alive for the invisible Hide UI toggle's A activation,
            // but remove every XAML pixel. The native ScenePanel remains the sole content.
            AnimateOpacity(DriftRoot, uiHidden ? 0 : 1);
        }

        private void OnPointerMoved(object sender, PointerRoutedEventArgs e) => NoteInput();

        private void NoteInput()
        {
            _lastInputUtc = DateTimeOffset.UtcNow;
            if (_isDimmed) SetDimmed(false);
        }

        private void IdleCheckTimer_Tick(object sender, object e)
        {
            if (!CanPresent) return;
            if (_viewModel.SurfaceState.UiHidden &&
                !_isDimmed &&
                DateTimeOffset.UtcNow - _lastInputUtc >= IdleDimDelay)
            {
                SetDimmed(true);
            }
        }

        private void SetDimmed(bool dimmed)
        {
            _isDimmed = dimmed;
            AnimateOpacity(BareSceneDimmer, dimmed ? 0.48 : 0);
        }

        private static void AnimateOpacity(UIElement element, double opacity)
        {
            var animation = new DoubleAnimation
            {
                To = opacity,
                Duration = new Duration(TimeSpan.FromSeconds(0.3)),
                EnableDependentAnimation = true,
            };
            var storyboard = new Storyboard();
            Storyboard.SetTarget(animation, element);
            Storyboard.SetTargetProperty(animation, "Opacity");
            storyboard.Children.Add(animation);
            storyboard.Begin();
        }

        private sealed class StopwatchClock : IMonotonicClock
        {
            private static readonly Stopwatch SessionStopwatch = Stopwatch.StartNew();
            public TimeSpan GetTimestamp() => SessionStopwatch.Elapsed;
        }
    }
}
