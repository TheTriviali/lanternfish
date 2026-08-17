using System;
using System.Linq;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;

namespace Lanternfish.ViewModels
{
    /// <summary>Best-effort destinations derived from the track metadata already in memory.</summary>
    public static class TrackNavigationTargets
    {
        public static Album? FindAlbum(MusicLibrary library, string title, string artist)
            => library.Albums.FirstOrDefault(album =>
                string.Equals(album.Title, title, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(album.Artist, artist, StringComparison.OrdinalIgnoreCase));

        public static ArtistSummary? FindArtist(MusicLibrary library, string artist)
        {
            var artists = ArtistGrouping.BuildAll(library.Albums);
            return artists.TryGetValue(AlbumKey.ForArtist(artist), out var result) ? result : null;
        }
    }
}
