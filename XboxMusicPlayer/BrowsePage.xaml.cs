using System;
using System.Collections.Generic;
using System.Linq;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.ViewModels;
using Lanternfish.Playback;

namespace Lanternfish
{
    /// <summary>
    /// Phase G (design/ui-plan-home.html §07) - Browse, formerly BrowsePage. Same page, same
    /// content views, same tile math; what changed is that it is no longer the app's landing
    /// screen and no longer owns the top-level chrome.
    ///
    /// Its Albums/Artists/My Music mode switch and My Music's sub-tab strip are BOTH gone,
    /// replaced by one subcategory row over a single <see cref="BrowseCategory"/> - see that
    /// enum's own header for why collapsing a mode plus an independent sub-tab into one field
    /// is the whole safety argument, not a tidying pass. The top-level tabs, the gear and the
    /// profile moved to Controls/TopNavControl.xaml, shared with Home and Search.
    ///
    /// Still owns the gamepad accelerators that aren't free XAML/GridView behaviour: X (play the
    /// focused thing now, skipping the detail page), Y (search), View (Now Playing), LB/RB (jump
    /// bar previous/next non-empty letter), Menu (contextual overflow). A is NOT hand-wired -
    /// GridView.IsItemClickEnabled already fires ItemClick for Enter/Space/gamepad-A on a
    /// focused item, platform-wide, for free.
    /// </summary>
    public sealed partial class BrowsePage : Page, Core.IBackHandler
    {
        public LibraryViewModel ViewModel { get; }

        // Set right before AlbumContextMenu.Show and consumed in AlbumContextMenu_Closed -
        // the menu takes gamepad focus away from whichever GridViewItem was focused when
        // Menu was pressed, so closing it needs to hand focus back to that same container
        // rather than leaving it stranded nowhere.
        private GridViewItem? _menuOriginContainer;

        // Phase D - My Music's Liked Songs is a ListView, so its origin container is a
        // ListViewItem, not a GridViewItem. Kept as a second field rather than widening the
        // one above to Control: AlbumContextMenu_Closed has to try exactly one of them, and a
        // single loosely-typed field would make "which view did this come from" ambiguous at
        // the moment focus needs handing back.
        private ListViewItem? _menuOriginListItem;

        public BrowsePage()
        {
            this.InitializeComponent();
            ViewModel = new LibraryViewModel(GetOrCreateLibrary(), ((App)Application.Current).PersonalLibrary, ((App)Application.Current).PlaybackEngine);
            this.DataContext = ViewModel;
            this.KeyDown += BrowsePage_KeyDown;
            JumpBar.LetterActivated += JumpBar_LetterActivated;
            ViewModel.PropertyChanged += ViewModel_PropertyChanged;
            RefreshSubcategoryVisuals();

            // §6.2's sticky toggle - applied here (not just read once at construction) so a
            // change made in Settings is reflected the moment this page is navigated back to,
            // without needing the control re-created. (Now-playing strip logic moved to
            // Controls/NowPlayingStripControl.xaml - it owns its own Loaded/Unloaded-scoped
            // timer, see this page's XAML for the <controls:NowPlayingStripControl/> usage.)
            this.Loaded += (_, __) => AmbientVisualizer.IsHighFrameRate = Core.AmbientVisualizerSettings.HighFrameRate;

            // Controller-flakiness investigation (2026-08-07) - see FocusHelpers' own header.
            // The grid is very often still empty when Loaded fires (a crawl publishing its
            // first page takes real time), so checking once on Loaded isn't enough - re-check
            // every time the displayed list actually changes shape. Phase C: both grids need
            // this now, not just Albums - whichever is the active mode's grid at the time.
            this.Loaded += (_, __) => Core.FocusHelpers.EnsureListFocus(this, ActiveGrid);

            // Land on the CONTENT, not on the nav row (Noah, 2026-08-08: "when opening the
            // browse tab maybe land on the topmost actual element to save time"). This is a
            // separate call from EnsureListFocus above and not a replacement for it - see
            // FocusHelpers.FocusContentOnEntry's header for why that one can never do this job:
            // the nav row is the first tab stop, so the page always technically "has focus" by
            // the time either runs. Re-run from the same collection-changed handlers, because
            // the grid is usually still empty at Loaded.
            this.Loaded += (_, __) => FocusContentOnEntry();
            ViewModel.DisplayedAlbums.CollectionChanged += DisplayedAlbums_CollectionChanged;
            ViewModel.DisplayedArtists.CollectionChanged += DisplayedArtists_CollectionChanged;

            // Same line SettingsPage already has, and the fix for the 4GB+ memory climb Noah
            // hit adding his Subsonic server: BrowsePage is rebuilt on EVERY navigation back to
            // it (NavigationCacheMode is the default Disabled), and each LibraryViewModel
            // subscribes to three events on the app-lifetime MusicLibrary singleton. Without
            // this Dispose, every past LibraryViewModel - and, through DisplayedAlbums, one
            // decoded BitmapImage per album in the whole library - stayed reachable forever.
            this.Unloaded += (_, __) =>
            {
                ViewModel.DisplayedAlbums.CollectionChanged -= DisplayedAlbums_CollectionChanged;
                ViewModel.DisplayedArtists.CollectionChanged -= DisplayedArtists_CollectionChanged;
                JumpBar.LetterActivated -= JumpBar_LetterActivated;
                ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
                ViewModel.Dispose();
            };
        }

