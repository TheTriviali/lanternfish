using System;
using System.Collections.Generic;
using System.Linq;
using Lanternfish.Core.Models;

namespace Lanternfish.Core.Library
{
    /// <summary>
    /// One merge group's outcome: every candidate for the same real-world album, ranked
    /// best-first (Candidates[0] == Primary). MusicLibrary displays Primary; a later item
    /// (13, see CHANGELOG.md - "Album gains Sources[]") is what actually threads this
    /// provenance into the bound Album model and the UI's "3 sources" affordance. Kept as
    /// its own type now, rather than waiting for that model change, so the ranking work
    /// done here isn't thrown away and redone: item 13 becomes "copy Candidates' SourceIds
    /// into the new field," not "figure out how to recover which sources contributed."
    /// </summary>
    public sealed class AlbumMergeResult
    {
        public Album Primary { get; init; } = null!;

        /// <summary>All copies of this album, ranked best-first per PHILOSOPHY.md §4.4. Always contains at least Primary.</summary>
        public IReadOnlyList<Album> Candidates { get; init; } = Array.Empty<Album>();

        public bool HasMultipleSources => Candidates.Count > 1;
    }

    /// <summary>
    /// The quality signal AlbumMerger's ranking compares, extracted uniformly from either a
    /// Track or an Album so the SAME comparer (CompareQuality) serves both today's
    /// album-level merge and item 8's future track-level merge without duplicating the
    /// ranking rules in two places.
    ///
    /// Bitrate (PHILOSOPHY.md §4.5's System.Audio.EncodingBitrate -> "bitrate", a THIRD thing
    /// distinct from BitDepth/SampleRate) is populated as of item 6 - LocalFileSource is the
    /// only producer today, same as the other three quality hints; Subsonic/Jellyfin/Emby's
    /// album-list endpoints still don't carry it, for the same reason they don't carry the
    /// others (see Album's own header comment).
    /// </summary>
    public readonly struct QualityProfile
    {
        public AudioFormat? Format { get; init; }
        public int? BitDepth { get; init; }
        public int? SampleRate { get; init; }
        public int? Bitrate { get; init; }
        public long? SizeBytes { get; init; }

        public static QualityProfile FromTrack(Track t) => new QualityProfile
        {
            Format = t.Format,
            BitDepth = t.BitDepth,
            SampleRate = t.SampleRate,
            Bitrate = t.Bitrate,
            SizeBytes = t.SizeBytes,
        };

        public static QualityProfile FromAlbum(Album a) => new QualityProfile
        {
            Format = a.Format,
            BitDepth = a.BitDepth,
            SampleRate = a.SampleRate,
            Bitrate = a.Bitrate,
            SizeBytes = a.SizeBytes,
        };
    }

