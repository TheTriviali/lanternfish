using Windows.UI.Xaml.Media.Imaging;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Navigation payload for the read-only Artist Info Frame destination (2026-08-16, Noah's
    /// render feedback on ArtistPage: "an Artist Info button... would intuitively show the
    /// whole bio plus any other applicable details" - the full-text answer to the bio panel's
    /// MaxLines="6" truncation on ArtistPage itself).
    ///
    /// Carries already-decoded bitmaps rather than a URI/id pair the destination would have to
    /// re-resolve: ArtistAlbumsViewModel has ALREADY loaded ArtBitmap/ArtistPhoto by the time
    /// the Artist Info button is reachable (both load on page arrival, same as R4's hero art),
    /// so re-fetching here would be a second network/disk round trip for art already in memory
    /// - the same "don't refetch what's already resolved" reasoning TrackInfoRequest.ToMergeResult
    /// avoids elsewhere. Whichever of the two is non-null is what the source panel showed; this
    /// page mirrors that choice rather than re-deriving it.
    /// </summary>
    public sealed class ArtistInfoRequest
    {
        public string ArtistName { get; }
        public string Monogram { get; }
        public string FactsText { get; }
        public string BiographyText { get; }
        public string GenresText { get; }
        public BitmapImage? ArtBitmap { get; }
        public BitmapImage? ArtistPhoto { get; }

        public ArtistInfoRequest(string artistName, string monogram, string factsText, string biographyText, string genresText, BitmapImage? artBitmap, BitmapImage? artistPhoto)
        {
            ArtistName = artistName;
            Monogram = monogram;
            FactsText = factsText;
            BiographyText = biographyText;
            GenresText = genresText;
            ArtBitmap = artBitmap;
            ArtistPhoto = artistPhoto;
        }
    }
}
