using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase D - turns stored personal-library entries (playlist rows, likes) back into
    /// playable PlaybackEngine queue entries.
    ///
    /// This is the payoff of Decision 2's "store identity and fallback candidates, never a
    /// stream URL," and it works because all three IMusicSource implementations resolve a
    /// stream from the track's ID alone - verified by reading SubsonicSource /
    /// MediaBrowserSourceBase / LocalFileSource's ResolveStreamUriAsync, each of which uses
    /// only StripSourcePrefix(track.Id). So a Track SYNTHESIZED from a saved TrackReference
    /// plus the entry's display snapshot is fully playable; nothing needs the original Track
    /// object, and a playlist therefore survives a library re-crawl, an app restart, and a
    /// source going away, exactly as designed.
    ///
    /// ⚠ If a future IMusicSource ever needs more than Id to resolve a stream, this is the
    /// file that breaks, and it will break as "playlists silently won't play from that
    /// source" rather than as a compile error. The fix then is to widen TrackReference (and
    /// bump PersonalLibrarySerializer's schema version), not to start persisting resolved
    /// URIs - those carry per-session credentials and are the thing Decision 2 exists to keep
    /// out of the file.
    ///
    /// UNAVAILABLE ENTRIES: candidates whose source isn't registered right now are still
    /// included in the queue entry, not filtered out. PlaybackEngine.TryBuildItemAsync throws
    /// per-candidate and lets TrackFailoverResolver move to the next one, so including them
    /// costs one cheap dictionary miss and keeps the ranked order intact. An entry where
    /// EVERY candidate fails is skipped by PlaybackEngine with a reported error - it is never
    /// silently dropped from the LIST the user is looking at (that's the view's job, and the
    /// row stays visible per Decision 2).
    /// </summary>
    // Public, unlike AlbumTileReconciler next door: PersonalTrackRowViewModel is public (XAML
    // binds to it) and exposes ToResolverEntry, so the Entry type it returns has to be at
    // least as accessible.
    public static class PersonalTrackResolver
    {
        /// <summary>
        /// One personal entry's worth of what this resolver needs, so playlist entries and
        /// likes (which have no common base type in the portable model - LikeEntry
        /// deliberately has no EntryId, see its header) can share one code path.
        /// </summary>
        public readonly struct Entry
        {
            public Entry(IReadOnlyList<TrackReference> candidates, string title, string artist, string album, TimeSpan duration)
            {
                Candidates = candidates;
                Title = title;
                Artist = artist;
                Album = album;
                Duration = duration;
            }

            public IReadOnlyList<TrackReference> Candidates { get; }
            public string Title { get; }
            public string Artist { get; }
            public string Album { get; }
            public TimeSpan Duration { get; }

            public static Entry From(PlaylistEntry entry) => new(entry.Candidates, entry.Title, entry.Artist, entry.Album, entry.Duration);

            // LikeEntry carries no duration (the portable model deliberately doesn't store
            // one for likes) - zero here only affects the pre-playback display snapshot, not
            // playback itself, since MediaPlayer reads the real duration off the stream.
            public static Entry From(LikeEntry entry) => new(entry.Candidates, entry.Title, entry.Artist, entry.Album, TimeSpan.Zero);
        }

        // --- the other direction: a live merged track -> storable identity ---

        /// <summary>
        /// Ranked candidate identities for a live track, preserving TrackMergeResult's own
        /// best-first order so a stored entry fails over in the same preference order the
        /// library would have chosen today. This is the ONLY place a live Track becomes
        /// persistable identity, so it's also the only place that has to be careful not to
        /// carry a resolved StreamUri along with it (Decision 2) - TrackReference has no
        /// field for one, which is the design making that mistake impossible rather than
        /// merely discouraged.
        /// </summary>
        public static IReadOnlyList<TrackReference> ToReferences(TrackMergeResult track)
        {
            var references = new List<TrackReference>(track.Candidates.Count);
            foreach (var candidate in track.Candidates)
            {
                references.Add(new TrackReference { SourceId = candidate.SourceId, TrackId = candidate.Id });
            }
            return references;
        }

        public static PlaylistEntry ToPlaylistEntry(TrackMergeResult track)
            => PersonalLibraryService.BuildEntry(
                ToReferences(track),
                track.Primary.Title,
                track.Primary.Artist,
                track.Primary.Album,
                track.Primary.Duration);

        public static PlaylistEntry ToPlaylistEntry(Entry entry)
            => PersonalLibraryService.BuildEntry(entry.Candidates, entry.Title, entry.Artist, entry.Album, entry.Duration);

        public static LikeEntry ToLikeEntry(TrackMergeResult track) => new LikeEntry
        {
            Candidates = ToReferences(track),
            Title = track.Primary.Title,
            Artist = track.Primary.Artist,
            Album = track.Primary.Album,
            AddedAtUtc = DateTimeOffset.UtcNow,
        };

        public static LikeEntry ToLikeEntry(Entry entry) => new LikeEntry
        {
            Candidates = entry.Candidates,
            Title = entry.Title,
            Artist = entry.Artist,
            Album = entry.Album,
            AddedAtUtc = DateTimeOffset.UtcNow,
        };

        public static async Task<IReadOnlyList<TrackMergeResult>> ToQueueAsync(MusicLibrary library, IReadOnlyList<Entry> entries)
        {
            var queue = new List<TrackMergeResult>(entries.Count);

            foreach (var entry in entries)
            {
                if (entry.Candidates.Count == 0) continue; // unusable row - the serializer already drops these on load, this is belt-and-braces

                var candidates = new List<Track>(entry.Candidates.Count);
                foreach (var reference in entry.Candidates)
                {
                    candidates.Add(await BuildTrackAsync(library, reference, entry));
                }

                queue.Add(new TrackMergeResult { Primary = candidates[0], Candidates = candidates });
            }

            return queue;
        }

        private static async Task<Track> BuildTrackAsync(MusicLibrary library, TrackReference reference, Entry entry)
        {
            var track = new Track
            {
                Id = reference.TrackId,
                SourceId = reference.SourceId,
                Title = entry.Title,
                Artist = entry.Artist,
                Album = entry.Album,
                Duration = entry.Duration,
            };

            // Art is best-effort and resolved here rather than left null, because ArtUri is
            // what both the in-app Now Playing art (ArtCache.GetAsync's stable
            // (sourceId, itemId) key) and the SMTC/lock-screen thumbnail hang off - a
            // playlist that plays with no art anywhere would look broken next to the same
            // track played from its album page. All three sources compute this synchronously
            // from the track id (Task.FromResult), so this adds no real latency; a source
            // that isn't registered right now just yields null, same as any other unavailable
            // candidate, and the monogram placeholder covers it.
            var source = library.TryGetSource(reference.SourceId);
            if (source != null)
            {
                try
                {
                    track.ArtUri = await source.ResolveArtUriAsync(track, Core.ArtCache.NowPlayingDecodeCap);
                }
                catch
                {
                    // No art for this candidate - never a reason to make the track unplayable.
                }
            }

            return track;
        }
    }
}