    /// <summary>
    /// PHILOSOPHY.md §4: edition consolidation with failover, not duplicate deletion - the
    /// same album on three servers is redundancy, and the point is to show one tile, rank
    /// the best copy to the front, and let playback fail over to another candidate if the
    /// chosen one goes down (the failover mechanism itself is PlaybackEngine's job; this
    /// class only produces the ranked list it fails over THROUGH).
    ///
    /// ⚠ THE ONE DETAIL THAT DECIDES WHICH DIRECTION THIS FEATURE POINTS (§4.4/§4.5):
    /// CompareQuality SKIPS a rule when either side is null - it does not treat null as
    /// "loses". As of item 6, local files populate all five quality hints; Subsonic/
    /// Jellyfin/Emby's album-LIST endpoints still supply none of them (see Album's own
    /// header comment for why that's not a bug - it's a genuinely different cost/benefit
    /// than local, not an oversight). Under a "known beats unknown" reading, EVERY local
    /// file would still lose to EVERY remote file whenever the remote side is later
    /// upgraded to report SOME field local doesn't - the exact inversion of §2's locked
    /// local-first default - and it would look entirely plausible in testing, because you'd
    /// still get a merged, deduplicated grid. Skip-on-unknown is what makes "local wins
    /// whenever quality is equal or unmeasurable" (§4.4) actually true regardless of which
    /// side of a comparison happens to know more.
    /// </summary>
    public static class AlbumMerger
    {
        /// <summary>
        /// Groups candidates by AlbumKey.ForAlbum and ranks each group. Candidates from
        /// every source are pooled together regardless of origin - a same-source duplicate
        /// (a library cataloged twice on one server) collapses exactly like a cross-source
        /// one, since nothing in PHILOSOPHY.md distinguishes the two cases and treating them
        /// alike is simpler than inventing an exception nobody asked for.
        ///
        /// sourcePriorityOrder is rule 4's total-order tiebreak (§4.4) - most-preferred
        /// source first. A SourceId absent from the list sorts after every listed one
        /// (treated as lowest priority, not an error), so a newly-added source doesn't need
        /// the list updated before it can be ranked at all.
        ///
        /// isReachable is rule 0, the reachability gate (§4.4/§4.6) - defaults to "everything
        /// reachable" since the actual volume/server-liveness probe is item 7, not built yet.
        /// If EVERY candidate in a group is unreachable, all of them are kept anyway rather
        /// than dropping the album from the grid entirely - browsing must not depend on the
        /// network (§1), and a tile the user can see (even if it fails to play until
        /// reconnected) is more honest than one that silently vanished.
        /// </summary>
        public static IReadOnlyList<AlbumMergeResult> MergeAlbums(
            IEnumerable<Album> candidates,
            IReadOnlyList<string> sourcePriorityOrder,
            Func<Album, bool>? isReachable = null,
            bool preferLocal = false,
            Func<Album, bool>? isLocal = null)
        {
            isReachable ??= static _ => true;
            isLocal ??= static _ => false;
            var priorityIndex = BuildPriorityIndex(sourcePriorityOrder);

            var groups = new Dictionary<string, List<Album>>(StringComparer.Ordinal);
            foreach (var album in candidates)
            {
                if (string.IsNullOrEmpty(album.Id)) continue; // can't be a merge target or a display row without an identity
                var key = AlbumKey.ForAlbum(album.Artist, album.Title);
                if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<Album>();
                list.Add(album);
            }

            var results = new List<AlbumMergeResult>(groups.Count);
            foreach (var group in groups.Values)
            {
                var reachable = group.Where(isReachable).ToList();
                var ranked = reachable.Count > 0 ? reachable : group; // all-unreachable: see summary above
                ranked.Sort((a, b) => CompareAlbumsBestFirst(a, b, priorityIndex, preferLocal, isLocal));

                results.Add(new AlbumMergeResult { Primary = ranked[0], Candidates = ranked });
            }
            return results;
        }

        /// <summary>
        /// Whether two TRACKS are the same real-world track - title match plus the ±3s
        /// duration guard (§4.1's trackKey / §4.3). NOT called from anywhere yet: track-
        /// level merging only happens lazily inside an opened album (§4.7), which is item
        /// 8's (TrackListCache) job, not this one's. Exposed now so that item doesn't have
        /// to reinvent the duration guard - the one rule PHILOSOPHY.md calls "the
        /// false-positive killer" is exactly the kind of thing that should have ONE
        /// implementation, not a second one written under deadline later.
        ///
        /// Callers are expected to only compare tracks already known to belong to the same
        /// matched album (i.e. call this within an AlbumMergeResult's candidates) - this
        /// does not itself check artist/album, only track title and duration.
        /// </summary>
        public static bool TracksMatch(Track a, Track b)
        {
            if (AlbumKey.NormalizeTrackTitle(a.Title) != AlbumKey.NormalizeTrackTitle(b.Title)) return false;
            return WithinDurationGuard(a.Duration, b.Duration);
        }

        /// <summary>
        /// §4.3: two tracks merge only if their durations are within ±3 seconds, OR one
        /// reports zero/unknown (Duration defaults to TimeSpan.Zero when a source doesn't
        /// supply it - see Track.cs - so zero IS "unknown" here, not "a zero-length track").
        /// This one cheap check is what stops a live version merging with the studio
        /// version, a radio edit with the album version, a 7" with the 12" mix, while still
        /// tolerating ordinary encoder-padding drift between two rips of the same master.
        /// </summary>
        private static bool WithinDurationGuard(TimeSpan a, TimeSpan b)
        {
            if (a <= TimeSpan.Zero || b <= TimeSpan.Zero) return true; // unknown on either side - guard can't fire, so it doesn't block the merge
            var diff = a > b ? a - b : b - a;
            return diff <= TimeSpan.FromSeconds(3);
        }

