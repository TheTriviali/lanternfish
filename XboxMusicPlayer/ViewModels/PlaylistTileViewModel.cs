using CommunityToolkit.Mvvm.ComponentModel;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase D - one tile in My Music's Playlists grid (design doc §04: "a playlist tile is
    /// just a fourth thing that happens to be tile-shaped, not a new layout language").
    /// Same in-place-update contract as AlbumTileViewModel/ArtistTileViewModel so a rename or
    /// an entry add doesn't cost the tile its container - and therefore its gamepad focus.
    ///
    /// No art: a client-only playlist has no cover of its own, and mosaicking its member
    /// albums' art would be real work (four ArtCache fetches per tile, invalidated on every
    /// edit) for a v1 that has no design approval for it. The typeset-name treatment
    /// ArtistTileTemplate already established covers it, reused rather than reinvented.
    /// </summary>
    public sealed partial class PlaylistTileViewModel : ObservableObject
    {
        public Playlist Playlist { get; private set; }

        public string PlaylistId => Playlist.PlaylistId;
        public string Name => Playlist.Name;
        public string TrackCountText => Playlist.Entries.Count == 1 ? "1 track" : $"{Playlist.Entries.Count} tracks";

        public PlaylistTileViewModel(Playlist playlist)
        {
            Playlist = playlist;
        }

        /// <summary>Rebinds this SAME wrapper to a replacement Playlist with the same PlaylistId - every playlist edit produces a new immutable instance (see PersonalLibraryService.ReplacePlaylistAsync), so without this a rename would swap the bound object and drop the tile's container.</summary>
        public void UpdatePlaylist(Playlist playlist)
        {
            Playlist = playlist;
            OnPropertyChanged(nameof(Playlist));
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(TrackCountText));
        }
    }
}
