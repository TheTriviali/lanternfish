using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;
using Lanternfish.ViewModels;

namespace Lanternfish
{
    /// <summary>
    /// Read-only Artist Info Frame destination - see ArtistInfoRequest's own header for why.
    /// No IBackHandler needed (unlike TrackInfoPage): this page has no modal overlay of its
    /// own to intercept B before the ordinary Frame.GoBack.
    /// </summary>
    public sealed partial class ArtistInfoPage : Page
    {
        private ArtistInfoRequest? _request;
        private CatalogViewLifetime? _lifetime;

        public ArtistInfoPage()
        {
            InitializeComponent();
            KeyDown += ArtistInfoPage_KeyDown;
            Loaded += (_, __) =>
            {
                _lifetime?.Dispose();
                _lifetime = new CatalogViewLifetime(null, ReleaseArt, ResumeArt);
                ResumeArt();
            };
            Unloaded += (_, __) => _lifetime?.Dispose();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _request = e.Parameter as ArtistInfoRequest;
            if (_request != null) Populate(_request);
            BiographyScroller.Focus(FocusState.Programmatic);
        }

        private void Populate(ArtistInfoRequest request)
        {
            MonogramText.Text = request.Monogram;
            NameText.Text = string.IsNullOrWhiteSpace(request.ArtistName) ? "Unknown artist" : request.ArtistName;
            FactsTextBlock.Text = request.FactsText ?? string.Empty;

            bool hasGenres = !string.IsNullOrWhiteSpace(request.GenresText);
            GenresTextBlock.Text = request.GenresText ?? string.Empty;
            GenresTextBlock.Visibility = hasGenres ? Visibility.Visible : Visibility.Collapsed;

            bool hasBio = !string.IsNullOrWhiteSpace(request.BiographyText);
            BiographyTextBlock.Text = request.BiographyText ?? string.Empty;
            BiographyScroller.Visibility = hasBio ? Visibility.Visible : Visibility.Collapsed;
            NoBioText.Visibility = hasBio ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ReleaseArt()
        {
            ArtImage.Source = PhotoImage.Source = null;
            ArtImage.Visibility = PhotoImage.Visibility = Visibility.Collapsed;
        }

        private void ResumeArt()
        {
            if (_lifetime == null || !_lifetime.IsActive || _request == null) return;
            if (_request.Cover != null) _ = LoadArtAsync(ArtImage, _request.Cover, _lifetime.Token);
            if (_request.Photo != null) _ = LoadArtAsync(PhotoImage, _request.Photo, _lifetime.Token);
        }

        private static async Task LoadArtAsync(Image image, ArtistInfoRequest.CachedArt art, CancellationToken ct)
        {
            try
            {
                var bitmap = await art.ReadAsync(((App)Application.Current).ArtCache, ct);
                if (ct.IsCancellationRequested || bitmap == null) return;
                image.Source = bitmap;
                image.Visibility = Visibility.Visible;
            }
            catch (Exception)
            {
                // The monogram and text remain usable on a failed cache read.
            }
        }

        private void ArtistInfoPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            var key = Core.GamepadKeyboardMap.Normalize(e.Key);
            if (key == VirtualKey.GamepadView)
            {
                // Same accelerator every browsing screen offers (ArtistPage/AlbumPage/
                // TrackInfoPage/etc.) - jump to Player without losing your place here.
                Frame.Navigate(typeof(NowPlayingPage));
                e.Handled = true;
            }
        }
    }
}
