using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Shapes;

namespace Lanternfish.PlayerConcept
{
    public sealed partial class MainPage : Page
    {
        private const int ShortcutHoldMilliseconds = 500;

        private readonly DispatcherTimer _playbackTimer = new DispatcherTimer();
        private readonly DispatcherTimer _visualizerTimer = new DispatcherTimer();
        private readonly DispatcherTimer _automaticSceneTimer = new DispatcherTimer();
        private readonly DispatcherTimer _shortcutHoldTimer = new DispatcherTimer();
        private readonly DispatcherTimer _sceneNameTimer = new DispatcherTimer();
        private readonly Random _random = new Random();
        private readonly ObservableCollection<SceneChoice> _scenes = new ObservableCollection<SceneChoice>();
        private readonly List<int> _sceneBag = new List<int>();

        private Rectangle[] _backgroundBars = Array.Empty<Rectangle>();
        private Storyboard? _titleMarquee;
        private VirtualKey _shortcutKey = VirtualKey.None;
        private bool _shortcutHeld;
        private bool _isPlaying;
        private bool _shuffle;
        private bool _liked;
        private bool _favoritesOnly;
        private bool _sceneFrontA = true;
        private bool _controlsEntered;
        private bool _pageLoaded;
        private bool _updatingSliders;
        private bool _fullChromeHidden;
        private int _repeatMode;
        private int _trackIndex;
        private int _sceneIndex;
        private int _secondsSinceScene;
        private int _dynamicSensitivity = 1;
        private double _positionSeconds = 31;
        private RightPanel _rightPanel;
        private Destination _destination;
        private VisualizerMode _visualizerMode = VisualizerMode.Dynamic;

        private readonly TrackSample[] _tracks =
        {
            new TrackSample("Everything In Its Right Place", "Radiohead", "Kid A", 251),
            new TrackSample("Bending Hectic", "The Smile", "Wall of Eyes", 488),
            new TrackSample("Sea of Voices", "Porter Robinson", "Worlds", 268),
            new TrackSample("Weird Fishes / Arpeggi", "Radiohead", "In Rainbows", 318)
        };

        private readonly string[][] _lyricLines =
        {
            new[]
            {
                "Yesterday I woke up sucking a lemon",
                "Everything in its right place",
                "There are two colours in my head",
                "What was that you tried to say?"
            },
            new[]
            {
                "In a little while",
                "We will take control",
                "This is only a concept",
                "Playback keeps moving underneath"
            }
        };

