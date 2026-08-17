using System.Collections.Generic;
using Lanternfish.Core.Models;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase C (design/ui-plan-artists-songs-jumpbar.html §07, "Confirmed - Artist identity
    /// for v1") - one Artist row in the Artists grid. Grouped by
    /// AlbumKey.ForArtist(album.Artist), the same normalized-string exact-match policy
    /// AlbumMerger already uses for albums - no fuzzy/edit-distance matching, no new
    /// "ArtistMerger" ranking machinery (there's no quality signal to rank between two
    /// artist-name strings the way there is between two audio files). Two differently
    /// spelled variants of the same real artist across sources show as two Artist rows
    /// until/unless that's revisited - same honest limitation AlbumMerger already accepts.
    ///
    /// Deliberately NOT a source-agnostic identity type living in Core/Library alongside
    /// Album/Track - like LibraryViewModel's own header explains for its filtered/sorted
    /// album projection, this is view-local grouping over MusicLibrary.Albums, not a new
    /// browse-layer concept MusicLibrary itself needs to know about.
    /// </summary>
    public sealed class ArtistSummary
    {
        /// <summary>AlbumKey.ForArtist(Name) - stable identity for reconciliation, independent of display casing.</summary>
        public string ArtistKey { get; }

        /// <summary>Display name - the first album's (un-normalized) Artist string encountered while grouping, so casing/punctuation looks natural rather than normalized.</summary>
        public string Name { get; }

        public IReadOnlyList<Album> Albums { get; }

        /// <summary>Every distinct SourceId across this artist's albums - mirrors Album.Sources' "N sources" badge affordance (PHILOSOPHY.md §4.7), reused rather than reinvented.</summary>
        public IReadOnlyList<string> SourceIds { get; }

        public int AlbumCount => Albums.Count;

        public ArtistSummary(string artistKey, string name, IReadOnlyList<Album> albums, IReadOnlyList<string> sourceIds)
        {
            ArtistKey = artistKey;
            Name = name;
            Albums = albums;
            SourceIds = sourceIds;
        }
    }
}