        /// <summary>
        /// Phase G - Home's Liked Songs tile navigates here with a category, so Browse can be
        /// opened directly onto a subcategory rather than onto whatever was last persisted.
        /// An absent or wrong-typed parameter leaves the persisted category alone, which is
        /// §07's "Browse remembers its last subcategory" behaviour.
        /// </summary>
        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is BrowseCategory category) ViewModel.Category = category;
        }

        // The subcategory row's selected visual isn't bindable (its tabs are literal XAML
        // ListViewItems with no backing collection - see RefreshSubcategoryVisuals), so it has
        // to be re-applied whenever the one field that decides it changes.
        private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LibraryViewModel.Category)) RefreshSubcategoryVisuals();
        }

        /// <summary>
        /// Whichever list/grid the active mode+sub-tab is currently showing. Every place that
        /// used to hardcode AlbumGridView for "the" content view goes through this - focus
        /// restoration, jump-bar scrolling, and the context menu's origin lookup all have to
        /// follow the mode switch or they silently act on a collapsed view.
        /// </summary>
        private ListViewBase ActiveGrid => ViewModel.Category switch
        {
            BrowseCategory.Artists => ArtistGridView,
            BrowseCategory.Songs => SongsListView,
            BrowseCategory.LikedSongs => LikedSongsListView,
            BrowseCategory.Playlists => PlaylistGridView,
            _ => AlbumGridView,
        };

        private PersonalLibraryService Personal => ((App)Application.Current).PersonalLibrary;

        private void DisplayedAlbums_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (!AppForegroundState.IsForeground || ViewModel.IsArtists) return;
            Core.FocusHelpers.EnsureListFocus(this, AlbumGridView);
            FocusContentOnEntry();
        }

        private void DisplayedArtists_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (!AppForegroundState.IsForeground || !ViewModel.IsArtists) return;
            Core.FocusHelpers.EnsureListFocus(this, ArtistGridView);
            FocusContentOnEntry();
        }

        /// <summary>
        /// Claims focus for the active grid while focus is still on the shared chrome. Guarded by
        /// a one-shot flag so it applies to ENTERING the page only: a crawl raises this same
        /// collection-changed path roughly once a second for its whole duration, and re-claiming
        /// focus on each of those would drag the player back to the grid mid-navigation.
        /// </summary>
        private bool _entryFocusDone;

        private void FocusContentOnEntry()
        {
            if (_entryFocusDone) return;
            var grid = ActiveGrid;
            if (grid.Items.Count == 0) return;
            _entryFocusDone = true;
            Core.FocusHelpers.FocusContentOnEntry(grid, TopNav);
        }

        private static Core.Library.MusicLibrary GetOrCreateLibrary()
        {
            // App.EnsureLibrary() always runs (OnLaunchedCore) before BrowsePage is navigated
            // to - see App.xaml.cs's own comment on Library's nullability contract. The "!"
            // documents that, matching how the pre-7a spike code already relied on it.
            return ((App)Application.Current).Library!;
        }

        // --- §9.2's controller map: the accelerators GridView doesn't give for free ---

        private void BrowsePage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // GamepadKeyboardMap also supplies the preferred label for switchable hints.
            var key = Core.GamepadKeyboardMap.Normalize(e.Key);

            // Checked first, unconditionally - same discipline every other modal-overlay
            // KeyDown handler in this app uses (NowPlayingPage's queue panel, SettingsPage's
            // View check) - B closes the menu instead of falling through to whatever else B
            // would normally do (here, nothing else handles B anyway; it's free via
            // SystemNavigationManager, so this only intercepts it while the menu is open).
            // The text prompt is checked before the menu because it can be open ON TOP of it
            // ("Add to playlist… > New playlist…"), so it's the one that owns B in that state.
            // It also swallows every other key: the field is focused and the player is typing,
            // so X/Y/Menu must not fire page accelerators mid-word.
            // B is absent from every branch below - App's back chain owns it (HandleBack at the
            // bottom of this file, and Core/IBackHandler.cs for why).
            if (NamePrompt.IsOpen) return;
            if (AlbumContextMenu.IsOpen) return;

            // Phase C (design doc §03/06): while gamepad focus is anywhere inside the
            // jump-bar rail, B means "cancel back to the grid" instead of the page's normal
            // Back-navigation meaning. D-pad/stick left out of the rail is NOT special-cased
            // - the rail sits to the right of the grid, so the platform's own XYFocus
            // geometry already lands back on the grid's rightmost column for free.
            //
            // That step now lives in HandleBack rather than here, with App's back chain, but the
            // reasoning is unchanged - and note the rail is NOT modal: unlike a context menu it
            // must not swallow other keys, so Y (search) / View (Now Playing) keep working from
            // anywhere on it. X and Menu fall through harmlessly - both resolve a focused GRID
            // container and no-op when focus is on the rail instead.
            switch (key)
            {
                case VirtualKey.GamepadY:
                    Frame.Navigate(typeof(SearchPage));
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadView:
                    Frame.Navigate(typeof(NowPlayingPage));
                    e.Handled = true;
                    break;

                // ⚠ Songs has NO branch here (2026-08-16, Noah's render feedback: "Having the X
                // play control in here isn't even really necessary because all you have to do is
                // hit A when it's selected anyways"). SongsListView_ItemClick's "play from here
                // through the rest of Songs" is EXACTLY what a Songs row's X used to do too - a
                // genuinely redundant control, unlike Albums (X plays the album immediately; A
                // opens it - two different actions) or Artists (same distinction). X on Songs now
                // falls through to the Albums branch below, which safely no-ops: AlbumGridView has
                // no GridViewItem to resolve when focus is on a Songs ListViewItem.
                case VirtualKey.GamepadX:
                    if (ViewModel.IsArtists) PlayFocusedArtistNow();
                    else if (ViewModel.IsLikedSongs || ViewModel.IsPlaylists) PlayFocusedMyMusicNow();
                    else if (!ViewModel.IsSongs) PlayFocusedAlbumNow();
                    e.Handled = true;
                    break;

                // Phase C (design doc §01/03/06): LB/RB no longer cycle a source filter chip
                // (that row is gone - see LibraryViewModel's own header on FilterOptions) -
                // they're the jump bar's primary previous/next-non-empty-letter accelerator,
                // usable from anywhere on the page without first moving focus onto the rail.
                case VirtualKey.GamepadLeftShoulder:
                    StepJumpBarLetter(-1);
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadRightShoulder:
                    StepJumpBarLetter(1);
                    e.Handled = true;
                    break;

                // LT/RT subcategory cycling (2026-08-16, Noah's render feedback) - see
                // LibraryViewModel.CycleCategory's own header for the reasoning and the "this is a
                // judgment call, not a locked decision" caveat.
                case VirtualKey.GamepadLeftTrigger:
                    ViewModel.CycleCategory(-1);
                    Core.FocusHelpers.EnsureListFocus(this, ActiveGrid);
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadRightTrigger:
                    ViewModel.CycleCategory(1);
                    Core.FocusHelpers.EnsureListFocus(this, ActiveGrid);
                    e.Handled = true;
                    break;

                // Menu opens the focused item's context menu (design/ui-plan-context-menu.html).
                // Settings moved to its own gear icon, SettingsButton_Click below, after Noah's
                // call that folding Settings into a specific item's menu was the wrong shape.
                case VirtualKey.GamepadMenu:
                    OpenAlbumContextMenu();
                    e.Handled = true;
                    break;
            }
        }

        // --- level 2: subcategories (design/ui-plan-home.html §07) ---

        private void Subcategory_ItemClick(object sender, ItemClickEventArgs e)
        {
            // Resolve whatever ItemClick handed us back to one of the four named tabs.
            //
            // ⚠ TWO shipped bugs live in this handler's history, both from assuming what
            // e.ClickedItem IS. When a ListView's items are literal ListViewItems declared in
            // XAML rather than a bound collection, ClickedItem is not reliably the ListViewItem -
            // it can be the item's CONTENT (here, the Border). So:
            //   1. The original SubcategoryTabs.Items.IndexOf(e.ClickedItem) never resolved, and
            //      every click silently fell through to the switch default. Invisible while that
            //      default was Albums (the tab most people press); surfaced as "Albums won't
            //      open" once the tab order changed and the default became Artists.
            //   2. Replacing it with ReferenceEquals against the ListViewItems failed the same
            //      way, and because the new code returned instead of defaulting, it presented as
            //      "stuck on one tab, nothing responds" on the first Xbox run.
            //
            // Hence: accept the container, its content, or any descendant of the container, and
            // log what actually arrived so a third round of this is a fact rather than a guess.
            var clicked = e.ClickedItem;
            var container = clicked as ListViewItem
                ?? FindAncestorContainer<ListViewItem>(clicked as DependencyObject);

            BrowseCategory? target = null;
            if (Matches(ArtistsTab)) target = BrowseCategory.Artists;
            else if (Matches(SongsTab)) target = BrowseCategory.Songs;
            else if (Matches(AlbumsTab)) target = BrowseCategory.Albums;
            else if (Matches(LikedTab)) target = BrowseCategory.LikedSongs;
            else if (Matches(PlaylistsTab)) target = BrowseCategory.Playlists;

            if (target == null)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[Browse] subcategory click unresolved - ClickedItem was {clicked?.GetType().FullName ?? "null"}");
                return;
            }

            ViewModel.Category = target.Value;

            bool Matches(ListViewItem tab)
                => ReferenceEquals(clicked, tab)
                || ReferenceEquals(clicked, tab.Content)
                || ReferenceEquals(container, tab);
            Core.FocusHelpers.EnsureListFocus(this, ActiveGrid);
        }

        /// <summary>
        /// Selected-subcategory styling - accent text plus a 2 epx accent underline, deliberately
        /// unlike the top row's pills (§02) so the two rows can never be mistaken for each other.
        ///
        /// Applied from code rather than a Style/converter because the four tabs are literal XAML
        /// ListViewItems with no backing view-model to bind an IsSelected onto, and giving them
        /// one would mean inventing a collection for a permanently-four-element set. Called from
        /// the constructor and from every Category change (see ViewModel_PropertyChanged), so
        /// there is no path that can leave the row disagreeing with the enum.
        /// </summary>
        private void RefreshSubcategoryVisuals()
        {
            var accent = (Brush)Application.Current.Resources["TvAccentBrush"];
            var muted = (Brush)Application.Current.Resources["TvInkMutedBrush"];
            var none = new SolidColorBrush(Windows.UI.Colors.Transparent);

            Apply(AlbumsTabText, AlbumsTabUnderline, ViewModel.IsAlbums);
            Apply(ArtistsTabText, ArtistsTabUnderline, ViewModel.IsArtists);
            Apply(SongsTabText, SongsTabUnderline, ViewModel.IsSongs);
            Apply(LikedTabText, LikedTabUnderline, ViewModel.IsLikedSongs);
            Apply(PlaylistsTabText, PlaylistsTabUnderline, ViewModel.IsPlaylists);

            void Apply(TextBlock text, Border underline, bool selected)
            {
                text.Foreground = selected ? accent : muted;
                text.FontWeight = selected ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal;
                underline.BorderBrush = selected ? accent : none;
            }
        }

        private void LikedSortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ViewModel?.MyMusic == null) return; // fires once during InitializeComponent, before the field assignment completes
            ViewModel.MyMusic.LikedSortMode = LikedSortCombo.SelectedIndex == 1 ? LikedSortMode.Title : LikedSortMode.RecentlyLiked;
        }

        // --- Phase D: playlists ---

        private void NewPlaylistButton_Click(object sender, RoutedEventArgs e) => PromptForNewPlaylist(null);

        /// <summary>
        /// Opens the name prompt and creates the playlist. <paramref name="entriesToAdd"/> is
        /// non-null when this was reached from "Add to playlist &gt; New playlist…", so the
        /// tracks that motivated the creation land in it immediately rather than the user
        /// having to create-then-add.
        /// </summary>
        private void PromptForNewPlaylist(IReadOnlyList<Personal.PlaylistEntry>? entriesToAdd)
        {
            NamePrompt.Show("New playlist", string.Empty, name => _ = CreatePlaylistAsync(name, entriesToAdd));
        }

        private async System.Threading.Tasks.Task CreatePlaylistAsync(string name, IReadOnlyList<Personal.PlaylistEntry>? entriesToAdd)
        {
            var (playlist, result) = await Personal.CreatePlaylistAsync(name, entriesToAdd);
            // Phase D's exit condition: a save failure is observable. Never discard a
            // PersistResult - see PersonalLibraryService's header.
            ReportPersist(result, playlist != null && entriesToAdd != null && entriesToAdd.Count > 0
                ? $"Added {entriesToAdd.Count} to “{playlist.Name}”."
                : null);
        }

        private void PlaylistGridView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is PlaylistTileViewModel tile) Frame.Navigate(typeof(PlaylistPage), tile.PlaylistId);
        }

        private void LikedSongsListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not PersonalTrackRowViewModel row) return;
            // A = play from here through the rest of Liked Songs, matching how A on an album
            // track row plays from there through the rest of the album.
            int index = ViewModel.MyMusic?.LikedSongs.IndexOf(row) ?? -1;
            if (index < 0) return;
            _ = PlayLikedSongsAsync(index);
        }

        /// <summary>Plays Liked Songs from a row and records the container in Recently played (§05 - Liked Songs is one of the four container-play sites).</summary>
        private async System.Threading.Tasks.Task PlayLikedSongsAsync(int startIndex)
        {
            if (ViewModel.MyMusic == null) return;
            if (await PlayPersonalRowsAsync(ViewModel.MyMusic.LikedSongs, startIndex))
            {
                ReportPersist(await RecentPlayRecorder.LikedSongsAsync(Personal, Personal.Likes.Count));
            }
        }

        // --- R2: Songs subcategory ---

        /// <summary>A on a Songs row - play from here through the rest of Songs, same convention as Liked Songs' own A.</summary>
        private void SongsListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not SearchTrackRowViewModel row) return;
            int index = ViewModel.DisplayedSongs.IndexOf(row);
            if (index < 0) return;
            _ = PlaySongsFromAsync(index);
        }

        // PlayFocusedSongNow (X on a focused Songs row) was deleted 2026-08-16 (Noah's render
        // feedback) - it duplicated SongsListView_ItemClick's own "play from here" exactly, and X
        // no longer dispatches to Songs at all (see BrowsePage_KeyDown's GamepadX case).

        /// <summary>Queues the WHOLE Songs list starting at startIndex - deliberately not just the clicked row, matching PlayLikedSongsAsync's shape for the same list-row-list-of-rows reason.</summary>
        private async System.Threading.Tasks.Task PlaySongsFromAsync(int startIndex)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var items = new List<TrackMergeResult>(ViewModel.DisplayedSongs.Count);
                foreach (var row in ViewModel.DisplayedSongs) items.Add(new TrackMergeResult { Primary = row.Track, Candidates = row.AsCandidates() });

                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = await engine.SetQueueAsync(items, Math.Min(startIndex, items.Count - 1));
                if (queued == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play these songs.", Core.ErrorCodes.PlayQueueFailed);
                    return;
                }
                engine.Play();
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        /// <summary>Context menu's "Play now" - just the one row, same distinction SearchPage's PlayTrackAsync draws against its own "play from here" activation.</summary>
        private async System.Threading.Tasks.Task PlaySingleSongAsync(SearchTrackRowViewModel row)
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

        private async System.Threading.Tasks.Task QueueSongAsync(SearchTrackRowViewModel row, bool playNext)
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

        private async System.Threading.Tasks.Task ToggleSongLikeAsync(TrackMergeResult track)
        {
            try
            {
                var (_, result) = await Personal.ToggleLikeAsync(PersonalTrackResolver.ToLikeEntry(track));
                PlaybackErrorText.Text = result.Succeeded ? string.Empty : Core.ErrorCodes.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't save your change: {ex.Message}", Core.ErrorCodes.LikeSaveFailed);
            }
        }

        /// <summary>Menu on a focused Songs row - same TrackVerbMenuBuilder/TrackNavigationTargets shape SearchPage's OpenResultContextMenu already uses for its own SearchTrackRowViewModel rows, since this is the same row type.</summary>
        private void OpenSongContextMenu()
        {
            var rowContainer = FindAncestorContainer<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (rowContainer == null) return;
            if (SongsListView.ItemFromContainer(rowContainer) is not SearchTrackRowViewModel row) return;
            _menuOriginListItem = rowContainer;

            var library = GetOrCreateLibrary();
            var track = new TrackMergeResult { Primary = row.Track, Candidates = row.AsCandidates() };
            var primaryRef = new Personal.TrackReference { SourceId = row.Track.SourceId, TrackId = row.Track.Id };
            var trackAlbum = TrackNavigationTargets.FindAlbum(library, row.Album, row.Artist);
            var trackArtist = TrackNavigationTargets.FindArtist(library, row.Artist);
            AlbumContextMenu.Show(row.Title, row.Artist, TrackVerbMenuBuilder.Build(new TrackVerbActions
            {
                PlayNow = () => _ = PlaySingleSongAsync(row),
                PlayNext = () => _ = QueueSongAsync(row, playNext: true),
                AddToQueue = () => _ = QueueSongAsync(row, playNext: false),
                IsLikedAtOpen = Personal.IsLiked(primaryRef),
                ToggleLike = () => _ = ToggleSongLikeAsync(track),
                AddToPlaylist = () => ShowAddEntriesToPlaylist(row.Title, new[] { PersonalTrackResolver.ToPlaylistEntry(track) }),
                GoToAlbum = trackAlbum != null ? () => Frame.Navigate(typeof(AlbumPage), trackAlbum) : null,
                GoToArtist = trackArtist != null ? () => Frame.Navigate(typeof(ArtistPage), trackArtist) : null,
                TrackInformation = () => Frame.Navigate(typeof(TrackInfoPage), new TrackInfoRequest(row.Track, track.Candidates)),
            }));
        }

        /// <summary>
        /// Shared "play this personal-library list from index N" used by Liked Songs' A and X.
        /// Returns whether playback actually started, which is what gates recording a Recently
        /// played entry - see RecentPlayRecorder's header on why a container that failed to
        /// start must not appear on Home.
        /// </summary>
        private async System.Threading.Tasks.Task<bool> PlayPersonalRowsAsync(IReadOnlyList<PersonalTrackRowViewModel> rows, int startIndex)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var entries = new List<PersonalTrackResolver.Entry>(rows.Count);
                foreach (var row in rows) entries.Add(row.ToResolverEntry());

                var queue = await PersonalTrackResolver.ToQueueAsync(GetOrCreateLibrary(), entries);
                if (queue.Count == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate("Couldn't play: nothing here is available right now.", Core.ErrorCodes.TrackUnavailable);
                    return false;
                }

                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = await engine.SetQueueAsync(queue, System.Math.Min(startIndex, queue.Count - 1));
                if (queued == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play these tracks.", Core.ErrorCodes.PlayQueueFailed);
                    return false;
                }
                engine.Play();
                return true;
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
                return false;
            }
        }

        /// <summary>
        /// The single place a PersistResult from PersonalLibraryService turns into something
        /// the user can see - Phase D's exit condition ("a save failure is observable rather
        /// than silently discarding a user change"). Success with no message clears the line
        /// rather than leaving a stale error sitting under a subsequent successful action.
        /// </summary>
        private void ReportPersist(Personal.PersistResult result, string? successMessage = null)
        {
            if (ViewModel.MyMusic == null) return;
            ViewModel.MyMusic.StatusText = result.Succeeded
                ? successMessage
                // Phase G §06 - the code turns a category ("couldn't save") into something that
                // resolves to one call site in a bug report filed a year from now.
                : PersonalLibraryService.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        private void NamePrompt_Closed(object sender, EventArgs e) => Core.FocusHelpers.EnsureListFocus(this, ActiveGrid);

        // --- Phase C jump bar (design doc §03) ---

        private void StepJumpBarLetter(int direction)
        {
            var entry = ViewModel.StepLetter(direction);
            if (entry != null) JumpToDisplayIndex(entry.FirstIndex);
        }

        private void JumpBar_LetterActivated(object sender, JumpBarEntryViewModel entry)
        {
            var target = ViewModel.JumpToEntry(entry);
            if (target != null) JumpToDisplayIndex(target.FirstIndex);
        }

        /// <summary>Scrolls the active grid to `index` and focuses that item's container once it's realized - ScrollIntoView doesn't guarantee a container exists on the same tick, same deferred-focus caveat FocusHelpers/ContextMenuControl.Show already document.</summary>
        private void JumpToDisplayIndex(int index)
        {
            var grid = ActiveGrid;
            if (index < 0 || index >= grid.Items.Count) return;
            grid.ScrollIntoView(grid.Items[index]);
            _ = grid.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (grid.ContainerFromIndex(index) is Control c) c.Focus(FocusState.Programmatic);
            });
        }

        // The Settings gear, its focus visuals and the profile monogram all moved to
        // Controls/TopNavControl.xaml in Phase G - they are on every top-level tab now, so
        // keeping three copies of them was the first thing the shared control removed.

        // Phase H deleted this page's "+ Add source" header button and its handler
        // (design/ui-plan-onboarding-h.md §5) - see the XAML's own note. Home's empty-state
        // button is now the only Add Source affordance outside Settings, deliberately, so it
        // never moves.

        // --- album context menu (design/ui-plan-context-menu.html) ---

        /// <summary>
        /// Menu's contextual overflow, dispatched by whatever's actually focused.
        /// </summary>
        private void OpenAlbumContextMenu()
        {
            if (ViewModel.IsArtists)
            {
                var artistContainer = FindAncestorContainer<GridViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
                if (artistContainer == null) return;
                if (ArtistGridView.ItemFromContainer(artistContainer) is not ArtistTileViewModel artist) return;
                _menuOriginContainer = artistContainer;
                AlbumContextMenu.Show(artist.Name, artist.AlbumCountText, new List<ContextMenuItem>
                {
                    new ContextMenuItem("Play artist", () => _ = PlayArtistNowAsync(artist.Artist)),
                });
                return;
            }

            if (ViewModel.IsLikedSongs || ViewModel.IsPlaylists)
            {
                OpenMyMusicContextMenu();
                return;
            }

            if (ViewModel.IsSongs)
            {
                OpenSongContextMenu();
                return;
            }

            _menuOriginContainer = FindAncestorContainer<GridViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (_menuOriginContainer == null) return;
            if (AlbumGridView.ItemFromContainer(_menuOriginContainer) is not AlbumTileViewModel tile) return;

            var album = tile.Album;
            var items = new List<ContextMenuItem>
            {
                new ContextMenuItem("Play now", () => PlayAlbumNow(album)),
                new ContextMenuItem("Play next", () => _ = QueueAlbumAsync(album, playNext: true)),
                new ContextMenuItem("Add to queue", () => _ = QueueAlbumAsync(album, playNext: false)),
                // No "Like" on an album tile, deliberately. A like is per-TRACK (LikeEntry has
                // no album shape), so an album-level Like would silently create one like per
                // track - a single button press producing a dozen invisible rows in Liked
                // Songs is a surprise, not a feature. Liking happens on AlbumPage's track rows.
                new ContextMenuItem("Add to playlist…", () => _ = ShowAddAlbumToPlaylistAsync(album)),
            };
            AlbumContextMenu.Show(album.Title, album.Artist, items);
        }

        private void OpenMyMusicContextMenu()
        {
            if (ViewModel.MyMusic == null) return;

            if (ViewModel.IsPlaylists)
            {
                var tileContainer = FindAncestorContainer<GridViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
                if (tileContainer == null) return;
                if (PlaylistGridView.ItemFromContainer(tileContainer) is not PlaylistTileViewModel tile) return;
                _menuOriginContainer = tileContainer;

                AlbumContextMenu.Show(tile.Name, tile.TrackCountText, new List<ContextMenuItem>
                {
                    new ContextMenuItem("Play", () => _ = PlayPlaylistAsync(tile.PlaylistId, shuffle: false)),
                    new ContextMenuItem("Shuffle", () => _ = PlayPlaylistAsync(tile.PlaylistId, shuffle: true)),
                    new ContextMenuItem("Rename…", () => PromptForRename(tile)),
                    new ContextMenuItem("Delete playlist", () => _ = DeletePlaylistAsync(tile.PlaylistId)),
                });
                return;
            }

            var rowContainer = FindAncestorContainer<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (rowContainer == null) return;
            if (LikedSongsListView.ItemFromContainer(rowContainer) is not PersonalTrackRowViewModel row) return;
            _menuOriginListItem = rowContainer;

            var library = GetOrCreateLibrary();
            var album = TrackNavigationTargets.FindAlbum(library, row.Album, row.Artist);
            var artist = TrackNavigationTargets.FindArtist(library, row.Artist);
            AlbumContextMenu.Show(row.Title, row.Artist, TrackVerbMenuBuilder.Build(new TrackVerbActions
            {
                PlayNow = () => _ = PlayPersonalRowsAsync(new[] { row }, 0),
                PlayNext = () => _ = QueuePersonalRowsAsync(new[] { row }, playNext: true),
                AddToQueue = () => _ = QueuePersonalRowsAsync(new[] { row }, playNext: false),
                IsLikedAtOpen = row.Candidates.Count > 0 && Personal.IsLiked(row.Candidates[0]),
                ToggleLike = () => _ = UnlikeRowAsync(row),
                AddToPlaylist = () => ShowAddEntriesToPlaylist(row.Title, new[] { BuildEntryFromRow(row) }),
                GoToAlbum = album != null ? () => Frame.Navigate(typeof(AlbumPage), album) : null,
                GoToArtist = artist != null ? () => Frame.Navigate(typeof(ArtistPage), artist) : null,
                TrackInformation = () => Frame.Navigate(typeof(TrackInfoPage), TrackInfoRequest.FromReferences(row.Title, row.Artist, row.Album, row.Duration, row.Candidates)),
            }));
        }

        private async System.Threading.Tasks.Task QueuePersonalRowsAsync(IReadOnlyList<PersonalTrackRowViewModel> rows, bool playNext)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var entries = new List<PersonalTrackResolver.Entry>(rows.Count);
                foreach (var row in rows) entries.Add(row.ToResolverEntry());
                var queue = await PersonalTrackResolver.ToQueueAsync(GetOrCreateLibrary(), entries);
                if (queue.Count == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate("Couldn't queue: nothing here is available right now.", Core.ErrorCodes.TrackUnavailable);
                    return;
                }

                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = playNext ? await engine.InsertNextAsync(queue) : await engine.AppendAsync(queue);
                if (queued == 0) PlaybackErrorText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't queue: {error}" : "Couldn't queue these tracks.", Core.ErrorCodes.QueueRequestFailed);
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't queue: {ex.Message}", Core.ErrorCodes.QueueActionFailed);
            }
        }

        private static Personal.PlaylistEntry BuildEntryFromRow(PersonalTrackRowViewModel row)
            => Core.Library.PersonalLibraryService.BuildEntry(row.Candidates, row.Title, row.Artist, row.Album, TimeSpan.Zero);

        private async System.Threading.Tasks.Task UnlikeRowAsync(PersonalTrackRowViewModel row)
        {
            if (row.Candidates.Count == 0) return;
            var (_, result) = await Personal.ToggleLikeAsync(new Personal.LikeEntry
            {
                Candidates = row.Candidates,
                Title = row.Title,
                Artist = row.Artist,
                Album = row.Album,
            });
            ReportPersist(result);
        }

        private void PromptForRename(PlaylistTileViewModel tile)
            => NamePrompt.Show("Rename playlist", tile.Name, name => _ = RenamePlaylistAsync(tile.PlaylistId, name));

        private async System.Threading.Tasks.Task RenamePlaylistAsync(string playlistId, string name)
            => ReportPersist(await Personal.RenamePlaylistAsync(playlistId, name));

        private async System.Threading.Tasks.Task DeletePlaylistAsync(string playlistId)
            => ReportPersist(await Personal.DeletePlaylistAsync(playlistId));

        private async System.Threading.Tasks.Task PlayPlaylistAsync(string playlistId, bool shuffle)
        {
            var playlist = Personal.FindPlaylist(playlistId);
            if (playlist == null) return;

            var rows = new List<PersonalTrackRowViewModel>(playlist.Entries.Count);
            for (int i = 0; i < playlist.Entries.Count; i++) rows.Add(PersonalTrackRowViewModel.ForPlaylistEntry(playlist.Entries[i], i + 1));

            // Shuffle is set BEFORE the queue is built so the very first track honours it,
            // rather than always starting at entry 0 and only shuffling from the second track
            // onward - MediaPlaybackList picks its traversal start when items are added.
            ((App)Application.Current).PlaybackEngine.Shuffle = shuffle;
            if (await PlayPersonalRowsAsync(rows, 0)) ReportPersist(await RecentPlayRecorder.PlaylistAsync(Personal, playlist));
        }

        /// <summary>
        /// "Add to playlist…" - a second pass of the SAME context-menu control rather than a
        /// nested/flyout menu: one playlist per item, plus a "New playlist…" escape hatch.
        /// Reusing the control means this inherits its scrim, focus handling, and A/B footer
        /// for free, and ModalOverlayState's counter already handles one overlay opening on
        /// top of another (see that class).
        /// </summary>
        private void ShowAddEntriesToPlaylist(string subject, IReadOnlyList<Personal.PlaylistEntry> entries)
        {
            var items = new List<ContextMenuItem>
            {
                new ContextMenuItem("New playlist…", () => PromptForNewPlaylist(entries)),
            };
            foreach (var playlist in Personal.Playlists)
            {
                string id = playlist.PlaylistId;
                string name = playlist.Name;
                items.Add(new ContextMenuItem(name, () => _ = AddEntriesAsync(id, name, entries)));
            }
            AlbumContextMenu.Show("Add to playlist", subject, items);
        }

        private async System.Threading.Tasks.Task AddEntriesAsync(string playlistId, string playlistName, IReadOnlyList<Personal.PlaylistEntry> entries)
        {
            bool duplicate = entries.Any(entry => Personal.ContainsTrack(playlistId, entry));
            var result = await Personal.AddEntriesAsync(playlistId, entries);
            ReportPersist(result, duplicate
                ? $"“{playlistName}” already had one of those tracks; added another copy."
                : $"Added {entries.Count} to “{playlistName}”.");
        }

        private async System.Threading.Tasks.Task ShowAddAlbumToPlaylistAsync(Album album)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var tracks = await GetOrCreateLibrary().ResolveTracksAsync(album);
                if (tracks.Count == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate("Couldn't add: this album has no tracks.", Core.ErrorCodes.TrackUnavailable);
                    return;
                }

                var entries = new List<Personal.PlaylistEntry>(tracks.Count);
                foreach (var track in tracks) entries.Add(PersonalTrackResolver.ToPlaylistEntry(track));
                ShowAddEntriesToPlaylist(album.Title, entries);
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't add: {ex.Message}", Core.ErrorCodes.TrackListLoadFailed);
            }
        }

        private void AlbumContextMenu_Closed(object sender, EventArgs e)
        {
            // Fires between the two passes of "Add to playlist…" too (the first menu closes,
            // then the second opens on top). Restoring focus here is still right: the second
            // Show defers its own focus call by a dispatcher tick, so it lands after this and
            // wins - and if the user cancelled instead, focus is already back where it came
            // from rather than stranded.
            //
            // See FocusHelpers' header - the origin container can be stale (recycled by the
            // virtualizing panel while the menu was open) and Focus() fails silently, not by
            // exception, so its return value has to actually be checked.
            bool refocused = (_menuOriginContainer != null && _menuOriginContainer.Focus(FocusState.Programmatic))
                          || (_menuOriginListItem != null && _menuOriginListItem.Focus(FocusState.Programmatic));
            _menuOriginContainer = null;
            _menuOriginListItem = null;
            if (!refocused) Core.FocusHelpers.EnsureListFocus(this, ActiveGrid);
        }

        /// <summary>"Play next"/"Add to queue" from the context menu - shares ResolveTracksAsync with PlayAlbumNow's "Play now" rather than a third copy of the same merge-resolution logic.</summary>
        private async System.Threading.Tasks.Task QueueAlbumAsync(Album album, bool playNext)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var tracks = await GetOrCreateLibrary().ResolveTracksAsync(album);
                if (tracks.Count == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate("Couldn't queue: this album has no tracks.", Core.ErrorCodes.TrackUnavailable);
                    return;
                }

                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = playNext
                    ? await engine.InsertNextAsync(tracks)
                    : await engine.AppendAsync(tracks);
                if (queued == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't queue: {error}" : "Couldn't queue this album.", Core.ErrorCodes.QueueRequestFailed);
                }
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't queue: {ex.Message}", Core.ErrorCodes.QueueActionFailed);
            }
        }

        private void PlayFocusedAlbumNow()
        {
            var container = FindAncestorContainer<GridViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (container == null) return;
            if (AlbumGridView.ItemFromContainer(container) is AlbumTileViewModel tile)
            {
                PlayAlbumNow(tile.Album);
            }
        }

        /// <summary>X in My Music: play the focused playlist, or Liked Songs from the focused row.</summary>
        private void PlayFocusedMyMusicNow()
        {
            if (ViewModel.MyMusic == null) return;

            if (ViewModel.IsPlaylists)
            {
                var container = FindAncestorContainer<GridViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
                if (container == null) return;
                if (PlaylistGridView.ItemFromContainer(container) is PlaylistTileViewModel tile) _ = PlayPlaylistAsync(tile.PlaylistId, shuffle: false);
                return;
            }

            var rowContainer = FindAncestorContainer<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (rowContainer == null) return;
            if (LikedSongsListView.ItemFromContainer(rowContainer) is not PersonalTrackRowViewModel row) return;
            int index = ViewModel.MyMusic.LikedSongs.IndexOf(row);
            if (index >= 0) _ = PlayLikedSongsAsync(index);
        }

        /// <summary>X's Artists-mode equivalent of PlayFocusedAlbumNow (design doc §02's hint bar - "X Play" applies on an Artist tile too) - queues every one of the artist's albums, in the same order the grid shows them, and starts playing from track 0 of the first.</summary>
        private void PlayFocusedArtistNow()
        {
            var container = FindAncestorContainer<GridViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (container == null) return;
            if (ArtistGridView.ItemFromContainer(container) is ArtistTileViewModel tile)
            {
                _ = PlayArtistNowAsync(tile.Artist);
            }
        }

        private async System.Threading.Tasks.Task PlayArtistNowAsync(ArtistSummary artist)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = await ArtistPlaybackHelper.PlayAllAsync(GetOrCreateLibrary(), engine, artist.Albums);
                if (queued == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {error}", Core.ErrorCodes.PlayQueueFailed);
                    return;
                }
                // Recorded only after playback actually started - §05, and see
                // RecentPlayRecorder's header on why a container that failed must not reach Home.
                ReportPersist(await RecentPlayRecorder.ArtistAsync(Personal, artist));
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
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

        /// <summary>
        /// Ties album-art loading to container realization instead of view-model
        /// construction - see AlbumTileViewModel.EnsureArtLoaded for the full reasoning and
        /// the memory arithmetic. This is the ONLY signal that reliably reports recycling
        /// on a virtualizing panel: Loaded/Unloaded don't fire when a container is reused
        /// in place, which is the common case while scrolling.
        ///
        /// Deliberately does not set args.Handled - the framework still applies the item
        /// template and bindings normally; this only observes realization so the view-model
        /// knows whether it is on screen. The container-reuse race AlbumTileViewModel's own
        /// header warns about is still avoided, because the bitmap continues to live on the
        /// view-model (keyed to the data item) rather than on the recycled container.
        /// </summary>
        private void AlbumGridView_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue)
            {
                if (args.Item is AlbumTileViewModel recycled) recycled.ReleaseArt();
                return;
            }
            if (args.Item is AlbumTileViewModel tile) tile.EnsureArtLoaded();
        }

        // --- navigation ---

        private void AlbumGridView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is AlbumTileViewModel tile)
            {
                Frame.Navigate(typeof(AlbumPage), tile.Album);
            }
        }

        /// <summary>Artist -> Albums (design doc §02, "Artist -> Album navigation, with back-nav returning to the artist") - Frame.Navigate + the existing B/Escape -> Frame.GoBack wiring (App.xaml.cs) already gives correct back behaviour for free, same as every other Frame.Navigate in this app.</summary>
        private void ArtistGridView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is ArtistTileViewModel tile)
            {
                Frame.Navigate(typeof(ArtistPage), tile.Artist);
            }
        }

        private void SortModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ViewModel == null) return; // fires once during InitializeComponent, before the field assignment above completes
            ViewModel.SortMode = SortModeCombo.SelectedIndex == 1 ? AlbumSortMode.RecentlyAdded : AlbumSortMode.Alphabetical;
        }

        /// <summary>
        /// X's "skip the detail page" path (§9.2). Resolves the merged album's real track
        /// list the same way AlbumPage does (TrackListCache, via MusicLibrary's provenance +
        /// TryGetSource), then queues and plays from track 0 - deliberately NOT a shortcut
        /// that only plays the grid's own (possibly stale/wrong-source) Track data directly.
        /// </summary>
        private async void PlayAlbumNow(Album album)
        {
            PlaybackErrorText.Text = string.Empty;
            try
            {
                var tracks = await GetOrCreateLibrary().ResolveTracksAsync(album);
                if (tracks.Count == 0)
                {
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate("Couldn't play: this album has no tracks.", Core.ErrorCodes.TrackUnavailable);
                    return;
                }

                var engine = ((App)Application.Current).PlaybackEngine;
                var (queued, error) = await engine.SetQueueAsync(tracks);
                if (queued == 0)
                {
                    // Previously a bare catch{} here meant pressing X could silently do
                    // nothing - exactly the "not able to start playback, no idea why" shape
                    // Noah hit with local files.
                    PlaybackErrorText.Text = Core.ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play this album.", Core.ErrorCodes.PlayQueueFailed);
                    return;
                }
                engine.Play();
                ReportPersist(await RecentPlayRecorder.AlbumAsync(Personal, album));
            }
            catch (Exception ex)
            {
                PlaybackErrorText.Text = Core.ErrorCodes.Annotate($"Couldn't play: {ex.Message}", Core.ErrorCodes.PlayActionFailed);
            }
        }

        /// <summary>
        /// This page's slice of App's back chain: prompt over menu, then the jump-bar rail's
        /// "cancel back to the grid" step (design doc §03/06). See Core/IBackHandler.cs.
        /// </summary>
        public bool HandleBack()
        {
            if (NamePrompt.IsOpen) return NamePrompt.HandleBack();
            if (AlbumContextMenu.IsOpen) { AlbumContextMenu.HandleBack(); return true; }
            if (JumpBar.HasFocus) { Core.FocusHelpers.EnsureListFocus(this, ActiveGrid); return true; }
            return false;
        }

    }
}
