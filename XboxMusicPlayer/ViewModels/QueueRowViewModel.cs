using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Lanternfish.Core.Models;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// One row of Now Playing's queue panel (design/ui-plan-nowplaying-queue.html, 2026-08-05).
    /// Wraps a live Track plus two independent, genuinely reactive flags - IsNowPlaying and
    /// IsFocused persist/move separately (see the mockup's own callout on this): the former
    /// tracks PlaybackEngine.CurrentIndex and can jump to a different row than the one the
    /// gamepad is currently on, the latter follows XAML's own focus system. ObservableObject
    /// here (not a plain class) is what lets NowPlayingPage flip these in place on the existing
    /// rows when the current track advances, rather than rebuilding the ObservableCollection -
    /// the same Clear()-drops-focus concern CLAUDE.md's bound-collection convention calls out
    /// elsewhere applies just as much to a live-updating queue as it does to the library grid.
    /// </summary>
    public sealed partial class QueueRowViewModel : ObservableObject
    {
        public Track Track { get; }

        [ObservableProperty]
        private bool isNowPlaying;

        [ObservableProperty]
        private bool isPast;

        public QueueRowViewModel(Track track) => Track = track;

        public string TitleText => Track.Title;
        public string ArtistText => Track.Artist;
        public string DurationText => Track.Duration > TimeSpan.Zero
            ? $"{(int)Track.Duration.TotalMinutes}:{Track.Duration.Seconds:D2}"
            : string.Empty;
    }
}
