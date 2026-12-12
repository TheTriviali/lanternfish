using System;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;
using Lanternfish.Core.Models;
using Lanternfish.Playback;

namespace Lanternfish.Controls
{
    /// <summary>
    /// See this control's own XAML header - Phase I's blurred album-art bed, and why the blur is
    /// a downscale-upscale rather than a real gaussian.
    /// </summary>
    public sealed partial class AmbientArtBedControl : UserControl
    {
        /// <summary>
        /// Decode cap for the bed, in pixels on the long edge. Small ON PURPOSE - this number IS
        /// the blur radius. Bigger means a sharper bed, not a better one.
        /// </summary>
        public const int BedDecodeCap = 24;

        public AmbientArtBedControl()
        {
            this.InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;

            // ⚠ FOUND ON A REAL RENDER, not by reading the code. The bed's Image is scaled 1.3x
            // about its centre so the soft edges of the upscale fall outside the frame - but a
            // UWP Grid does NOT clip its children, and neither does a Border without a
            // CornerRadius. So the overscaled image painted straight past the 960x540 canvas and
            // out through the Viewbox, washing the letterbox bars above and below the canvas with
            // blurred album art. Invisible on a 16:9 window, obvious the moment the window isn't.
            //
            // Clip is set from code because a RectangleGeometry needs real numbers and this
            // control is sized by its parent - there is nothing to write in XAML.
            this.SizeChanged += (_, e) => this.Clip = new Windows.UI.Xaml.Media.RectangleGeometry
            {
                Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height),
            };
        }

        // Which album the bed is currently showing, so a rebuild that resolves to the same album
        // doesn't re-fetch and re-crossfade. Home rebuilds about once a second for the length of
        // a crawl; without this the bed would flicker for the whole of it.
        private string? _currentKey;
        private Album? _album;
        private bool _isLoaded;
        private Storyboard? _fadeStoryboard;

        // Guards against an out-of-order finish: two SetAlbum calls in flight, the first one
        // slower, would otherwise leave the bed showing the older album.
        private int _generation;

        /// <summary>
        /// Points the bed at an album. Null clears it. Safe to call on every rebuild - a repeat
        /// of the album already showing is a no-op.
        /// </summary>
        public void SetAlbum(Album? album)
        {
            _album = album;
            RefreshAlbum();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_isLoaded) return;
            _isLoaded = true;
            AppForegroundState.Changed += OnForegroundChanged;
            RefreshAlbum();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = false;
            AppForegroundState.Changed -= OnForegroundChanged;
            ReleaseBitmap();
        }

        private void OnForegroundChanged(bool foreground)
        {
            if (foreground) RefreshAlbum();
            else ReleaseBitmap();
        }

        private void ReleaseBitmap()
        {
            _generation++;
            _currentKey = null;
            _fadeStoryboard?.Stop();
            _fadeStoryboard = null;
            BedImage.Source = null;
        }

        private void RefreshAlbum()
        {
            if (!_isLoaded || !AppForegroundState.IsForeground) return;
            var album = _album;
            string? key = album == null ? null : album.SourceId + "" + album.Id;
            if (string.Equals(key, _currentKey, StringComparison.Ordinal)) return;
            _currentKey = key;

            int generation = ++_generation;
            if (album?.ArtUri == null)
            {
                _fadeStoryboard?.Stop();
                _fadeStoryboard = null;
                BedImage.Source = null;
                return;
            }
            _ = LoadAsync(album, generation);
        }

        private async Task LoadAsync(Album album, int generation)
        {
            try
            {
                var artCache = ((App)Application.Current).ArtCache;
                var bitmap = await artCache.GetAsync(album.ArtUri, BedDecodeCap, album.SourceId, album.Id);
                if (generation != _generation || !_isLoaded || !AppForegroundState.IsForeground) return;

                BedImage.Source = bitmap;
                if (bitmap != null) FadeIn();
            }
            catch (Exception)
            {
                // A bed that fails to load is a bed that isn't there. There is no user-visible
                // failure to report and nothing to retry - the next album will try again. Home's
                // status line is for things the player asked for.
                if (generation == _generation) BedImage.Source = null;
            }
        }

        /// <summary>
        /// Cross-fades in rather than snapping. The bed changes colour across the entire screen,
        /// so a hard cut is the most visible thing on the page - the opposite of what an ambient
        /// layer is for. 420 ms is slow enough to read as a wash and short enough that it has
        /// settled before the player has finished looking at the card.
        /// </summary>
        private void FadeIn()
        {
            var fade = new DoubleAnimation
            {
                From = 0,
                To = 0.55, // the spec's bed opacity, and the XAML's resting value
                Duration = new Duration(TimeSpan.FromMilliseconds(420)),
                EnableDependentAnimation = false,
            };
            Storyboard.SetTarget(fade, BedImage);
            Storyboard.SetTargetProperty(fade, "Opacity");

            _fadeStoryboard?.Stop();
            _fadeStoryboard = new Storyboard();
            _fadeStoryboard.Children.Add(fade);
            _fadeStoryboard.Begin();
        }
    }
}
