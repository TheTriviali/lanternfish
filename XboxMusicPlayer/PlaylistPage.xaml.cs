using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Lanternfish.Core.Library;
using Lanternfish.Personal;
using Lanternfish.ViewModels;

namespace Lanternfish
{
    /// <summary>
    /// Phase D (design/ui-plan-artists-songs-jumpbar.html §05) - one playlist's detail view.
    /// Navigated to with the playlist's id (a string), not the Playlist object itself:
    /// a Playlist is immutable and replaced wholesale on every edit
    /// (PersonalLibraryService.ReplacePlaylistAsync), so a captured instance would be stale
    /// the moment anything changed. The id is the only stable handle.
    /// </summary>
    public sealed partial class PlaylistPage : Page, Core.IBackHandler
    {
        public PlaylistDetailViewModel? ViewModel { get; private set; }

        private ListViewItem? _menuOriginContainer;

        private PersonalLibraryService Personal => ((App)Application.Current).PersonalLibrary;
        private MusicLibrary Library => ((App)Application.Current).Library!;

        public PlaylistPage()
        {
            this.InitializeComponent();
            this.KeyDown += PlaylistPage_KeyDown;
            this.Unloaded += (_, __) =>
            {
                if (ViewModel != null)
                {
                    ViewModel.Deleted -= OnPlaylistDeleted;
                    ViewModel.Entries.CollectionChanged -= Entries_CollectionChanged;
                    ViewModel.Dispose();
                }
            };
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is not string playlistId) return;

            ViewModel = new PlaylistDetailViewModel(Personal, Library, playlistId);
            this.DataContext = ViewModel;
            ViewModel.Deleted += OnPlaylistDeleted;
            ViewModel.Entries.CollectionChanged += Entries_CollectionChanged;

