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
        public ArtistInfoPage()
        {
            InitializeComponent();
            KeyDown += ArtistInfoPage_KeyDown;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is ArtistInfoRequest request) Populate(request);
            BiographyScroller.Focus(FocusState.Programmatic);
        }

        private void Populate(ArtistInfoRequest request)
        {
            MonogramText.Text = request.Monogram;
            NameText.Text = string.IsNullOrWhiteSpace(request.ArtistName) ? "Unknown artist" : request.ArtistName;
            FactsTextBlock.Text = request.FactsText ?? string.Empty;

            // Same monogram -> cover -> photo layering as ArtistPage's own hero slot (R4) -
            // last non-null wins, so a local-only artist still shows its album cover.
            if (request.ArtBitmap != null)
            {
                ArtImage.Source = request.ArtBitmap;
                ArtImage.Visibility = Visibility.Visible;
            }
            if (request.ArtistPhoto != null)
            {
                PhotoImage.Source = request.ArtistPhoto;
                PhotoImage.Visibility = Visibility.Visible;
            }

            bool hasGenres = !string.IsNullOrWhiteSpace(request.GenresText);
            GenresTextBlock.Text = request.GenresText ?? string.Empty;
            GenresTextBlock.Visibility = hasGenres ? Visibility.Visible : Visibility.Collapsed;

            bool hasBio = !string.IsNullOrWhiteSpace(request.BiographyText);
            BiographyTextBlock.Text = request.BiographyText ?? string.Empty;
            BiographyScroller.Visibility = hasBio ? Visibility.Visible : Visibility.Collapsed;
            NoBioText.Visibility = hasBio ? Visibility.Collapsed : Visibility.Visible;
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
