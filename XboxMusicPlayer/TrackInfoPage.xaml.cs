using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.ViewModels;

namespace Lanternfish
{
    /// <summary>Read-only facts already known about one track; deliberately performs no lookup
    /// that could reach the network - see LoadArtAsync's header for the one exception that
    /// isn't one (disk/memory cache only).</summary>
    public sealed partial class TrackInfoPage : Page, Core.IBackHandler
    {
        private TrackInfoRequest? _request;

        private CatalogViewLifetime? _lifetime;

        public TrackInfoPage()
        {
            InitializeComponent();
            KeyDown += TrackInfoPage_KeyDown;
            Loaded += (_, __) =>
            {
                _lifetime?.Dispose();
                _lifetime = new CatalogViewLifetime(((App)Application.Current).Library, ReleaseArt, ResumeArt);
                ResumeArt();
            };
            Unloaded += (_, __) => _lifetime?.Dispose();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _request = e.Parameter as TrackInfoRequest;
            if (_request != null) Populate(_request);
            // The facts scroller is this page's only focusable element; give it focus so the
            // first D-pad press scrolls rather than landing nowhere.
            FactsScroller.Focus(FocusState.Programmatic);
        }

        private void Populate(TrackInfoRequest request)
        {
            Track track = request.Primary;
            MonogramText.Text = Monogram(track.Title);
            TitleText.Text = EmptyFallback(track.Title, "Unknown track");
            ArtistAlbumText.Text = JoinKnown(track.Artist, track.Album, " — ");
            FactsPanel.Children.Clear();

            AddFact("Artist", track.Artist);
            AddFact("Album", track.Album);
            if (track.DiscNumber.HasValue) AddFact("Disc", track.DiscNumber.Value.ToString(CultureInfo.InvariantCulture));
            if (track.TrackNumber.HasValue) AddFact("Track", track.TrackNumber.Value.ToString(CultureInfo.InvariantCulture));
            if (track.Duration > TimeSpan.Zero) AddFact("Duration", FormatDuration(track.Duration));
            if (track.Format != AudioFormat.Unknown) AddFact("Format", track.Format.ToString().ToUpperInvariant());
            // What's actually on the wire, which the Format fact above does NOT promise - a
            // MediaBrowser-family Opus track streams transcoded AAC/HLS regardless of what its
            // library metadata says (see StreamFormatInfo's own header; Noah caught this live,
            // 2026-08-16, on exactly that combination). Omitted only if the owning source is
            // gone (e.g. removed from Settings since this track was cached).
            var owningSource = string.IsNullOrEmpty(track.SourceId) ? null : ((App)Application.Current).Library?.TryGetSource(track.SourceId);
            if (owningSource != null) AddFact("Streaming as", owningSource.DescribeStreamFormat(track).Description);
            if (track.BitDepth.HasValue) AddFact("Bit depth", track.BitDepth.Value + " bit");
            if (track.SampleRate.HasValue) AddFact("Sample rate", FormatSampleRate(track.SampleRate.Value));
            if (track.Bitrate.HasValue) AddFact("Bitrate", track.Bitrate.Value + " kbps");
            if (track.SizeBytes.HasValue) AddFact("Size", FormatSize(track.SizeBytes.Value));
            AddFact("Source", DisplaySource(track.SourceId));
            AddFact("Direct stream", track.PreferDirectStream ? "Preferred when safe" : "Compatibility stream preferred");
            AddFact("Local path", track.Path);

            if (request.Candidates.Count > 1)
            {
                AddHeading("Available copies");
                var sources = new HashSet<string>(StringComparer.Ordinal);
                foreach (var candidate in request.Candidates)
                {
                    string source = DisplaySource(candidate.SourceId);
                    if (sources.Add(source)) AddFact("Copy", source);
                }
            }
        }

        private void ReleaseArt()
        {
            ArtImage.Visibility = Visibility.Collapsed;
            ArtImage.Source = null;
        }

