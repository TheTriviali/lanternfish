using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Lanternfish.Core.Models;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase E1 - one row in Search's Songs section (design/ui-plan-search-e1.md §4).
    ///
    /// A THIRD track-row view-model, and the duplication is deliberate rather than lazy. The
    /// other two are wrong for this in opposite directions:
    ///  - PersonalTrackRowViewModel wraps a stored SNAPSHOT plus TrackReference candidates and
    ///    must render correctly with every source offline. Its own header says not to force a
    ///    live Track into it, because that means giving it a null-Track mode - which is how
    ///    "unavailable" quietly becomes "crashes or disappears".
    ///  - TrackRowViewModel (AlbumViewModel.cs) wraps a live Track but is album-scoped: it
    ///    exposes a track NUMBER and no artist/album columns, because on an album screen those
    ///    are the page header. A search result's whole point is that its album is unknown.
    ///
    /// This one wraps a live Track and exposes the artist and album, which is exactly what a
    /// search row needs and neither of the others provides.
    ///
    /// Property NAMES deliberately match PersonalTrackRowTemplate's bindings so that template is
    /// reused verbatim rather than a fourth near-identical row template being written. That
    /// works because the app binds with {Binding}, not x:Bind - late-bound by name, no shared
    /// base type needed (CLAUDE.md's binding convention, load-bearing here). R2 (2026-08-16)
    /// reuses this same row type a fourth time for All Songs, and that reuse is what makes this
    /// class observable now - see IsPlaying below.
    /// </summary>
    public sealed partial class SearchTrackRowViewModel : ObservableObject
    {
        public SearchTrackRowViewModel(Track track, SearchMatchTier tier)
        {
            Track = track;
            Tier = tier;
        }

        public Track Track { get; private set; }

        // All Songs reuses the row only for the same source and track id.
        internal void UpdateTrack(Track track)
        {
            var previous = Track;
            if (ReferenceEquals(previous, track)) return;
            Track = track;
            OnPropertyChanged(nameof(Track));
            if (previous.Title != track.Title) OnPropertyChanged(nameof(Title));
            if (previous.Artist != track.Artist) OnPropertyChanged(nameof(Artist));
            if (previous.Album != track.Album) OnPropertyChanged(nameof(Album));
            if (previous.Duration != track.Duration) OnPropertyChanged(nameof(DurationText));
        }

        /// <summary>
        /// R2 render feedback (2026-08-16, Noah: "no highlight or feedback for what song is
        /// playing"). Owned and updated by whichever view-model built this row (LibraryViewModel's
        /// Songs tab today) via a PlaybackEngine.CurrentTrackChanged subscription - this class has
        /// no engine reference of its own, on purpose, so a row built by a future caller (Search)
        /// that never sets this just renders as "not playing", not wrong.
        /// </summary>
        [ObservableProperty]
        private bool isPlaying;

        /// <summary>How well this row matched, kept so the section can order by SearchRanking.CompareItems without re-scoring.</summary>
        public SearchMatchTier Tier { get; }

        /// <summary>Total-order tiebreak for CompareItems - Track.Id is source-prefixed and unique.</summary>
        public string Identity => Track.Id;

        public string LeadingText => "♪"; // ♪ - a song row has no position or like state to show
        public string Title => string.IsNullOrEmpty(Track.Title) ? "Unknown title" : Track.Title;
        public string Artist => Track.Artist;
        public string Album => Track.Album;

        public string DurationText => Track.Duration > TimeSpan.Zero
            ? $"{(int)Track.Duration.TotalMinutes}:{Track.Duration.Seconds:D2}"
            : string.Empty;

        /// <summary>
        /// Always false: this row exists because a source answered a search a moment ago, so
        /// by construction its source is registered and reachable. Present only because the
        /// shared row template binds it - a genuine playback failure is discovered by
        /// PlaybackEngine's failover at play time, which is the correct place for it.
        /// </summary>
        public bool IsUnavailable => false;

        /// <summary>The single-track candidate list PlaybackEngine wants. One entry - a search result has no merged alternates; the merge only exists for albums in the crawled index.</summary>
        public IReadOnlyList<Track> AsCandidates() => new[] { Track };
    }
}
