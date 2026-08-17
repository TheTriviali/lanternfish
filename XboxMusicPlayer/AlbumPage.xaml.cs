using System;
using System.Collections.Generic;
using Windows.System;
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
    /// Phase 7a (see CHANGELOG.md / PHILOSOPHY.md §4.7, §9) - album detail. Navigated to with an
    /// Album (the grid's own merged row) as the parameter; AlbumViewModel does the actual
    /// TrackListCache.GetMergedTracksAsync work (§4.7's "playback fails over" made visible).
    /// </summary>
    public sealed partial class AlbumPage : Page, Core.IBackHandler
    {
        public AlbumViewModel? ViewModel { get; private set; }

        // Same purpose as BrowsePage's own field - see its doc comment.
        private ListViewItem? _menuOriginContainer;
        private readonly Random _shuffleRandom = new Random();
        private int _lastShuffleStartIndex = -1;

        public AlbumPage()
        {
            this.InitializeComponent();
            this.KeyDown += AlbumPage_KeyDown;
            // Controller-flakiness investigation (2026-08-07) - see FocusHelpers' own header.
            // The track list is filled asynchronously (TrackListCache), so it's very often
            // still empty when Loaded fires.
            this.Loaded += (_, __) => Core.FocusHelpers.EnsureListFocus(this, TrackListView);
            // Same discipline as BrowsePage/SettingsPage - see AlbumViewModel.Dispose's own
            // comment for why this exists while there's nothing to tear down yet.
            this.Unloaded += (_, __) =>
            {
                if (ViewModel != null) ViewModel.Tracks.CollectionChanged -= Tracks_CollectionChanged;
                ViewModel?.Dispose();
            };
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is Album album)
            {
                ViewModel = new AlbumViewModel(((App)Application.Current).Library!, album, ((App)Application.Current).PlaybackEngine);
                this.DataContext = ViewModel;
                ViewModel.Tracks.CollectionChanged += Tracks_CollectionChanged;
            }
        }

        private void Tracks_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => Core.FocusHelpers.EnsureListFocus(this, TrackListView);

        private void AlbumPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // GamepadKeyboardMap also supplies the preferred label for switchable hints.
            var key = Core.GamepadKeyboardMap.Normalize(e.Key);

            // Prompt first - it opens from the menu, so it can be the topmost overlay. Same
            // ordering and reasoning as BrowsePage/PlaylistPage's handlers.
            // B is absent from every branch below - App's back chain owns it (HandleBack at
            // the bottom of this file, and Core/IBackHandler.cs for why).
            if (NamePrompt.IsOpen) return;
            if (TrackContextMenu.IsOpen) return;

            switch (key)
            {
                case VirtualKey.GamepadX:
                    PlayAlbumFrom(0);
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadMenu:
                    OpenTrackContextMenu();
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadView:
                    // Same accelerator as every other screen (§9.2/§7's persistent-strip
                    // extraction) - jump to Now Playing without losing your place here (B
                    // still comes back to this exact album via the normal back stack).
                    Frame.Navigate(typeof(NowPlayingPage));
                    e.Handled = true;
                    break;
            }
        }

        // --- track context menu (design/ui-plan-context-menu.html) - song-scoped, not
        //     album-scoped: A on the row already plays the whole album starting here, so
        //     all three menu actions here act on just this one track. ---

        private void OpenTrackContextMenu()
        {
            _menuOriginContainer = FindAncestorContainer<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (ViewModel == null) return;
            if (_menuOriginContainer == null || TrackListView.ItemFromContainer(_menuOriginContainer) is not TrackRowViewModel row)
            {
                OpenAlbumContextMenu();
                return;
            }

            var track = row.Primary;
            var mergeResult = row.ToMergeResult(); // Phase B (HANDOFF.md) - carries the full candidate list, not just the winner, so these actions can fail over

            // Phase D - Like is per-TRACK, which is why it appears here and not on an album
            // tile's menu (see BrowsePage.OpenAlbumContextMenu's own note). The label reflects
            // current state rather than offering both: a track is either liked or not, and a
            // two-item Like/Unlike pair would leave one of them always inert.
            var personal = ((App)Application.Current).PersonalLibrary;
            var primaryRef = new Personal.TrackReference { SourceId = track.SourceId, TrackId = track.Id };
            bool isLiked = personal.IsLiked(primaryRef);

            var artist = TrackNavigationTargets.FindArtist(((App)Application.Current).Library!, track.Artist);
            var items = TrackVerbMenuBuilder.Build(new TrackVerbActions
            {
                PlayNow = () => _ = PlayTrackNowAsync(mergeResult),
                PlayNext = () => _ = QueueTrackAsync(mergeResult, playNext: true),
                AddToQueue = () => _ = QueueTrackAsync(mergeResult, playNext: false),
                IsLikedAtOpen = isLiked,
                ToggleLike = () => _ = ToggleLikeAsync(mergeResult),
                AddToPlaylist = () => ShowAddToPlaylist(mergeResult),
                GoToArtist = artist != null ? () => Frame.Navigate(typeof(ArtistPage), artist) : null,
                TrackInformation = () => Frame.Navigate(typeof(TrackInfoPage), new TrackInfoRequest(track, mergeResult.Candidates)),
            });
            TrackContextMenu.Show(track.Title, track.Artist, items);
        }

        private void OpenAlbumContextMenu()
        {
            if (ViewModel == null) return;
            var artist = TrackNavigationTargets.FindArtist(((App)Application.Current).Library!, ViewModel.Album.Artist);
            var items = new List<ContextMenuItem>
            {
                new ContextMenuItem("Play now", () => _ = PlayAlbumAsync(shuffle: false, startIndex: 0)),
                new ContextMenuItem("Play next", () => _ = QueueAlbumAsync(playNext: true)),
                new ContextMenuItem("Add to queue", () => _ = QueueAlbumAsync(playNext: false)),
                new ContextMenuItem("Add all to playlist…", ShowAddAlbumToPlaylist),
            };
            if (artist != null) items.Add(new ContextMenuItem("Go to artist", () => Frame.Navigate(typeof(ArtistPage), artist)));
            TrackContextMenu.Show(ViewModel.Title, ViewModel.Artist, items);
        }

        private async System.Threading.Tasks.Task ToggleLikeAsync(TrackMergeResult track)
        {
            if (ViewModel == null) return;
            var personal = ((App)Application.Current).PersonalLibrary;
            var (_, result) = await personal.ToggleLikeAsync(PersonalTrackResolver.ToLikeEntry(track));
            // Phase D's exit condition - a failed save is observable. Reuses this page's
            // existing error line rather than inventing a second status surface.
            ViewModel.ErrorText = result.Succeeded ? null : PersonalLibraryService.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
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

        private async System.Threading.Tasks.Task AddToPlaylistAsync(string playlistId, Personal.PlaylistEntry entry)
        {
            if (ViewModel == null) return;
            var personal = ((App)Application.Current).PersonalLibrary;
            bool duplicate = personal.ContainsTrack(playlistId, entry);
            var result = await personal.AddEntriesAsync(playlistId, new[] { entry });
            ViewModel.ErrorText = result.Succeeded
                ? (duplicate ? "That playlist already has this track; added another copy." : null)
                : PersonalLibraryService.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        private async System.Threading.Tasks.Task CreateWithTrackAsync(string name, Personal.PlaylistEntry entry)
        {
            if (ViewModel == null) return;
            var (_, result) = await ((App)Application.Current).PersonalLibrary.CreatePlaylistAsync(name, new[] { entry });
            ViewModel.ErrorText = result.Succeeded ? null : PersonalLibraryService.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        private void ShowAddAlbumToPlaylist()
        {
            if (ViewModel == null) return;
            var entries = new List<Personal.PlaylistEntry>(ViewModel.Tracks.Count);
            foreach (var row in ViewModel.Tracks) entries.Add(PersonalTrackResolver.ToPlaylistEntry(row.ToMergeResult()));
            if (entries.Count == 0)
            {
                ViewModel.ErrorText = Core.ErrorCodes.Annotate("Couldn't add this album: its tracks are still loading.", Core.ErrorCodes.TrackUnavailable);
                return;
            }

            var personal = ((App)Application.Current).PersonalLibrary;
            var items = new List<ContextMenuItem>
            {
                new ContextMenuItem("New playlist…", () => NamePrompt.Show("New playlist", string.Empty, name => _ = CreateWithTracksAsync(name, entries))),
            };
            foreach (var playlist in personal.Playlists)
            {
                string id = playlist.PlaylistId;
                items.Add(new ContextMenuItem(playlist.Name, () => _ = AddTracksToPlaylistAsync(id, entries)));
            }
            TrackContextMenu.Show("Add album to playlist", ViewModel.Title, items);
        }

        private async System.Threading.Tasks.Task AddTracksToPlaylistAsync(string playlistId, IReadOnlyList<Personal.PlaylistEntry> entries)
        {
            if (ViewModel == null) return;
            var personal = ((App)Application.Current).PersonalLibrary;
            bool containsExistingTrack = false;
            foreach (var entry in entries)
            {
                if (!personal.ContainsTrack(playlistId, entry)) continue;
                containsExistingTrack = true;
                break;
            }

            var result = await personal.AddEntriesAsync(playlistId, entries);
            ViewModel.ErrorText = result.Succeeded
                ? (containsExistingTrack ? "That playlist already has part of this album; added the tracks anyway." : null)
                : PersonalLibraryService.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        private async System.Threading.Tasks.Task CreateWithTracksAsync(string name, IReadOnlyList<Personal.PlaylistEntry> entries)
        {
            if (ViewModel == null) return;
            var (_, result) = await ((App)Application.Current).PersonalLibrary.CreatePlaylistAsync(name, entries);
            ViewModel.ErrorText = result.Succeeded ? null : PersonalLibraryService.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        private void NamePrompt_Closed(object sender, EventArgs e)
            => Core.FocusHelpers.EnsureListFocus(this, TrackListView);

        private void TrackContextMenu_Closed(object sender, EventArgs e)
        {
            // See FocusHelpers' header - the origin container can be stale and Focus() fails
            // silently, not by exception, so its return value has to actually be checked.
            bool refocused = _menuOriginContainer != null && _menuOriginContainer.Focus(FocusState.Programmatic);
            _menuOriginContainer = null;
            if (!refocused) Core.FocusHelpers.EnsureListFocus(this, TrackListView);
        }

        private async System.Threading.Tasks.Task PlayTrackNowAsync(TrackMergeResult track)
        {
            if (ViewModel == null) return;
            try
            {
                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = await engine.SetQueueAsync(new[] { track });
                if (queued == 0)
                {
                    ViewModel.ErrorText = Core.ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play this track.", Core.ErrorCodes.PlayQueueFailed);
                    return;
                }
                ViewModel.ErrorText = null;
                engine.Play();
            }
            catch (Exception ex)
            {
                ViewModel.ErrorText = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        private async System.Threading.Tasks.Task QueueTrackAsync(TrackMergeResult track, bool playNext)
        {
            if (ViewModel == null) return;
            try
            {
                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = playNext
                    ? await engine.InsertNextAsync(new[] { track })
                    : await engine.AppendAsync(new[] { track });
                ViewModel.ErrorText = queued == 0
                    ? Core.ErrorCodes.Annotate(error != null ? $"Couldn't queue: {error}" : "Couldn't queue this track.", Core.ErrorCodes.QueueRequestFailed)
                    : null;
            }
            catch (Exception ex)
            {
                ViewModel.ErrorText = Core.ErrorCodes.Annotate($"Couldn't queue: {ex.Message}", Core.ErrorCodes.QueueActionFailed);
            }
        }

        private async System.Threading.Tasks.Task QueueAlbumAsync(bool playNext)
        {
            if (ViewModel == null) return;
            if (ViewModel.Tracks.Count == 0)
            {
                ViewModel.ErrorText = Core.ErrorCodes.Annotate("Couldn't queue this album: its tracks are still loading.", Core.ErrorCodes.TrackUnavailable);
                return;
            }

            var tracks = new List<TrackMergeResult>(ViewModel.Tracks.Count);
            foreach (var row in ViewModel.Tracks) tracks.Add(row.ToMergeResult());
            try
            {
                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = playNext ? await engine.InsertNextAsync(tracks) : await engine.AppendAsync(tracks);
                ViewModel.ErrorText = queued == 0
                    ? Core.ErrorCodes.Annotate(error != null ? $"Couldn't queue: {error}" : "Couldn't queue this album.", Core.ErrorCodes.QueueRequestFailed)
                    : null;
            }
            catch (Exception ex)
            {
                ViewModel.ErrorText = Core.ErrorCodes.Annotate($"Couldn't queue: {ex.Message}", Core.ErrorCodes.QueueActionFailed);
            }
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

        // A = play track (§9.2) - ListView.IsItemClickEnabled already fires this for
        // Enter/Space/gamepad-A on a focused row, same free platform behaviour the Library
        // grid relies on for "open album".
        private void TrackListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (ViewModel == null || e.ClickedItem is not TrackRowViewModel row) return;
            int index = 0;
            foreach (var t in ViewModel.Tracks)
            {
                if (ReferenceEquals(t, row)) break;
                index++;
            }
            PlayAlbumFrom(index);
        }

        private void PlayButton_Click(object sender, RoutedEventArgs e) => _ = PlayAlbumAsync(shuffle: false, startIndex: 0);

        private void ShuffleButton_Click(object sender, RoutedEventArgs e)
            => _ = PlayAlbumAsync(shuffle: true, startIndex: NextShuffleStartIndex());

        /// <summary>
        /// Album Shuffle chooses the first song itself instead of always handing index zero to
        /// MediaPlaybackList. Avoiding the immediately previous roll when possible also makes
        /// repeated presses feel like a shuffle rather than a sticky button, without changing
        /// PlaybackEngine's platform-owned shuffle order for the rest of the queue.
        /// </summary>
        private int NextShuffleStartIndex()
        {
            int count = ViewModel?.Tracks.Count ?? 0;
            if (count <= 1) return 0;

            int next = _shuffleRandom.Next(count);
            if (next == _lastShuffleStartIndex)
            {
                next = (next + _shuffleRandom.Next(1, count)) % count;
            }
            _lastShuffleStartIndex = next;
            return next;
        }

        private void ArtistButton_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            var artist = TrackNavigationTargets.FindArtist(((App)Application.Current).Library!, ViewModel.Album.Artist);
            // Unlike the menu's Go to artist - which is simply absent when there is no target -
            // this button is always on screen, so a miss has to say something. Silently doing
            // nothing is the "pressed A and nothing happened" case ContextMenuItem.IsInvokable
            // exists to prevent; the same standard applies to a focusable button.
            if (artist == null)
            {
                ViewModel.ErrorText = Core.ErrorCodes.Annotate("Couldn't open the artist: nothing in your library is filed under this album's artist.", Core.ErrorCodes.NavigationTargetUnavailable);
                return;
            }
            Frame.Navigate(typeof(ArtistPage), artist);
        }

        private void PlayAlbumFrom(int startIndex) => _ = PlayAlbumAsync(shuffle: false, startIndex);

        private async System.Threading.Tasks.Task PlayAlbumAsync(bool shuffle, int startIndex)
        {
            if (ViewModel == null || ViewModel.Tracks.Count == 0) return;
            try
            {
                var tracks = new List<TrackMergeResult>(ViewModel.Tracks.Count);
                foreach (var row in ViewModel.Tracks) tracks.Add(row.ToMergeResult());

                var engine = ((App)Application.Current).PlaybackEngine;
                engine.Shuffle = shuffle;
                var (queued, error) = await engine.SetQueueAsync(tracks, startIndex);
                if (queued == 0)
                {
                    // Previously a bare catch{} here meant "nothing plays, nothing shown" -
                    // exactly what Noah hit trying to play a local track. Reuses the same
                    // ErrorText this page already shows for a failed track-list load.
                    ViewModel.ErrorText = Core.ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play this album.", Core.ErrorCodes.PlayQueueFailed);
                    return;
                }
                ViewModel.ErrorText = null;
                engine.Play();

                // Phase G §05 - the album container started playing. Recorded here as well as on
                // Browse's grid because these are two genuinely different entry points to the
                // same statement of intent, and RecentPlayRecorder is what keeps the container
                // key derivation identical between them.
                var persist = await RecentPlayRecorder.AlbumAsync(((App)Application.Current).PersonalLibrary, ViewModel.Album);
                if (!persist.Succeeded)
                {
                    ViewModel.ErrorText = Core.Library.PersonalLibraryService.Annotate(
                        $"Couldn't save your change: {persist.ErrorMessage}", persist.Code);
                }
            }
            catch (Exception ex)
            {
                ViewModel.ErrorText = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        /// <summary>This page's slice of App's back chain - prompt over menu, then let the Frame pop. See Core/IBackHandler.cs.</summary>
        public bool HandleBack()
        {
            if (NamePrompt.IsOpen) return NamePrompt.HandleBack();
            if (TrackContextMenu.IsOpen) { TrackContextMenu.HandleBack(); return true; }
            return false;
        }

    }
}