        private void ResumeArt()
        {
            if (_request != null && _lifetime != null && _lifetime.IsActive)
                _ = LoadArtAsync(_request, _lifetime.Token);
        }

        /// <summary>
        /// Fills ArtImage from whatever is ALREADY on disk/in memory - never a network GET.
        /// A cache-hit Track's ArtUri is null by design (see Core/Library/TrackListCache.cs's
        /// own header), so this can't resolve a URI the way NowPlayingPage/FeatureCardViewModel
        /// do; instead it probes ArtCache.TryGetCachedAsync under the two identities other
        /// surfaces are already known to cache art under (see CLAUDE.md's ArtCache row): the
        /// track's own id at NowPlayingDecodeCap (what Now Playing/the Home dock cache for
        /// whatever is/was playing) and, failing that, its album's id at GridDecodeCap (what
        /// the library grid caches from ordinary browsing). Either, both, or neither may be on
        /// disk; a miss on both just leaves the monogram already painted underneath - the
        /// correct fallback, not an error state. This is ROADMAP.md's former Delegate-now #1 /
        /// spec §5.6's "disk-tier read" answer, chosen over a memory-only accessor (this page is
        /// commonly the FIRST view of a track, so the memory tier is often empty) and over an
        /// accepted fetch (N7's no-fetch rule for this page stands).
        /// </summary>
        private async Task LoadArtAsync(TrackInfoRequest request, CancellationToken ct)
        {
            if (Application.Current is not App app) return;
            Track track = request.Primary;

            try
            {
                BitmapImage? bitmap = await app.ArtCache.TryGetCachedAsync(Core.ArtCache.NowPlayingDecodeCap, track.SourceId, track.Id, ct);
                if (ct.IsCancellationRequested) return;
                bitmap ??= await TryAlbumArtAsync(app, track, ct);
                if (ct.IsCancellationRequested || !ReferenceEquals(_request, request)) return;
                if (bitmap != null)
                {
                    ArtImage.Source = bitmap;
                    ArtImage.Visibility = Visibility.Visible;
                }
            }
            catch (Exception)
            {
                // Monogram is already showing underneath; a failed disk read/decode just means no art this time.
            }
        }

        private static async Task<BitmapImage?> TryAlbumArtAsync(App app, Track track, CancellationToken ct)
        {
            var library = app.Library;
            if (library == null) return null;
            var album = TrackNavigationTargets.FindAlbum(library, track.Album, track.Artist);
            if (album == null) return null;
            return await app.ArtCache.TryGetCachedAsync(Core.ArtCache.GridDecodeCap, album.SourceId, album.Id, ct);
        }

        private void TrackInfoPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (TrackContextMenu.IsOpen) return;
            var key = Core.GamepadKeyboardMap.Normalize(e.Key);

            switch (key)
            {
                case VirtualKey.GamepadMenu when _request != null:
                    ShowTrackMenu(_request);
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadView:
                    // Same accelerator as every other browsing screen (AlbumPage/ArtistPage/
                    // BrowsePage/etc.) - jump to Player without losing your place here; B
                    // returns to this exact track via the normal back stack. Missing here was
                    // Noah's own catch (2026-08-16): Track Info could show a track playing right
                    // now with no way to reach play/pause short of a full manual back-out.
                    Frame.Navigate(typeof(NowPlayingPage));
                    e.Handled = true;
                    break;
            }
        }

