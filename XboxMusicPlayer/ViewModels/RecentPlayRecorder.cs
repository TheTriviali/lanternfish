using System.Threading.Tasks;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase G (design/ui-plan-home.html §05) - the one place a container-started-playing event
    /// becomes a <see cref="RecentEntry"/>.
    ///
    /// It exists to make the CONTAINER KEY derivation single-sourced. Home resolves a history
    /// row by looking its key up in the live merged index, so the function that writes the key
    /// and the function that reads it have to agree exactly - and there are six call sites that
    /// record (Browse's album grid, an album page, two artist entry points, playlists, Liked
    /// Songs). Six hand-written <c>AlbumKey.ForAlbum(album.Artist, album.Title)</c> calls is six
    /// chances for one of them to pass the wrong pair of strings and produce a row that renders
    /// as permanently "unavailable" for no visible reason.
    ///
    /// ⚠ CALL ONLY AFTER PLAYBACK ACTUALLY STARTED, and only for a real statement of intent.
    /// "Play next" and "Add to queue" are queue edits, not statements that the user is listening
    /// to this thing now, and §05 excludes them explicitly. Recording a container whose queue
    /// came back empty would put a row on Home for music that never played.
    ///
    /// ⚠ EVERY CALLER MUST SURFACE THE RETURNED PersistResult. The design gate's rev 1 proposed
    /// exempting history writes from Phase D's "every persist failure is observable" rule; Noah
    /// ruled no exception, and XMP-PER05 is what makes the resulting message identifiable.
    /// </summary>
    internal static class RecentPlayRecorder
    {
        public static Task<PersistResult> AlbumAsync(PersonalLibraryService personal, Album album)
            => personal.RecordRecentAsync(
                RecentKind.Album,
                AlbumKey.ForAlbum(album.Artist, album.Title),
                album.Title,
                album.Artist);

        public static Task<PersistResult> ArtistAsync(PersonalLibraryService personal, ArtistSummary artist)
            => personal.RecordRecentAsync(
                RecentKind.Artist,
                // ArtistSummary.ArtistKey IS AlbumKey.ForArtist(name) - see its own header - so
                // this is the same key ArtistGrouping will hand back when Home resolves the row.
                artist.ArtistKey,
                artist.Name,
                "Artist");

        public static Task<PersistResult> PlaylistAsync(PersonalLibraryService personal, Playlist playlist)
            => personal.RecordRecentAsync(
                RecentKind.Playlist,
                playlist.PlaylistId,
                playlist.Name,
                playlist.Entries.Count == 1 ? "Playlist · 1 song" : $"Playlist · {playlist.Entries.Count} songs");

        /// <summary>Liked Songs is a single pseudo-container, so its key is empty - there is only ever one row of this kind.</summary>
        public static Task<PersistResult> LikedSongsAsync(PersonalLibraryService personal, int songCount)
            => personal.RecordRecentAsync(
                RecentKind.LikedSongs,
                string.Empty,
                "Liked Songs",
                songCount == 1 ? "1 song" : $"{songCount} songs");
    }
}