        // --- ranking ---

        private static int CompareAlbumsBestFirst(Album a, Album b, IReadOnlyDictionary<string, int> priorityIndex, bool preferLocal, Func<Album, bool> isLocal)
        {
            if (preferLocal && isLocal(a) != isLocal(b)) return isLocal(a) ? -1 : 1;
            int quality = CompareQuality(QualityProfile.FromAlbum(a), QualityProfile.FromAlbum(b));
            if (quality != 0) return -quality; // higher quality sorts first -> negate for ascending OrderBy

            int pa = priorityIndex.TryGetValue(a.SourceId, out var ia) ? ia : int.MaxValue;
            int pb = priorityIndex.TryGetValue(b.SourceId, out var ib) ? ib : int.MaxValue;
            if (pa != pb) return pa.CompareTo(pb); // lower index = higher priority = sorts first

            // Total-order safety net so OrderBy's underlying sort never has to guess - only
            // reachable in practice for two candidates from the same (or two equally
            // unlisted) sources, which quality/priority alone can't otherwise separate.
            return string.CompareOrdinal(a.Id, b.Id);
        }

        /// <summary>
        /// Rule 4's total-order lookup table (§4.4) - internal rather than private as of item 8
        /// (TrackListCache), which reuses this exact tiebreak for track-level candidate ranking
        /// within an opened album instead of re-deriving "index in the priority list, missing =
        /// lowest priority" a second time.
        /// </summary>
        internal static Dictionary<string, int> BuildPriorityIndex(IReadOnlyList<string> order)
        {
            var index = new Dictionary<string, int>(order.Count, StringComparer.Ordinal);
            for (int i = 0; i < order.Count; i++)
            {
                if (!index.ContainsKey(order[i])) index[order[i]] = i; // first occurrence wins if a caller passes a dupe
            }
            return index;
        }

        /// <summary>
        /// Rules 1-3 of §4.4, in order, each SKIPPING (not losing) when either side is null
        /// - see this class's header for why that direction is the one that matters. Returns
        /// &gt;0 if x is the better copy, &lt;0 if y is, 0 if every rule was tied or
        /// unmeasurable (the caller's rule-4 source-priority tiebreak decides from there).
        /// </summary>
        public static int CompareQuality(QualityProfile x, QualityProfile y)
        {
            int byLossless = CompareNullable(IsLosslessOrNull(x), IsLosslessOrNull(y));
            if (byLossless != 0) return byLossless;

            int byBitDepth = CompareNullable(x.BitDepth, y.BitDepth);
            if (byBitDepth != 0) return byBitDepth;

            int bySampleRate = CompareNullable(x.SampleRate, y.SampleRate);
            if (bySampleRate != 0) return bySampleRate;

            int byBitrate = CompareNullable(x.Bitrate, y.Bitrate);
            if (byBitrate != 0) return byBitrate;

            return CompareNullable(x.SizeBytes, y.SizeBytes); // §4.4 rule 3's explicit fallback proxy within a format
        }

        // Format.Unknown is itself a case of "we don't know", not a known-lossy fact - a
        // server that fails to report a container shouldn't be ranked as if it had reported
        // a lossy one.
        private static bool? IsLosslessOrNull(QualityProfile p) => p.Format switch
        {
            null => null,
            AudioFormat.Unknown => null,
            AudioFormat.Flac or AudioFormat.Alac or AudioFormat.Wav => true,
            _ => false,
        };

        // The single line that, gotten backwards (i.e. "null loses" instead of "null
        // skips"), silently inverts the local-first default - see this class's header.
        private static int CompareNullable<T>(T? x, T? y) where T : struct, IComparable<T>
            => x.HasValue && y.HasValue ? x.Value.CompareTo(y.Value) : 0;
    }
}