        private void ShowTrackMenu(TrackInfoRequest request)
        {
            var track = request.Primary;
            var app = (App)Application.Current;
            var library = app.Library;
            var album = library == null ? null : TrackNavigationTargets.FindAlbum(library, track.Album, track.Artist);
            var artist = library == null ? null : TrackNavigationTargets.FindArtist(library, track.Artist);
            var reference = new Lanternfish.Personal.TrackReference { SourceId = track.SourceId, TrackId = track.Id };
            TrackContextMenu.Show(track.Title ?? string.Empty, track.Artist ?? string.Empty, TrackVerbMenuBuilder.Build(new TrackVerbActions
            {
                PlayNow = () => _ = PlayNowAsync(request),
                PlayNext = () => _ = QueueAsync(request, true),
                AddToQueue = () => _ = QueueAsync(request, false),
                IsLikedAtOpen = app.PersonalLibrary.IsLiked(reference),
                ToggleLike = () => _ = app.PersonalLibrary.ToggleLikeAsync(PersonalTrackResolver.ToLikeEntry(request.ToMergeResult())),
                AddToPlaylist = () => ShowPlaylistChoices(request),
                GoToAlbum = album == null ? null : (Action)(() => Frame.Navigate(typeof(AlbumPage), album)),
                GoToArtist = artist == null ? null : (Action)(() => Frame.Navigate(typeof(ArtistPage), artist)),
                // Intentionally omitted: this page already is Track information.
            }));
        }

        private void ShowPlaylistChoices(TrackInfoRequest request)
        {
            var entry = PersonalTrackResolver.ToPlaylistEntry(request.ToMergeResult());
            var items = new List<ContextMenuItem>();
            foreach (var playlist in ((App)Application.Current).PersonalLibrary.Playlists)
            {
                string id = playlist.PlaylistId;
                items.Add(new ContextMenuItem(playlist.Name, () => _ = ((App)Application.Current).PersonalLibrary.AddEntriesAsync(id, new[] { entry })));
            }
            if (items.Count == 0) return;
            TrackContextMenu.Show("Add to playlist", TitleText.Text ?? string.Empty, items);
        }

        private async Task PlayNowAsync(TrackInfoRequest request)
        {
            var engine = ((App)Application.Current).PlaybackEngine;
            var (count, _) = await engine.SetQueueAsync(new[] { request.ToMergeResult() });
            if (count > 0) engine.Play();
        }

        private async Task QueueAsync(TrackInfoRequest request, bool playNext)
        {
            var engine = ((App)Application.Current).PlaybackEngine;
            if (playNext) await engine.InsertNextAsync(new[] { request.ToMergeResult() });
            else await engine.AppendAsync(new[] { request.ToMergeResult() });
        }

        public bool HandleBack() => TrackContextMenu.HandleBack();
        private void TrackContextMenu_Closed(object sender, EventArgs e) { }

        private void AddHeading(string text) => FactsPanel.Children.Add(new TextBlock { Text = text, FontSize = 11, FontFamily = new FontFamily("Consolas"), Foreground = (Brush)Application.Current.Resources["TvAccentBrush"], Margin = new Thickness(0, 10, 0, 1) });
        private void AddFact(string label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) }); grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = (Brush)Application.Current.Resources["TvInkDimBrush"] });
            var text = new TextBlock { Text = value, FontSize = 12, Foreground = (Brush)Application.Current.Resources["TvInkBrush"], TextTrimming = TextTrimming.CharacterEllipsis }; Grid.SetColumn(text, 1); grid.Children.Add(text); FactsPanel.Children.Add(grid);
        }
        private string DisplaySource(string sourceId) => string.IsNullOrEmpty(sourceId) ? string.Empty : ((App)Application.Current).Library?.TryGetSource(sourceId)?.DisplayName ?? "Configured source";
        private static string EmptyFallback(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;
        private static string JoinKnown(string a, string b, string separator) => string.IsNullOrWhiteSpace(a) ? b ?? string.Empty : string.IsNullOrWhiteSpace(b) ? a : a + separator + b;
        private static string Monogram(string value) => string.IsNullOrWhiteSpace(value) ? "♪" : value.Substring(0, 1).ToUpperInvariant();
        private static string FormatDuration(TimeSpan value) => ((int)value.TotalMinutes).ToString(CultureInfo.InvariantCulture) + ":" + value.Seconds.ToString("D2", CultureInfo.InvariantCulture);
        private static string FormatSampleRate(int value) => (value / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " kHz";
        private static string FormatSize(long value) => value < 1024 * 1024 ? Math.Max(1, value / 1024) + " KB" : (value / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
    }
}
