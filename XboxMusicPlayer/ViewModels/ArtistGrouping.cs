using System;
using System.Collections.Generic;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase C's album-list-to-ArtistSummary grouping, extracted from
    /// LibraryViewModel.RebuildArtists in Phase G so Home's "Recently played artists" shelf
    /// resolves an artist key to exactly the same ArtistSummary the Browse grid and ArtistPage
    /// would produce - identical album set, identical ordering, identical source union.
    ///
    /// A second hand-rolled copy is specifically what must not happen here: the grouping key is
    /// AlbumKey.ForArtist, which is the same normalized exact-match policy AlbumMerger uses for
    /// albums, and a history row's ContainerKey is written using that same function. Two
    /// implementations that drift by one normalization step would make history rows silently
    /// stop resolving - a bug that looks like "the shelf randomly shows some artists as
    /// unavailable" and points nowhere near its cause.
    /// </summary>
    internal static class ArtistGrouping
    {
        /// <summary>
        /// One O(n) pass over the merged album list, keyed by AlbumKey.ForArtist. The display
        /// name is the first un-normalized Artist string encountered, so casing and punctuation
        /// look natural rather than normalized.
        /// </summary>
        public static Dictionary<string, ArtistSummary> BuildAll(IEnumerable<Album> albums, Func<string, bool>? include = null)
        {
            // Normalize each distinct spelling once. Remember excluded keys too, so an
            // alias cannot change the first display name or drop albums from a match.
            // Both maps are local to this pass and retain no catalog across suspension.
            var byName = new Dictionary<string, List<Album>?>(StringComparer.Ordinal);
            var byKey = new Dictionary<string, List<Album>?>(StringComparer.Ordinal);
            foreach (var album in albums)
            {
                var name = album.Artist ?? string.Empty;
                if (!byName.TryGetValue(name, out var list))
                {
                    var key = AlbumKey.ForArtist(name);
                    if (!byKey.TryGetValue(key, out list))
                    {
                        list = include == null || include(DisplayName(album)) ? new List<Album>() : null;
                        byKey.Add(key, list);
                    }
                    byName.Add(name, list);
                }
                list?.Add(album);
            }

            var result = new Dictionary<string, ArtistSummary>(include == null ? byKey.Count : 0, StringComparer.Ordinal);
            foreach (var pair in byKey)
            {
                if (pair.Value == null) continue;
                var sourceIds = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var album in pair.Value)
                {
                    // Sources is always populated by MusicLibrary.BuildMerged (Track.cs's own
                    // header) - the SourceId fallback only guards a per-source Album that
                    // reached here before any merge pass has run.
                    if (album.Sources.Count == 0)
                    {
                        if (seen.Add(album.SourceId)) sourceIds.Add(album.SourceId);
                    }
                    else
                    {
                        for (int i = 0; i < album.Sources.Count; i++)
                        {
                            var source = album.Sources[i];
                            if (seen.Add(source)) sourceIds.Add(source);
                        }
                    }
                }
                result[pair.Key] = new ArtistSummary(pair.Key, DisplayName(pair.Value[0]), pair.Value, sourceIds);
            }

            return result;
        }

        private static string DisplayName(Album album)
            => string.IsNullOrWhiteSpace(album.Artist) ? "(Unknown Artist)" : album.Artist;
    }
}
