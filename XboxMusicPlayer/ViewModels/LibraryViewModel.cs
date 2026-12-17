using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Playback;
using Lanternfish.Player.Logic.Player;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>PHILOSOPHY.md §9.6 (decided 2026-08-05) - the two sort options 7a ships.</summary>
    public enum AlbumSortMode
    {
        Alphabetical,
        RecentlyAdded,
    }

    /// <summary>
    /// Phase G (design/ui-plan-home.html §02/§07) - Browse's subcategories, and the ONLY thing
    /// that decides which content view Browse is showing.
    ///
    /// ⚠ THIS ENUM REPLACED A MODE PLUS AN INDEPENDENT SUB-TAB, and that replacement is the
    /// entire safety argument for the two-level shell. The 2026-08-08 bug - "No liked songs yet"
    /// painted across the Albums grid - was possible because <c>LibraryMode</c> and
    /// <c>MyMusicSection</c> were two peer fields in one view-model, and four content views were
    /// gated on one but not the other. Two LEVELS of navigation are not the hazard; two peer
    /// fields are. Level 1 is now owned by a different mechanism entirely - the navigation Frame,
    /// which the platform guarantees has exactly one live page - and level 2 is this single enum,
    /// living only here.
    ///
    /// So: never add a second field to this class that also decides what content is showing. If
    /// a new browse cut is needed, it is a case on THIS enum. Songs is inserted after Artists at
    /// Phase E2 - which is the whole reason this shape was chosen over a flat top-level row, and
    /// it will require no change to the top-level tabs at all.
    /// </summary>
    public enum BrowseCategory
    {
        Albums,
        Artists,
        Songs,
        LikedSongs,
        Playlists,
    }

    /// <summary>
    /// One filter-chip entry (ui-plan.html's Library screen header). SourceId null = the
    /// synthetic "All" chip, which has no backing SourceStatus - everything else mirrors one
    /// entry of MusicLibrary.Sources.
    ///
    /// IsSelected (quality-audit pass, 2026-08-05) - same reactive-flag pattern
    /// SettingsCategoryOption already uses for the rail, added here so the chip's own pill
    /// Border can render a custom "selected" look (thin accent border, no fill) instead of
    /// relying on ListViewItem's default full-tile accent-fill visual, which didn't line up
    /// with the pill's rounded shape (see BrowsePage.xaml's chip DataTemplate).
    /// </summary>
    public sealed partial class SourceFilterOption : ObservableObject
    {
        public string? SourceId { get; }
        public string DisplayName { get; }
        public SourceStatus? Status { get; }

        [ObservableProperty]
        private bool isSelected;

        public SourceFilterOption(string? sourceId, string displayName, SourceStatus? status)
        {
            SourceId = sourceId;
            DisplayName = displayName;
            Status = status;
        }

        public static SourceFilterOption All { get; } = new(null, "All Music", null);
    }

    /// <summary>
    /// Phase 7a (see CHANGELOG.md / PHILOSOPHY.md §9) - the Library page's view-model. Wraps
    /// MusicLibrary rather than replacing it: MusicLibrary already owns the merge/refresh-state
    /// machinery (PHILOSOPHY.md §5.4/§5.5) and this class must not re-derive any of it. What it
    /// adds is purely view-local state MusicLibrary has no reason to know about - which chip is
    /// selected, which sort mode is active - plus the filtered/sorted PROJECTION of
    /// MusicLibrary.Albums that projection actually requires.
    ///
    /// DisplayedAlbums is reconciled in place (Add/Remove/Move/Replace), never Clear()'d - the
    /// same discipline MusicLibrary.ApplyMerged itself already documents needing, for the exact
    /// same reason (CLAUDE.md's "Clear() raises a Reset, which drops every GridView container,
    /// which destroys gamepad focus"). This is a SECOND place that discipline has to be applied,
    /// not automatic just because MusicLibrary.Albums itself already follows it - filtering/
    /// sorting produces a different ordering (and a different subset), so it's a fresh
    /// reconciliation problem, not a pass-through.
    /// </summary>
    public sealed partial class LibraryViewModel : ObservableObject, IDisposable
    {
        // BrowsePage checks focus once per projection, after the list is populated.
        // Listening on the view model also follows a previously collapsed tab on reuse.
        internal event EventHandler? CatalogRowsRebuilt;

        private readonly MusicLibrary _library;

        // Captured at construction (this class is always built on the UI thread, from
        // BrowsePage's constructor) and used only to coalesce rebuilds - see QueueRebuild.
        // Null in a headless host, which that method handles explicitly.
        private readonly CoreDispatcher? _dispatcher;
        private bool _rebuildQueued;
        private volatile bool _disposed;
        private readonly CatalogPresentationGate _catalogGate = new();

        // Jump bar's "you are here" marker - see StepLetter/JumpToEntry. Reset to null
        // whenever JumpBarEntries is rebuilt (RebuildJumpBar), since the old instance it
        // pointed at is gone.
        private JumpBarEntryViewModel? _currentLetter;

        /// <summary>R2 render feedback (2026-08-16) - null in a headless host, same optional pattern as `personal` below.</summary>
        private readonly Lanternfish.Playback.PlaybackEngine? _engine;

        public LibraryViewModel(MusicLibrary library, PersonalLibraryService? personal = null, Lanternfish.Playback.PlaybackEngine? engine = null)
        {
            _library = library;
            _dispatcher = Window.Current?.Dispatcher;
            _engine = engine;
            if (_engine != null) _engine.CurrentTrackChanged += OnCurrentTrackChanged;

            // Optional so a headless host can still construct this - same reasoning as
            // _dispatcher/_app being nullable. In the real app BrowsePage always passes it.
            if (personal != null)
            {
                MyMusic = new MyMusicViewModel(personal, library);
                MyMusic.ContentChanged += OnMyMusicContentChanged;
            }

            FilterOptions.Add(SourceFilterOption.All);
            foreach (var status in _library.Sources) FilterOptions.Add(new SourceFilterOption(status.SourceId, status.DisplayName, status));
            // Set the initial filter after subscribing. Its change handler performs
            // the initial rebuild, including a persisted Songs tab.

            ((INotifyCollectionChanged)_library.Albums).CollectionChanged += OnAlbumsChanged;
            ((INotifyCollectionChanged)_library.Sources).CollectionChanged += OnSourcesChanged;
            _library.PropertyChanged += OnLibraryPropertyChanged;

            // See App.SourcesRestored - "no sources configured" isn't an answerable question
            // until the launch-time reconnect has finished registering them, and answering it
            // early makes the onboarding-only Add Source button flash on every launch.
            _app = Application.Current as App;
            if (_app != null)
            {
                _app.SourcesRestoredChanged += OnSourcesRestoredChanged;
                RefreshSourceGatedSurfaces();
            }

            AppForegroundState.Changed += OnForegroundChanged;
            SelectedFilterOption = FilterOptions[0];
        }

        // Nullable, and null-checked at every use: a headless host (the verification harness)
        // has no App instance, same reason _dispatcher is nullable above.
        private readonly App? _app;

        private void OnSourcesRestoredChanged(object? sender, EventArgs e) => RefreshSourceGatedSurfaces();

        /// <summary>
        /// Re-evaluates everything on this page gated on (SourcesRestored + the source list).
        /// Was RefreshShowAddSourceButton until Phase H deleted the header's "+ Add Source"
        /// button and its ShowAddSourceButton property (design/ui-plan-onboarding-h.md §5);
        /// what survives is the library empty-state split, which NothingToCrawl derives from
        /// the exact same two inputs and therefore has to be raised on the exact same signals.
        /// </summary>
        private void RefreshSourceGatedSurfaces() => RaiseContentSurfaceProperties();

        /// <summary>"All Music" first, then one entry per MusicLibrary.Sources. No longer bound by any XAML (Phase C retired the header's live source-filter chip row - design doc §01/07) but left in place: Settings-only per-source enable/disable is scoped, not yet built, and may still want this projection when it lands.</summary>
        public ObservableCollection<SourceFilterOption> FilterOptions { get; } = new();

        /// <summary>The merged, filtered, sorted view the Albums-mode GridView binds to.</summary>
        public ObservableCollection<AlbumTileViewModel> DisplayedAlbums { get; private set; } = new();

        /// <summary>Phase C - the Artists-mode grid's projection, grouped by AlbumKey.ForArtist. See ArtistSummary's own header for the identity policy.</summary>
        public ObservableCollection<ArtistTileViewModel> DisplayedArtists { get; private set; } = new();

        /// <summary>
        /// R2 - the Songs subcategory's flat, cross-source list from MusicLibrary.GetSongsAsync.
        ///
        /// Reuses SearchTrackRowViewModel rather than a fourth near-identical track-row type - its
        /// own header already frames it as "wraps a live Track and exposes the artist and album,
        /// which is exactly what [a flat, album-unaware row] needs", which describes All Songs as
        /// precisely as it describes Search's Songs section. That reuse also means this collection
        /// binds to the SAME PersonalTrackRowTemplate Search and Liked Songs already share - no
        /// new DataTemplate. The Tier every row carries is a Search-only ranking concept nothing
        /// here reads (this list sorts itself, in MusicLibrary); any value is harmless, and
        /// LoadSongsAsync explains the one it passes.
        /// </summary>
        public ObservableCollection<SearchTrackRowViewModel> DisplayedSongs { get; private set; } = new();

        /// <summary>Phase C (design doc §03) - the jump bar rail's entries for whichever mode/sort is currently active. Empty/irrelevant entries aren't filtered out of this list - ShowJumpBar and each entry's own HasEntries carry that instead, same "state, not visibility, drives XAML" pattern the rest of this app already uses.</summary>
        public ObservableCollection<JumpBarEntryViewModel> JumpBarEntries { get; } = new();

        [ObservableProperty]
        private bool showJumpBar;

        [ObservableProperty]
        private SourceFilterOption? selectedFilterOption;

        [ObservableProperty]
        private AlbumSortMode sortMode = AlbumSortMode.Alphabetical;

        /// <summary>
        /// R2 render feedback (2026-08-16, Noah: prefers "a smaller toast-style element" over the
        /// original full-page blocking spinner). True for the WHOLE duration of any load or
        /// refresh, first-ever or background - see LoadSongsAsync's own header for why that's
        /// safe now: rows stream in incrementally underneath it instead of the list staying blank
        /// until this goes false, so there's no reason to hide the status during a background
        /// refresh the way the old blocking spinner had to.
        /// </summary>
        [ObservableProperty]
        private bool isSongsLoading;

        /// <summary>R2 render feedback - "Loading songs — 128 so far…", updated as rows stream in. Bound by the small toast-style status line, not a blocking overlay.</summary>
        [ObservableProperty]
        private string songsLoadStatusText = string.Empty;

        /// <summary>R2 - "No songs found" or a coded failure message; null/empty means nothing to show.</summary>
        [ObservableProperty]
        private string? songsErrorText;

        private volatile CancellationTokenSource? _songsLoad;
        private bool _songsDirty;
        private readonly object _songsProgressLock = new();
        private (CancellationTokenSource Owner, IReadOnlyList<Track> Songs)? _pendingSongs;
        private bool _songsProgressQueued;

        /// <summary>
        /// Browse's one and only content selector. See <see cref="BrowseCategory"/>'s header -
        /// there must never be a second field on this class that also decides what is showing.
        /// </summary>
        [ObservableProperty]
        private BrowseCategory category = Core.BrowseStateSettings.LastCategory;

        public bool IsAlbums => Category == BrowseCategory.Albums;
        public bool IsArtists => Category == BrowseCategory.Artists;
        public bool IsSongs => Category == BrowseCategory.Songs;
        public bool IsLikedSongs => Category == BrowseCategory.LikedSongs;
        public bool IsPlaylists => Category == BrowseCategory.Playlists;

        /// <summary>Phase D - the personal-library collections behind the Liked Songs and Playlists categories. Null only in a headless host (see the constructor); BrowsePage always has one.</summary>
        public MyMusicViewModel? MyMusic { get; }

        /// <summary>Albums is the only category with a sort choice of its own; Artists is always alphabetical and Liked Songs has its own separate sort.</summary>
        public bool ShowSortCombo => IsAlbums;

        /// <summary>The Liked-Songs sort picker, shown only on that subcategory.</summary>
        public bool ShowLikedSortCombo => IsLikedSongs;

        /// <summary>"+ New playlist", contextual to the Playlists subcategory (design doc §04).</summary>
        public bool ShowNewPlaylistButton => IsPlaylists;

        // --- content surfaces -----------------------------------------------------------------
        //
        // Phase G note, kept because it is the reason this class looks the way it does: these
        // four used to read `IsMyMusicMode && MyMusic.IsLikedSongsSection` - a MODE and an
        // independent SUB-TAB, ANDed by hand at every site because UWP has no multi-binding. One
        // site that forgot half the condition is precisely the 2026-08-08 bug ("No liked songs
        // yet" painted across the Albums grid), and the empty-state text was only its visible
        // half: LikedSongsListView had the identical binding and was invisible purely because the
        // collection happened to be empty, so the first liked song would have spilled real rows
        // onto the Albums grid.
        //
        // With one enum there is no second condition to forget. That is not a tidier version of
        // the same code - it makes the bug unrepresentable.
        public bool ShowLikedSongsList => IsLikedSongs;
        public bool ShowPlaylistsGrid => IsPlaylists;
        public bool ShowLikedEmptyState => IsLikedSongs && MyMusic != null && MyMusic.LikedSongs.Count == 0;
        public bool ShowPlaylistsEmptyState => IsPlaylists && MyMusic != null && MyMusic.Playlists.Count == 0;

        /// <summary>
        /// R2 render feedback (2026-08-16) - renamed from ShowSongsSpinner: this now gates a
        /// small toast-style status line, not a blocking ProgressRing overlay (see
        /// SongsLoadStatusText/IsSongsLoading's own headers).
        /// </summary>
        public bool ShowSongsLoadStatus => IsSongs && IsSongsLoading;
        public bool ShowSongsError => IsSongs && !string.IsNullOrEmpty(SongsErrorText);

        partial void OnIsSongsLoadingChanged(bool value)
        {
            OnPropertyChanged(nameof(ShowSongsLoadStatus));
            OnPropertyChanged(nameof(CombinedStatusText));
        }
        partial void OnSongsErrorTextChanged(string? value) => OnPropertyChanged(nameof(ShowSongsError));
        partial void OnSongsLoadStatusTextChanged(string value) => OnPropertyChanged(nameof(CombinedStatusText));

        /// <summary>
        /// The jump bar is only honest over an alphabetically-ordered list. Liked Songs defaults
        /// to most-recently-liked (its natural order), and a letter rail over a recency-ordered
        /// list would be exactly the "the rail's promise about collation doesn't match what's
        /// displayed" bug the Phase C design doc's §03 collation note calls out. Albums follows
        /// the same rule (no rail under Recently Added); Playlists never gets one - it is a
        /// user-ordered grid, not an alphabetic list.
        ///
        /// Lives here rather than on MyMusicViewModel (where it was in Phase D) because it now
        /// depends on the category, and the category is deliberately the only place that
        /// question is answered.
        /// </summary>
        public bool SupportsLikedJumpBar => IsLikedSongs && MyMusic != null && MyMusic.LikedSortMode == LikedSortMode.Title;

        // --- the library's own empty state (2026-08-08) --------------------------------------
        //
        // Splits what used to be one spinner-on-Empty binding into "actually working" vs
        // "nothing to work with". MusicLibrary.State collapses both onto Empty, so a fresh
        // install with no sources sat under a ProgressRing and "Finding your music…" forever
        // while the app did precisely nothing (Noah's report). A spinner is a promise that
        // something is coming; making that promise with zero enabled sources is a lie the user
        // can wait on indefinitely.
        //
        // Both are also mode-gated: this is the Albums/Artists library crawl's status, and it
        // has nothing to say about My Music, which has its own empty states above.
        private bool IsLibraryMode => IsAlbums || IsArtists;

        // SourcesRestored, not just a count check - "no sources configured" isn't answerable
        // until launch-time reconnect has finished registering them (same reasoning
        // RefreshSourceGatedSurfaces already documents), and answering early would flash the
        // add-a-source prompt on every launch.
        private bool NothingToCrawl => _app != null && _app.SourcesRestored && _library.EnabledSourceCount == 0;

        public bool ShowLibrarySpinner => IsLibraryMode && State == LibraryRefreshState.Empty && !NothingToCrawl;
        public bool ShowLibraryEmptyMessage => IsLibraryMode && State == LibraryRefreshState.Empty && NothingToCrawl;

        /// <summary>
        /// Distinguishes "you haven't added anything" from "you turned everything off" - the
        /// two ways to have nothing to crawl need different next actions, and a generic "no
        /// music" line would name neither.
        ///
        /// The zero-sources line used to read "Add a source above" and pointed at this page's
        /// own header button, which Phase H deleted (design/ui-plan-onboarding-h.md §5). It has
        /// to name where that button actually lives now, or it is an instruction to press
        /// something that is not on screen. Home is named rather than Settings for the same
        /// reason Home's own empty state carries a real button instead of naming Settings
        /// (Noah, 2026-08-08).
        /// </summary>
        public string LibraryEmptyMessage => _library.Sources.Count == 0
            ? "No sources yet. Add one from Home to get started."
            : "Every source is turned off. Turn one back on in Settings.";

        /// <summary>Proxies MusicLibrary.State so the page can bind one object instead of reaching through to App.Library.State directly.</summary>
        public LibraryRefreshState State => _library.State;

        /// <summary>Same proxy pattern as State - the "Adding X — N albums so far…" line, empty when no crawl is running.</summary>
        public string RefreshProgressText => _library.RefreshProgressText;

        /// <summary>
        /// R2 render feedback (2026-08-16, Noah: "a smaller toast-style element" for Songs
        /// loading, replacing the old blocking spinner). StatusRowControl's own header documents
        /// exactly ONE status-text zone per tab, specifically because this file already shipped
        /// the two-floating-elements collision bug twice (the crawl-progress-vs-subcategory-tabs
        /// overlap that zone was built to fix, and the two red error lines fixed the same day) -
        /// so Songs loading shares that zone rather than adding a second floating toast next to
        /// it. Crawl progress wins when both are true: a library crawl is the rarer, more
        /// important event, and "still loading songs" is already visible as rows streaming into
        /// the list underneath, so it costs nothing to yield the text slot.
        /// </summary>
        public string CombinedStatusText => !string.IsNullOrEmpty(RefreshProgressText)
            ? RefreshProgressText
            : (ShowSongsLoadStatus ? SongsLoadStatusText : string.Empty);

        /// <summary>PHILOSOPHY.md §3's "see the unedited truth" toggle - passed straight through, MusicLibrary owns the actual behaviour.</summary>
        public bool MergeDuplicates
        {
            get => _library.MergeDuplicates;
            set
            {
                if (_library.MergeDuplicates == value) return;
                _library.MergeDuplicates = value; // triggers MusicLibrary's own async re-merge -> Albums.CollectionChanged -> Rebuild()
                OnPropertyChanged();
            }
        }

        partial void OnSelectedFilterOptionChanged(SourceFilterOption? value)
        {
            foreach (var option in FilterOptions) option.IsSelected = ReferenceEquals(option, value);
            Rebuild();
        }
        partial void OnSortModeChanged(AlbumSortMode value) => Rebuild();

        partial void OnCategoryChanged(BrowseCategory value)
        {
            // §07 - Browse remembers its last subcategory, so returning from an album lands where
            // you were and a relaunch does too.
            Core.BrowseStateSettings.LastCategory = value;
            if (value != BrowseCategory.Songs) CancelSongsLoad();

            RaiseCategoryDependentProperties();
            // Full rebuild, not just the jump bar: Rebuild() only refreshes the ACTIVE category's
            // projection (see its own header for why), so the one being switched TO is whatever
            // it was left at last time and needs catching up before its grid shows.
            Rebuild();
        }

        private void RaiseCategoryDependentProperties()
        {
            OnPropertyChanged(nameof(IsAlbums));
            OnPropertyChanged(nameof(IsArtists));
            OnPropertyChanged(nameof(IsSongs));
            OnPropertyChanged(nameof(IsLikedSongs));
            OnPropertyChanged(nameof(IsPlaylists));
            OnPropertyChanged(nameof(ShowSortCombo));
            OnPropertyChanged(nameof(ShowLikedSortCombo));
            OnPropertyChanged(nameof(ShowNewPlaylistButton));
            OnPropertyChanged(nameof(SupportsLikedJumpBar));
            OnPropertyChanged(nameof(ShowSongsLoadStatus));
            OnPropertyChanged(nameof(ShowSongsError));
            RaiseContentSurfaceProperties();
        }

        // The personal-library collections changed (a like added, a playlist renamed, the sort
        // flipped). The empty states and the jump bar derive from their contents, which this
        // object cannot observe directly, so the child has to say so.
        private void OnMyMusicContentChanged(object? sender, EventArgs e)
        {
            OnPropertyChanged(nameof(SupportsLikedJumpBar));
            RaiseContentSurfaceProperties();
            if (IsLikedSongs) RebuildJumpBar();
        }

        /// <summary>
        /// The four mode-gated My Music surfaces plus the library's own empty state. Called
        /// from every input that can change any of them: mode switch, My Music sub-tab/content
        /// change (MyMusicViewModel raises ContentChanged for all four of its own mutation
        /// paths), MusicLibrary.State/EnabledSourceCount, and source registration/restore.
        /// One method rather than four scattered lists so a newly-added surface can't be
        /// wired into some of those paths and silently missed on the others.
        /// </summary>
        private void RaiseContentSurfaceProperties()
        {
            OnPropertyChanged(nameof(ShowLikedSongsList));
            OnPropertyChanged(nameof(ShowPlaylistsGrid));
            OnPropertyChanged(nameof(ShowLikedEmptyState));
            OnPropertyChanged(nameof(ShowPlaylistsEmptyState));
            OnPropertyChanged(nameof(ShowLibrarySpinner));
            OnPropertyChanged(nameof(ShowLibraryEmptyMessage));
            OnPropertyChanged(nameof(LibraryEmptyMessage));
        }

        /// <summary>
        /// Coalesces a burst of CollectionChanged events into ONE rebuild, and this is a
        /// scalability fix rather than a micro-optimization. MusicLibrary.ApplyMerged emits
        /// one event per row it inserts or moves, so a single 200-album crawl page raised
        /// ~200 events - and rebuilding per event meant 200 full re-sorts plus 200 full
        /// reconciliations of the entire library, every second, on the UI thread. At 4,288
        /// albums that is billions of string comparisons per published page, which is the
        /// mechanism behind the "sat there, then the whole program locked up" report; at the
        /// 20,000 albums a 200k-song library implies it is hopeless by two more orders of
        /// magnitude.
        ///
        /// Posting back to the dispatcher is what does the coalescing: ApplyMerged runs its
        /// whole batch inside a single dispatcher work item, so every event in that batch is
        /// raised before this posted callback gets to run, and they collapse into one
        /// rebuild. User-initiated rebuilds (filter chip, sort mode) still call Rebuild
        /// directly - those are single events that should feel instant, with nothing to
        /// coalesce.
        /// </summary>
        private void OnAlbumsChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRebuild();

        private void QueueRebuild()
        {
            if (_rebuildQueued || _disposed || !_catalogGate.CanRefresh(AppForegroundState.IsForeground)) return;

            // No dispatcher means no XAML host (the headless verification harness) - there
            // is nothing to coalesce against and no frames to protect, so stay synchronous.
            if (_dispatcher == null)
            {
                Rebuild();
                return;
            }

            _rebuildQueued = true;
            _ = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                _rebuildQueued = false;
                if (_disposed || !_catalogGate.CanRefresh(AppForegroundState.IsForeground)) return;
                Rebuild();
            });
        }

        private void OnSourcesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            // Mirrors MusicLibrary.Sources' own Add/Remove-only discipline (it never Resets
            // either - see AddSourceAsync/RemoveSourceAsync) directly onto FilterOptions,
            // offset by 1 for the synthetic "All" entry at index 0. A chip ListView reacts to
            // these the same granular way a GridView reacts to MusicLibrary.Albums' own events.
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    for (int i = 0; i < e.NewItems!.Count; i++)
                    {
                        var status = (SourceStatus)e.NewItems[i]!;
                        FilterOptions.Insert(e.NewStartingIndex + 1 + i, new SourceFilterOption(status.SourceId, status.DisplayName, status));
                    }
                    break;
                case NotifyCollectionChangedAction.Remove:
                    for (int i = e.OldItems!.Count - 1; i >= 0; i--)
                    {
                        var status = (SourceStatus)e.OldItems[i]!;
                        int idx = IndexOfFilterOption(status.SourceId);
                        if (idx >= 0)
                        {
                            if (ReferenceEquals(SelectedFilterOption, FilterOptions[idx])) SelectedFilterOption = FilterOptions[0]; // its chip is gone - fall back to "All" rather than point at nothing
                            FilterOptions.RemoveAt(idx);
                        }
                    }
                    break;
                default:
                    // MusicLibrary.Sources only ever raises Add/Remove (see its own header) -
                    // nothing else to handle, but don't silently ignore a shape change if that
                    // contract ever changes.
                    break;
            }

            RefreshSourceGatedSurfaces();
        }

        private int IndexOfFilterOption(string sourceId)
        {
            for (int i = 0; i < FilterOptions.Count; i++)
            {
                if (FilterOptions[i].SourceId == sourceId) return i;
            }
            return -1;
        }

        private void OnLibraryPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MusicLibrary.IsIndexResident)) TryResumeCatalog();
            if (e.PropertyName == nameof(MusicLibrary.State))
            {
                OnPropertyChanged(nameof(State));
                RaiseContentSurfaceProperties(); // the spinner/message split keys off State
            }
            if (e.PropertyName == nameof(MusicLibrary.RefreshProgressText))
            {
                OnPropertyChanged(nameof(RefreshProgressText));
                OnPropertyChanged(nameof(CombinedStatusText));
            }

            // Disabling the last enabled source doesn't necessarily move the AGGREGATE state
            // (Empty -> Empty when it was never indexed), so State alone is not a sufficient
            // trigger for the "nothing to crawl" message - see NothingToCrawl.
            if (e.PropertyName == nameof(MusicLibrary.EnabledSourceCount)) RaiseContentSurfaceProperties();
        }

        /// <summary>
        /// Rebuilds the ACTIVE mode's projection only, off one coalesced
        /// MusicLibrary.Albums change - see QueueRebuild's own header for why this is
        /// coalesced rather than run per event.
        ///
        /// Only the active mode, deliberately. Rebuilding both unconditionally meant that
        /// while browsing Albums, every crawl publish also re-grouped the entire album list
        /// into artists and re-sorted the result - at the 20,000-album target that is tens of
        /// thousands of dictionary operations plus a ~5,000-element sort per second, on the
        /// UI thread, for a collection nobody is looking at. That is the same shape as the
        /// scalability bug the 2026-08-07 pass fixed (see ReconcileAlbums' history), so it is
        /// not worth reintroducing for convenience. The inactive projection goes stale and is
        /// rebuilt by OnModeChanged before its grid is ever shown.
        /// </summary>
        private void Rebuild()
        {
            if (_disposed || !_catalogGate.CanRefresh(AppForegroundState.IsForeground)) return;
            // Liked Songs and Playlists have no album-derived projection at all - their
            // collections come from PersonalLibraryService and are maintained by
            // MyMusicViewModel's own subscriptions, so a library crawl publishing albums is
            // genuinely nothing to do here beyond refreshing the rail.
            //
            // Songs is different from those two: it IS album-derived (MusicLibrary.GetSongsAsync
            // walks the same Albums list Albums/Artists mode already show), so a crawl publish
            // while Songs is the active category does need to refresh it, same as Albums/Artists
            // - LoadSongsAsync's own in-flight guard is what keeps that affordable rather than a
            // network re-walk on every one-second incremental-publish tick.
            if (Category == BrowseCategory.Artists) RebuildArtists();
            else if (Category == BrowseCategory.Albums) RebuildAlbums();
            else if (Category == BrowseCategory.Songs)
            {
                // A cache hit completes synchronously and already updates the rail.
                _ = LoadSongsAsync();
                if (!IsSongsLoading && !ShowSongsError) return;
            }
            RebuildJumpBar();
            if (IsArtists || IsAlbums) CatalogRowsRebuilt?.Invoke(this, EventArgs.Empty);
        }

        // A page owns its song projection. Only the latest progress snapshot may
        // be queued on the dispatcher, and retired work cannot repopulate it.
        private async Task LoadSongsAsync()
        {
            if (_disposed || !_catalogGate.CanRefresh(AppForegroundState.IsForeground) || Category != BrowseCategory.Songs) return;
            if (_songsLoad != null)
            {
                _songsDirty = true;
                return;
            }

            var owner = new CancellationTokenSource();
            _songsLoad = owner;
            _songsDirty = false;
            IsSongsLoading = true;
            SongsLoadStatusText = DisplayedSongs.Count == 0 ? "Loading songs…" : "Refreshing songs…";
            try
            {
                // A refresh starts from album one. Its partial snapshots would remove
                // focused rows from later albums, only to add them back a moment later.
                Action<IReadOnlyList<Track>>? progress = DisplayedSongs.Count == 0
                    ? snapshot => OnSongsProgress(owner, snapshot) : null;
                var songs = await _library.LoadAllSongsAsync(progress, owner.Token);
                if (!OwnsSongsLoad(owner)) return;
                ClearPendingSongs(owner);
                PublishSongs(songs);
                SongsErrorText = songs.Count == 0 ? "No songs found." : null;
            }
            catch (OperationCanceledException)
            {
                // Navigation, backgrounding, or a retired index is not a load error.
            }
            catch (Exception ex)
            {
                if (OwnsSongsLoad(owner))
                    SongsErrorText = Core.ErrorCodes.Annotate($"Couldn't load songs: {ex.Message}", Core.ErrorCodes.TrackListLoadFailed);
            }
            finally
            {
                ClearPendingSongs(owner);
                if (ReferenceEquals(_songsLoad, owner))
                {
                    _songsLoad = null;
                    IsSongsLoading = false;
                    bool refresh = _songsDirty;
                    _songsDirty = false;
                    if (refresh && !_disposed && AppForegroundState.IsForeground &&
                        Category == BrowseCategory.Songs) _ = LoadSongsAsync();
                }
                owner.Dispose();
            }
        }

        private bool OwnsSongsLoad(CancellationTokenSource owner)
            => !_disposed && AppForegroundState.IsForeground &&
                ReferenceEquals(_songsLoad, owner) && !owner.IsCancellationRequested;

        private void ClearPendingSongs(CancellationTokenSource owner)
        {
            lock (_songsProgressLock)
                if (_pendingSongs.HasValue && ReferenceEquals(_pendingSongs.Value.Owner, owner))
                    _pendingSongs = null;
        }

        private void CancelSongsLoad()
        {
            var owner = _songsLoad;
            _songsLoad = null;
            _songsDirty = false;
            if (owner != null)
            {
                ClearPendingSongs(owner);
                CancellationCleanup.Cancel(owner);
            }
            IsSongsLoading = false;
        }

        private void OnSongsProgress(CancellationTokenSource owner, IReadOnlyList<Track> songsSoFar)
        {
            if (!OwnsSongsLoad(owner)) return;
            if (_dispatcher == null || _dispatcher.HasThreadAccess)
            {
                ApplySongsProgress(owner, songsSoFar);
                return;
            }

            lock (_songsProgressLock)
            {
                if (!OwnsSongsLoad(owner)) return;
                _pendingSongs = (owner, songsSoFar);
                if (_songsProgressQueued) return;
                _songsProgressQueued = true;
            }

            _ = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                (CancellationTokenSource Owner, IReadOnlyList<Track> Songs)? pending;
                lock (_songsProgressLock)
                {
                    pending = _pendingSongs;
                    _pendingSongs = null;
                    _songsProgressQueued = false;
                }
                if (pending.HasValue) ApplySongsProgress(pending.Value.Owner, pending.Value.Songs);
            });
        }

        private void ApplySongsProgress(CancellationTokenSource owner, IReadOnlyList<Track> songsSoFar)
        {
            if (!OwnsSongsLoad(owner)) return;
            PublishSongs(songsSoFar);
            SongsLoadStatusText = $"Loading songs — {songsSoFar.Count:N0} so far…";
        }

        private void PublishSongs(IReadOnlyList<Track> songs)
        {
            ReconcileSongs(DisplayedSongs, songs);
            ApplyNowPlayingToSongs();
            RebuildJumpBar();
            CatalogRowsRebuilt?.Invoke(this, EventArgs.Empty);
        }

        private void OnForegroundChanged(bool foreground)
        {
            if (_disposed) return;
            if (foreground)
            {
                TryResumeCatalog();
                return;
            }

            _catalogGate.Suspend();
            CancelSongsLoad();
            foreach (var tile in DisplayedAlbums) tile.SuspendArt();

            // The selected collection, its containers and jump-bar focus stay intact.
            // Each collapsed tab can hold the entire previous catalog. Detach only those
            // projections, once, without a Reset or thousands of Remove notifications.
            // Rebuild populates a tab when the user next selects it.
            if (!IsSongs && DisplayedSongs.Count != 0)
            {
                DisplayedSongs = new();
                OnPropertyChanged(nameof(DisplayedSongs));
            }
            if (!IsArtists && DisplayedArtists.Count != 0)
            {
                DisplayedArtists = new();
                OnPropertyChanged(nameof(DisplayedArtists));
            }
            if (!IsAlbums && DisplayedAlbums.Count != 0)
            {
                DisplayedAlbums = new();
                OnPropertyChanged(nameof(DisplayedAlbums));
            }
        }

        private void TryResumeCatalog()
        {
            if (_disposed || !_catalogGate.TryResume(AppForegroundState.IsForeground, _library.IsIndexResident)) return;
            Rebuild();
            foreach (var tile in DisplayedAlbums) tile.ResumeArt();
        }

        /// <summary>
        /// R2 render feedback (2026-08-16, Noah: "no highlight or feedback for what song is
        /// playing"). Called after every reconcile (a freshly-inserted row starts at IsPlaying
        /// false regardless of whether it's the live track) and from the CurrentTrackChanged
        /// subscription below (playback advances while Songs is open). O(n) over DisplayedSongs,
        /// which this app's current library sizes make cheap; see the class header's own caveat
        /// about the Songs list not yet being built for the 20,000-album target.
        /// </summary>
        private void ApplyNowPlayingToSongs()
        {
            if (_disposed || !AppForegroundState.IsForeground || Category != BrowseCategory.Songs) return;
            var playing = _engine?.CurrentTrack;
            foreach (var row in DisplayedSongs)
                row.IsPlaying = playing != null && row.Track.SourceId == playing.SourceId && row.Track.Id == playing.Id;
        }

        /// <summary>
        /// ⚠ MUST MARSHAL - this handler runs on a MEDIA-PIPELINE THREAD, not the UI thread.
        /// PlaybackEngine raises CurrentTrackChanged from MediaPlaybackList.CurrentItemChanged,
        /// a WinRT callback the platform delivers on its own thread. Setting
        /// SearchTrackRowViewModel.IsPlaying from there raises PropertyChanged, and under .NET
        /// Native PropertyChangedEventArgs is a projected WinRT type whose factory is
        /// thread-affine - so constructing it off the UI thread throws
        /// "The application called an interface that was marshalled for a different thread"
        /// (HRESULT 0x8001010E) out of an event handler, with no catch above it.
        ///
        /// Shipped broken 2026-08-16 with the now-playing-highlight feature and found by Noah on
        /// a real render the same day. It was NOT specific to any one track: it fired on the
        /// first track change after opening this tab, whether that track played correctly or not.
        /// Every other subscriber to this event already marshals - HomePlayerDockControl and
        /// PlayerViewModel both wrap their handler bodies in RunOnUi, and HomeViewModel routes
        /// through QueueRebuild's dispatcher hop - which is exactly why this one looked correct
        /// in review: it was the only one that didn't, and the omission is invisible in the diff.
        ///
        /// ⚠ Do NOT "simplify" this back to a direct call. ApplyNowPlayingToSongs is also invoked
        /// from ApplySongsProgress, which is ALREADY on the UI thread - that call site is the
        /// reason this one looks redundant and is not.
        /// </summary>
        private void OnCurrentTrackChanged(object? sender, EventArgs e)
        {
            if (!_catalogGate.CanRefresh(AppForegroundState.IsForeground)) return;
            // Null dispatcher means no XAML host (the headless verification harness) - nothing to
            // marshal to and no frames to protect, same reasoning as QueueRebuild's own branch.
            if (_dispatcher == null)
            {
                ApplyNowPlayingToSongs();
                return;
            }

            _ = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (_disposed) return; // navigated away between the track change and this callback
                ApplyNowPlayingToSongs();
            });
        }

        // Reuse each occurrence once, including duplicate songs. A restored library
        // can provide a new Track (updated path or tags) for the same source and id.
        private static void ReconcileSongs(ObservableCollection<SearchTrackRowViewModel> current, IReadOnlyList<Track> target)
        {
            static (string, string) Key(Track track) => (track.SourceId, track.Id);

            int prefix = 0;
            while (prefix < current.Count && prefix < target.Count &&
                Key(current[prefix].Track) == Key(target[prefix]))
            {
                current[prefix].UpdateTrack(target[prefix]);
                prefix++;
            }

            // Initial load, append-only progress, unchanged refresh and tail removal
            // need no per-song lookup table.
            if (prefix == current.Count || prefix == target.Count)
            {
                while (current.Count > target.Count) current.RemoveAt(current.Count - 1);
                for (int i = prefix; i < target.Count; i++)
                    current.Add(new SearchTrackRowViewModel(target[i], SearchMatchTier.Exact));
                return;
            }

            var counts = new Dictionary<(string, string), (int Have, int Need)>();
            for (int i = prefix; i < target.Count; i++)
            {
                var key = Key(target[i]);
                counts.TryGetValue(key, out var count);
                counts[key] = (0, count.Need + 1);
            }
            for (int i = prefix; i < current.Count; i++)
            {
                var key = Key(current[i].Track);
                counts.TryGetValue(key, out var count);
                counts[key] = (count.Have + 1, count.Need);
            }

            // Remove surplus rows from the end. A single deletion near the start
            // should not cause a Move for every surviving row after it.
            for (int i = current.Count - 1; i >= prefix; i--)
            {
                var key = Key(current[i].Track);
                var count = counts[key];
                if (count.Have <= count.Need) continue;
                current.RemoveAt(i);
                counts[key] = (count.Have - 1, count.Need);
            }

            for (int i = prefix; i < target.Count; i++)
            {
                var key = Key(target[i]);
                var count = counts[key];
                if (count.Have == 0)
                {
                    current.Insert(i, new SearchTrackRowViewModel(target[i], SearchMatchTier.Exact));
                    continue;
                }

                int index = i;
                while (Key(current[index].Track) != key) index++;
                if (index != i) current.Move(index, i);
                current[i].UpdateTrack(target[i]);
                counts[key] = (count.Have - 1, count.Need);
            }
        }

        private void RebuildAlbums()
        {
            string? sourceFilter = SelectedFilterOption?.SourceId;
            IEnumerable<Album> filtered = sourceFilter == null
                ? _library.Albums
                // Sources[] is what a merged row actually carries (item 13, Track.cs §4.7);
                // SourceId alone covers the merge-toggle-off view, where every row IS its own
                // single-source entry and Sources is a defensive one-element fallback rather
                // than the live merge output - checking both keeps the chip correct either way.
                : _library.Albums.Where(a => a.SourceId == sourceFilter || a.Sources.Contains(sourceFilter));

            // Every ordering ends in an Id tiebreak - same reasoning MusicLibrary.cs's own
            // header gives for its crawl's stable sort: without a total order, equal-comparing
            // albums can swap between rebuilds under an unstable sort, and ReconcileAlbums below
            // would faithfully turn that into a focus-moving Move on every rebuild.
            List<Album> target = SortMode switch
            {
                AlbumSortMode.RecentlyAdded => filtered
                    .OrderByDescending(a => a.DateCreated ?? DateTimeOffset.MinValue)
                    .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(a => a.Id, StringComparer.Ordinal)
                    .ToList(),
                _ => filtered
                    .OrderBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(a => a.Id, StringComparer.Ordinal)
                    .ToList(),
            };

            ReconcileAlbums(DisplayedAlbums, target);
        }

        /// <summary>
        /// Phase C - the Artists-mode projection. Groups the SAME merged album list Albums
        /// mode already shows by AlbumKey.ForArtist(album.Artist) (design doc §07's "Confirmed
        /// - Artist identity for v1") - no separate artist fetch, no new MusicLibrary
        /// capability, just a different grouping of data already in memory. Always sorted
        /// OrdinalIgnoreCase by display name (there's no "Recently Added" concept for an
        /// artist grouping several albums with different dates) - matches the jump bar's own
        /// proposed collation (design doc §03's "Open question - collation").
        /// </summary>
        private void RebuildArtists()
        {
            // Grouping extracted to ArtistGrouping (Phase G) so Home's "Recently played artists"
            // shelf resolves an artist key to the exact same ArtistSummary this grid shows - see
            // that class's header for why a second copy would be a silent-divergence bug.
            var summaries = new List<ArtistSummary>(ArtistGrouping.BuildAll(_library.Albums).Values);

            List<ArtistSummary> target = summaries
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.ArtistKey, StringComparer.Ordinal) // total-order tiebreak - same reasoning as every other sort in this file
                .ToList();

            ReconcileArtists(DisplayedArtists, target);
        }

        /// <summary>Same Remove/Insert/Move-in-place discipline as ReconcileAlbums/AlbumTileReconciler - kept private/inline since, unlike album tiles, no second page needs an artist-tile reconciler yet.</summary>
        private static void ReconcileArtists(ObservableCollection<ArtistTileViewModel> current, IReadOnlyList<ArtistSummary> target)
        {
            var targetKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var artist in target) targetKeys.Add(artist.ArtistKey);

            for (int i = current.Count - 1; i >= 0; i--)
            {
                if (!targetKeys.Contains(current[i].Artist.ArtistKey)) current.RemoveAt(i);
            }

            var currentKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tile in current) currentKeys.Add(tile.Artist.ArtistKey);

            for (int i = 0; i < target.Count; i++)
            {
                if (i < current.Count && current[i].Artist.ArtistKey == target[i].ArtistKey)
                {
                    if (!ReferenceEquals(current[i].Artist, target[i])) current[i].UpdateArtist(target[i]);
                    continue;
                }

                if (!currentKeys.Contains(target[i].ArtistKey))
                {
                    current.Insert(i, new ArtistTileViewModel(target[i]));
                    currentKeys.Add(target[i].ArtistKey);
                    continue;
                }

                int existingIndex = -1;
                for (int j = i; j < current.Count; j++)
                {
                    if (current[j].Artist.ArtistKey == target[i].ArtistKey) { existingIndex = j; break; }
                }
                if (existingIndex >= 0)
                {
                    current.Move(existingIndex, i);
                    if (!ReferenceEquals(current[i].Artist, target[i])) current[i].UpdateArtist(target[i]);
                }
                else
                {
                    current.Insert(i, new ArtistTileViewModel(target[i]));
                    currentKeys.Add(target[i].ArtistKey);
                }
            }
        }

        /// <summary>
        /// Phase C (design doc §03) - recomputes the jump bar rail for whichever mode/sort is
        /// currently active. Artists mode is always alphabetical, so it's always eligible;
        /// Albums mode only makes sense for the Alphabetical sort (Recently Added has no
        /// letter-ordering promise to keep - a rail there would be lying). ShowJumpBar is the
        /// design doc's own threshold: "&gt;12 items - roughly two grid rows or 12 list rows,
        /// otherwise it just adds chrome that does nothing."
        ///
        /// RAIL ORDER MUST MATCH THE DISPLAYED SORT'S ORDER, and that's the whole reason the
        /// overflow bucket is emitted FIRST rather than last. Both displayed collections sort
        /// OrdinalIgnoreCase, where digits (0x30-0x39) and most punctuation sort BEFORE
        /// letters (0x41+) and non-Latin scripts sort AFTER 'Z'. So the real on-screen order
        /// is: "#" bucket, A-Z, then any non-Latin first letters. Emitting "#" last (the first
        /// version of this method did, following the mockup's illustrative rail art) made
        /// FirstIndex non-monotonic down the rail, which in turn made LB/RB stepping jump
        /// backwards to index 0 on the last step - the rail would have been quietly lying
        /// about ordering, which is exactly the correctness bug the design doc's collation
        /// note warns about.
        ///
        /// Reconciled in place, never Clear()'d - see JumpBarEntryViewModel's own header for
        /// why (this runs ~1/second for the length of a crawl, and the rail is a ListView
        /// whose containers - and a player's gamepad focus on one - must survive that).
        /// </summary>
        private void RebuildJumpBar()
        {
            IEnumerable<string> keys = Category switch
            {
                BrowseCategory.Artists => DisplayedArtists.Select(a => a.Name),
                // Empty keys collapse the rail, which is how "this category/sort cannot honour a
                // letter rail" is expressed without a second code path - see SupportsLikedJumpBar.
                BrowseCategory.LikedSongs when SupportsLikedJumpBar => MyMusic?.JumpBarKeys ?? Array.Empty<string>(),
                BrowseCategory.Albums when SortMode == AlbumSortMode.Alphabetical => DisplayedAlbums.Select(a => a.Artist),
                // Songs is always Title-sorted (MusicLibrary.GetSongsAsync's own collation), so
                // unlike Albums it needs no sort-mode guard - it's honest every time it's shown.
                BrowseCategory.Songs => DisplayedSongs.Select(s => s.Title),
                _ => Array.Empty<string>(),
            };

            var firstIndexByLetter = new Dictionary<string, int>(StringComparer.Ordinal);
            var extraLetters = new List<string>();
            int count = 0;
            foreach (var key in keys)
            {
                int i = count++;
                string letter = JumpBarKey.FirstLetter(key);
                if (firstIndexByLetter.ContainsKey(letter)) continue;
                firstIndexByLetter[letter] = i;
                bool isAsciiLetter = letter.Length == 1 && letter[0] is >= 'A' and <= 'Z';
                if (!isAsciiLetter && letter != JumpBarKey.Overflow) extraLetters.Add(letter);
            }
            ShowJumpBar = count > 12;
            // Non-Latin buckets are discovered in display order already (the loop above walks
            // the sorted collection), so they need no separate sort to stay monotonic.

            var target = new List<string>(1 + 26 + extraLetters.Count);
            if (firstIndexByLetter.ContainsKey(JumpBarKey.Overflow)) target.Add(JumpBarKey.Overflow);
            for (char c = 'A'; c <= 'Z'; c++) target.Add(c.ToString());
            target.AddRange(extraLetters);

            ReconcileJumpBar(target);

            foreach (var entry in JumpBarEntries)
            {
                bool has = firstIndexByLetter.TryGetValue(entry.Letter, out int idx);
                entry.Update(has, has ? idx : -1);
            }

            // The marker's letter may have just gone empty (a re-merge, a source removed).
            // Dropping it then means the next LB/RB press restarts from the rail's edge
            // rather than stepping relative to a letter that no longer has anything behind it.
            if (_currentLetter != null && !_currentLetter.HasEntries)
            {
                _currentLetter.IsCurrent = false;
                _currentLetter = null;
            }
        }

        /// <summary>
        /// Remove/Insert-only reconcile of the rail against `target`'s letters, keyed on
        /// Letter. In the overwhelmingly common case (A-Z already present, no new script
        /// discovered) this does nothing at all, which is the point - see
        /// JumpBarEntryViewModel's header. No Move pass: the only entries that ever change
        /// position are the overflow bucket appearing at the front and non-Latin letters
        /// appended at the back, both of which a plain insert already places correctly.
        /// </summary>
        private void ReconcileJumpBar(IReadOnlyList<string> target)
        {
            var targetLetters = new HashSet<string>(StringComparer.Ordinal);
            foreach (var letter in target) targetLetters.Add(letter);

            for (int i = JumpBarEntries.Count - 1; i >= 0; i--)
            {
                if (targetLetters.Contains(JumpBarEntries[i].Letter)) continue;
                if (ReferenceEquals(JumpBarEntries[i], _currentLetter)) _currentLetter = null; // about to be removed - don't leave the marker pointing at an orphan
                JumpBarEntries.RemoveAt(i);
            }

            for (int i = 0; i < target.Count; i++)
            {
                if (i < JumpBarEntries.Count && JumpBarEntries[i].Letter == target[i]) continue;
                JumpBarEntries.Insert(i, new JumpBarEntryViewModel(target[i]));
            }
        }

        /// <summary>
        /// LB/RB (design doc §03/06) - steps the "current letter" marker to the previous/next
        /// non-empty entry and returns it so the host page can scroll/focus its FirstIndex.
        /// Null return means there's nowhere to step (no entries at all, or already at an
        /// edge with direction pushing further past it - clamps rather than wraps, so
        /// repeatedly pressing RB at the end is a safe no-op instead of surprising the player
        /// by wrapping back to A).
        /// </summary>
        public JumpBarEntryViewModel? StepLetter(int direction)
        {
            var withEntries = JumpBarEntries.Where(e => e.HasEntries).ToList();
            if (withEntries.Count == 0) return null;

            int currentPos = _currentLetter != null ? withEntries.IndexOf(_currentLetter) : -1;
            int nextPos = currentPos < 0
                ? (direction > 0 ? 0 : withEntries.Count - 1)
                : currentPos + direction;
            if (nextPos < 0 || nextPos >= withEntries.Count) return null; // clamp - see summary

            return SetCurrentLetter(withEntries[nextPos]);
        }

        /// <summary>Rail A-press (design doc §03/06) - jumps straight to the chosen letter. Null if the letter has no entries (shouldn't be reachable - see JumpBarControl, which disables those - but defensive rather than trusting the caller).</summary>
        public JumpBarEntryViewModel? JumpToEntry(JumpBarEntryViewModel entry)
            => entry.HasEntries ? SetCurrentLetter(entry) : null;

        /// <summary>
        /// LT/RT subcategory cycling (2026-08-16, Noah's render feedback: "with 5 subtabs and
        /// dense info below it could take a while to swap through raw dpad nav"). Before this,
        /// switching subcategories meant moving focus up to the tab row (D-pad Up) and then
        /// stepping across it one tab at a time - up to four hops between Artists and Playlists.
        /// LT/RT jump the category directly from anywhere on the page, the same "doesn't require
        /// the tab row to own focus first" property LB/RB's jump-bar stepping already has.
        ///
        /// ⚠ This is an implementer's judgment call, not a re-derivation of an existing decision:
        /// LT/RT were unclaimed on Browse (CLAUDE.md's gamepad map has no entry for either here),
        /// and pairing them with the already-shipped LB/RB jump-bar pair mirrors how Home already
        /// pairs LT (Settings) with RT (Play/Pause) - two adjacent controls, two related but
        /// distinct "step through something" gestures. If this reads wrong on a controller, it's
        /// cheap to rebind; it does not touch a persisted format or IMusicSource.
        ///
        /// Order matches the subcategory tab row's own left-to-right order (BrowsePage.xaml,
        /// reordered the same session: Artists, Albums, Songs, Liked Songs, Playlists). Clamps
        /// rather than wraps, same convention as StepLetter above - repeatedly pressing RT at
        /// Playlists is a safe no-op, not a surprise wrap back to Artists.
        /// </summary>
        private static readonly BrowseCategory[] TabOrder =
        {
            BrowseCategory.Artists,
            BrowseCategory.Albums,
            BrowseCategory.Songs,
            BrowseCategory.LikedSongs,
            BrowseCategory.Playlists,
        };

        public void CycleCategory(int direction)
        {
            int current = Array.IndexOf(TabOrder, Category);
            if (current < 0) current = 0;
            int next = current + direction;
            if (next < 0 || next >= TabOrder.Length) return; // clamp, not wrap - see summary
            Category = TabOrder[next];
        }

        private JumpBarEntryViewModel SetCurrentLetter(JumpBarEntryViewModel entry)
        {
            if (_currentLetter != null) _currentLetter.IsCurrent = false;
            _currentLetter = entry;
            entry.IsCurrent = true;
            return entry;
        }

        // Reconciles DisplayedAlbums to exactly match `target`'s order using only
        // Remove/Insert/Move - never Clear() - so a bound GridView never sees a Reset (see
        // this class's own header). Extracted to AlbumTileReconciler.cs (Phase C) so
        // ArtistPage's own single-artist album grid can reuse the exact same algorithm and
        // complexity reasoning instead of a second hand-rolled copy - see that file's header
        // for the full O(n²)-avoidance writeup.
        private static void ReconcileAlbums(ObservableCollection<AlbumTileViewModel> current, IReadOnlyList<Album> target)
            => AlbumTileReconciler.Reconcile(current, target);

        public void Dispose()
        {
            _disposed = true; // a rebuild may already be queued on the dispatcher - see QueueRebuild
            AppForegroundState.Changed -= OnForegroundChanged;
            CancelSongsLoad();
            ((INotifyCollectionChanged)_library.Albums).CollectionChanged -= OnAlbumsChanged;
            ((INotifyCollectionChanged)_library.Sources).CollectionChanged -= OnSourcesChanged;
            _library.PropertyChanged -= OnLibraryPropertyChanged;
            if (_app != null) _app.SourcesRestoredChanged -= OnSourcesRestoredChanged;
            if (_engine != null) _engine.CurrentTrackChanged -= OnCurrentTrackChanged; // R2 - app-lifetime singleton, must unsubscribe (CLAUDE.md)
            if (MyMusic != null)
            {
                MyMusic.ContentChanged -= OnMyMusicContentChanged;
                MyMusic.Dispose(); // it holds subscriptions to the app-lifetime PersonalLibraryService - see its own header
            }
        }
    }
}
