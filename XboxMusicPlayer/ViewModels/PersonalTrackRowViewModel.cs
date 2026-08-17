using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Lanternfish.Core.Library;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase D - one row in a personal-library list: a Liked Songs row or a playlist-detail
    /// row. One view-model for both because the two render identically (design doc §04/§05
    /// use the same <c>.songrow</c> template for each) and differ only in what their leading
    /// column shows - a heart for likes, a position number in a playlist.
    ///
    /// Deliberately NOT reusing TrackRowViewModel (AlbumViewModel.cs): that one wraps a live
    /// Track fetched from a source right now. A personal row is the opposite case by design -
    /// it's a stored display snapshot plus a candidate list, and it must render correctly
    /// when every one of those candidates' sources is offline or gone (Decision 2's
    /// "an unavailable entry stays visible"). Forcing them into one type would mean giving
    /// TrackRowViewModel a null-Track mode, which is how "unavailable" quietly becomes
    /// "crashes or disappears."
    /// </summary>
    public sealed partial class PersonalTrackRowViewModel : ObservableObject
    {
        /// <summary>The playlist row's PlaylistEntry.EntryId. Empty for a Liked Songs row - a like has no EntryId by design (see LikeEntry's header); its identity is Candidates[0].</summary>
        public string EntryId { get; }

        public IReadOnlyList<TrackReference> Candidates { get; }
        public string Title { get; }
        public string Artist { get; }
        public string Album { get; }
        public string DurationText { get; }

        /// <summary>
        /// The raw value behind <see cref="DurationText"/>. Kept because Track Info shows facts it
        /// is *given* and omits everything else - handing it TimeSpan.Zero from a playlist row
        /// would hide a duration the same row is displaying two columns to the left. Zero on a
        /// Liked Songs row is honest: a stored like genuinely has no duration.
        /// </summary>
        public TimeSpan Duration { get; }

        /// <summary>
        /// True when not one of this row's candidate sources is currently registered, i.e.
        /// nothing could play it right now. Observable because it genuinely changes under the
        /// user: a server finishing its silent reconnect, or being removed in Settings, flips
        /// rows between states while the list is on screen.
        /// </summary>
        [ObservableProperty]
        private bool isUnavailable;

        /// <summary>Leading column: a heart on Liked Songs, the 1-based position on a playlist. Observable because a playlist reorder or removal renumbers every row below it.</summary>
        [ObservableProperty]
        private string leadingText = string.Empty;

        private PersonalTrackRowViewModel(string entryId, IReadOnlyList<TrackReference> candidates, string title, string artist, string album, TimeSpan duration)
        {
            EntryId = entryId;
            Candidates = candidates;
            Title = string.IsNullOrEmpty(title) ? "Unknown title" : title;
            Artist = artist;
            Album = album;
            Duration = duration;
            // A stored like has no duration (LikeEntry doesn't persist one - see
            // PersonalTrackResolver.Entry.From) so it renders blank rather than a fake "0:00".
            DurationText = duration > TimeSpan.Zero ? $"{(int)duration.TotalMinutes}:{duration.Seconds:D2}" : string.Empty;
        }

        public static PersonalTrackRowViewModel ForLike(LikeEntry like)
            => new(string.Empty, like.Candidates, like.Title, like.Artist, like.Album, TimeSpan.Zero) { LeadingText = "♥" };

        public static PersonalTrackRowViewModel ForPlaylistEntry(PlaylistEntry entry, int position)
            => new(entry.EntryId, entry.Candidates, entry.Title, entry.Artist, entry.Album, entry.Duration) { LeadingText = position.ToString() };

        /// <summary>
        /// Availability is "is any candidate's source registered", not "is it online" -
        /// deliberately the weaker claim, because it's the only one that can be answered
        /// without a network round-trip per row. A registered-but-down server still shows as
        /// available and fails at play time into PlaybackEngine's mid-playback failover
        /// (Phase B), which is the correct place for that to be discovered.
        /// </summary>
        public void RefreshAvailability(MusicLibrary library)
        {
            foreach (var candidate in Candidates)
            {
                if (library.TryGetSource(candidate.SourceId) != null)
                {
                    IsUnavailable = false;
                    return;
                }
            }
            IsUnavailable = true;
        }

        public PersonalTrackResolver.Entry ToResolverEntry()
            => new(Candidates, Title, Artist, Album, TimeSpan.Zero);
    }
}
