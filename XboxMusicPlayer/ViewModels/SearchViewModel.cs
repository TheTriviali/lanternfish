using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI.Core;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase E1 - one section of the search results surface (design/ui-plan-search-e1.md §4).
    ///
    /// Songs renders as rows, everything else as a horizontal shelf. Which one is chosen by
    /// the two booleans below rather than a DataTemplateSelector, matching how
    /// ShelfTileViewModel already picks between its three art treatments - the codebase's
    /// established answer to "UWP has no multi-binding".
    /// </summary>
    public sealed partial class SearchSectionViewModel : ObservableObject
    {
        /// <summary>Rows visible before "See all" - §4's vertical budget, which fits two sections above the fold.</summary>
        public const int SongsPreviewCount = 3;

        /// <summary>Tiles visible in a shelf before "See all". The shelf scrolls horizontally, so this is generous compared to the songs cap.</summary>
        public const int ShelfPreviewCount = 8;

        public SearchSectionViewModel(SearchSectionKind kind, SearchMatchTier bestTier, IReadOnlyList<object> allItems)
        {
            Kind = kind;
            BestTier = bestTier;
            AllItems = allItems;
            Items = new ObservableCollection<object>(allItems.Take(PreviewCount));
        }

        public SearchSectionKind Kind { get; }
        public SearchMatchTier BestTier { get; private set; }

        /// <summary>Every match, including the ones "See all" reveals. The bound Items is a window onto this.</summary>
        public IReadOnlyList<object> AllItems { get; private set; }

        public ObservableCollection<object> Items { get; }

        public bool ShowSongList => Kind == SearchSectionKind.Songs;
        public bool ShowShelf => Kind != SearchSectionKind.Songs;

        private int PreviewCount => ShowSongList ? SongsPreviewCount : ShelfPreviewCount;

        public string Header => Kind switch
        {
            SearchSectionKind.Songs => "Songs",
            SearchSectionKind.Artists => "Artists",
            SearchSectionKind.Albums => "Albums",
            _ => "Playlists",
        };

        [ObservableProperty]
        private bool isExpanded;

        /// <summary>Muted per-source failure line under the Songs header - §6. Empty when every source answered.</summary>
        [ObservableProperty]
        private string errorText = string.Empty;

        public bool HasError => !string.IsNullOrEmpty(ErrorText);

        partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

        public bool CanSeeAll => AllItems.Count > PreviewCount;
        public string SeeAllText => IsExpanded ? "Show less" : $"See all ({AllItems.Count})";

        partial void OnIsExpandedChanged(bool value)
        {
            SyncItems();
            OnPropertyChanged(nameof(SeeAllText));
        }

        private void SyncItems()
        {
            var target = IsExpanded ? AllItems : AllItems.Take(PreviewCount).ToList();

            // Append/trim in place rather than Clear() - CLAUDE.md's rule. Clear() raises a
            // Reset, which drops every container and destroys gamepad focus, and this runs both
            // on a user's See-all press AND on a straggler source arriving, the latter being
            // exactly the background-driven case the rule exists for.
            while (Items.Count > target.Count) Items.RemoveAt(Items.Count - 1);
            for (int i = 0; i < target.Count; i++)
            {
                if (i < Items.Count)
                {
                    if (!ReferenceEquals(Items[i], target[i])) Items[i] = target[i];
                }
                else Items.Add(target[i]);
            }
        }

        /// <summary>
        /// A source that answered after the render gate closed. Its results are merged into
        /// this section's ordering, but the SECTION's position is never recomputed - §3's
        /// stability rule. The user's thumb is already on this page.
        /// </summary>
        public void AppendLateResults(IReadOnlyList<object> more, Comparison<object> order)
        {
            if (more.Count == 0) return;

            var combined = new List<object>(AllItems);
            combined.AddRange(more);
            combined.Sort(order);
            AllItems = combined;

            SyncItems();
            OnPropertyChanged(nameof(CanSeeAll));
            OnPropertyChanged(nameof(SeeAllText));
        }
    }

    /// <summary>
    /// Phase E1 - the search orchestrator (design/ui-plan-search-e1.md).
    ///
    /// THE SHAPE OF THIS CLASS IS DRIVEN BY ONE FACT, verified against the code and worth not
    /// re-deriving: three of the four sections cost nothing. Albums come from the crawled
    /// in-memory index (which is what SearchPage filtered BEFORE E1 - it never called
    /// SearchAlbumsAsync at all), artists are derived from that same index via ArtistGrouping,
    /// and playlists are local. Only SONGS touch the network. So this class never issues a
    /// network call for the other three, and the entire timing dance below exists for songs
    /// alone.
    ///
    /// Timing policy (§3), approved conditionally on the wait feeling smooth:
    ///  - 350ms debounce on keystrokes;
    ///  - fire every source in parallel, render when ALL answer or 800ms elapses;
    ///  - rank ONCE, then never re-rank for this query - late sources append inside their own
    ///    section. Re-ranking would move the section the user is reaching for.
    ///
    /// IDisposable because it subscribes to MusicLibrary, an app-lifetime singleton, and this
    /// page is rebuilt on every navigation (NavigationCacheMode is Disabled) - the exact
    /// subscription that caused a 4GB climb when it was missed. SearchPage previously did this
    /// subscription itself with no view-model; it moves here, per HANDOFF's steer.
    /// </summary>
    public sealed partial class SearchViewModel : ObservableObject, IDisposable
    {
        private const int DebounceMs = 350;
        private const int RenderGateMs = 800;

        /// <summary>Below this, a spinner appears and vanishes fast enough to read as a glitch rather than as progress (§3).</summary>
        private const int SpinnerDelayMs = 250;

        private readonly MusicLibrary _library;
        private readonly PersonalLibraryService _personal;
        private readonly CoreDispatcher _dispatcher;

        private readonly CatalogViewLifetime _lifetime;
        private readonly HashSet<string> _lateSources = new(StringComparer.Ordinal);
        private CancellationTokenSource? _pending;
        private bool _needsSearch;
        private string _query = string.Empty;

        public SearchViewModel(MusicLibrary library, PersonalLibraryService personal)
        {
            _library = library;
            _personal = personal;
            _dispatcher = CoreWindow.GetForCurrentThread().Dispatcher;

            ProgressText = _library.RefreshProgressText;
            _lifetime = new CatalogViewLifetime(library, Suspend, Resume);
            _library.PropertyChanged += Library_PropertyChanged;
            foreach (var query in SearchHistorySettings.Load()) RecentQueries.Add(query);
        }

        public ObservableCollection<SearchSectionViewModel> Sections { get; } = new();
        public ObservableCollection<string> RecentQueries { get; } = new();

        /// <summary>The §3 hero. Null unless exactly one item matched exactly - a low-confidence hero teaches the user to distrust the top of the page.</summary>
        [ObservableProperty]
        private object? heroItem;

        [ObservableProperty]
        private string heroLabel = string.Empty;

        // The hero's text is flattened to plain strings at assign time rather than rendered
        // from HeroItem by a polymorphic template. HeroItem can be either a
        // SearchTrackRowViewModel (Title/Artist) or a ShelfTileViewModel (Title/Subtitle), and
        // those property names differ - binding one template to both would need a
        // DataTemplateSelector for a single row. HeroItem is still kept, because activating the
        // hero has to know what it actually is.
        [ObservableProperty]
        private string heroTitle = string.Empty;

        [ObservableProperty]
        private string heroSubtitle = string.Empty;

        /// <summary>
        /// Dim level for the results while a newer query is in flight (§3's "the page never
        /// blanks"). A plain double rather than a Bool-to-Opacity converter: the one existing
        /// opacity converter means "this item is unavailable", and reusing it here would make a
        /// stale-results dim indistinguishable from an unplayable row.
        /// </summary>
        public double ResultsOpacity => IsStale ? 0.45 : 1.0;

        partial void OnIsStaleChanged(bool value) => OnPropertyChanged(nameof(ResultsOpacity));

        [ObservableProperty]
        private bool showSpinner;

        [ObservableProperty]
        private bool showEmptyPrompt = true;

        [ObservableProperty]
        private bool showNoResults;

        /// <summary>Dims the previous query's results while a new one is in flight, so the page never blanks mid-type (§3).</summary>
        [ObservableProperty]
        private bool isStale;

        /// <summary>The shared status row's crawl line - this page has no other owner for it.</summary>
        [ObservableProperty]
        private string progressText = string.Empty;

        public bool HasHero => HeroItem != null;
        public bool HasRecentQueries => RecentQueries.Count > 0;
        public bool ShowRecentQueries => ShowEmptyPrompt && HasRecentQueries;

        partial void OnHeroItemChanged(object? value) => OnPropertyChanged(nameof(HasHero));
        partial void OnShowEmptyPromptChanged(bool value) => OnPropertyChanged(nameof(ShowRecentQueries));

        private void Library_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (_lifetime.IsActive && e.PropertyName == nameof(MusicLibrary.RefreshProgressText))
                ProgressText = _library.RefreshProgressText;
        }

        private void CancelPending()
        {
            var pending = _pending;
            _pending = null;
            ShowSpinner = false;
            if (pending == null) return;
            try { pending.Cancel(); }
            catch (AggregateException ex) { System.Diagnostics.Debug.WriteLine("[Search] Cancellation failed: " + ex); }
            finally { pending.Dispose(); }
        }

        private void Suspend()
        {
            CancelPending();
            foreach (var section in Sections)
                if (section.ShowShelf)
                    foreach (var item in section.AllItems)
                        if (item is ShelfTileViewModel tile) tile.SuspendArt();
        }

        private void Resume()
        {
            ProgressText = _library.RefreshProgressText;
            foreach (var section in Sections)
                if (section.ShowShelf)
                    foreach (var item in section.AllItems)
                        if (item is ShelfTileViewModel tile) tile.ResumeArt();

            // A rendered query owns its existing sections, focus targets and expansion.
            // Only retry sources which never contributed before we were hidden.
            if (_needsSearch) StartQuery();
            else if (_lateSources.Count > 0)
            {
                _pending = new CancellationTokenSource();
                var ct = _pending.Token;
                var remaining = _library.BeginTrackSearch(_query, ct, _lateSources);
                _lateSources.Clear();
                WatchLateSources(remaining, _query, ct);
            }
        }

        /// <summary>Called from the query box's TextChanged. Debounced - every keystroke supersedes the one before it.</summary>
        public void OnQueryChanged(string raw)
        {
            _query = raw?.Trim() ?? string.Empty;
            CancelPending();
            _lateSources.Clear();
            _needsSearch = _query.Length > 0;
            ShowEmptyPrompt = !_needsSearch;
            if (!_needsSearch)
            {
                Sections.Clear();
                HeroItem = null;
                ShowNoResults = false;
                IsStale = false;
                return;
            }

            if (_lifetime.IsActive) StartQuery();
        }

        private void StartQuery()
        {
            _pending = new CancellationTokenSource();
            _ = RunAsync(_query, _pending.Token);
        }

        private async Task RunAsync(string query, CancellationToken ct)
        {
            try
            {
                await Task.Delay(DebounceMs, ct).ConfigureAwait(true);

                ct.ThrowIfCancellationRequested();
                IsStale = Sections.Count > 0;
                var handles = _library.BeginTrackSearch(query, ct);
                var all = Task.WhenAll(handles.Select(h => h.Task));
                if (!all.IsCompleted)
                {
                    // Both deadlines start together. No detached spinner can wake after
                    // Render has already completed, or after another query took ownership.
                    var deadline = Task.Delay(RenderGateMs, ct);
                    await Task.WhenAny(all, Task.Delay(SpinnerDelayMs, ct));
                    ct.ThrowIfCancellationRequested();
                    if (!all.IsCompleted && !deadline.IsCompleted)
                    {
                        ShowSpinner = true;
                        await Task.WhenAny(all, deadline);
                        ct.ThrowIfCancellationRequested();
                    }
                }

                var songRows = new List<SearchTrackRowViewModel>();
                var failures = new List<string>();
                var late = new List<SourceTrackSearch>();

                foreach (var handle in handles)
                {
                    if (handle.Task.IsCompleted)
                    {
                        var outcome = handle.Task.Result;
                        if (outcome.Error != null) failures.Add(handle.DisplayName);
                        else songRows.AddRange(ToRows(outcome.Tracks, query));
                    }
                    else late.Add(handle); // still in flight at the gate - appended later, never re-ranked
                }

                // Materialize local matches only for a query that actually reached render.
                Render(query, songRows, BuildAlbums(query), BuildArtists(query), BuildPlaylists(query), failures);
                _needsSearch = false;
                RememberQuery(query);
                WatchLateSources(late, query, ct);
            }
            catch (OperationCanceledException)
            {
                // superseded by a newer keystroke - the newer run owns the UI now
            }
            catch (Exception ex)
            {
                await RunOnUiAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    _needsSearch = false;
                    ShowSpinner = false;
                    IsStale = false;
                    ShowNoResults = Sections.Count == 0;
                    System.Diagnostics.Debug.WriteLine($"[E1 search] orchestrator failed: {ex}");
                }).ConfigureAwait(true);
            }
        }

        // --- section builders ---

        private List<SearchTrackRowViewModel> ToRows(IReadOnlyList<Track> tracks, string query)
        {
            var rows = new List<SearchTrackRowViewModel>(tracks.Count);
            foreach (var t in tracks)
            {
                var tier = SearchRanking.BestMatch(query, t.Title, t.Artist, t.Album);
                if (tier == SearchMatchTier.None) continue; // the server matched on something we don't show - don't present an unexplained row
                rows.Add(new SearchTrackRowViewModel(t, tier));
            }
            return rows;
        }

        private List<(ShelfTileViewModel Tile, SearchMatchTier Tier, string Label, string Id)> BuildAlbums(string query)
        {
            var hits = new List<(ShelfTileViewModel, SearchMatchTier, string, string)>();
            foreach (var album in _library.Albums)
            {
                var tier = SearchRanking.BestMatch(query, album.Title, album.Artist);
                if (tier == SearchMatchTier.None) continue;
                hits.Add((ShelfTileViewModel.ForAlbum(album.Id, album, album.Title, album.Artist), tier, album.Title, album.Id));
            }
            return hits;
        }

        private List<(ShelfTileViewModel Tile, SearchMatchTier Tier, string Label, string Id)> BuildArtists(string query)
        {
            var hits = new List<(ShelfTileViewModel, SearchMatchTier, string, string)>();
            // Same ArtistGrouping the Artists grid and Home's shelves use - a second grouping
            // here would be the silent-divergence bug that class was extracted to prevent.
            var matches = ArtistGrouping.BuildAll(_library.Albums, name => SearchRanking.Match(name, query) != SearchMatchTier.None);
            foreach (var summary in matches.Values)
            {
                var tier = SearchRanking.Match(summary.Name, query);
                var subtitle = summary.Albums.Count == 1 ? "1 album" : $"{summary.Albums.Count} albums";
                hits.Add((ShelfTileViewModel.ForArtist(summary.ArtistKey, summary, summary.Name, subtitle), tier, summary.Name, summary.ArtistKey));
            }
            return hits;
        }

        private List<(ShelfTileViewModel Tile, SearchMatchTier Tier, string Label, string Id)> BuildPlaylists(string query)
        {
            var hits = new List<(ShelfTileViewModel, SearchMatchTier, string, string)>();
            foreach (var playlist in _personal.Playlists)
            {
                var tier = SearchRanking.Match(playlist.Name, query);
                if (tier == SearchMatchTier.None) continue;
                var count = playlist.Entries.Count;
                hits.Add((ShelfTileViewModel.ForPlaylist(playlist.PlaylistId, playlist, playlist.Name,
                    count == 1 ? "1 song" : $"{count} songs"), tier, playlist.Name, playlist.PlaylistId));
            }
            return hits;
        }

        // --- render ---

        private void Render(
            string query,
            List<SearchTrackRowViewModel> songs,
            List<(ShelfTileViewModel Tile, SearchMatchTier Tier, string Label, string Id)> albums,
            List<(ShelfTileViewModel Tile, SearchMatchTier Tier, string Label, string Id)> artists,
            List<(ShelfTileViewModel Tile, SearchMatchTier Tier, string Label, string Id)> playlists,
            List<string> failures)
        {
            ShowSpinner = false;
            IsStale = false;

            songs.Sort((a, b) => SearchRanking.CompareItems(a.Tier, a.Title, a.Identity, b.Tier, b.Title, b.Identity));
            SortTiles(albums);
            SortTiles(artists);
            SortTiles(playlists);

            var built = new List<SearchSectionViewModel>();
            AddSection(built, SearchSectionKind.Songs, songs.Cast<object>().ToList(), BestTier(songs.Select(s => s.Tier)));
            AddSection(built, SearchSectionKind.Artists, artists.Select(a => (object)a.Tile).ToList(), BestTier(artists.Select(a => a.Tier)));
            AddSection(built, SearchSectionKind.Albums, albums.Select(a => (object)a.Tile).ToList(), BestTier(albums.Select(a => a.Tier)));
            AddSection(built, SearchSectionKind.Playlists, playlists.Select(a => (object)a.Tile).ToList(), BestTier(playlists.Select(a => a.Tier)));

            built.Sort((a, b) => SearchRanking.CompareSections(
                a.Kind, a.BestTier, a.AllItems.Count,
                b.Kind, b.BestTier, b.AllItems.Count));

            if (failures.Count > 0)
            {
                var songSection = built.FirstOrDefault(s => s.Kind == SearchSectionKind.Songs);
                var line = ErrorCodes.Annotate($"Couldn't search {string.Join(", ", failures)}.", ErrorCodes.TrackSearchFailed);
                if (songSection != null) songSection.ErrorText = line;
                else built.Add(new SearchSectionViewModel(SearchSectionKind.Songs, SearchMatchTier.None, Array.Empty<object>()) { ErrorText = line });
            }

            // Wholesale rebuild is correct HERE specifically: every rebuild is the direct result
            // of the user's own typing on this screen, which is the exception PlaylistDetailViewModel
            // documents. The background-driven case - a late source arriving - is handled by
            // AppendLateResults instead, which reconciles in place.
            Sections.Clear();
            foreach (var section in built) Sections.Add(section);

            AssignHero(songs, albums, artists, playlists);

            ShowNoResults = built.Count == 0 || built.All(s => s.AllItems.Count == 0);
        }

        private static SearchMatchTier BestTier(IEnumerable<SearchMatchTier> tiers)
        {
            var best = SearchMatchTier.None;
            foreach (var t in tiers) if (t < best) best = t;
            return best;
        }

        private static void SortTiles(List<(ShelfTileViewModel Tile, SearchMatchTier Tier, string Label, string Id)> hits)
            => hits.Sort((a, b) => SearchRanking.CompareItems(a.Tier, a.Label, a.Id, b.Tier, b.Label, b.Id));

        private static void AddSection(List<SearchSectionViewModel> into, SearchSectionKind kind, IReadOnlyList<object> items, SearchMatchTier tier)
        {
            if (items.Count == 0) return; // §6 - an empty section is omitted, never a labelled empty shelf
            into.Add(new SearchSectionViewModel(kind, tier, items));
        }

        private void AssignHero(
            List<SearchTrackRowViewModel> songs,
            List<(ShelfTileViewModel Tile, SearchMatchTier Tier, string Label, string Id)> albums,
            List<(ShelfTileViewModel Tile, SearchMatchTier Tier, string Label, string Id)> artists,
            List<(ShelfTileViewModel Tile, SearchMatchTier Tier, string Label, string Id)> playlists)
        {
            var exact = new List<(object Item, string Label)>();
            foreach (var s in songs) if (s.Tier == SearchMatchTier.Exact) exact.Add((s, "Song"));
            foreach (var a in artists) if (a.Tier == SearchMatchTier.Exact) exact.Add((a.Tile, "Artist"));
            foreach (var a in albums) if (a.Tier == SearchMatchTier.Exact) exact.Add((a.Tile, "Album"));
            foreach (var p in playlists) if (p.Tier == SearchMatchTier.Exact) exact.Add((p.Tile, "Playlist"));

            if (SearchRanking.QualifiesAsHero(SearchMatchTier.Exact, exact.Count))
            {
                HeroItem = exact[0].Item;
                HeroLabel = "Top result · " + exact[0].Label;
                (HeroTitle, HeroSubtitle) = exact[0].Item switch
                {
                    SearchTrackRowViewModel row => (row.Title, row.Artist),
                    ShelfTileViewModel tile => (tile.Title, tile.Subtitle),
                    _ => (string.Empty, string.Empty),
                };
            }
            else
            {
                HeroItem = null;
                HeroLabel = string.Empty;
                HeroTitle = string.Empty;
                HeroSubtitle = string.Empty;
            }
        }

        private void WatchLateSources(IReadOnlyList<SourceTrackSearch> late, string query, CancellationToken ct)
        {
            foreach (var handle in late)
            {
                _lateSources.Add(handle.SourceId);
                _ = AppendLateSourceAsync(handle, query, ct);
            }
        }

        private async Task AppendLateSourceAsync(SourceTrackSearch handle, string query, CancellationToken ct)
        {
            try
            {
                var outcome = await handle.Task;
                if (ct.IsCancellationRequested) return;
                var rows = ToRows(outcome.Tracks, query);
                if (rows.Count == 0 && outcome.Error == null) return;

                var section = Sections.FirstOrDefault(s => s.Kind == SearchSectionKind.Songs);
                if (section == null)
                {
                    // The first song may arrive AFTER the render gate. Append a new
                    // section at the bottom without moving any existing shelf.
                    section = new SearchSectionViewModel(SearchSectionKind.Songs,
                        BestTier(rows.Select(r => r.Tier)), Array.Empty<object>());
                    Sections.Add(section);
                }
                if (outcome.Error != null)
                {
                    section.ErrorText = ErrorCodes.Annotate($"Couldn't search {handle.DisplayName}.", ErrorCodes.TrackSearchFailed);
                    return;
                }

                section.AppendLateResults(rows, (a, b) =>
                {
                    var x = (SearchTrackRowViewModel)a;
                    var y = (SearchTrackRowViewModel)b;
                    return SearchRanking.CompareItems(x.Tier, x.Title, x.Identity, y.Tier, y.Title, y.Identity);
                });
                ShowNoResults = false;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[E1 search] straggler {handle.SourceId} failed: {ex.Message}");
            }
            finally
            {
                if (!ct.IsCancellationRequested) _lateSources.Remove(handle.SourceId);
            }
        }

        private async Task RunOnUiAsync(Action action)
        {
            if (_dispatcher.HasThreadAccess) { action(); return; }
            await _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => action());
        }

        private void RememberQuery(string query)
        {
            for (int i = RecentQueries.Count - 1; i >= 0; i--)
            {
                if (string.Equals(RecentQueries[i], query, StringComparison.OrdinalIgnoreCase)) RecentQueries.RemoveAt(i);
            }
            RecentQueries.Insert(0, query);
            while (RecentQueries.Count > SearchHistorySettings.MaxEntries) RecentQueries.RemoveAt(RecentQueries.Count - 1);
            SearchHistorySettings.Save(RecentQueries);
            OnPropertyChanged(nameof(HasRecentQueries));
            OnPropertyChanged(nameof(ShowRecentQueries));
        }

        public void Dispose()
        {
            _library.PropertyChanged -= Library_PropertyChanged;
            _lifetime.Dispose();
        }
    }
}
