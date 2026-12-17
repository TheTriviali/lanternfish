using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;
using Windows.Media.Playback;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;
using Lanternfish.Player.Logic.Player;
using Lanternfish.Core.Models;
using Lanternfish.Playback;

namespace Lanternfish.Controls
{
    /// <summary>
    /// Home-only player navigation and transport dock. It owns the short-lived display snapshot
    /// and simple transport verbs; its host owns the two routes into Player.
    /// </summary>
    public sealed partial class HomePlayerDockControl : UserControl
    {
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private CancellationTokenSource? _artCancellation;
        private DateTimeOffset _seekUiHoldUntil = DateTimeOffset.MinValue;
        private DateTimeOffset _lastSeekAt = DateTimeOffset.MinValue;
        private bool _isUpdatingSeek;
        private volatile bool _isLoaded;
        private volatile int _presentationGeneration;
        private Track? _artTrack;
        private bool CanPresent => _isLoaded && AppForegroundState.IsForeground;

        private static readonly TimeSpan SeekRepeatInterval = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan SeekUiHold = TimeSpan.FromMilliseconds(750);

        public event EventHandler? LyricsRequested;
        public event EventHandler? VisualizerRequested;
        public event EventHandler? LikeRequested;
        public event EventHandler? AddRequested;

        public HomePlayerDockControl()
        {
            InitializeComponent();
            _timer.Tick += (_, __) => { if (CanPresent) RefreshProgress(); };
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private PlaybackEngine Engine => ((App)Application.Current).PlaybackEngine;

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = true;
            Engine.CurrentTrackChanged += Engine_CurrentTrackChanged;
            Engine.PlayModeChanged += Engine_PlayModeChanged;
            Engine.NativePlayer.PlaybackSession.PlaybackStateChanged += PlaybackSession_PlaybackStateChanged;
            ((App)Application.Current).PersonalLibrary.Changed += PersonalLibrary_Changed;
            AppForegroundState.Changed += OnForegroundChanged;
            OnForegroundChanged(AppForegroundState.IsForeground);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = false;
            AppForegroundState.Changed -= OnForegroundChanged;
            StopPresentation();
            Engine.CurrentTrackChanged -= Engine_CurrentTrackChanged;
            Engine.PlayModeChanged -= Engine_PlayModeChanged;
            Engine.NativePlayer.PlaybackSession.PlaybackStateChanged -= PlaybackSession_PlaybackStateChanged;
            ((App)Application.Current).PersonalLibrary.Changed -= PersonalLibrary_Changed;
        }

        private void OnForegroundChanged(bool foreground)
        {
            if (!foreground)
            {
                StopPresentation();
                return;
            }
            if (!CanPresent) return;
            Refresh();
            _ = RefreshVisualizerTitleAsync();
            _timer.Start();
        }

        private void StopPresentation()
        {
            _presentationGeneration++;
            _timer.Stop();
            CancellationCleanup.CancelAndDispose(_artCancellation);
            _artCancellation = null;
            _artTrack = null;
            ArtImage.Source = null;
            ArtImage.Visibility = Visibility.Collapsed;
        }

        // Playback callbacks are not documented as UI-thread callbacks. Marshal every event
        // before touching XAML; Loaded's direct Refresh is already on this control's UI thread.
        private void Engine_CurrentTrackChanged(object? sender, EventArgs e) => RunOnUi(Refresh);
        private void Engine_PlayModeChanged(object? sender, EventArgs e) => RunOnUi(RefreshMode);
        private void PlaybackSession_PlaybackStateChanged(MediaPlaybackSession sender, object args) => RunOnUi(RefreshPlayPause);
        private void PersonalLibrary_Changed(object? sender, EventArgs e) => RunOnUi(RefreshLikeState);

