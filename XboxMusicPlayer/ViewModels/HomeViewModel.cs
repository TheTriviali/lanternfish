using System;
using System.Threading;
using Lanternfish.Playback;
using Lanternfish.Player.Logic.Player;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase G (design/ui-plan-home.html) - Home's view-model: a stack of shelves rendered from
    /// the persisted <c>{ kind, enabled, order }</c> layout, each reconciled in place against
    /// the live merged index and the personal library.
    ///
    /// Subscribes to the app-lifetime MusicLibrary and PersonalLibraryService, so it is
    /// IDisposable and HomePage must dispose it - CLAUDE.md's "every page/control that
    /// subscribes to an app-lifetime singleton's events must unsubscribe" rule, the one that
    /// caused a real 4 GB memory climb when it was missed.
    /// </summary>
    public sealed partial class HomeViewModel : ObservableObject, IDisposable
    {
        /// <summary>
        /// Tiles built per shelf. Seven fit on screen with a 24 epx peek of the eighth (§03), so
        /// 12 gives roughly half a screen of scroll headroom past the peek without making a
        /// rebuild - which runs about once a second for the length of a crawl - proportional to
        /// library size. Nothing about the layout depends on this number; it only bounds work.
        /// </summary>
        private const int TilesPerShelf = 12;

        private readonly MusicLibrary _library;
        private readonly PersonalLibraryService _personal;

        // Captured at construction (always on the UI thread, from HomePage's constructor) and
        // used only to coalesce rebuilds - see QueueRebuild. Null in a headless host.
        private readonly CoreDispatcher? _dispatcher;
        private int _rebuildQueued;
        private int _fullRebuildRequested;
        private volatile bool _disposed;
        private Dictionary<string, Album>? _albumsByKey;
        private readonly CatalogPresentationGate _catalogGate = new();

        /// <summary>
        /// ⚠ LOAD-BEARING (§04, "the randomness has to be frozen"). The "From your library"
        /// sample is drawn ONCE per page instance and held. A crawl publishes roughly once a
        /// second and every publish rebuilds every shelf; re-sampling on each rebuild would
        /// reshuffle tiles under the player's thumb about once a second and destroy the focused
        /// container each time. Later publishes reconcile this frozen key list against the live
        /// index, which is why the reconciler sees a stable order and does nothing.
        ///
        /// Null means "not drawn yet" - either the library is still settling, or Home was just
        /// entered. Re-entering Home builds a fresh HomeViewModel and therefore a fresh sample,
        /// which is the intended "it changes when you come back" behaviour.
        ///
        /// Holds merged ALBUM KEYS, not Album.Id: the winning candidate of a merged row - and so
        /// its Id - can change as sources finish crawling, which would silently drop tiles out
        /// of a sample that is supposed to be frozen.
        /// </summary>
        private IReadOnlyList<string>? _frozenSampleKeys;

        private readonly Random _random = new();

        // Phase I: the feature card's Resume state names a track number, which is only knowable
        // from a queue loaded in THIS process (nothing persists a playback position - see
        // FeatureCardViewModel's header). Nullable for the same reason _dispatcher is: the
        // verification harness has no engine.
        private readonly Playback.PlaybackEngine? _engine;

        public HomeViewModel(MusicLibrary library, PersonalLibraryService personal, Playback.PlaybackEngine? engine = null)
        {
            _library = library;
            _personal = personal;
            _engine = engine;
            _dispatcher = Window.Current?.Dispatcher;

            if (_engine != null)
            {
                _engine.CurrentTrackChanged += OnPlaybackChanged;
                _engine.QueueChanged += OnPlaybackChanged;
                // Added 2026-08-15 (Noah: "Resume" on a track that is actually playing right now
                // reads as nonsense - there's nothing to pick up). Whether the card should say
                // Resume depends on PLAYING vs PAUSED, not just "is a queue loaded", so a state
                // flip has to reach the card even with the track and queue unchanged. Raised off
                // the media pipeline's thread - same as OnPlaybackChanged above - hence the
                // dispatcher marshal in OnPlaybackStateChanged rather than calling Rebuild direct.
                _engine.NativePlayer.PlaybackSession.PlaybackStateChanged += OnPlaybackStateChanged;
            }

            ((INotifyCollectionChanged)_library.Albums).CollectionChanged += OnAlbumsChanged;
            _library.PropertyChanged += OnLibraryPropertyChanged;
            _personal.Changed += OnPersonalChanged;
            _personal.RecentsChanged += OnPersonalChanged;
            _personal.ShelvesChanged += OnShelvesChanged;

            // Same two inputs, and the same reasoning, as LibraryViewModel.RefreshSourceGatedSurfaces:
            // "no sources configured" is not answerable until launch-time reconnect has finished
            // registering them, and answering early flashes the onboarding button on every launch.
            // Phase H also depends on this: App's onboarding trigger keys off the SAME signal, so
            // this button and the welcome flow can never disagree about whether there are sources.
            _app = Application.Current as App;
            if (_app != null)
            {
                _app.SourcesRestoredChanged += OnSourcesRestoredChanged;
                RefreshShowAddSourceButton();
            }

            AppForegroundState.Changed += OnForegroundChanged;
            RebuildShelfList();
            Rebuild();
        }

        // Nullable and null-checked at every use - a headless host (the verification harness) has
        // no App instance, same reason _dispatcher is nullable above.
        private readonly App? _app;

        private void OnSourcesRestoredChanged(object? sender, EventArgs e) => RefreshShowAddSourceButton();

        private void RefreshShowAddSourceButton()
            => ShowAddSourceButton = _app != null && _app.SourcesRestored && _library.Sources.Count == 0;

        /// <summary>
        /// Onboarding chrome inside the empty state (Noah, 2026-08-08): the message used to name
        /// Settings as the place to go, which is a worse instruction than a button that just goes
        /// there. Gated identically to Browse's header button, so the two can't disagree about
        /// whether a source exists.
        /// </summary>
        [ObservableProperty]
        private bool showAddSourceButton;

        /// <summary>
        /// Phase I's feature card. Owned here rather than by the page so it is recomputed on the
        /// same coalesced cadence as the shelves - it reads the same merged index this class
        /// already builds once per rebuild, and re-deriving it on a separate signal would mean a
        /// second full pass over the library.
        /// </summary>
        public FeatureCardViewModel FeatureCard { get; } = new();

        /// <summary>The shelves currently laid out, in display order. Only the ENABLED ones are here; a disabled shelf is absent, and an enabled-but-empty one is present with IsVisible false (see ShelfViewModel's header for why that distinction matters for focus).</summary>
        public ObservableCollection<ShelfViewModel> Shelves { get; } = new();

        /// <summary>Proxies MusicLibrary's crawl progress line into the shared three-zone status row, so it sits at the same y on Home as it does on Browse (§03).</summary>
        public string RefreshProgressText => _library.RefreshProgressText;

        /// <summary>
        /// One shared line for anything that failed while the player was on this screen - a
        /// failed play, and every PersistResult a Home action produces. Phase D's exit condition
        /// applies here unchanged: a save failure is observable, and since Phase G it also
        /// carries an error code (§06).
        /// </summary>
        [ObservableProperty]
        private string? statusText;

        /// <summary>
        /// True when there is genuinely nothing to put on Home. Distinct from "still crawling":
        /// a spinner is a promise that something is coming, and PHILOSOPHY.md §5.5 plus the
        /// 2026-08-08 empty-state fix are both explicit that making that promise with nothing to
        /// crawl is a lie the user can wait on indefinitely.
        /// </summary>
        public bool ShowEmptyState
        {
            get
            {
                // Phase I: the card counts. A library with albums but no history and no playlists
                // has no visible shelf and still has a perfectly good discover card to land on -
                // painting "Add a source to get started" over it would be wrong twice over.
                if (FeatureCard.HasContent) return false;
                foreach (var shelf in Shelves)
                {
                    if (shelf.IsVisible) return false;
                }
                return true;
            }
        }

        /// <summary>Names the next action rather than only reporting absence - the same rule the Browse empty states follow.</summary>
        public string EmptyStateMessage => _library.State == LibraryRefreshState.Empty && _library.EnabledSourceCount > 0
            ? "Finding your music…"
            : "Add a source to get started.";

        // --- change plumbing ---

        // Coalesces a burst of CollectionChanged events into ONE rebuild. Identical reasoning to
        // LibraryViewModel.QueueRebuild - MusicLibrary.ApplyMerged raises one event per row it
        // inserts or moves, so a single 200-album crawl page raises ~200 events and rebuilding
        // per event would mean 200 full shelf rebuilds per second on the UI thread.
        private void OnAlbumsChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRebuild();

        private void OnPersonalChanged(object? sender, EventArgs e) => QueueRebuild();

        // Raised off the media pipeline's thread, not the UI thread - which is exactly why this
        // goes through QueueRebuild rather than calling Rebuild directly. The card's "Resume -
        // track N" and the ambient bed both follow what is loaded.
        private void OnPlaybackChanged(object? sender, EventArgs e) => QueueRebuild(cardOnly: true);

        private void OnPlaybackStateChanged(Windows.Media.Playback.MediaPlaybackSession sender, object args) => QueueRebuild(cardOnly: true);

        private void OnShelvesChanged(object? sender, EventArgs e)
        {
            if (_disposed || !_catalogGate.CanRefresh(AppForegroundState.IsForeground)) return;
            RebuildShelfList();
            Rebuild();
        }

        private void OnLibraryPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MusicLibrary.IsIndexResident)) TryResumeCatalog();
            if (e.PropertyName == nameof(MusicLibrary.RefreshProgressText)) OnPropertyChanged(nameof(RefreshProgressText));

            // State is what gates the frozen sample: it may only be drawn once the library has
            // settled (§04 - "a sample over 1,240 of an eventual 4,288 albums is worse than
            // none"), so a transition out of Refreshing is exactly when the shelf can appear.
            if (e.PropertyName == nameof(MusicLibrary.State) || e.PropertyName == nameof(MusicLibrary.EnabledSourceCount))
            {
                OnPropertyChanged(nameof(EmptyStateMessage));
                QueueRebuild();
            }
        }

        private void QueueRebuild(bool cardOnly = false)
        {
            if (_disposed || !_catalogGate.CanRefresh(AppForegroundState.IsForeground)) return;
            if (!cardOnly) Interlocked.Exchange(ref _fullRebuildRequested, 1);
            if (_dispatcher == null)
            {
                DrainRebuild();
                return;
            }

            if (Interlocked.Exchange(ref _rebuildQueued, 1) != 0) return;
            _ = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, DrainRebuild);
        }

        private void DrainRebuild()
        {
            Interlocked.Exchange(ref _rebuildQueued, 0);
            bool full = Interlocked.Exchange(ref _fullRebuildRequested, 0) != 0;
            if (_disposed || !_catalogGate.CanRefresh(AppForegroundState.IsForeground)) return;
            if (full || _albumsByKey == null) Rebuild();
            else RefreshFeatureCard(_albumsByKey);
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
            _albumsByKey = null;
            foreach (var shelf in Shelves)
                foreach (var tile in shelf.Tiles) tile.SuspendArt();
            FeatureCard.SuspendArt();
        }

        private void TryResumeCatalog()
        {
            if (_disposed || !_catalogGate.TryResume(AppForegroundState.IsForeground, _library.IsIndexResident)) return;
            RebuildShelfList();
            Rebuild();
            foreach (var shelf in Shelves)
                foreach (var tile in shelf.Tiles) tile.ResumeArt();
            FeatureCard.ResumeArt();
        }

        // --- shelf list (the persisted layout) ---

        /// <summary>
        /// Brings <see cref="Shelves"/> in line with the persisted layout, keyed on ShelfKind and
        /// reconciled with Remove/Insert/Move so a "Move shelf up" keeps the moved shelf's tiles,
        /// containers and focus rather than rebuilding it from nothing.
        ///
        /// ⚠ CHANGED 2026-08-15: this now targets EVERY ShelfKind <c>_personal.Shelves</c> knows
        /// about (it always has all six - NormalizeShelves' own guarantee), not just the ones
        /// Enabled. Visibility - including a disabled kind temporarily borrowed as filler - is
        /// decided per-rebuild in <see cref="Rebuild"/> instead, via each shelf's IsVisible. That
        /// split is what lets a filler shelf appear and disappear as the library changes without
        /// inserting/removing rows from this collection each time, which is exactly the container
        /// churn this method exists to avoid (its own original header, still true).
        /// </summary>
        private void RebuildShelfList()
        {
            var target = new List<ShelfKind>();
            foreach (var preference in _personal.Shelves)
            {
                target.Add(preference.Kind);
            }

            for (int i = Shelves.Count - 1; i >= 0; i--)
            {
                if (!target.Contains(Shelves[i].Kind)) Shelves.RemoveAt(i);
            }

            for (int i = 0; i < target.Count; i++)
            {
                if (i < Shelves.Count && Shelves[i].Kind == target[i]) continue;

                int existing = -1;
                for (int j = i; j < Shelves.Count; j++)
                {
                    if (Shelves[j].Kind == target[i]) { existing = j; break; }
                }
                if (existing >= 0) Shelves.Move(existing, i);
                else Shelves.Insert(i, new ShelfViewModel(target[i], ShelfViewModel.LabelFor(target[i])));
            }
        }

        /// <summary>The shelves the user has hidden, for the Menu's "Show hidden shelves…" entry (§04). Empty when nothing is hidden, which is what lets the host omit that entry entirely rather than showing an empty submenu.</summary>
        public IReadOnlyList<ShelfKind> HiddenShelfKinds
        {
            get
            {
                var hidden = new List<ShelfKind>();
                foreach (var preference in _personal.Shelves)
                {
                    if (!preference.Enabled) hidden.Add(preference.Kind);
                }
                return hidden;
            }
        }

        // --- content ---

        /// <summary>
        /// Recomputes the card and every shelf now. Public only for the feature card's reroll,
        /// which is a direct user edit on this screen and must show its result on the same tick
        /// rather than waiting for the next library or personal-library event - there may not be
        /// another one.
        /// </summary>
        public void Refresh() => Rebuild();

        private void Rebuild()
        {
            if (_disposed || !_catalogGate.CanRefresh(AppForegroundState.IsForeground)) return;
            // One O(n) pass to index the merged library by its stable merged key. Every shelf
            // that has to turn a stored key back into a live album - Recently played, Liked
            // songs, the frozen random sample - shares this one dictionary rather than each
            // doing its own scan, which at the 20,000-album target is the difference between one
            // pass and several per publish.
            var albumsByKey = new Dictionary<string, Album>(StringComparer.Ordinal);
            foreach (var album in _library.Albums)
            {
                string key = AlbumKey.ForAlbum(album.Artist, album.Title);
                if (!albumsByKey.ContainsKey(key)) albumsByKey[key] = album;
            }

            _albumsByKey = albumsByKey;

            // Built only when something actually needs it. Grouping the whole library by artist
            // costs a second O(n) pass plus a dictionary per rebuild, and the common case is that
            // no history row is an artist and the artists shelf is hidden by default.
            Dictionary<string, ArtistSummary>? artistsByKey = null;
            if (NeedsArtistIndex()) artistsByKey = ArtistGrouping.BuildAll(_library.Albums);

            var enabledByKind = new Dictionary<ShelfKind, bool>();
            foreach (var preference in _personal.Shelves) enabledByKind[preference.Kind] = preference.Enabled;

            // ⚠ Kinds in Shelves vs. kinds that get BUILT are separate questions (fixed
            // 2026-08-15) - RebuildShelfList targets every ShelfKind for container-churn reasons
            // (see its own header), but building tiles for a hidden-and-off-by-default shelf on
            // every publish was a real cost: BuildRecentlyAddedTiles is an OrderByDescending over
            // the whole album list, so at the 20,000-album target that was a full sort roughly
            // once a second for the length of a crawl. Only build a kind that's actually on.
            var built = new Dictionary<ShelfKind, IReadOnlyList<ShelfTileViewModel>>();
            IReadOnlyList<ShelfTileViewModel> TilesFor(ShelfKind kind)
            {
                if (!built.TryGetValue(kind, out var tiles))
                {
                    tiles = BuildTiles(kind, albumsByKey, artistsByKey);
                    built[kind] = tiles;
                }
                return tiles;
            }

            bool IsOn(ShelfKind kind) => enabledByKind.TryGetValue(kind, out var enabled) && enabled;

            // Filler promotion (borrowing a disabled-by-default shelf to fill in for a thin
            // Recently played) was RETIRED 2026-08-16, Noah's call, after seeing it render for
            // real: *"kinda just wanted From your library to extend across the whole field
            // horizontally until Recently Played enters the picture"* - simpler than promoting a
            // THIRD kind to fill the gap. ShelfWrapPanel's own 2026-08-16 fix (a row with exactly
            // one visible shelf spans the full width) is what actually delivers that now - this
            // method just shows whichever kinds are genuinely ON, nothing borrowed.
            foreach (var shelf in Shelves)
            {
                shelf.CountText = CountTextFor(shelf.Kind);

                if (IsOn(shelf.Kind))
                {
                    var tiles = TilesFor(shelf.Kind);
                    ShelfTileReconciler.Reconcile(shelf.Tiles, tiles);
                    // Recently played needs a real row before it counts as content; every other
                    // kind just needs one tile. See MinimumRecentTiles.
                    shelf.IsVisible = shelf.Kind == ShelfKind.RecentlyPlayed
                        ? tiles.Count >= MinimumRecentTiles
                        : tiles.Count > 0;
                }
                else
                {
                    // Guarded so an already-empty hidden shelf doesn't raise a Reset for nothing.
                    if (shelf.Tiles.Count > 0) ShelfTileReconciler.Reconcile(shelf.Tiles, Array.Empty<ShelfTileViewModel>());
                    shelf.IsVisible = false;
                }
            }

            RefreshFeatureCard(albumsByKey);
        }

        private void RefreshFeatureCard(Dictionary<string, Album> albumsByKey)
        {
            // ⚠ "Not paused", NOT "== Playing" (fixed 2026-08-15, same day it was written). This
            // flag decides whether the feature card shows Resume or Discover, which swaps its
            // album, art, title and primary button wholesale - and MediaPlaybackState dips through
            // Opening/Buffering on every track change and every seek. Testing for Playing exactly
            // meant Home's largest element flashed a different album each time the engine
            // rebuffered, then flashed back. Buffering is still "it's going"; only a genuine pause
            // (or nothing loaded) is a thing there is anything to resume FROM.
            var playbackState = _engine?.NativePlayer.PlaybackSession.PlaybackState;
            bool isActivelyPlaying = playbackState != null
                && playbackState != Windows.Media.Playback.MediaPlaybackState.Paused
                && playbackState != Windows.Media.Playback.MediaPlaybackState.None;
            FeatureCard.Refresh(_personal.Recents, albumsByKey, _engine?.CurrentTrack, _engine?.CurrentIndex ?? -1, isActivelyPlaying);

            OnPropertyChanged(nameof(ShowEmptyState));
        }

        // ⚠ CHANGED 2026-08-15: Shelves now ALWAYS contains RecentArtists (see RebuildShelfList's
        // own header), so "is it present in Shelves" stopped meaning "is it on" the moment that
        // shipped - it would be true every rebuild regardless of the persisted preference, forcing
        // the artist index to build even while the shelf is hidden. Check the persisted Enabled
        // flag directly instead - Enabled is the whole answer for this one kind (filler, which
        // used to complicate this, was retired 2026-08-16).
        private bool NeedsArtistIndex()
        {
            foreach (var preference in _personal.Shelves)
            {
                if (preference.Kind == ShelfKind.RecentArtists && preference.Enabled) return true;
            }
            foreach (var recent in _personal.Recents)
            {
                if (recent.Kind == RecentKind.Artist) return true;
            }
            return false;
        }

        /// <summary>
        /// How many plays Recently played needs before it's worth a row of its own. A shelf with
        /// one or two tiles reads as an unfinished stub, not a feature (Noah, 2026-08-15) - below
        /// this floor the shelf stays collapsed, same as if it had zero tiles.
        /// </summary>
        private const int MinimumRecentTiles = 3;

        // Filler promotion (FillerPriority/MaxFillerShelves/_fillerSuppressed/SuppressFiller) was
        // RETIRED 2026-08-16 - see Rebuild's own note on why. ApplyShelfVisibility was folded into
        // Rebuild on 2026-08-15 for a reason unrelated to filler (deciding the live set before
        // reconciling, to avoid a Reset-shaped rebuild-and-refill every publish) that still
        // stands, so that fold was NOT reverted along with filler itself.

        private string CountTextFor(ShelfKind kind) => kind switch
        {
            // Only the two shelves whose count is a TOTAL get one. A capped-at-12 recency window
            // showing "12" would read as a total and be wrong.
            ShelfKind.Playlists => _personal.Playlists.Count.ToString(),
            ShelfKind.LikedSongs => _personal.Likes.Count.ToString(),
            _ => string.Empty,
        };

        private IReadOnlyList<ShelfTileViewModel> BuildTiles(
            ShelfKind kind,
            Dictionary<string, Album> albumsByKey,
            Dictionary<string, ArtistSummary>? artistsByKey) => kind switch
        {
            ShelfKind.RecentlyPlayed => BuildRecentTiles(albumsByKey, artistsByKey, artistsOnly: false),
            ShelfKind.RecentArtists => BuildRecentTiles(albumsByKey, artistsByKey, artistsOnly: true),
            ShelfKind.RecentlyAdded => BuildRecentlyAddedTiles(),
            ShelfKind.Playlists => BuildPlaylistTiles(),
            ShelfKind.LikedSongs => BuildLikedTiles(albumsByKey),
            ShelfKind.FromYourLibrary => BuildSampleTiles(albumsByKey),
            _ => Array.Empty<ShelfTileViewModel>(),
        };

        /// <summary>
        /// "Recently played", and - filtered to one kind - "Recently played artists", which §04
        /// notes "falls out of RecentEntry.Kind == Artist" and is why the two share one builder.
        ///
        /// A row whose container no longer resolves stays VISIBLE with its stored display
        /// snapshot, dimmed and badged (§05). Dropping it would be exactly the silent
        /// disappearance Decision 2 forbids, and would also make the shelf lie about what the
        /// user actually played.
        /// </summary>
        private IReadOnlyList<ShelfTileViewModel> BuildRecentTiles(
            Dictionary<string, Album> albumsByKey,
            Dictionary<string, ArtistSummary>? artistsByKey,
            bool artistsOnly)
        {
            var tiles = new List<ShelfTileViewModel>();
            foreach (var recent in _personal.Recents)
            {
                if (artistsOnly && recent.Kind != RecentKind.Artist) continue;
                if (tiles.Count >= TilesPerShelf) break;

                switch (recent.Kind)
                {
                    case RecentKind.Album:
                        albumsByKey.TryGetValue(recent.ContainerKey, out var album);
                        tiles.Add(ShelfTileViewModel.ForAlbum(recent.ContainerKey, album, recent.Title, recent.Subtitle, recent.EntryId));
                        break;

                    case RecentKind.Artist:
                        ArtistSummary? artist = null;
                        artistsByKey?.TryGetValue(recent.ContainerKey, out artist);
                        tiles.Add(ShelfTileViewModel.ForArtist(recent.ContainerKey, artist, recent.Title, recent.Subtitle, recent.EntryId));
                        break;

                    case RecentKind.Playlist:
                        // A resolved playlist shows its CURRENT name and count, not the snapshot
                        // taken when it was played - a rename or an edit since then is exactly
                        // the case the snapshot is a fallback for, not a record of. The stored
                        // pair is used only when the playlist no longer exists.
                        var playlist = _personal.FindPlaylist(recent.ContainerKey);
                        tiles.Add(playlist != null
                            ? ShelfTileViewModel.ForPlaylist(
                                recent.ContainerKey, playlist, playlist.Name,
                                playlist.Entries.Count == 1 ? "Playlist · 1 song" : "Playlist · " + playlist.Entries.Count + " songs",
                                recent.EntryId)
                            : ShelfTileViewModel.ForPlaylist(recent.ContainerKey, null, recent.Title, recent.Subtitle, recent.EntryId));
                        break;

                    case RecentKind.LikedSongs:
                        tiles.Add(ShelfTileViewModel.ForLikedSongs(LikedSongsSubtitle(), _personal.Likes.Count == 0, recent.EntryId));
                        break;
                }
            }
            return tiles;
        }

        /// <summary>
        /// §04's "Recently added", with the total-order tiebreak the reconcile-in-place rule
        /// requires: <c>DateCreated desc, then Id ordinal</c>. Without the Id tiebreak, albums
        /// sharing a timestamp - common, since a batch copied to a USB drive at once carries
        /// near-identical StorageFile.DateCreated - can swap places between rebuilds and become
        /// focus-moving Move operations for nothing.
        ///
        /// Albums with NO DateCreated are excluded rather than sorted last. All three sources
        /// populate the field today, so a null means that particular album's date genuinely
        /// isn't known - and putting an album of unknown age on a shelf labelled "Recently
        /// added" would be the shelf telling a small lie, the same objection §05 raises against
        /// calling the history shelf "Jump back in".
        /// </summary>
        private IReadOnlyList<ShelfTileViewModel> BuildRecentlyAddedTiles()
        {
            var dated = new List<Album>();
            foreach (var album in _library.Albums)
            {
                if (album.DateCreated.HasValue) dated.Add(album);
            }

            return dated
                .OrderByDescending(a => a.DateCreated!.Value)
                .ThenBy(a => a.Id, StringComparer.Ordinal)
                .Take(TilesPerShelf)
                .Select(a => ShelfTileViewModel.ForAlbum(AlbumKey.ForAlbum(a.Artist, a.Title), a, a.Title, a.Artist))
                .ToList();
        }

        private IReadOnlyList<ShelfTileViewModel> BuildPlaylistTiles()
        {
            var tiles = new List<ShelfTileViewModel>();
            foreach (var playlist in _personal.Playlists)
            {
                if (tiles.Count >= TilesPerShelf) break;
                tiles.Add(ShelfTileViewModel.ForPlaylist(
                    playlist.PlaylistId, playlist, playlist.Name,
                    playlist.Entries.Count == 1 ? "1 track" : playlist.Entries.Count + " tracks"));
            }
            return tiles;
        }

        // PersonalLibraryService.Likes is already most-recently-liked-first (see its SortLikes),
        // so "most recent first" is a straight pass-through with no re-sort here.
        private IReadOnlyList<ShelfTileViewModel> BuildLikedTiles(Dictionary<string, Album> albumsByKey)
        {
            var tiles = new List<ShelfTileViewModel>();
            foreach (var like in _personal.Likes)
            {
                if (tiles.Count >= TilesPerShelf) break;

                albumsByKey.TryGetValue(AlbumKey.ForAlbum(like.Artist, like.Album), out var album);
                tiles.Add(ShelfTileViewModel.ForTrack(like, album, IsLikeUnavailable(like)));
            }
            return tiles;
        }

        // "Is any candidate's source registered", deliberately the weaker claim - the same
        // definition PersonalTrackRowViewModel.RefreshAvailability uses, and for the same reason:
        // it's the only one answerable without a network round-trip per row.
        private bool IsLikeUnavailable(LikeEntry like)
        {
            foreach (var candidate in like.Candidates)
            {
                if (_library.TryGetSource(candidate.SourceId) != null) return false;
            }
            return true;
        }

        private string LikedSongsSubtitle()
            => _personal.Likes.Count == 1 ? "1 song" : _personal.Likes.Count + " songs";

        /// <summary>
        /// "From your library" - the frozen random sample (§04). See <see cref="_frozenSampleKeys"/>
        /// for why the freeze is load-bearing rather than an optimization.
        /// </summary>
        private IReadOnlyList<ShelfTileViewModel> BuildSampleTiles(Dictionary<string, Album> albumsByKey)
        {
            EnsureSampleDrawn(albumsByKey);
            if (_frozenSampleKeys == null) return Array.Empty<ShelfTileViewModel>();

            var tiles = new List<ShelfTileViewModel>(_frozenSampleKeys.Count);
            foreach (var key in _frozenSampleKeys)
            {
                // A key that stops resolving (its source was disabled while Home was open) drops
                // out of this shelf rather than showing an "unavailable" tile. Unlike a history
                // row, a random pick carries no statement about what the user did - there is
                // nothing to be honest ABOUT, and a dimmed placeholder would just be noise.
                if (albumsByKey.TryGetValue(key, out var album))
                {
                    tiles.Add(ShelfTileViewModel.ForAlbum(key, album, album.Title, album.Artist));
                }
            }
            return tiles;
        }

        private void EnsureSampleDrawn(Dictionary<string, Album> albumsByKey)
        {
            if (_frozenSampleKeys != null) return;

            // §04: "withheld while any source is actively crawling and drawn once the library
            // settles" - a sample over a partial library is worse than none. Empty means nothing
            // is indexed yet, so there is nothing to draw from either.
            if (_library.State == LibraryRefreshState.Refreshing || _library.State == LibraryRefreshState.Empty) return;
            if (albumsByKey.Count == 0) return;

            var keys = new List<string>(albumsByKey.Keys);
            int take = Math.Min(TilesPerShelf, keys.Count);

            // Partial Fisher-Yates: shuffles only the prefix it actually needs, so drawing 12
            // from 20,000 albums costs 12 swaps rather than a full shuffle of the key list.
            for (int i = 0; i < take; i++)
            {
                int j = _random.Next(i, keys.Count);
                (keys[i], keys[j]) = (keys[j], keys[i]);
            }

            _frozenSampleKeys = keys.GetRange(0, take);
        }

        public void Dispose()
        {
            _disposed = true; // a rebuild may already be queued on the dispatcher - see QueueRebuild
            AppForegroundState.Changed -= OnForegroundChanged;
            _albumsByKey = null;
            if (_app != null) _app.SourcesRestoredChanged -= OnSourcesRestoredChanged;
            if (_engine != null)
            {
                _engine.CurrentTrackChanged -= OnPlaybackChanged;
                _engine.QueueChanged -= OnPlaybackChanged;
                _engine.NativePlayer.PlaybackSession.PlaybackStateChanged -= OnPlaybackStateChanged;
            }
            ((INotifyCollectionChanged)_library.Albums).CollectionChanged -= OnAlbumsChanged;
            _library.PropertyChanged -= OnLibraryPropertyChanged;
            _personal.Changed -= OnPersonalChanged;
            _personal.RecentsChanged -= OnPersonalChanged;
            _personal.ShelvesChanged -= OnShelvesChanged;
        }
    }
}