            _ = this.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal,
                () => Core.FocusHelpers.EnsureListFocus(this, EntriesListView));
        }

        private void Entries_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => Core.FocusHelpers.EnsureListFocus(this, EntriesListView);

        // The playlist was deleted (from this page's own Menu > Delete, most likely) - there
        // is nothing left to show, so leave rather than render a detail view of a ghost.
        private void OnPlaylistDeleted(object? sender, EventArgs e)
        {
            if (Frame.CanGoBack) Frame.GoBack();
        }

        private void PlaylistPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            var key = Core.GamepadKeyboardMap.Normalize(e.Key);

            // Prompt first, then menu - the rename prompt opens from the menu, so it can be
            // the topmost overlay. Same ordering and reasoning as BrowsePage's handler.
            // B is absent from every branch below - App's back chain owns it (HandleBack at
            // the bottom of this file, and Core/IBackHandler.cs for why).
            if (NamePrompt.IsOpen) return;
            if (EntryContextMenu.IsOpen) return;

            switch (key)
            {
                case VirtualKey.GamepadMenu:
                    OpenEntryContextMenu();
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadView:
                    Frame.Navigate(typeof(NowPlayingPage));
                    e.Handled = true;
                    break;

                // LB/RB = reorder, the app-wide "cycle/reorder" convention (CLAUDE.md's
                // gamepad map) and the same meaning the queue panel already gives them on a
                // row list - design doc §05 asks for exactly this rather than a new binding.
                case VirtualKey.GamepadLeftShoulder:
                    _ = MoveFocusedEntryAsync(-1);
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadRightShoulder:
                    _ = MoveFocusedEntryAsync(1);
                    e.Handled = true;
                    break;
            }
        }

        // --- playback ---

        private void PlayButton_Click(object sender, RoutedEventArgs e) => _ = PlayAsync(shuffle: false, startIndex: 0);
        private void ShuffleButton_Click(object sender, RoutedEventArgs e) => _ = PlayAsync(shuffle: true, startIndex: 0);

        private void EntriesListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (ViewModel == null || e.ClickedItem is not PersonalTrackRowViewModel row) return;
            int index = ViewModel.Entries.IndexOf(row);
            if (index >= 0) _ = PlayAsync(shuffle: false, startIndex: index);
        }

        private async Task PlayAsync(bool shuffle, int startIndex)
        {
            if (ViewModel == null) return;
            StatusText.Text = string.Empty;
            try
            {
                var entries = new List<PersonalTrackResolver.Entry>(ViewModel.Entries.Count);
                foreach (var row in ViewModel.Entries) entries.Add(row.ToResolverEntry());

                var queue = await PersonalTrackResolver.ToQueueAsync(Library, entries);
                if (queue.Count == 0)
                {
                    StatusText.Text = Core.ErrorCodes.Annotate("Couldn't play: nothing in this playlist is available right now.", Core.ErrorCodes.TrackUnavailable);
                    return;
                }

                var engine = ((App)Application.Current).PlaybackEngine;
                // Set before queueing so the FIRST track honours it - MediaPlaybackList picks
                // its traversal start when items are added, so shuffling afterwards would
                // always begin at entry 0 and only shuffle from the second track on.
                engine.Shuffle = shuffle;

                var (queued, error) = await engine.SetQueueAsync(queue, startIndex);
                if (queued == 0)
                {
                    StatusText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play this playlist.", Core.ErrorCodes.PlayQueueFailed);
                    return;
                }
                engine.Play();

                // Phase G §05 - one of the four container-play sites. Only after playback
                // actually started, and its PersistResult is surfaced like every other one
                // (Noah's call: history writes get an error code, not an exemption from Phase D's
                // "every persist failure is observable" rule).
                var personal = ((App)Application.Current).PersonalLibrary;
                var playlist = personal.FindPlaylist(ViewModel.PlaylistId);
                if (playlist != null)
                {
                    var persist = await ViewModels.RecentPlayRecorder.PlaylistAsync(personal, playlist);
                    if (!persist.Succeeded)
                    {
                        StatusText.Text = Core.Library.PersonalLibraryService.Annotate(
                            $"Couldn't save your change: {persist.ErrorMessage}", persist.Code);
                    }
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        // --- edit ---

        private PersonalTrackRowViewModel? FocusedRow()
        {
            var container = FindAncestorContainer<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (container == null) return null;
            return EntriesListView.ItemFromContainer(container) as PersonalTrackRowViewModel;
        }

        private async Task MoveFocusedEntryAsync(int direction)
        {
            if (ViewModel == null) return;
            var row = FocusedRow();
            if (row == null) return;

            int from = ViewModel.Entries.IndexOf(row);
            int to = from + direction;
            if (from < 0 || to < 0 || to >= ViewModel.Entries.Count) return;

            ReportPersist(await Personal.MoveEntryAsync(ViewModel.PlaylistId, from, to));

            // PlaylistDetailViewModel rebuilds its rows wholesale after an edit (see its own
            // header for why that's correct here), so the container the player was on is gone.
            // Re-focusing the row's NEW index is what makes a held LB/RB actually walk an
            // entry up the list instead of losing focus after one press - the same bug
            // HANDOFF.md's Settings-reorder item describes, fixed up front rather than found
            // on hardware. Deferred a tick because the container at the new index isn't
            // realized synchronously after the rebuild.
            _ = this.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (EntriesListView.ContainerFromIndex(to) is Control c) c.Focus(FocusState.Programmatic);
            });
        }

        private void OpenEntryContextMenu()
        {
            if (ViewModel == null) return;

            _menuOriginContainer = FindAncestorContainer<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            var row = _menuOriginContainer != null
                ? EntriesListView.ItemFromContainer(_menuOriginContainer) as PersonalTrackRowViewModel
                : null;

            var items = new List<ContextMenuItem>();

            if (row != null)
            {
                int index = ViewModel.Entries.IndexOf(row);
                var entry = row.ToResolverEntry();
                var album = TrackNavigationTargets.FindAlbum(Library, row.Album, row.Artist);
                var artist = TrackNavigationTargets.FindArtist(Library, row.Artist);
                bool isLiked = row.Candidates.Count > 0 && Personal.IsLiked(row.Candidates[0]);
                items.AddRange(TrackVerbMenuBuilder.Build(new TrackVerbActions
                {
                    PlayNow = () => _ = PlayRowNowAsync(row),
                    PlayNext = () => _ = QueueRowAsync(row, playNext: true),
                    AddToQueue = () => _ = QueueRowAsync(row, playNext: false),
                    IsLikedAtOpen = isLiked,
                    ToggleLike = () => _ = ToggleLikeAsync(entry),
                    AddToPlaylist = () => ShowAddToPlaylist(entry),
                    GoToAlbum = album != null ? () => Frame.Navigate(typeof(AlbumPage), album) : null,
                    GoToArtist = artist != null ? () => Frame.Navigate(typeof(ArtistPage), artist) : null,
                    TrackInformation = () => Frame.Navigate(typeof(TrackInfoPage), TrackInfoRequest.FromReferences(row.Title, row.Artist, row.Album, row.Duration, row.Candidates)),
                }));
                items.Add(new ContextMenuItem("Play from here", () => _ = PlayAsync(shuffle: false, startIndex: Math.Max(0, index))));
                items.Add(new ContextMenuItem("Move to top", () => _ = MoveEntryToTopAsync(index)));
                items.Add(new ContextMenuItem("Remove from playlist", () => _ = RemoveEntryAsync(row.EntryId)));
            }

            // Playlist-scoped actions are always offered, even with no row focused (an empty
            // playlist still needs to be renameable and deletable). The caption is load-bearing
            // rather than decorative: the shared track verbs above already spend the labels
            // "Play next" and "Add to queue" on the focused ROW, so without a scope divider this
            // menu offers each of them twice with nothing to tell them apart. Same one-press,
            // no-ambiguity shape Phase G established for shelves and the Player's "Queue ▸".
            if (row != null) items.Add(ContextMenuItem.Section("Playlist ▸"));
            items.Add(new ContextMenuItem("Play next", () => _ = QueuePlaylistAsync(playNext: true)));
            items.Add(new ContextMenuItem("Add to queue", () => _ = QueuePlaylistAsync(playNext: false)));
            items.Add(new ContextMenuItem("Rename playlist…", () => NamePrompt.Show("Rename playlist", ViewModel.Name, name => _ = RenameAsync(name))));
            items.Add(new ContextMenuItem("Delete playlist", () => _ = DeleteAsync()));

            EntryContextMenu.Show(row?.Title ?? ViewModel.Name, row?.Artist ?? ViewModel.SubtitleText, items);
        }

        private async Task PlayRowNowAsync(PersonalTrackRowViewModel row)
        {
            StatusText.Text = string.Empty;
            try
            {
                var queue = await PersonalTrackResolver.ToQueueAsync(Library, new[] { row.ToResolverEntry() });
                if (queue.Count == 0)
                {
                    StatusText.Text = Core.ErrorCodes.Annotate("Couldn't play this track: it is unavailable right now.", Core.ErrorCodes.TrackUnavailable);
                    return;
                }
                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = await engine.SetQueueAsync(queue);
                if (queued == 0)
                {
                    StatusText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play this track.", Core.ErrorCodes.PlayQueueFailed);
                    return;
                }
                engine.Play();
            }
            catch (Exception ex)
            {
                StatusText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        private async Task QueueRowAsync(PersonalTrackRowViewModel row, bool playNext)
        {
            StatusText.Text = string.Empty;
            try
            {
                var queue = await PersonalTrackResolver.ToQueueAsync(Library, new[] { row.ToResolverEntry() });
                if (queue.Count == 0)
                {
                    StatusText.Text = Core.ErrorCodes.Annotate("Couldn't queue this track: it is unavailable right now.", Core.ErrorCodes.TrackUnavailable);
                    return;
                }
                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = playNext ? await engine.InsertNextAsync(queue) : await engine.AppendAsync(queue);
                if (queued == 0) StatusText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't queue: {error}" : "Couldn't queue this track.", Core.ErrorCodes.QueueRequestFailed);
            }
            catch (Exception ex)
            {
                StatusText.Text = Core.ErrorCodes.Annotate($"Couldn't queue: {ex.Message}", Core.ErrorCodes.QueueActionFailed);
            }
        }

        private async Task QueuePlaylistAsync(bool playNext)
        {
            if (ViewModel == null) return;
            StatusText.Text = string.Empty;
            try
            {
                var entries = new List<PersonalTrackResolver.Entry>(ViewModel.Entries.Count);
                foreach (var row in ViewModel.Entries) entries.Add(row.ToResolverEntry());
                var queue = await PersonalTrackResolver.ToQueueAsync(Library, entries);
                if (queue.Count == 0)
                {
                    StatusText.Text = Core.ErrorCodes.Annotate("Couldn't queue: nothing in this playlist is available right now.", Core.ErrorCodes.TrackUnavailable);
                    return;
                }
                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = playNext ? await engine.InsertNextAsync(queue) : await engine.AppendAsync(queue);
                if (queued == 0) StatusText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't queue: {error}" : "Couldn't queue this playlist.", Core.ErrorCodes.QueueRequestFailed);
            }
            catch (Exception ex)
            {
                StatusText.Text = Core.ErrorCodes.Annotate($"Couldn't queue: {ex.Message}", Core.ErrorCodes.QueueActionFailed);
            }
        }

        private async Task ToggleLikeAsync(PersonalTrackResolver.Entry entry)
        {
            var (_, result) = await Personal.ToggleLikeAsync(PersonalTrackResolver.ToLikeEntry(entry));
            ReportPersist(result);
        }

        private void ShowAddToPlaylist(PersonalTrackResolver.Entry source)
        {
            var entry = PersonalTrackResolver.ToPlaylistEntry(source);
            var items = new List<ContextMenuItem>
            {
                new ContextMenuItem("New playlist…", () => NamePrompt.Show("New playlist", string.Empty, name => _ = CreateWithEntryAsync(name, entry))),
            };
            foreach (var playlist in Personal.Playlists)
            {
                string id = playlist.PlaylistId;
                items.Add(new ContextMenuItem(playlist.Name, () => _ = AddEntryAsync(id, entry)));
            }
            EntryContextMenu.Show("Add to playlist", source.Title, items);
        }

        private async Task AddEntryAsync(string playlistId, PlaylistEntry entry)
        {
            bool duplicate = Personal.ContainsTrack(playlistId, entry);
            var result = await Personal.AddEntriesAsync(playlistId, new[] { entry });
            ReportPersist(result);
            if (result.Succeeded && duplicate) StatusText.Text = "That playlist already has this track; added another copy.";
        }

        private async Task CreateWithEntryAsync(string name, PlaylistEntry entry)
        {
            var (_, result) = await Personal.CreatePlaylistAsync(name, new[] { entry });
            ReportPersist(result);
        }

        private async Task MoveEntryToTopAsync(int index)
        {
            if (ViewModel == null || index <= 0) return;
            ReportPersist(await Personal.MoveEntryAsync(ViewModel.PlaylistId, index, 0));
        }

        private async Task RemoveEntryAsync(string entryId)
        {
            if (ViewModel == null) return;
            ReportPersist(await Personal.RemoveEntryAsync(ViewModel.PlaylistId, entryId));
        }

        private async Task RenameAsync(string name)
        {
            if (ViewModel == null) return;
            ReportPersist(await Personal.RenamePlaylistAsync(ViewModel.PlaylistId, name));
        }

        private async Task DeleteAsync()
        {
            if (ViewModel == null) return;
            var result = await Personal.DeletePlaylistAsync(ViewModel.PlaylistId);
            // On success the view-model's Deleted event navigates back; only a FAILURE has
            // anything left to say on a page that's about to disappear.
            if (!result.Succeeded) ReportPersist(result);
        }

        /// <summary>Phase D's exit condition - a failed save is observable, never swallowed. See PersonalLibraryService's header.</summary>
        private void ReportPersist(PersistResult result)
            => StatusText.Text = result.Succeeded ? string.Empty : Core.ErrorCodes.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);

        private void EntryContextMenu_Closed(object sender, EventArgs e)
        {
            bool refocused = _menuOriginContainer != null && _menuOriginContainer.Focus(FocusState.Programmatic);
            _menuOriginContainer = null;
            if (!refocused) Core.FocusHelpers.EnsureListFocus(this, EntriesListView);
        }

        private void NamePrompt_Closed(object sender, EventArgs e)
            => Core.FocusHelpers.EnsureListFocus(this, EntriesListView);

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

        /// <summary>This page's slice of App's back chain - prompt over menu, then let the Frame pop. See Core/IBackHandler.cs.</summary>
        public bool HandleBack()
        {
            if (NamePrompt.IsOpen) return NamePrompt.HandleBack();
            if (EntryContextMenu.IsOpen) { EntryContextMenu.HandleBack(); return true; }
            return false;
        }

    }
}
