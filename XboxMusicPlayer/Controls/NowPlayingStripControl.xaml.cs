using System;
using Windows.Media.Playback;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Lanternfish.Controls
{
    /// <summary>See this control's own XAML header - PHILOSOPHY.md §7's mini-player, extracted from BrowsePage so every browsing screen can host it.</summary>
    public sealed partial class NowPlayingStripControl : UserControl
    {
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

        public NowPlayingStripControl()
        {
            this.InitializeComponent();
            _timer.Tick += (_, __) => Refresh();
            this.Loaded += (_, __) =>
            {
                Refresh(); // don't wait 500ms for the first paint on a fresh page navigation
                _timer.Start();
            };
            this.Unloaded += (_, __) => _timer.Stop();
        }

        private void Refresh()
        {
            var player = ((App)Application.Current).PlaybackEngine.NativePlayer;
            var item = (player.Source as MediaPlaybackList)?.CurrentItem;
            if (item == null)
            {
                // Phase I: the panel's height is fixed so the hint bar below never moves, so
                // "nothing playing" is a DIMMED placeholder occupying the same row rather than
                // a collapsed one. 0.45 per the spec's second card state.
                Root.Opacity = 0.45;
                TitleText.Text = "Nothing playing";
                SubtitleText.Text = "Pick an album to get started";
                TimeText.Text = string.Empty;
                return;
            }

            Root.Opacity = 1.0;
            var music = item.GetDisplayProperties().MusicProperties;
            TitleText.Text = string.IsNullOrEmpty(music.Title) ? "(unknown title)" : music.Title;
            SubtitleText.Text = string.IsNullOrEmpty(music.Artist)
                ? music.AlbumTitle
                : string.IsNullOrEmpty(music.AlbumTitle) ? music.Artist : $"{music.Artist} — {music.AlbumTitle}";

            var session = player.PlaybackSession;
            TimeText.Text = $"{Format(session.Position)} / {Format(session.NaturalDuration)}";
        }

        private static string Format(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:D2}";
    }
}
