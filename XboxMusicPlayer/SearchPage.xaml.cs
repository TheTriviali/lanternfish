using System;
using System.Collections.Generic;
using System.Linq;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.ViewModels;

namespace Lanternfish
{
    /// <summary>
    /// Phase E1 - Search rebuilt as a multi-entity surface (design/ui-plan-search-e1.md).
    ///
    /// The page is now thin: SearchViewModel owns the debounce, the per-source fan-out, the
    /// 800ms render gate and the ranking. This file owns activation, the context menu, and
    /// focus - the things that need the visual tree.
    ///
    /// ⚠ The MusicLibrary.PropertyChanged subscription that used to live here MOVED into the
    /// view-model, which is IDisposable and disposed on Unloaded below. That subscription is
    /// the app-lifetime-singleton case CLAUDE.md warns about - the one that caused a 4GB climb
    /// when it was missed - so it needs exactly one owner, not two.
    /// </summary>
    public sealed partial class SearchPage : Page, Core.IBackHandler
    {
        private readonly MusicLibrary _library;

        public SearchViewModel ViewModel { get; }

        // Same purpose as BrowsePage's own field - see its doc comment.
        private ListViewItem? _menuOriginContainer;

        public SearchPage()
        {
            this.InitializeComponent();
            var app = (App)Application.Current;
            _library = app.Library!;

            ViewModel = new SearchViewModel(_library, app.PersonalLibrary);
            this.DataContext = ViewModel;

            this.Loaded += (_, __) => QueryBox.Focus(FocusState.Programmatic);
            this.KeyDown += SearchPage_KeyDown;

            // The view-model holds the singleton subscription; disposing it here is what keeps
            // this page from leaking once per navigation.
            this.Unloaded += (_, __) => ViewModel.Dispose();

            ViewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SearchViewModel.ProgressText)) StatusRow.ProgressText = ViewModel.ProgressText;
            };
            StatusRow.ProgressText = ViewModel.ProgressText;
        }

        private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
            => ViewModel.OnQueryChanged(QueryBox.Text);

        // --- accelerators ---

        private void SearchPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // GamepadKeyboardMap also supplies the preferred label for switchable hints.
            var key = Core.GamepadKeyboardMap.Normalize(e.Key);

            // B is absent here - App's back chain owns it (HandleBack at the bottom of this
            // file, and Core/IBackHandler.cs for why).
            if (NamePrompt.IsOpen) return;
            if (ResultContextMenu.IsOpen) return;

            if (key == VirtualKey.GamepadView)
            {
                Frame.Navigate(typeof(NowPlayingPage));
                e.Handled = true;
            }
            else if (key == VirtualKey.GamepadMenu)
            {
                OpenResultContextMenu();
                e.Handled = true;
            }
            else if (key == VirtualKey.GamepadX && !string.IsNullOrEmpty(QueryBox.Text))
            {
                QueryBox.Text = string.Empty;
                QueryBox.Focus(FocusState.Programmatic);
                e.Handled = true;
            }
        }

        // --- activation ---

        private async void SongRow_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is SearchTrackRowViewModel row) await PlayTrackAsync(row);
        }

        private void ShelfTile_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is ShelfTileViewModel tile) ActivateTile(tile);
        }

        private void RecentQuery_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not string query) return;
            QueryBox.Text = query;
            QueryBox.Focus(FocusState.Programmatic);
        }

        private async void HeroButton_Click(object sender, RoutedEventArgs e)
        {
            switch (ViewModel.HeroItem)
            {
                case SearchTrackRowViewModel row: await PlayTrackAsync(row); break;
                case ShelfTileViewModel tile: ActivateTile(tile); break;
            }
        }

        /// <summary>
        /// Opening a container navigates; the shelf tile kinds map onto the destinations that
        /// already exist, so nothing new is introduced here. A Track tile cannot appear in
        /// these sections (songs render as rows), hence no case for it.
        /// </summary>
        private void ActivateTile(ShelfTileViewModel tile)
        {
            switch (tile.Kind)
            {
                case ShelfTileKind.Album when tile.Album != null:
                    Frame.Navigate(typeof(AlbumPage), tile.Album);
                    break;
                case ShelfTileKind.Artist when tile.Artist != null:
                    Frame.Navigate(typeof(ArtistPage), tile.Artist);
                    break;
                case ShelfTileKind.Playlist when tile.Playlist != null:
                    Frame.Navigate(typeof(PlaylistPage), tile.Playlist);
                    break;
            }
        }

        /// <summary>
        /// Plays one search result immediately.
        ///
        /// ⚠ Deliberately records NOTHING in Recently played. Phase G §05 scopes history to
        /// containers, and a bare track is not one. Noah has since asked for track-level
        /// history (design/ui-plan-search-e1.md §7) - that needs its own store, because
        /// PersonalLibraryStore rewrites the whole document per mutation and a per-song write
        /// rate would rewrite every playlist and like once per track. When that store lands,
        /// THIS is the call site that records a standalone play.
        /// </summary>
        private async System.Threading.Tasks.Task PlayTrackAsync(SearchTrackRowViewModel row)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = await engine.SetQueueAsync(new[] { new TrackMergeResult { Primary = row.Track, Candidates = row.AsCandidates() } });
                if (queued == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play this song.", Core.ErrorCodes.PlayQueueFailed);
                    return;
                }
                engine.Play();
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        // --- context menu ---

        private void OpenResultContextMenu()
        {
            _menuOriginContainer = FindAncestorContainer<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (_menuOriginContainer == null) return;

            switch (_menuOriginContainer.Content)
            {
                case SearchTrackRowViewModel row:
                    var track = new TrackMergeResult { Primary = row.Track, Candidates = row.AsCandidates() };
                    var personal = ((App)Application.Current).PersonalLibrary;
                    var primaryRef = new Personal.TrackReference { SourceId = row.Track.SourceId, TrackId = row.Track.Id };
                    var trackAlbum = TrackNavigationTargets.FindAlbum(_library, row.Album, row.Artist);
                    var trackArtist = TrackNavigationTargets.FindArtist(_library, row.Artist);
                    ResultContextMenu.Show(row.Title, row.Artist, TrackVerbMenuBuilder.Build(new TrackVerbActions
                    {
                        PlayNow = () => _ = PlayTrackAsync(row),
                        PlayNext = () => _ = QueueTrackAsync(row, playNext: true),
                        AddToQueue = () => _ = QueueTrackAsync(row, playNext: false),
                        IsLikedAtOpen = personal.IsLiked(primaryRef),
                        ToggleLike = () => _ = ToggleLikeAsync(track),
                        AddToPlaylist = () => ShowAddToPlaylist(track),
                        GoToAlbum = trackAlbum != null ? () => Frame.Navigate(typeof(AlbumPage), trackAlbum) : null,
                        GoToArtist = trackArtist != null ? () => Frame.Navigate(typeof(ArtistPage), trackArtist) : null,
                        TrackInformation = () => Frame.Navigate(typeof(TrackInfoPage), new TrackInfoRequest(row.Track, track.Candidates)),
                    }));
                    break;

                case ShelfTileViewModel { Kind: ShelfTileKind.Album, Album: { } album }:
                    ResultContextMenu.Show(album.Title, album.Artist, new List<ContextMenuItem>
                    {
                        new ContextMenuItem("Play now", () => _ = PlayAlbumNowAsync(album)),
                        new ContextMenuItem("Play next", () => _ = QueueAlbumAsync(album, playNext: true)),
                        new ContextMenuItem("Add to queue", () => _ = QueueAlbumAsync(album, playNext: false)),
                    });
                    break;

                case ShelfTileViewModel { Kind: ShelfTileKind.Artist, Artist: { } artist }:
                    ResultContextMenu.Show(artist.Name, artist.AlbumCount == 1 ? "1 album" : artist.AlbumCount + " albums", new List<ContextMenuItem>
                    {
                        new ContextMenuItem("View artist", () => Frame.Navigate(typeof(ArtistPage), artist)),
                    });
                    break;

                case ShelfTileViewModel { Kind: ShelfTileKind.Playlist, Playlist: { } playlist }:
                    ResultContextMenu.Show(playlist.Name, playlist.Entries.Count == 1 ? "1 song" : playlist.Entries.Count + " songs", new List<ContextMenuItem>
                    {
                        new ContextMenuItem("Open playlist", () => Frame.Navigate(typeof(PlaylistPage), playlist.PlaylistId)),
                    });
                    break;
            }
        }

        private void ResultContextMenu_Closed(object sender, EventArgs e)
        {
            // See FocusHelpers' header - the origin container can be recycled while the menu is
            // open and Focus() reports failure by returning false, not by throwing.
            bool refocused = _menuOriginContainer != null && _menuOriginContainer.Focus(FocusState.Programmatic);
            _menuOriginContainer = null;
            if (!refocused) QueryBox.Focus(FocusState.Programmatic);
        }

        private async System.Threading.Tasks.Task ToggleLikeAsync(TrackMergeResult track)
        {
            try
            {
                var (_, result) = await ((App)Application.Current).PersonalLibrary.ToggleLikeAsync(PersonalTrackResolver.ToLikeEntry(track));
                PlaybackErrorText.Text = result.Succeeded ? string.Empty : Core.ErrorCodes.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't save your change: {ex.Message}", Core.ErrorCodes.LikeSaveFailed);
            }
        }

        private void ShowAddToPlaylist(TrackMergeResult track)
        {
            var entry = PersonalTrackResolver.ToPlaylistEntry(track);
            var personal = ((App)Application.Current).PersonalLibrary;
            var items = new List<ContextMenuItem>
            {
                new ContextMenuItem("New playlist…", () => NamePrompt.Show("New playlist", string.Empty, name => _ = CreateWithTrackAsync(name, entry))),
            };
            foreach (var playlist in personal.Playlists)
            {
                string id = playlist.PlaylistId;
                items.Add(new ContextMenuItem(playlist.Name, () => _ = AddToPlaylistAsync(id, entry)));
            }
            ResultContextMenu.Show("Add to playlist", track.Primary.Title, items);
        }

        private async System.Threading.Tasks.Task AddToPlaylistAsync(string playlistId, Personal.PlaylistEntry entry)
        {
            var personal = ((App)Application.Current).PersonalLibrary;
            bool duplicate = personal.ContainsTrack(playlistId, entry);
            var result = await personal.AddEntriesAsync(playlistId, new[] { entry });
            PlaybackErrorText.Text = result.Succeeded
                ? (duplicate ? "That playlist already has this track; added another copy." : string.Empty)
                : Core.ErrorCodes.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        private async System.Threading.Tasks.Task CreateWithTrackAsync(string name, Personal.PlaylistEntry entry)
        {
            var (_, result) = await ((App)Application.Current).PersonalLibrary.CreatePlaylistAsync(name, new[] { entry });
            PlaybackErrorText.Text = result.Succeeded ? string.Empty : Core.ErrorCodes.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        private void NamePrompt_Closed(object sender, EventArgs e) => QueryBox.Focus(FocusState.Programmatic);

        private async System.Threading.Tasks.Task QueueTrackAsync(SearchTrackRowViewModel row, bool playNext)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var engine = ((App)Application.Current).PlaybackEngine;
                var items = new[] { new TrackMergeResult { Primary = row.Track, Candidates = row.AsCandidates() } };
                var (queued, error) = playNext ? await engine.InsertNextAsync(items) : await engine.AppendAsync(items);
                if (queued == 0) PlaybackErrorText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't queue: {error}" : "Couldn't queue this song.", Core.ErrorCodes.QueueRequestFailed);
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't queue: {ex.Message}", Core.ErrorCodes.QueueActionFailed);
            }
        }

        private async System.Threading.Tasks.Task PlayAlbumNowAsync(Album album)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var tracks = await _library.ResolveTracksAsync(album);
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

                // Phase G §05 - an album IS a container, so this one still records.
                var persist = await RecentPlayRecorder.AlbumAsync(((App)Application.Current).PersonalLibrary, album);
                if (!persist.Succeeded)
                {
                    PlaybackErrorText.Text = PersonalLibraryService.Annotate(
                        $"Couldn't save your change: {persist.ErrorMessage}", persist.Code);
                }
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        private async System.Threading.Tasks.Task QueueAlbumAsync(Album album, bool playNext)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var tracks = await _library.ResolveTracksAsync(album);
                if (tracks.Count == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate("Couldn't queue: this album has no tracks.", Core.ErrorCodes.TrackUnavailable);
                    return;
                }

                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = playNext ? await engine.InsertNextAsync(tracks) : await engine.AppendAsync(tracks);
                if (queued == 0) PlaybackErrorText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't queue: {error}" : "Couldn't queue this album.", Core.ErrorCodes.QueueRequestFailed);
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't queue: {ex.Message}", Core.ErrorCodes.QueueActionFailed);
            }
        }

        // --- overflow ---

        private void SeeAll_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is SearchSectionViewModel section)
            {
                section.IsExpanded = !section.IsExpanded;
            }
        }

        /// <summary>
        /// Realization-driven art loading, same as every other tile strip in the app - a shelf
        /// holds AlbumTileViewModel-style art that must be released on recycle or a long search
        /// session accumulates decoded bitmaps.
        /// </summary>
        private void ShelfStrip_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue)
            {
                if (args.Item is ShelfTileViewModel recycled) recycled.ReleaseArt();
                return;
            }
            if (args.Item is ShelfTileViewModel tile) tile.EnsureArtLoaded();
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

        /// <summary>This page's slice of App's back chain. See Core/IBackHandler.cs.</summary>
        public bool HandleBack()
        {
            if (NamePrompt.IsOpen) return NamePrompt.HandleBack();
            if (ResultContextMenu.IsOpen) { ResultContextMenu.HandleBack(); return true; }
            return false;
        }

    }
}
