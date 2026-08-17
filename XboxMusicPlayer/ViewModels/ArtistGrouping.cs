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
        public static Dictionary<string, ArtistSummary> BuildAll(IEnumerable<Album> albums)
        {
            var byKey = new Dictionary<string, List<Album>>(StringComparer.Ordinal);
            var displayNames = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var album in albums)
            {
                string key = AlbumKey.ForArtist(album.Artist);
                if (!byKey.TryGetValue(key, out var list))
                {
                    list = new List<Album>();
                    byKey[key] = list;
                    displayNames[key] = string.IsNullOrWhiteSpace(album.Artist) ? "(Unknown Artist)" : album.Artist;
                }
                list.Add(album);
            }

            var result = new Dictionary<string, ArtistSummary>(byKey.Count, StringComparer.Ordinal);
            foreach (var pair in byKey)
            {
                var sourceIds = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var album in pair.Value)
                {
                    // Sources is always populated by MusicLibrary.BuildMerged (Track.cs's own
                    // header) - the SourceId fallback only guards a per-source Album that
                    // reached here before any merge pass has run.
                    IReadOnlyList<string> albumSources = album.Sources.Count > 0
                        ? album.Sources
                        : new[] { album.SourceId };
                    foreach (var src in albumSources)
                    {
                        if (seen.Add(src)) sourceIds.Add(src);
                    }
                }
                result[pair.Key] = new ArtistSummary(pair.Key, displayNames[pair.Key], pair.Value, sourceIds);
            }

            return result;
        }
    }
}
