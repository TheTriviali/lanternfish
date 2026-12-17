using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml.Media.Imaging;
using Lanternfish.Core;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// A Frame can keep its navigation parameters long after a page unloads. Preserve
    /// text and stable cache identities here. Never pin decoded images, the source view
    /// model, or authenticated artwork URLs in the back stack.
    /// </summary>
    public sealed class ArtistInfoRequest
    {
        public string ArtistName { get; }
        public string Monogram { get; }
        public string FactsText { get; }
        public string BiographyText { get; }
        public string GenresText { get; }
        internal CachedArt? Cover { get; }
        internal CachedArt? Photo { get; }

        public ArtistInfoRequest(ArtistAlbumsViewModel artist)
        {
            ArtistName = artist.ArtistName;
            Monogram = artist.Monogram;
            FactsText = artist.FactsText;
            BiographyText = artist.BiographyText;
            GenresText = artist.GenresText;
            if (artist.ArtBitmap != null && artist.HeroAlbum != null)
                Cover = new CachedArt(artist.ArtBitmap, artist.HeroAlbum.SourceId, artist.HeroAlbum.Id);
            if (artist.ArtistPhoto != null)
                Photo = new CachedArt(artist.ArtistPhoto, artist.PhotoSourceId, artist.PhotoItemId);
        }

        internal sealed class CachedArt
        {
            private readonly WeakReference<BitmapImage> _image;
            private readonly string _sourceId;
            private readonly string _itemId;

            public CachedArt(BitmapImage image, string sourceId, string itemId)
            {
                _image = new WeakReference<BitmapImage>(image);
                _sourceId = sourceId;
                _itemId = itemId;
            }

            // Reuse the just-displayed image even if it has fallen out of the LRU.
            // After collection, a cold miss stays a monogram and never starts a download.
            public Task<BitmapImage?> ReadAsync(ArtCache cache, CancellationToken ct)
                => _image.TryGetTarget(out var bitmap) ? Task.FromResult<BitmapImage?>(bitmap)
                    : cache.TryGetCachedAsync(ArtCache.NowPlayingDecodeCap, _sourceId, _itemId, ct);
        }
    }
}
