using CommunityToolkit.Mvvm.ComponentModel;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase C - one Artists-grid tile's view-model. Unlike AlbumTileViewModel, there is no
    /// async art load here at all: design/ui-plan-artists-songs-jumpbar.html §02a's own
    /// annotation is explicit that no backend today exposes an artist photo, so every tile
    /// always renders the typeset-name fallback (see ArtistTileTemplate in
    /// Styles/SharedTemplates.xaml - a Viewbox-wrapped TextBlock, real text shaping, not
    /// per-character math) rather than a monogram-with-photo-fallback the way an Album tile
    /// does. A real photo source would add an ArtBitmap property here the same way
    /// AlbumTileViewModel has one - not built because there's nothing to load yet.
    /// </summary>
    public sealed partial class ArtistTileViewModel : ObservableObject
    {
        public ArtistSummary Artist { get; private set; }

        public string Name => Artist.Name;

        public string AlbumCountText => Artist.AlbumCount == 1 ? "1 album" : $"{Artist.AlbumCount} albums";

        /// <summary>Bound through SourceCountBadgeVisibilityConverter, same "N sources" affordance an Album tile already uses (PHILOSOPHY.md §4.7).</summary>
        public System.Collections.Generic.IReadOnlyList<string> Sources => Artist.SourceIds;

        public ArtistTileViewModel(ArtistSummary artist)
        {
            Artist = artist;
        }

        /// <summary>Rebinds this SAME wrapper to an updated ArtistSummary with the same ArtistKey (a re-merge can change album membership without changing artist identity) - mirrors AlbumTileViewModel.UpdateAlbum so a bound tile keeps its identity and gamepad focus survives.</summary>
        public void UpdateArtist(ArtistSummary artist)
        {
            Artist = artist;
            OnPropertyChanged(nameof(Artist));
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(AlbumCountText));
            OnPropertyChanged(nameof(Sources));
        }
    }
}
