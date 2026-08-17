using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.ViewModels;

namespace Lanternfish
{
    /// <summary>
    /// Phase C (see CHANGELOG.md / design/ui-plan-artists-songs-jumpbar.html §02) - one
    /// artist's album grid. Navigated to with an ArtistSummary (the Artists-mode grid's own
    /// row) as the parameter, same shape AlbumPage already takes an Album - see this page's
    /// own XAML header for the navigation/back-nav reasoning.
    ///
    /// Extended 2026-08-16 with a hero art thumbnail, album sort, and a lazily-loaded Tracks
    /// subcategory (ArtistAlbumsViewModel's own header explains what was deliberately left out
    /// and why - top tracks/appears-on/album-type grouping all need data no source reports).
    /// </summary>
    public sealed partial class ArtistPage : Page, Core.IBackHandler
    {
        public ArtistAlbumsViewModel? ViewModel { get; private set; }

        // Same purpose as AlbumPage's own field - see its doc comment.
        private ListViewItem? _menuOriginContainer;

        public ArtistPage()
        {
            this.InitializeComponent();
            this.KeyDown += ArtistPage_KeyDown;
            // Same discipline as every other page in this app - see ArtistAlbumsViewModel.
            // Dispose's own comment for what it actually does and why it exists even though
            // this view-model subscribes to nothing.
            this.Unloaded += (_, __) => ViewModel?.Dispose();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is ArtistSummary artist)
            {
                ViewModel = new ArtistAlbumsViewModel(((App)Application.Current).Library!, artist);
                this.DataContext = ViewModel;
                _ = ViewModel.LoadArtAsync();

                // R3/R4 - deliberately NOT awaited alongside the cover above, and deliberately
                // not sequenced after it: the cover is usually already cached and this is a
                // network round trip, so chaining them would hold a fast load behind a slow one
                // (CLAUDE.md's independent-async-work rule - this page's own AlbumViewModel
                // ancestor shipped exactly that bug once). A failure inside is swallowed by the
                // view-model; this page renders identically without it.
                _ = ViewModel.LoadArtistInfoAsync();

                // R1 - the ambient bed shows the same album the hero art does (HeroAlbum is
                // decided once in the view-model's constructor, so this can run synchronously
                // alongside LoadArtAsync rather than waiting on it). Repeat-safe by design.
                AmbientBed.SetAlbum(ViewModel.HeroAlbum);

                // 2026-08-16, Noah's render feedback: "we can default focus to Play (or
                // whatever its flexible replacement would be)" - now that Play All/Shuffle/
                // Artist Info are real header actions and X no longer plays the whole artist
                // (see ArtistPage_KeyDown), the grid is no longer the obvious first stop.
                // Falls back to the old grid-focus behavior if the button isn't focusable yet
                // for some reason (CLAUDE.md: always check what Control.Focus() returned)
                // rather than silently leaving focus nowhere.
                _ = this.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                {
                    if (!PlayAllButton.Focus(FocusState.Programmatic))
                    {
                        Core.FocusHelpers.EnsureListFocus(this, AlbumGridView);
                    }
                });
            }
        }

        private void ArtistPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // GamepadKeyboardMap also supplies the preferred label for switchable hints.
            var key = Core.GamepadKeyboardMap.Normalize(e.Key);

            if (TrackContextMenu.IsOpen) return;
            if (NamePrompt.IsOpen) return;

            switch (key)
            {
                // 2026-08-16, Noah's render feedback: X used to play the WHOLE artist, which
                // was redundant with the header's Play All button once that existed with a
                // real label. Repurposed as the per-album equivalent of BrowsePage's Albums-
                // grid X (PlayFocusedAlbumNow mirrors PlayFocusedAlbumNow there) - the
                // "dedicated control to play album when an album is highlighted" he asked for.
                // Scoped to Albums only: on Tracks there's no album tile to resolve, and A
                // already plays a focused track directly.
                case VirtualKey.GamepadX when ViewModel?.Subcategory == ArtistSubcategory.Albums:
                    PlayFocusedAlbumNow();
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadMenu when ViewModel?.Subcategory == ArtistSubcategory.Tracks:
                    OpenTrackContextMenu();
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadView:
                    Frame.Navigate(typeof(NowPlayingPage));
                    e.Handled = true;
                    break;
            }
        }

        // --- subcategory tabs ---

        private void AlbumsTab_Click(object sender, RoutedEventArgs e) => SetSubcategory(ArtistSubcategory.Albums);
        private void TracksTab_Click(object sender, RoutedEventArgs e) => SetSubcategory(ArtistSubcategory.Tracks);

        private void SetSubcategory(ArtistSubcategory value)
        {
            if (ViewModel == null || ViewModel.Subcategory == value) return;
            ViewModel.Subcategory = value;
            ApplySubcategoryVisuals(value);
            _ = this.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                Core.FocusHelpers.EnsureListFocus(this, value == ArtistSubcategory.Tracks ? (ListViewBase)TrackListView : AlbumGridView));
        }

        /// <summary>
        /// Everything in code-behind rather than XAML bindings against the enum - this app has
        /// no enum-to-visibility converter today and one two-state toggle doesn't earn adding
        /// one (BoolToVisibilityConverter already covers every other Visibility binding on this
        /// page). Mirrors BrowsePage's subcategory tab language: accent+SemiBold for the active
        /// tab, muted for the inactive one.
        /// </summary>
        private void ApplySubcategoryVisuals(ArtistSubcategory value)
        {
            bool tracks = value == ArtistSubcategory.Tracks;
            AlbumGridView.Visibility = tracks ? Visibility.Collapsed : Visibility.Visible;
            TrackListView.Visibility = tracks ? Visibility.Visible : Visibility.Collapsed;
            SortModeCombo.Visibility = tracks ? Visibility.Collapsed : Visibility.Visible;

            var accent = (Brush)Application.Current.Resources["TvAccentBrush"];
            var muted = (Brush)Application.Current.Resources["TvInkMutedBrush"];
            ((TextBlock)AlbumsTabButton.Content).Foreground = tracks ? muted : accent;
            ((TextBlock)AlbumsTabButton.Content).FontWeight = tracks ? FontWeights.Normal : FontWeights.SemiBold;
            ((TextBlock)TracksTabButton.Content).Foreground = tracks ? accent : muted;
            ((TextBlock)TracksTabButton.Content).FontWeight = tracks ? FontWeights.SemiBold : FontWeights.Normal;

            PrimaryActionHint.Label = tracks ? "Play track" : "Open album";
            MenuHint.Visibility = tracks ? Visibility.Visible : Visibility.Collapsed;
            // X only means anything on Albums (see ArtistPage_KeyDown's GamepadX case) - no
            // album tile exists to resolve on Tracks.
            PlayAlbumHint.Visibility = tracks ? Visibility.Collapsed : Visibility.Visible;
        }

        private void SortModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ViewModel == null || SortModeCombo.SelectedIndex < 0) return;
            ViewModel.SortMode = SortModeCombo.SelectedIndex == 1 ? AlbumSortMode.RecentlyAdded : AlbumSortMode.Alphabetical;
        }

        // A = open album (§9.2 convention) - GridView.IsItemClickEnabled already fires this
        // for Enter/Space/gamepad-A on a focused tile, same free platform behaviour the
        // Albums/Artists grids on BrowsePage rely on.
        private void AlbumGridView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is AlbumTileViewModel tile)
            {
                Frame.Navigate(typeof(AlbumPage), tile.Album);
            }
        }

        /// <summary>See AlbumTileViewModel.EnsureArtLoaded's own header - same realize/release discipline BrowsePage's Albums grid already uses, reused verbatim here since this is the same tile type.</summary>
        private void AlbumGridView_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue)
            {
                if (args.Item is AlbumTileViewModel recycled) recycled.ReleaseArt();
                return;
            }
            if (args.Item is AlbumTileViewModel tile) tile.EnsureArtLoaded();
        }

        // A = play track (matches every other track ListView's convention - AlbumPage/PlaylistPage).
        private void TrackListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is ArtistTrackRowViewModel row) _ = PlayTrackNowAsync(row.Row.ToMergeResult());
        }

        // --- header actions ---

        private void PlayAllButton_Click(object sender, RoutedEventArgs e) => _ = PlayArtistAsync(shuffle: false);
        private void ShuffleButton_Click(object sender, RoutedEventArgs e) => _ = PlayArtistAsync(shuffle: true);

        /// <summary>
        /// Navigates to the read-only Artist Info destination (2026-08-16, Noah's render
        /// feedback) with data ArtistAlbumsViewModel has ALREADY loaded - see
        /// ArtistInfoRequest's own header on why this doesn't re-fetch anything.
        /// </summary>
        private void ArtistInfoButton_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            Frame.Navigate(typeof(ArtistInfoPage), new ArtistInfoRequest(
                ViewModel.ArtistName, ViewModel.Monogram, ViewModel.FactsText,
                ViewModel.BiographyText, ViewModel.GenresText, ViewModel.ArtBitmap, ViewModel.ArtistPhoto));
        }

        /// <summary>
        /// X's "skip the detail page" path for a single highlighted album (2026-08-16, Noah's
        /// render feedback) - mirrors BrowsePage.PlayFocusedAlbumNow/PlayAlbumNow exactly,
        /// down to resolving the album's real track list via MusicLibrary rather than trusting
        /// whatever Track data the tile itself happens to be holding.
        /// </summary>
        private void PlayFocusedAlbumNow()
        {
            var container = FindAncestorContainer<GridViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (container == null) return;
            if (AlbumGridView.ItemFromContainer(container) is AlbumTileViewModel tile)
            {
                _ = PlayAlbumNowAsync(tile.Album);
            }
        }

        private async Task PlayAlbumNowAsync(Album album)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var library = ((App)Application.Current).Library!;
                var tracks = await library.ResolveTracksAsync(album);
                if (tracks.Count == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate("Couldn't play: this album has no tracks.", Core.ErrorCodes.TrackUnavailable);
                    return;
                }

                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = await engine.SetQueueAsync(tracks);
                if (queued == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play this album.", Core.ErrorCodes.PlayQueueFailed);
                    return;
                }
                engine.Play();

                var persist = await RecentPlayRecorder.AlbumAsync(((App)Application.Current).PersonalLibrary, album);
                if (!persist.Succeeded)
                {
                    PlaybackErrorText.Text = Core.Library.PersonalLibraryService.Annotate(
                        $"Couldn't save your change: {persist.ErrorMessage}", persist.Code);
                }
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        private async Task PlayArtistAsync(bool shuffle)
        {
            if (ViewModel == null) return;
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var library = ((App)Application.Current).Library!;
                var engine = ((App)Application.Current).PlaybackEngine;
                var albums = new List<Album>(ViewModel.Albums.Count);
                foreach (var tile in ViewModel.Albums) albums.Add(tile.Album);

                var (queued, error) = await ArtistPlaybackHelper.PlayAllAsync(library, engine, albums, shuffle);
                if (queued == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {error}", Core.ErrorCodes.PlayQueueFailed);
                    return;
                }

                // Phase G §05 - the artist container started playing. Only after it actually did.
                var persist = await RecentPlayRecorder.ArtistAsync(((App)Application.Current).PersonalLibrary, ViewModel.Artist);
                if (!persist.Succeeded)
                {
                    PlaybackErrorText.Text = Core.Library.PersonalLibraryService.Annotate(
                        $"Couldn't save your change: {persist.ErrorMessage}", persist.Code);
                }
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        // --- track context menu (Tracks subcategory only - Albums has no per-row track menu,
        //     same as BrowsePage's Albums grid) ---

        private void OpenTrackContextMenu()
        {
            _menuOriginContainer = FindAncestorContainer<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (ViewModel == null || _menuOriginContainer == null ||
                TrackListView.ItemFromContainer(_menuOriginContainer) is not ArtistTrackRowViewModel row)
            {
                return;
            }

            var track = row.Primary;
            var mergeResult = row.Row.ToMergeResult();

            var personal = ((App)Application.Current).PersonalLibrary;
            var primaryRef = new Personal.TrackReference { SourceId = track.SourceId, TrackId = track.Id };
            bool isLiked = personal.IsLiked(primaryRef);

            var library = ((App)Application.Current).Library!;
            var album = TrackNavigationTargets.FindAlbum(library, track.Album, track.Artist);
            var items = TrackVerbMenuBuilder.Build(new TrackVerbActions
            {
                PlayNow = () => _ = PlayTrackNowAsync(mergeResult),
                PlayNext = () => _ = QueueTrackAsync(mergeResult, playNext: true),
                AddToQueue = () => _ = QueueTrackAsync(mergeResult, playNext: false),
                IsLikedAtOpen = isLiked,
                ToggleLike = () => _ = ToggleLikeAsync(mergeResult),
                AddToPlaylist = () => ShowAddToPlaylist(mergeResult),
                // GoToArtist omitted - every row on this page already belongs to the artist
                // this page IS, same self-referential omission AlbumPage gives GoToAlbum.
                GoToAlbum = album != null ? () => Frame.Navigate(typeof(AlbumPage), album) : null,
                TrackInformation = () => Frame.Navigate(typeof(TrackInfoPage), new TrackInfoRequest(track, mergeResult.Candidates)),
            });
            TrackContextMenu.Show(track.Title, track.Artist, items);
        }

        private async Task ToggleLikeAsync(TrackMergeResult track)
        {
            var personal = ((App)Application.Current).PersonalLibrary;
            var (_, result) = await personal.ToggleLikeAsync(PersonalTrackResolver.ToLikeEntry(track));
            PlaybackErrorText.Text = result.Succeeded ? string.Empty : Core.Library.PersonalLibraryService.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        /// <summary>Second pass of the same context-menu control - see BrowsePage.ShowAddEntriesToPlaylist for why that shape rather than a nested flyout.</summary>
        private void ShowAddToPlaylist(TrackMergeResult track)
        {
            var personal = ((App)Application.Current).PersonalLibrary;
            var entry = PersonalTrackResolver.ToPlaylistEntry(track);

            var items = new List<ContextMenuItem>
            {
                new ContextMenuItem("New playlist…", () => NamePrompt.Show("New playlist", string.Empty, name => _ = CreateWithTrackAsync(name, entry))),
            };
            foreach (var playlist in personal.Playlists)
            {
                string id = playlist.PlaylistId;
                items.Add(new ContextMenuItem(playlist.Name, () => _ = AddToPlaylistAsync(id, entry)));
            }
            TrackContextMenu.Show("Add to playlist", track.Primary.Title, items);
        }

        private async Task AddToPlaylistAsync(string playlistId, Personal.PlaylistEntry entry)
        {
            var personal = ((App)Application.Current).PersonalLibrary;
            bool duplicate = personal.ContainsTrack(playlistId, entry);
            var result = await personal.AddEntriesAsync(playlistId, new[] { entry });
            PlaybackErrorText.Text = result.Succeeded
                ? (duplicate ? "That playlist already has this track; added another copy." : string.Empty)
                : Core.Library.PersonalLibraryService.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        private async Task CreateWithTrackAsync(string name, Personal.PlaylistEntry entry)
        {
            var (_, result) = await ((App)Application.Current).PersonalLibrary.CreatePlaylistAsync(name, new[] { entry });
            PlaybackErrorText.Text = result.Succeeded ? string.Empty : Core.Library.PersonalLibraryService.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        private async Task PlayTrackNowAsync(TrackMergeResult track)
        {
            try
            {
                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = await engine.SetQueueAsync(new[] { track });
                PlaybackErrorText.Text = queued == 0
                    ? Core.ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play this track.", Core.ErrorCodes.PlayQueueFailed)
                    : string.Empty;
                if (queued > 0) engine.Play();
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        private async Task QueueTrackAsync(TrackMergeResult track, bool playNext)
        {
            try
            {
                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = playNext
                    ? await engine.InsertNextAsync(new[] { track })
                    : await engine.AppendAsync(new[] { track });
                PlaybackErrorText.Text = queued == 0
                    ? Core.ErrorCodes.Annotate(error != null ? $"Couldn't queue: {error}" : "Couldn't queue this track.", Core.ErrorCodes.QueueRequestFailed)
                    : string.Empty;
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't queue: {ex.Message}", Core.ErrorCodes.QueueRequestFailed);
            }
        }

        private void TrackContextMenu_Closed(object sender, EventArgs e) { }
        private void NamePrompt_Closed(object sender, EventArgs e) { }

        public bool HandleBack()
        {
            if (NamePrompt.IsOpen) return NamePrompt.HandleBack();
            if (TrackContextMenu.IsOpen) { TrackContextMenu.HandleBack(); return true; }
            return false;
        }

        private static T? FindAncestorContainer<T>(DependencyObject? start) where T : DependencyObject
        {
            var current = start;
            while (current != null)
            {
                if (current is T match) return match;
                current = VisualTreeHelper.GetParent(current);
            }
            return null;
        }
    }
}