        public MainPage()
        {
            InitializeComponent();

            _playbackTimer.Interval = TimeSpan.FromSeconds(1);
            _playbackTimer.Tick += PlaybackTimer_Tick;
            _visualizerTimer.Interval = TimeSpan.FromMilliseconds(170);
            _visualizerTimer.Tick += VisualizerTimer_Tick;
            _automaticSceneTimer.Interval = TimeSpan.FromSeconds(1);
            _automaticSceneTimer.Tick += AutomaticSceneTimer_Tick;
            _shortcutHoldTimer.Interval = TimeSpan.FromMilliseconds(ShortcutHoldMilliseconds);
            _shortcutHoldTimer.Tick += ShortcutHoldTimer_Tick;
            _sceneNameTimer.Interval = TimeSpan.FromMilliseconds(1450);
            _sceneNameTimer.Tick += SceneNameTimer_Tick;

            Loaded += MainPage_Loaded;
            Unloaded += MainPage_Unloaded;
        }

        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            _pageLoaded = true;
            _backgroundBars = new[] { BgBar1, BgBar2, BgBar3, BgBar4, BgBar5, BgBar6, BgBar7, BgBar8, BgBar9 };
            InitializeScenes();
            SceneListView.ItemsSource = _scenes;
            UpdateTrack();
            ApplyScene(0, false, "Ready");
            UpdatePlaybackVisuals();
            UpdateModeVisuals();
            UpdateFavoritesVisuals();
            UpdateProgress();
            UpdateLyrics();
            _visualizerTimer.Start();
            _automaticSceneTimer.Start();
            FocusLabelText.Text = "Use a direction to enter controls";
            await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => Focus(FocusState.Programmatic));
        }

        private void MainPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _pageLoaded = false;
            _playbackTimer.Stop();
            _visualizerTimer.Stop();
            _automaticSceneTimer.Stop();
            _shortcutHoldTimer.Stop();
            _sceneNameTimer.Stop();
            _titleMarquee?.Stop();
        }

        private void InitializeScenes()
        {
            if (_scenes.Count != 0)
            {
                return;
            }

            _scenes.Add(new SceneChoice("Calamari", Color.FromArgb(255, 47, 114, 85), Color.FromArgb(255, 5, 16, 12), true));
            _scenes.Add(new SceneChoice("Chromatic Pulse", Color.FromArgb(255, 67, 74, 157), Color.FromArgb(255, 12, 8, 34), true));
            _scenes.Add(new SceneChoice("Lantern Bloom", Color.FromArgb(255, 196, 123, 55), Color.FromArgb(255, 25, 11, 8), true));
            _scenes.Add(new SceneChoice("Moon Jelly", Color.FromArgb(255, 42, 133, 148), Color.FromArgb(255, 4, 18, 26), false));
            _scenes.Add(new SceneChoice("Glass Current", Color.FromArgb(255, 87, 116, 138), Color.FromArgb(255, 7, 15, 22), false));
            _scenes.Add(new SceneChoice("Red Tide", Color.FromArgb(255, 164, 53, 59), Color.FromArgb(255, 28, 5, 9), false));
            _scenes.Add(new SceneChoice("Soft Machines", Color.FromArgb(255, 112, 82, 156), Color.FromArgb(255, 16, 8, 27), false));
            _scenes.Add(new SceneChoice("Deep Field", Color.FromArgb(255, 51, 82, 118), Color.FromArgb(255, 3, 7, 18), false));
        }

        private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (IsBackKey(e.Key))
            {
                HandleBack();
                e.Handled = true;
                return;
            }

            if (FullScreenLayer.Visibility == Visibility.Visible && _fullChromeHidden)
            {
                RevealFullChrome();
                e.Handled = true;
                return;
            }

            if (VisualizerConfigLayer.Visibility == Visibility.Visible)
            {
                if (IsXKey(e.Key))
                {
                    ToggleSelectedFavorite();
                    e.Handled = true;
                }
                else if (IsYKey(e.Key))
                {
                    ToggleSelectedDisabled();
                    e.Handled = true;
                }

                return;
            }

            if (IsXKey(e.Key) || IsYKey(e.Key))
            {
                if (_shortcutKey == VirtualKey.None)
                {
                    _shortcutKey = e.Key;
                    _shortcutHeld = false;
                    _shortcutHoldTimer.Start();
                }

                e.Handled = true;
                return;
            }

            if (!_controlsEntered && MainChrome.Visibility == Visibility.Visible && IsDirectionalKey(e.Key))
            {
                _controlsEntered = true;
                PlayButton.Focus(FocusState.Keyboard);
                ShowStatus("A selects the focused control");
                e.Handled = true;
            }
        }

        private void Page_KeyUp(object sender, KeyRoutedEventArgs e)
        {
            if (_shortcutKey == VirtualKey.None || !IsSameShortcut(e.Key, _shortcutKey))
            {
                return;
            }

            _shortcutHoldTimer.Stop();
            VirtualKey releasedKey = _shortcutKey;
            _shortcutKey = VirtualKey.None;
            if (!_shortcutHeld)
            {
                if (IsXKey(releasedKey))
                {
                    VisualizerButton.Focus(FocusState.Keyboard);
                    ShowStatus("X focused Visualizers - hold X for options");
                }
                else
                {
                    KaraokeButton.Focus(FocusState.Keyboard);
                    ShowStatus("Y focused Karaoke - hold Y to enter");
                }
            }

            e.Handled = true;
        }

        private void ShortcutHoldTimer_Tick(object sender, object e)
        {
            _shortcutHoldTimer.Stop();
            _shortcutHeld = true;
            if (IsXKey(_shortcutKey))
            {
                OpenVisualizerConfig();
            }
            else if (IsYKey(_shortcutKey))
            {
                ShowDestination(Destination.Karaoke);
            }
        }

        private static bool IsBackKey(VirtualKey key) =>
            key == VirtualKey.GamepadB || key == VirtualKey.Escape || key == VirtualKey.GoBack;

        private static bool IsXKey(VirtualKey key) => key == VirtualKey.GamepadX || key == VirtualKey.X;

        private static bool IsYKey(VirtualKey key) => key == VirtualKey.GamepadY || key == VirtualKey.Y;

        private static bool IsSameShortcut(VirtualKey first, VirtualKey second) =>
            (IsXKey(first) && IsXKey(second)) || (IsYKey(first) && IsYKey(second));

        private static bool IsDirectionalKey(VirtualKey key) =>
            key == VirtualKey.Left || key == VirtualKey.Right || key == VirtualKey.Up || key == VirtualKey.Down ||
            key == VirtualKey.GamepadDPadLeft || key == VirtualKey.GamepadDPadRight ||
            key == VirtualKey.GamepadDPadUp || key == VirtualKey.GamepadDPadDown ||
            key == VirtualKey.GamepadLeftThumbstickLeft || key == VirtualKey.GamepadLeftThumbstickRight ||
            key == VirtualKey.GamepadLeftThumbstickUp || key == VirtualKey.GamepadLeftThumbstickDown;

        private void PlaybackTimer_Tick(object sender, object e)
        {
            if (!_isPlaying)
            {
                return;
            }

            _positionSeconds += 1;
            if (_positionSeconds >= _tracks[_trackIndex].DurationSeconds)
            {
                if (_repeatMode == 2)
                {
                    _positionSeconds = 0;
                }
                else
                {
                    StepTrack(1);
                }
            }

            UpdateProgress();
            UpdateLyrics();
        }

        private void VisualizerTimer_Tick(object sender, object e)
        {
            for (int i = 0; i < _backgroundBars.Length; i++)
            {
                double energy = _isPlaying ? 0.35 + _random.NextDouble() * 0.65 : 0.12 + _random.NextDouble() * 0.14;
                _backgroundBars[i].Height = 45 + energy * (110 + (i % 3) * 55);
            }
        }

        private void AutomaticSceneTimer_Tick(object sender, object e)
        {
            if (!_isPlaying || _visualizerMode == VisualizerMode.Off)
            {
                return;
            }

            _secondsSinceScene++;
            if (_visualizerMode == VisualizerMode.Timed)
            {
                if (_secondsSinceScene >= (int)IntervalSlider.Value)
                {
                    SelectRandomScene("Timed change");
                }
                return;
            }

            int dwell = (int)DwellSlider.Value;
            int sectionLength = _dynamicSensitivity == 0 ? 31 : _dynamicSensitivity == 1 ? 23 : 17;
            if (_secondsSinceScene >= dwell && ((int)_positionSeconds % sectionLength == 0))
            {
                SelectRandomScene("Section change");
            }
        }

        private void PlayButton_Click(object sender, RoutedEventArgs e)
        {
            _isPlaying = !_isPlaying;
            if (_isPlaying)
            {
                _playbackTimer.Start();
                ShowStatus("Playing");
            }
            else
            {
                _playbackTimer.Stop();
                ShowStatus("Paused");
            }
            UpdatePlaybackVisuals();
        }

        private void UpdatePlaybackVisuals()
        {
            string glyph = _isPlaying ? "\uE769" : "\uE768";
            PlayButton.Content = glyph;
            DestinationPlayButton.Content = glyph;
            FullPlayButton.Content = glyph;
            PlayButton.Tag = _isPlaying ? "A  Pause" : "A  Play";
        }

        private void PreviousButton_Click(object sender, RoutedEventArgs e) => StepTrack(-1);

        private void NextButton_Click(object sender, RoutedEventArgs e) => StepTrack(1);

        private void StepTrack(int direction)
        {
            if (_shuffle)
            {
                _trackIndex = _random.Next(_tracks.Length);
            }
            else
            {
                _trackIndex = (_trackIndex + direction + _tracks.Length) % _tracks.Length;
            }

            _positionSeconds = 0;
            _liked = false;
            UpdateTrack();
            UpdateProgress();
            UpdateLyrics();
            SetSelected(LikeButton, false);
            ShowStatus(direction < 0 ? "Previous track" : "Next track");
        }

        private void UpdateTrack()
        {
            TrackSample track = _tracks[_trackIndex];
            TrackTitleText.Text = track.Title;
            ArtistText.Text = "by " + track.Artist;
            AlbumText.Text = "From the album " + track.Album;
            SourceText.Text = _trackIndex % 2 == 0
                ? "Streamed from jellyfin.homelab.net\nat 320 kbps MP3 - high quality"
                : "Playing from USB Music\nlossless FLAC - local source";
            StartTitleMarquee();
        }

        private async void StartTitleMarquee()
        {
            _titleMarquee?.Stop();
            TitleTranslate.X = 0;
            await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () =>
            {
                if (!new UISettings().AnimationsEnabled)
                {
                    return;
                }

                TrackTitleText.Measure(new Size(double.PositiveInfinity, 44));
                double overflow = Math.Max(0, TrackTitleText.DesiredSize.Width - TitleViewport.ActualWidth);
                if (overflow < 8)
                {
                    return;
                }

                var move = new DoubleAnimation
                {
                    BeginTime = TimeSpan.FromMilliseconds(1500),
                    To = -overflow,
                    Duration = TimeSpan.FromSeconds(Math.Max(3, overflow / 20)),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EnableDependentAnimation = true,
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
                };
                Storyboard.SetTarget(move, TitleTranslate);
                Storyboard.SetTargetProperty(move, "X");
                _titleMarquee = new Storyboard();
                _titleMarquee.Children.Add(move);
                _titleMarquee.Begin();
            });
        }

        private void UpdateProgress()
        {
            TrackSample track = _tracks[_trackIndex];
            _updatingSliders = true;
            SeekSlider.Maximum = track.DurationSeconds;
            SeekSlider.Value = Math.Min(_positionSeconds, track.DurationSeconds);
            FineSeekSlider.Maximum = track.DurationSeconds;
            FineSeekSlider.Value = Math.Min(_positionSeconds, track.DurationSeconds);
            _updatingSliders = false;
            ElapsedText.Text = FormatTime(_positionSeconds);
            RemainingText.Text = "-" + FormatTime(Math.Max(0, track.DurationSeconds - _positionSeconds));
            FineSeekTimeText.Text = FormatTime(_positionSeconds) + " / " + FormatTime(track.DurationSeconds);
        }

        private static string FormatTime(double seconds)
        {
            TimeSpan value = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"m\:ss");
        }

        private void SeekSlider_ValueChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (!_pageLoaded || _updatingSliders)
            {
                return;
            }

            _positionSeconds = e.NewValue;
            UpdateProgress();
            UpdateLyrics();
        }

        private void SeekSlider_GotFocus(object sender, RoutedEventArgs e)
        {
            ShowStatus("Fine seek - Left/Right adjust, Up returns to controls");
        }

        private void FineSeekSlider_ValueChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (!_pageLoaded || _updatingSliders)
            {
                return;
            }

            _positionSeconds = e.NewValue;
            UpdateProgress();
            UpdateLyrics();
        }

        private void UpdateLyrics()
        {
            string[] lyrics = _lyricLines[_trackIndex % _lyricLines.Length];
            int active = ((int)_positionSeconds / 8) % lyrics.Length;
            string previous = lyrics[(active + lyrics.Length - 1) % lyrics.Length];
            string current = lyrics[active];
            string next = lyrics[(active + 1) % lyrics.Length];

            LyricsPreviousText.Text = previous;
            LyricsActiveText.Text = current;
            LyricsNextText.Text = next;
            FocusLyricsPrevious.Text = previous;
            FocusLyricsActive.Text = current;
            FocusLyricsNext.Text = next;
            KaraokePreviousText.Text = previous;
            KaraokeActiveText.Text = current;
            KaraokeNextText.Text = next;
        }

        private void PreviousSceneButton_Click(object sender, RoutedEventArgs e) => CycleScene(-1);

        private void NextSceneButton_Click(object sender, RoutedEventArgs e) => CycleScene(1);

        private void VisualizerButton_Click(object sender, RoutedEventArgs e) => OpenVisualizerConfig();

        private void RandomButton_Click(object sender, RoutedEventArgs e) => SelectRandomScene("Random scene");

        private void CycleScene(int direction)
        {
            IReadOnlyList<int> eligible = GetEligibleSceneIndices();
            if (eligible.Count == 0)
            {
                return;
            }

            int position = eligible.IndexOf(_sceneIndex);
            if (position < 0)
            {
                position = 0;
            }
            else
            {
                position = (position + direction + eligible.Count) % eligible.Count;
            }
            ApplyScene(eligible[position], true, direction < 0 ? "Previous scene" : "Next scene");
        }

        private void SelectRandomScene(string reason)
        {
            IReadOnlyList<int> eligible = GetEligibleSceneIndices();
            if (eligible.Count == 0)
            {
                return;
            }

            if (_sceneBag.Count == 0 || _sceneBag.Any(index => !eligible.Contains(index)))
            {
                RefillSceneBag(eligible);
            }

            int selected = _sceneBag[0];
            _sceneBag.RemoveAt(0);
            ApplyScene(selected, true, reason);
        }

        private void RefillSceneBag(IReadOnlyList<int> eligible)
        {
            _sceneBag.Clear();
            _sceneBag.AddRange(eligible);
            for (int i = _sceneBag.Count - 1; i > 0; i--)
            {
                int j = _random.Next(i + 1);
                int swap = _sceneBag[i];
                _sceneBag[i] = _sceneBag[j];
                _sceneBag[j] = swap;
            }

            if (_sceneBag.Count > 1 && _sceneBag[0] == _sceneIndex)
            {
                int swap = _sceneBag[0];
                _sceneBag[0] = _sceneBag[1];
                _sceneBag[1] = swap;
            }
        }

        private IReadOnlyList<int> GetEligibleSceneIndices()
        {
            var enabled = Enumerable.Range(0, _scenes.Count).Where(index => !_scenes[index].IsDisabled).ToList();
            if (!_favoritesOnly)
            {
                VisualizerWarningText.Text = string.Empty;
                return enabled;
            }

            var favorites = enabled.Where(index => _scenes[index].IsFavorite).ToList();
            if (favorites.Count > 0)
            {
                VisualizerWarningText.Text = string.Empty;
                return favorites;
            }

            var curatedFallback = enabled.Take(3).ToList();
            if (curatedFallback.Count > 0)
            {
                VisualizerWarningText.Text = "No favorites are available. Using a small curated fallback set until you favorite a scene.";
                return curatedFallback;
            }

            VisualizerWarningText.Text = "Every scene is disabled. Calamari remains available as a safety fallback.";
            return new[] { 0 };
        }

        private void ApplyScene(int index, bool animate, string reason)
        {
            if (index < 0 || index >= _scenes.Count)
            {
                return;
            }

            _sceneIndex = index;
            _secondsSinceScene = 0;
            SceneChoice scene = _scenes[index];
            Brush backgroundBrush = CreateSceneBrush(scene.PrimaryColor, scene.SecondaryColor);

            if (!animate || !new UISettings().AnimationsEnabled)
            {
                SceneBackdropA.Background = backgroundBrush;
                SceneBackdropA.Opacity = 1;
                SceneBackdropB.Opacity = 0;
                _sceneFrontA = true;
            }
            else if (_sceneFrontA)
            {
                SceneBackdropB.Background = backgroundBrush;
                Crossfade(SceneBackdropB, SceneBackdropA);
                _sceneFrontA = false;
            }
            else
            {
                SceneBackdropA.Background = backgroundBrush;
                Crossfade(SceneBackdropA, SceneBackdropB);
                _sceneFrontA = true;
            }

            VisualizerNameText.Text = "Visualizer: " + scene.DisplayName;
            FullVisualizerNameText.Text = scene.DisplayName;
            FullVisualizerNameText.Opacity = 1;
            if (FullScreenLayer.Visibility == Visibility.Visible && _fullChromeHidden)
            {
                _sceneNameTimer.Stop();
                _sceneNameTimer.Start();
            }

            for (int i = 0; i < _scenes.Count; i++)
            {
                _scenes[i].IsCurrent = i == index;
            }
            SceneListView.SelectedItem = scene;
            ShowStatus(reason + ": " + scene.DisplayName);
        }

        private static Brush CreateSceneBrush(Color primary, Color secondary)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            brush.GradientStops.Add(new GradientStop { Color = secondary, Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = primary, Offset = 0.56 });
            brush.GradientStops.Add(new GradientStop { Color = Darken(secondary, 10), Offset = 1 });
            return brush;
        }

        private static Color Lighten(Color color, byte amount) => Color.FromArgb(
            color.A,
            (byte)Math.Min(255, color.R + amount),
            (byte)Math.Min(255, color.G + amount),
            (byte)Math.Min(255, color.B + amount));

        private static Color Darken(Color color, byte amount) => Color.FromArgb(
            color.A,
            (byte)Math.Max(0, color.R - amount),
            (byte)Math.Max(0, color.G - amount),
            (byte)Math.Max(0, color.B - amount));

        private static void Crossfade(UIElement incoming, UIElement outgoing)
        {
            var fadeIn = new DoubleAnimation
            {
                To = 1,
                Duration = TimeSpan.FromMilliseconds(620),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            };
            var fadeOut = new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromMilliseconds(620),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(fadeIn, incoming);
            Storyboard.SetTargetProperty(fadeIn, "Opacity");
            Storyboard.SetTarget(fadeOut, outgoing);
            Storyboard.SetTargetProperty(fadeOut, "Opacity");
            var storyboard = new Storyboard();
            storyboard.Children.Add(fadeIn);
            storyboard.Children.Add(fadeOut);
            storyboard.Begin();
        }

        private void SceneNameTimer_Tick(object sender, object e)
        {
            _sceneNameTimer.Stop();
            if (_fullChromeHidden)
            {
                FullVisualizerNameText.Opacity = 0;
            }
        }

        private void FavoritesOnlyButton_Click(object sender, RoutedEventArgs e)
        {
            _favoritesOnly = !_favoritesOnly;
            _sceneBag.Clear();
            UpdateFavoritesVisuals();
            EnsureCurrentSceneIsEligible();
        }

        private void ConfigFavoritesOnlyButton_Click(object sender, RoutedEventArgs e) => FavoritesOnlyButton_Click(sender, e);

        private void UpdateFavoritesVisuals()
        {
            SetSelected(FavoritesOnlyButton, _favoritesOnly);
            FavoritesOnlyButton.Tag = "Favorited visualizers only: " + (_favoritesOnly ? "on" : "off");
            ConfigFavoritesOnlyButton.Content = "Favorites only: " + (_favoritesOnly ? "On" : "Off");
            GetEligibleSceneIndices();
            ShowStatus(_favoritesOnly ? "Favorites-only visualizers" : "All enabled visualizers");
        }

        private void VisualizerModeButton_Click(object sender, RoutedEventArgs e) => CycleVisualizerMode();

        private void ConfigModeButton_Click(object sender, RoutedEventArgs e) => CycleVisualizerMode();

        private void CycleVisualizerMode()
        {
            _visualizerMode = _visualizerMode == VisualizerMode.Dynamic
                ? VisualizerMode.Timed
                : _visualizerMode == VisualizerMode.Timed ? VisualizerMode.Off : VisualizerMode.Dynamic;
            _secondsSinceScene = 0;
            UpdateModeVisuals();
        }

        private void UpdateModeVisuals()
        {
            string modeName;
            switch (_visualizerMode)
            {
                case VisualizerMode.Timed:
                    modeName = "Timed";
                    ModeBadgeText.Text = "\u25F7";
                    break;
                case VisualizerMode.Off:
                    modeName = "Off";
                    ModeBadgeText.Text = "OFF";
                    break;
                default:
                    modeName = "Dynamic";
                    ModeBadgeText.Text = "\u26A1";
                    break;
            }
            VisualizerModeButton.Tag = "Visualizer change: " + modeName;
            ConfigModeButton.Content = "Change mode: " + modeName;
            SetSelected(VisualizerModeButton, _visualizerMode != VisualizerMode.Off);
            ShowStatus(_visualizerMode == VisualizerMode.Off
                ? "Automatic scene changes off - manual selection remains available"
                : modeName + " scene changes");
        }

        private void OpenVisualizerConfig()
        {
            CloseTransient();
            CloseRightPanel(false);
            VisualizerConfigLayer.Visibility = Visibility.Visible;
            SceneListView.SelectedIndex = _sceneIndex;
            ConfigFavoritesOnlyButton.Focus(FocusState.Programmatic);
            ShowStatus("Visualizer options - A preview, X favorite, Y disable");
        }

        private void CloseVisualizerConfigButton_Click(object sender, RoutedEventArgs e) => CloseVisualizerConfig();

        private void CloseVisualizerConfig()
        {
            VisualizerConfigLayer.Visibility = Visibility.Collapsed;
            VisualizerButton.Focus(FocusState.Programmatic);
        }

        private void SceneListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is SceneChoice scene)
            {
                int index = _scenes.IndexOf(scene);
                if (scene.IsDisabled)
                {
                    ShowStatus(scene.DisplayName + " is disabled - press Y to enable");
                    return;
                }
                ApplyScene(index, true, "Preview");
            }
        }

        private SceneChoice GetSelectedScene() => SceneListView.SelectedItem as SceneChoice ?? _scenes[_sceneIndex];

        private void ToggleSelectedFavorite()
        {
            SceneChoice scene = GetSelectedScene();
            if (scene.IsDisabled)
            {
                scene.IsDisabled = false;
            }
            scene.IsFavorite = !scene.IsFavorite;
            _sceneBag.Clear();
            UpdateFavoritesVisuals();
            EnsureCurrentSceneIsEligible();
            ShowStatus(scene.DisplayName + (scene.IsFavorite ? " favorited" : " unfavorited"));
        }

        private void ToggleSelectedDisabled()
        {
            SceneChoice scene = GetSelectedScene();
            scene.IsDisabled = !scene.IsDisabled;
            if (scene.IsDisabled)
            {
                scene.IsFavorite = false;
            }
            _sceneBag.Clear();
            UpdateFavoritesVisuals();
            EnsureCurrentSceneIsEligible();
            ShowStatus(scene.DisplayName + (scene.IsDisabled ? " disabled" : " enabled"));
        }

        private void EnsureCurrentSceneIsEligible()
        {
            IReadOnlyList<int> eligible = GetEligibleSceneIndices();
            if (!eligible.Contains(_sceneIndex))
            {
                ApplyScene(eligible[0], true, "Fallback scene");
            }
        }

        private void IntervalSlider_ValueChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (IntervalLabel != null)
            {
                IntervalLabel.Text = "Timed interval: " + Math.Round(e.NewValue) + " seconds";
            }
        }

        private void DwellSlider_ValueChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (DwellLabel != null)
            {
                DwellLabel.Text = "Minimum scene time: " + Math.Round(e.NewValue) + " seconds";
            }
        }

        private void SensitivityButton_Click(object sender, RoutedEventArgs e)
        {
            _dynamicSensitivity = (_dynamicSensitivity + 1) % 3;
            string name = _dynamicSensitivity == 0 ? "Relaxed" : _dynamicSensitivity == 1 ? "Normal" : "Responsive";
            ((Button)sender).Content = "Dynamic sensitivity: " + name;
            ShowStatus(name + " section-change sensitivity");
        }

        private void FullscreenButton_Click(object sender, RoutedEventArgs e)
        {
            CloseTransient();
            CloseRightPanel(false);
            MainChrome.Visibility = Visibility.Collapsed;
            FullScreenLayer.Visibility = Visibility.Visible;
            _fullChromeHidden = false;
            FullChrome.Visibility = Visibility.Visible;
            FullVisualizerNameText.Opacity = 1;
            FullPlayButton.Focus(FocusState.Programmatic);
            ShowStatus("Full-screen visualizer - Hide UI for an unobstructed view");
        }

        private void ExitFullScreenButton_Click(object sender, RoutedEventArgs e) => CloseFullScreen();

        private void CloseFullScreen()
        {
            _sceneNameTimer.Stop();
            FullScreenLayer.Visibility = Visibility.Collapsed;
            MainChrome.Visibility = Visibility.Visible;
            _fullChromeHidden = false;
            FullChrome.Visibility = Visibility.Visible;
            FullVisualizerNameText.Opacity = 1;
            FullscreenButton.Focus(FocusState.Programmatic);
        }

        private void HideFullChromeButton_Click(object sender, RoutedEventArgs e)
        {
            _fullChromeHidden = true;
            FullChrome.Visibility = Visibility.Collapsed;
            FullVisualizerNameText.Opacity = 0.42;
            Focus(FocusState.Programmatic);
        }

        private void RevealFullChrome()
        {
            _fullChromeHidden = false;
            FullChrome.Visibility = Visibility.Visible;
            FullVisualizerNameText.Opacity = 1;
            FullPlayButton.Focus(FocusState.Programmatic);
        }

        private void QueueButton_Click(object sender, RoutedEventArgs e) => ToggleRightPanel(RightPanel.Queue);

        private void LyricsButton_Click(object sender, RoutedEventArgs e) => ToggleRightPanel(RightPanel.Lyrics);

        private void ToggleRightPanel(RightPanel panel)
        {
            CloseTransient();
            if (_rightPanel == panel)
            {
                CloseRightPanel(true);
                return;
            }

            _rightPanel = panel;
            RightStage.Visibility = Visibility.Visible;
            QueueCompactPanel.Visibility = panel == RightPanel.Queue ? Visibility.Visible : Visibility.Collapsed;
            LyricsCompactPanel.Visibility = panel == RightPanel.Lyrics ? Visibility.Visible : Visibility.Collapsed;
            BrowserPanel.Visibility = panel == RightPanel.Browser ? Visibility.Visible : Visibility.Collapsed;
            SetSelected(QueueButton, panel == RightPanel.Queue);
            SetSelected(LyricsButton, panel == RightPanel.Lyrics || panel == RightPanel.Browser);

            if (panel == RightPanel.Queue)
            {
                QueueRow1.Focus(FocusState.Programmatic);
            }
            else if (panel == RightPanel.Lyrics)
            {
                ExpandLyricsButton.Focus(FocusState.Programmatic);
            }
            else
            {
                OpenBrowserButton.Focus(FocusState.Programmatic);
            }
        }

        private void CloseRightPanel(bool restoreFocus)
        {
            RightPanel previous = _rightPanel;
            _rightPanel = RightPanel.None;
            RightStage.Visibility = Visibility.Collapsed;
            QueueCompactPanel.Visibility = Visibility.Collapsed;
            LyricsCompactPanel.Visibility = Visibility.Collapsed;
            BrowserPanel.Visibility = Visibility.Collapsed;
            SetSelected(QueueButton, false);
            SetSelected(LyricsButton, false);
            if (restoreFocus)
            {
                (previous == RightPanel.Queue ? QueueButton : LyricsButton).Focus(FocusState.Programmatic);
            }
        }

        private void QueueRow_Click(object sender, RoutedEventArgs e)
        {
            ShowStatus((sender as Button)?.Tag as string ?? "Queue track");
        }

        private void ExpandQueueButton_Click(object sender, RoutedEventArgs e) => ShowDestination(Destination.Queue);

        private void ExpandLyricsButton_Click(object sender, RoutedEventArgs e) => ShowDestination(Destination.Lyrics);

        private void SearchWebButton_Click(object sender, RoutedEventArgs e) => ToggleRightPanel(RightPanel.Browser);

        private void OpenBrowserButton_Click(object sender, RoutedEventArgs e)
        {
            ShowStatus("Browser options: expand here or hand off to the system browser");
        }

        private void KaraokeButton_Click(object sender, RoutedEventArgs e) => ShowDestination(Destination.Karaoke);

        private void ShowDestination(Destination destination)
        {
            CloseTransient();
            CloseRightPanel(false);
            _destination = destination;
            MainChrome.Visibility = Visibility.Collapsed;
            DestinationLayer.Visibility = Visibility.Visible;
            ExpandedQueueView.Visibility = destination == Destination.Queue ? Visibility.Visible : Visibility.Collapsed;
            LyricsFocusView.Visibility = destination == Destination.Lyrics ? Visibility.Visible : Visibility.Collapsed;
            KaraokeView.Visibility = destination == Destination.Karaoke ? Visibility.Visible : Visibility.Collapsed;
            DestinationTitleText.Text = destination == Destination.Queue ? "QUEUE" : destination == Destination.Lyrics ? "LYRICS FOCUS" : "KARAOKE";
            DestinationTransport.Visibility = destination == Destination.Queue ? Visibility.Visible : Visibility.Visible;

            if (destination == Destination.Queue)
            {
                ExpandedQueueRow1.Focus(FocusState.Programmatic);
            }
            else
            {
                DestinationPlayButton.Focus(FocusState.Programmatic);
            }
        }

        private void DestinationBackButton_Click(object sender, RoutedEventArgs e) => CloseDestination();

        private void CloseDestination()
        {
            Destination previous = _destination;
            _destination = Destination.None;
            DestinationLayer.Visibility = Visibility.Collapsed;
            MainChrome.Visibility = Visibility.Visible;
            if (previous == Destination.Queue)
            {
                QueueButton.Focus(FocusState.Programmatic);
            }
            else if (previous == Destination.Lyrics)
            {
                LyricsButton.Focus(FocusState.Programmatic);
            }
            else
            {
                KaraokeButton.Focus(FocusState.Programmatic);
            }
        }

        private void ExpandedQueueRow_Click(object sender, RoutedEventArgs e)
        {
            ShowStatus("Menu exposes Play now, Play next, reorder, remove, and save queue");
        }

        private void VolumeButton_Click(object sender, RoutedEventArgs e)
        {
            if (VolumePanel.Visibility == Visibility.Visible)
            {
                CloseTransient();
                return;
            }
            ShowTransient(VolumePanel);
            VolumeSlider.Focus(FocusState.Programmatic);
        }

        private void VolumeSlider_ValueChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (VolumeValueText != null)
            {
                VolumeValueText.Text = Math.Round(e.NewValue) + "%";
            }
        }

        private void FineSeekButton_Click(object sender, RoutedEventArgs e)
        {
            if (FineSeekPanel.Visibility == Visibility.Visible)
            {
                CloseTransient();
                return;
            }
            ShowTransient(FineSeekPanel);
            FineSeekSlider.Focus(FocusState.Programmatic);
        }

        private void AddButton_Click(object sender, RoutedEventArgs e)
        {
            if (AddPlaylistPanel.Visibility == Visibility.Visible)
            {
                CloseTransient();
                return;
            }
            ShowTransient(AddPlaylistPanel);
            QuickAddButton.Focus(FocusState.Programmatic);
        }

        private void QuickAddButton_Click(object sender, RoutedEventArgs e)
        {
            CloseTransient();
            AddButton.Focus(FocusState.Programmatic);
            ShowStatus("Added to quick playlist: Living Room Rotation");
        }

        private void ChoosePlaylistButton_Click(object sender, RoutedEventArgs e)
        {
            CloseTransient();
            AddButton.Focus(FocusState.Programmatic);
            ShowStatus("Standard playlist picker would open here");
        }

        private void ShowTransient(FrameworkElement panel)
        {
            CloseTransient();
            TransientScrim.Visibility = Visibility.Visible;
            panel.Visibility = Visibility.Visible;
        }

        private void CloseTransient()
        {
            TransientScrim.Visibility = Visibility.Collapsed;
            VolumePanel.Visibility = Visibility.Collapsed;
            FineSeekPanel.Visibility = Visibility.Collapsed;
            AddPlaylistPanel.Visibility = Visibility.Collapsed;
        }

        private void RepeatButton_Click(object sender, RoutedEventArgs e)
        {
            _repeatMode = (_repeatMode + 1) % 3;
            RepeatButton.Content = _repeatMode == 2 ? "1" : "\uE8EE";
            RepeatButton.Tag = _repeatMode == 0 ? "Repeat: off" : _repeatMode == 1 ? "Repeat: all" : "Repeat: one";
            SetSelected(RepeatButton, _repeatMode != 0);
            ShowStatus(RepeatButton.Tag.ToString());
        }

        private void ShuffleButton_Click(object sender, RoutedEventArgs e)
        {
            _shuffle = !_shuffle;
            SetSelected(ShuffleButton, _shuffle);
            ShuffleButton.Tag = "Shuffle: " + (_shuffle ? "on" : "off");
            ShowStatus(ShuffleButton.Tag.ToString());
        }

        private void LikeButton_Click(object sender, RoutedEventArgs e)
        {
            _liked = !_liked;
            LikeButton.Content = _liked ? "\u2665" : "\u2661";
            LikeButton.Tag = "Like track: " + (_liked ? "on" : "off");
            SetSelected(LikeButton, _liked);
            ShowStatus(_liked ? "Track liked" : "Like removed");
        }

        private void BackButton_Click(object sender, RoutedEventArgs e) => HandleBack();

        private void HandleBack()
        {
            if (VisualizerConfigLayer.Visibility == Visibility.Visible)
            {
                CloseVisualizerConfig();
                return;
            }
            if (VolumePanel.Visibility == Visibility.Visible || FineSeekPanel.Visibility == Visibility.Visible || AddPlaylistPanel.Visibility == Visibility.Visible)
            {
                CloseTransient();
                return;
            }
            if (_rightPanel != RightPanel.None)
            {
                CloseRightPanel(true);
                return;
            }
            if (_destination != Destination.None)
            {
                CloseDestination();
                return;
            }
            if (FullScreenLayer.Visibility == Visibility.Visible)
            {
                CloseFullScreen();
                return;
            }
            ShowStatus("Back would return to the previous app page");
        }

        private void ActionButton_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag != null)
            {
                FocusLabelText.Text = button.Tag.ToString();
            }
        }

        private void ShowStatus(string text)
        {
            FocusLabelText.Text = text;
        }

        private static void SetSelected(Button button, bool selected)
        {
            button.Background = selected
                ? new SolidColorBrush(Color.FromArgb(150, 95, 185, 129))
                : new SolidColorBrush(Colors.Transparent);
        }

        private sealed class TrackSample
        {
            public TrackSample(string title, string artist, string album, double durationSeconds)
            {
                Title = title;
                Artist = artist;
                Album = album;
                DurationSeconds = durationSeconds;
            }

            public string Title { get; }
            public string Artist { get; }
            public string Album { get; }
            public double DurationSeconds { get; }
        }

        private sealed class SceneChoice : INotifyPropertyChanged
        {
            private bool _isFavorite;
            private bool _isDisabled;
            private bool _isCurrent;

            public SceneChoice(string displayName, Color primaryColor, Color secondaryColor, bool isFavorite)
            {
                DisplayName = displayName;
                PrimaryColor = primaryColor;
                SecondaryColor = secondaryColor;
                _isFavorite = isFavorite;
                SwatchBrush = CreateSceneBrush(primaryColor, secondaryColor);
            }

            public string DisplayName { get; }
            public Color PrimaryColor { get; }
            public Color SecondaryColor { get; }
            public Brush SwatchBrush { get; }

            public bool IsFavorite
            {
                get => _isFavorite;
                set
                {
                    if (_isFavorite == value) return;
                    _isFavorite = value;
                    RaiseDerivedProperties();
                }
            }

            public bool IsDisabled
            {
                get => _isDisabled;
                set
                {
                    if (_isDisabled == value) return;
                    _isDisabled = value;
                    RaiseDerivedProperties();
                }
            }

            public bool IsCurrent
            {
                get => _isCurrent;
                set
                {
                    if (_isCurrent == value) return;
                    _isCurrent = value;
                    RaiseDerivedProperties();
                }
            }

            public string StateText => IsDisabled ? "Disabled" : IsFavorite ? "Favorite" : "Available";
            public string MarkerText => IsCurrent ? "NOW PLAYING" : IsDisabled ? "excluded from automation" : "";
            public double RowOpacity => IsDisabled ? 0.46 : 1;

            public event PropertyChangedEventHandler? PropertyChanged;

            private void RaiseDerivedProperties()
            {
                OnPropertyChanged(nameof(IsFavorite));
                OnPropertyChanged(nameof(IsDisabled));
                OnPropertyChanged(nameof(IsCurrent));
                OnPropertyChanged(nameof(StateText));
                OnPropertyChanged(nameof(MarkerText));
                OnPropertyChanged(nameof(RowOpacity));
            }

            private void OnPropertyChanged([CallerMemberName] string? name = null) =>
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        private enum RightPanel
        {
            None,
            Queue,
            Lyrics,
            Browser
        }

        private enum Destination
        {
            None,
            Queue,
            Lyrics,
            Karaoke
        }

        private enum VisualizerMode
        {
            Dynamic,
            Timed,
            Off
        }
    }

    internal static class ReadOnlyListExtensions
    {
        public static int IndexOf<T>(this IReadOnlyList<T> values, T value)
        {
            for (int i = 0; i < values.Count; i++)
            {
                if (EqualityComparer<T>.Default.Equals(values[i], value))
                {
                    return i;
                }
            }
            return -1;
        }
    }
}