        private void RunOnUi(Action action)
        {
            if (!CanPresent) return;
            int generation = _presentationGeneration;
            _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (CanPresent && generation == _presentationGeneration) action();
            });
        }

        private void Refresh()
        {
            if (!CanPresent) return;
            var track = Engine.CurrentTrack;
            TitleText.Text = track == null || string.IsNullOrWhiteSpace(track.Title) ? "Nothing playing" : track.Title;
            LyricsEntryText.Text = track == null ? "Pick an album to get started" : "Open lyrics in Player";
            ArtMonogramText.Text = MonogramOf(track?.Title);
            RefreshMode();
            RefreshPlayPause();
            RefreshLikeState();
            RefreshProgress();
            if (!ReferenceEquals(_artTrack, track))
            {
                _artTrack = track;
                _ = RefreshArtAsync(track);
            }
        }

        private void RefreshLikeState()
        {
            var candidates = Engine.CandidatesAt(Engine.CurrentIndex);
            var track = candidates.Count > 0 ? candidates[0] : Engine.CurrentTrack;
            bool canLike = track != null;
            bool liked = canLike && ((App)Application.Current).PersonalLibrary.IsLiked(
                new Lanternfish.Personal.TrackReference { SourceId = track!.SourceId, TrackId = track.Id });

            LikeGlyph.Foreground = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources[
                liked ? "TvAccentBrush" : "TvInkMutedBrush"];
            LikeButton.Opacity = canLike ? 1.0 : 0.42;
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(
                LikeButton,
                !canLike ? "Like track, unavailable, nothing playing" : liked ? "Unlike track" : "Like track");
        }

        private async Task RefreshVisualizerTitleAsync()
        {
            if (!CanPresent) return;
            int generation = _presentationGeneration;
            VisualizerTitleText.Text = "Current visualizer";
            string selectedId = Lanternfish.Visualizer.VisualizerPreference.Get();
            try
            {
                var scenes = await Lanternfish.Visualizer.VisualizerSceneCatalog.LoadAsync();
                if (!CanPresent || generation != _presentationGeneration) return;
                foreach (var scene in scenes)
                {
                    if (!string.Equals(scene.SceneId, selectedId, StringComparison.Ordinal)) continue;
                    VisualizerTitleText.Text = scene.DisplayName;
                    break;
                }
            }
            catch
            {
                // The destination remains usable; the generic label is the honest fallback.
            }
        }

        private void RefreshMode()
        {
            ShuffleButton.Opacity = Engine.Shuffle ? 1.0 : 0.55;
            RepeatButton.Opacity = Engine.Repeat == RepeatMode.Off ? 0.55 : 1.0;
            RepeatBadge.Visibility = Engine.Repeat == RepeatMode.One ? Visibility.Visible : Visibility.Collapsed;
            string repeat = Engine.Repeat == RepeatMode.Off ? "Repeat off" : Engine.Repeat == RepeatMode.All ? "Repeat all" : "Repeat one";
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(RepeatButton, repeat);
        }

        private void RefreshPlayPause()
        {
            bool playing = Engine.NativePlayer.PlaybackSession.PlaybackState == MediaPlaybackState.Playing;
            PlayPauseGlyph.Text = playing ? "\uE769" : "\uE768";
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(PlayPauseButton, playing ? "Pause" : "Play");
        }

        private void RefreshProgress()
        {
            var session = Engine.NativePlayer.PlaybackSession;
            var duration = session.NaturalDuration;
            var position = session.Position;
            bool canSeek = duration > TimeSpan.Zero;

            SeekSlider.Opacity = canSeek ? 1.0 : 0.4;
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(
                SeekSlider,
                canSeek ? "Playback position" : "Playback position, seeking unavailable");

            _isUpdatingSeek = true;
            try
            {
                double maximum = Math.Max(1, duration.TotalSeconds);
                SeekSlider.Maximum = maximum;
                if (DateTimeOffset.UtcNow >= _seekUiHoldUntil)
                    SeekSlider.Value = Math.Max(0, Math.Min(maximum, position.TotalSeconds));
            }
            finally
            {
                _isUpdatingSeek = false;
            }

            ElapsedText.Text = FormatClock(position);
            RemainingText.Text = "−" + FormatClock(canSeek ? duration - position : TimeSpan.Zero);
        }

        private async Task RefreshArtAsync(Track? track)
        {
            CancellationCleanup.CancelAndDispose(_artCancellation);
            _artCancellation = new CancellationTokenSource();
            var token = _artCancellation.Token;

            ArtImage.Source = null;
            ArtImage.Visibility = Visibility.Collapsed;
            if (track == null) return;

            try
            {
                var source = ((App)Application.Current).Library?.TryGetSource(track.SourceId);
                var uri = source == null
                    ? track.ArtUri
                    : await source.ResolveArtUriAsync(track, Core.ArtCache.GridDecodeCap) ?? track.ArtUri;
                if (token.IsCancellationRequested || !CanPresent) return;
                var bitmap = await ((App)Application.Current).ArtCache.GetAsync(
                    uri, Core.ArtCache.GridDecodeCap, track.SourceId, track.Id, token);
                if (!token.IsCancellationRequested && CanPresent &&
                    ReferenceEquals(track, Engine.CurrentTrack) && bitmap != null)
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
                // The monogram remains the honest fallback for unavailable artwork.
            }
        }

        private static string MonogramOf(string? title)
        {
            var text = title?.Trim();
            if (string.IsNullOrWhiteSpace(text)) return "♪";
            return text!.Substring(0, 1).ToUpperInvariant();
        }

        private void LyricsButton_Click(object sender, RoutedEventArgs e) => LyricsRequested?.Invoke(this, EventArgs.Empty);
        private void VisualizerButton_Click(object sender, RoutedEventArgs e) => VisualizerRequested?.Invoke(this, EventArgs.Empty);

        // Discoverability wash, added 2026-08-15 - see LyricsButton's XAML header. Pointer and
        // gamepad focus share one pair of handlers per button: a controller's GotFocus/LostFocus
        // and a mouse's PointerEntered/PointerExited both mean "this target is being considered."
        //
        // The wash COLOR is set once in XAML from Palette's neon brush; these only toggle
        // Opacity. It used to be a hardcoded SolidColorBrush built here, which is how the
        // retired cyan survived in a place a grep for the hue in .xaml files would never
        // find it - the same "the build and the palette silently disagree" trap the named
        // brushes in Palette.xaml exist to close.
        private void LyricsButton_PointerEntered(object sender, RoutedEventArgs e) => LyricsHoverBg.Opacity = 1;
        private void LyricsButton_PointerExited(object sender, RoutedEventArgs e) => LyricsHoverBg.Opacity = 0;
        private void VisualizerButton_PointerEntered(object sender, RoutedEventArgs e) => VisualizerHoverBg.Opacity = 1;
        private void VisualizerButton_PointerExited(object sender, RoutedEventArgs e) => VisualizerHoverBg.Opacity = 0;
        private void LikeButton_Click(object sender, RoutedEventArgs e) => LikeRequested?.Invoke(this, EventArgs.Empty);
        private void AddButton_Click(object sender, RoutedEventArgs e) => AddRequested?.Invoke(this, EventArgs.Empty);
        private void RepeatButton_Click(object sender, RoutedEventArgs e) => Engine.CycleRepeat();
        private void ShuffleButton_Click(object sender, RoutedEventArgs e) => Engine.Shuffle = !Engine.Shuffle;
        private void PreviousButton_Click(object sender, RoutedEventArgs e) => Engine.Previous();
        private void NextButton_Click(object sender, RoutedEventArgs e) => Engine.Next();
        private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
        {
            if (Engine.NativePlayer.PlaybackSession.PlaybackState == MediaPlaybackState.Playing) Engine.Pause();
            else Engine.Play();
        }

        private void SeekSlider_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            var key = Core.GamepadKeyboardMap.Normalize(e.Key);
            bool isLeft = key == VirtualKey.Left || key == VirtualKey.GamepadDPadLeft;
            bool isRight = key == VirtualKey.Right || key == VirtualKey.GamepadDPadRight;
            if (!isLeft && !isRight) return;

            var duration = Engine.NativePlayer.PlaybackSession.NaturalDuration;
            if (duration <= TimeSpan.Zero)
            {
                e.Handled = true;
                return;
            }

            // D-pad repeats outpace MediaPlaybackSession.Position. Accumulate from the visible
            // slider value and rate-limit writes, rather than stacking seeks from a stale read.
            var now = DateTimeOffset.UtcNow;
            if (now - _lastSeekAt >= SeekRepeatInterval)
            {
                _lastSeekAt = now;
                double delta = isLeft ? -SeekSlider.SmallChange : SeekSlider.SmallChange;
                double target = Math.Max(SeekSlider.Minimum, Math.Min(SeekSlider.Maximum, SeekSlider.Value + delta));
                _isUpdatingSeek = true;
                try
                {
                    SeekSlider.Value = target;
                }
                finally
                {
                    _isUpdatingSeek = false;
                }
                _seekUiHoldUntil = now + SeekUiHold;
                Engine.SeekTo(TimeSpan.FromSeconds(target));
            }
            e.Handled = true;
        }

        private void SeekSlider_ValueChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (_isUpdatingSeek || !_isLoaded || SeekSlider.FocusState == FocusState.Unfocused ||
                Engine.NativePlayer.PlaybackSession.NaturalDuration <= TimeSpan.Zero)
                return;

            _seekUiHoldUntil = DateTimeOffset.UtcNow + SeekUiHold;
            Engine.SeekTo(TimeSpan.FromSeconds(e.NewValue));
        }

        private static string FormatClock(TimeSpan value)
        {
            if (value < TimeSpan.Zero) value = TimeSpan.Zero;
            return $"{(int)value.TotalMinutes}:{value.Seconds:D2}";
        }

        /// <summary>Used by Home to restore focus after the shared playlist picker closes.</summary>
        public Control AddAction => AddButton;

        /// <summary>Home's RT/X/Y jump-or-activate shortcuts target these three controls directly - see HomePage.xaml.cs's ApplyShortcut, the same pattern as Player's ShortcutActivationDecider.</summary>
        public Control PlayShortcutTarget => PlayPauseButton;
        public Control NowPlayingShortcutTarget => LyricsButton;
        public Control VisualizerShortcutTarget => VisualizerButton;

        /// <summary>Activates whichever of the three shortcut targets a jump-or-activate press resolved to. Kept here rather than in HomePage so the actual button Click handlers stay the single source of truth for what each one does.</summary>
        public void ActivatePlayShortcut() => PlayPauseButton_Click(this, new RoutedEventArgs());
        public void ActivateNowPlayingShortcut() => LyricsButton_Click(this, new RoutedEventArgs());
        public void ActivateVisualizerShortcut() => VisualizerButton_Click(this, new RoutedEventArgs());

        /// <summary>Points every dock action back toward the live content above it.</summary>
        public void SetActionsUpTarget(DependencyObject? target)
        {
            LyricsButton.XYFocusUp = target;
            RepeatButton.XYFocusUp = target;
            ShuffleButton.XYFocusUp = target;
            PreviousButton.XYFocusUp = target;
            PlayPauseButton.XYFocusUp = target;
            NextButton.XYFocusUp = target;
            LikeButton.XYFocusUp = target;
            AddButton.XYFocusUp = target;
            VisualizerButton.XYFocusUp = target;
        }
    }
}
