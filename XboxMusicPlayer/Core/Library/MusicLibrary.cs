using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Player.Logic.Player;
using Lanternfish.Core.Models;
using Lanternfish.Core.Sources;

namespace Lanternfish.Core.Library
{
    /// <summary>
    /// PHILOSOPHY.md §5.5. Deliberately modelled as explicit states rather than a pair of
    /// bools, because this is UI surface (that's the whole reason Phase 6.5 comes before
    /// Phase 7): Empty is the ONLY state where a spinner is allowed, Refreshing draws a thin
    /// progress line with no layout shift, and Offline is a small persistent marker on a
    /// source's chip - not a dialog, not a toast.
    /// </summary>
    public enum LibraryRefreshState
    {
        /// <summary>Never indexed and nothing to show. The only legal spinner.</summary>
        Empty,

        /// <summary>Serving cached/loaded data, no crawl in flight.</summary>
        Ready,

        /// <summary>Serving data while a crawl runs behind it (stale-while-revalidate).</summary>
        Refreshing,

        /// <summary>Data is being served, but the last refresh attempt failed.</summary>
        Offline,

        /// <summary>
        /// Settings-side per-source enable/disable (2026-08-08). The user turned this source
        /// off: it stays registered (config + credential untouched, so re-enabling needs no
        /// re-auth), but contributes nothing to the merged view and is skipped by every
        /// automatic/explicit crawl (RefreshAllAsync/RefreshStaleAsync/RefreshSourceAsync) -
        /// see SetSourceEnabledAsync. Deliberately its own state rather than reusing Offline:
        /// "the user turned this off" and "we tried to reach it and failed" read completely
        /// differently on a Settings row and must not share one label/icon.
        /// </summary>
        Disabled,
    }

    /// <summary>
    /// Marshals work onto the UI thread. Exists as an interface for exactly two reasons,
    /// both load-bearing: it keeps MusicLibrary free of any WinRT reference (so the refresh
    /// state machine - one of the parts of this codebase most prone to
    /// plausible-looking wrong code when rushed - can be exercised headlessly against fakes
    /// instead of only through a packaged app), and it makes the "which thread is this
    /// running on" question explicit at every call site rather than implicit in whether
    /// somebody remembered not to write ConfigureAwait(false).
    /// </summary>
    public interface IUiScheduler
    {
        /// <summary>True when the caller is already on the UI thread (fast path - no marshalling needed).</summary>
        bool HasAccess { get; }

        Task RunAsync(Action action);
    }

    /// <summary>
    /// Runs everything inline on the calling thread. For headless use (the verification
    /// harness) and for any future non-XAML host. NOT correct for the real app - use the
    /// CoreDispatcher-backed scheduler in LibraryHost.cs there.
    /// </summary>
    public sealed class ImmediateUiScheduler : IUiScheduler
    {
        public bool HasAccess => true;

        public Task RunAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Result of a successful snapshot load - deliberately distinct from "no snapshot exists
    /// yet" (the store returns null for that, not an empty snapshot; a source with zero
    /// albums and a source never indexed are different states, and conflating them is what
    /// puts a permanent spinner over an empty library - see ComputeAggregateState).
    /// GeneratedAtUtc drives PHILOSOPHY.md §5.5's ">30 min since the last successful crawl"
    /// rule. Declared in this file rather than alongside LibraryIndex so that nothing in the
    /// ILibrarySnapshotStore contract pulls in Windows.* - see LibraryHost.cs.
    /// </summary>
    public sealed class LibrarySnapshot
    {
        public IReadOnlyList<Album> Albums { get; init; } = Array.Empty<Album>();
        public DateTimeOffset GeneratedAtUtc { get; init; }
    }

    /// <summary>
    /// Persistence seam over LibraryIndex. Same two reasons as IUiScheduler: LibraryIndex
    /// talks to Windows.Storage (which needs package identity, so it can't run in a plain
    /// console harness), and a fake store lets the crawl/publish/persist sequencing be
    /// asserted directly. The real implementation is a thin pass-through - see
    /// LibraryIndexSnapshotStore in LibraryHost.cs.
    /// </summary>
    public interface ILibrarySnapshotStore
    {
        Task<LibrarySnapshot?> LoadAsync(string sourceId, CancellationToken ct = default);
        Task SaveAsync(string sourceId, IReadOnlyList<Album> albums, CancellationToken ct = default);
        Task DeleteAsync(string sourceId);
    }

    /// <summary>
    /// Per-source browse status, bound directly by Phase 7's source filter chips
    /// (a horizontal ListView, see BrowsePage.xaml). Observable because a chip has to repaint the
    /// moment its source flips to Offline mid-crawl, without the whole grid re-binding.
    /// </summary>
    public sealed class SourceStatus : INotifyPropertyChanged
    {
        private LibraryRefreshState _state = LibraryRefreshState.Empty;
        private DateTimeOffset? _lastSuccessfulCrawlUtc;
        private int _albumCount;
        private string? _lastError;
        private string _displayName;

        public SourceStatus(string sourceId, string displayName)
        {
            SourceId = sourceId;
            _displayName = displayName;
        }

        public string SourceId { get; }

        /// <summary>
        /// The user-facing name. Seeded from the IMusicSource's own DisplayName and settable
        /// afterwards because a source can be renamed from Settings (2026-08-15) - this is the
        /// property every screen in the app reads, so a rename that lands here repaints the
        /// Settings row, the Album page's source pill, and Search's per-source labels without
        /// re-registering the source. The name is persisted on SourceConfig, and the source
        /// object is reconstructed from that config on the next launch; the live IMusicSource
        /// instance keeps its original name for the rest of this session and nothing displays it.
        /// </summary>
        public string DisplayName
        {
            get => _displayName;
            internal set => Set(ref _displayName, value);
        }

        public LibraryRefreshState State
        {
            get => _state;
            internal set => Set(ref _state, value);
        }

        /// <summary>
        /// Null until this source has been crawled successfully at least once (a snapshot
        /// loaded from disk counts - it carries the timestamp of the crawl that produced
        /// it). Drives PHILOSOPHY.md §5.5's ">30 min since the last successful crawl"
        /// foreground-return rule.
        /// </summary>
        public DateTimeOffset? LastSuccessfulCrawlUtc
        {
            get => _lastSuccessfulCrawlUtc;
            internal set => Set(ref _lastSuccessfulCrawlUtc, value);
        }

        public int AlbumCount
        {
            get => _albumCount;
            internal set => Set(ref _albumCount, value);
        }

        /// <summary>Last crawl failure's message, for a diagnostic tooltip. Cleared on the next success.</summary>
        public string? LastError
        {
            get => _lastError;
            internal set => Set(ref _lastError, value);
        }

        /// <summary>
        /// How many albums the in-flight crawl has fetched so far - null whenever no crawl is
        /// running for this source. Drives the "Adding your music — N albums so far…" progress
        /// line: distinct from AlbumCount, which during a REFRESH of an existing source keeps
        /// showing the full already-served count (stale-while-revalidate) rather than sawing
        /// down to zero and counting back up.
        /// </summary>
        public int? CrawlProgressCount
        {
            get => _crawlProgressCount;
            internal set => Set(ref _crawlProgressCount, value);
        }
        private int? _crawlProgressCount;

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>
    /// The browse layer: an aggregate that sits ABOVE IMusicSource (PHILOSOPHY.md §5.4),
    /// owning the persisted album index, the merged view across sources, and the refresh
    /// state machine. Explicitly NOT a caching decorator around each source - a decorator
    /// can't do cross-source dedup, can't push stale-while-revalidate through a
    /// Task&lt;IReadOnlyList&lt;&gt;&gt; return, and would be a pass-through for half the
    /// interface. The load-bearing consequence: **IMusicSource does not change by a single
    /// line**, which is what keeps Phases 1-6 proven against real hardware.
    ///
    /// Clean split with PlaybackEngine: this owns browse and metadata, PlaybackEngine owns
    /// the queue and transport. Both hold the same IMusicSource instances.
    ///
    /// THREADING - read this before editing, it is one of the parts of this codebase most
    /// likely to produce plausible-looking wrong code if rushed.
    /// Every public member is safe to call from any thread. Internally there is exactly one
    /// rule: **nothing mutates Albums, Sources, or any state property except inside
    /// RunOnUiAsync.** Crawls deliberately DO use ConfigureAwait(false) so that JSON parsing
    /// and album mapping stay off the UI thread on a 6-column grid that has frames to hit -
    /// which means crawl continuations land on arbitrary pool threads, which is precisely
    /// why the marshalling is explicit rather than inherited from a "never write
    /// ConfigureAwait(false)" convention. ArtCache can rely on that convention because it's
    /// a leaf that only ever runs from a UI event handler; this class cannot, because
    /// MemoryPressureManager fires its trim callbacks from whatever thread the platform
    /// raises AppMemoryUsageLimitChanging on, and DropMemoryIndex clears a XAML-bound
    /// collection. An implicit invariant would be one careless edit away from
    /// RPC_E_WRONG_THREAD in a code path that only executes under real memory pressure on a
    /// console - i.e. the single worst place to find a bug.
    ///
    /// FAILURE POLICY: a failed crawl NEVER clears what's already being served. That is the
    /// entire point of the design (P1: "browsing never blocks on the network", and Noah runs
    /// a homelab where a rebooting miniserver is a real Tuesday). Failure sets that source's
    /// state to Offline and leaves its albums exactly where they were.
    ///
    /// DEDUP/MERGE (items 4-5, now wired) runs through AlbumKey + AlbumMerger inside
    /// BuildMerged whenever MergeDuplicates is true (the default). With it false, BuildMerged
    /// falls back to the ordered concatenation that was this method's ONLY behaviour before
    /// those two files existed - still correct, not a leftover, since that IS what §3's
    /// "see the unedited truth" toggle requires. MergeProvenance exposes the full ranked
    /// candidate list behind each displayed row for whenever item 13 wires up the "N
    /// sources" tile affordance.
    ///
    /// WHAT'S DELIBERATELY NOT HERE YET, so a later session doesn't think it's missing:
    /// - **Incremental refresh** (§5.5's "fetch the newest ~100, stop early on a known id")
    ///   is deferred on purpose, not forgotten: both backends express it through a sort
    ///   parameter (SortBy=DateCreated / type=newest) that IMusicSource.GetAlbumsAsync does
    ///   not expose, so implementing it means changing IMusicSource - the one thing §2 locks
    ///   as unchangeable. It needs its own decision (a new optional interface members? a
    ///   capability probe?), not a quiet signature edit smuggled in here. The full crawl is
    ///   the correctness fallback anyway, per that same section.
    /// - **Track lists** are item 8 (TrackListCache), a separate lazy per-album cache. This
    ///   class is albums-only, which is the whole sizing argument in §5.2.
    /// </summary>
    /// <summary>
    /// Phase E1 - one source's in-flight track search, handed back by
    /// <see cref="MusicLibrary.BeginTrackSearch"/>. Carries the display name so a failure can
    /// name the source the user recognises ("Couldn't search watch.dember.net") rather than an
    /// internal SourceId.
    /// </summary>
    public sealed class SourceTrackSearch
    {
        public SourceTrackSearch(string sourceId, string displayName, Task<SourceTrackSearchOutcome> task)
        {
            SourceId = sourceId;
            DisplayName = displayName;
            Task = task;
        }

        public string SourceId { get; }
        public string DisplayName { get; }
        public Task<SourceTrackSearchOutcome> Task { get; }
    }

    /// <summary>What one source's track search produced. <see cref="Error"/> non-null means it failed; the track list is then empty rather than absent.</summary>
    public sealed class SourceTrackSearchOutcome
    {
        public SourceTrackSearchOutcome(IReadOnlyList<Track> tracks, string? error, long elapsedMs)
        {
            Tracks = tracks;
            Error = error;
            ElapsedMs = elapsedMs;
        }

        public IReadOnlyList<Track> Tracks { get; }
        public string? Error { get; }
        public long ElapsedMs { get; }
    }

    public sealed class MusicLibrary : INotifyPropertyChanged, IDisposable
    {
        /// <summary>
        /// Kept under Subsonic's documented getAlbumList2 cap of 500 so a clamp costs no
        /// extra round-trips. Correctness does NOT depend on this number being right - see
        /// CrawlSourceAsync, which terminates on an empty page precisely so that a server
        /// clamping to something smaller than we asked for can't truncate the library.
        /// </summary>
        private const int PageSize = 200;

        /// <summary>
        /// Hard ceiling on crawl iterations - 200k albums, far past any real library. Guards
        /// a server that ignores `offset` and serves page 1 forever. The duplicate-id check
        /// in the crawl catches that case first in practice; this is the backstop for a
        /// server that ignores offset AND rotates results, where the app would otherwise
        /// spin and grow memory until it's killed at the 128MB ceiling with no clue why.
        /// </summary>
        private const int MaxPages = 1000;

        /// <summary>PHILOSOPHY.md §5.5 - refresh on foreground return only if the last successful crawl is older than this.</summary>
        public static readonly TimeSpan ForegroundRefreshInterval = TimeSpan.FromMinutes(30);

        private readonly IUiScheduler _ui;
        private readonly ILibrarySnapshotStore _store;

        private readonly ObservableCollection<Album> _albums = new();
        private readonly ObservableCollection<SourceStatus> _sources = new();

        // Guards _entries, and the CTS swap in RefreshSourceAsync. Held only for pointer
        // swaps and list reads - never across an await, so it can stay a plain lock.
        private readonly object _lock = new();
        private readonly List<SourceEntry> _entries = new();

        // Item 7 (§4.6): whichever registered sources opt into the reachability gate,
        // keyed by SourceId. Guarded by _lock like everything else _entries-adjacent - reads
        // happen from IsAlbumReachable (called by BuildMerged, always on the UI thread) while
        // writes happen from AddSourceAsync/RemoveSourceAsync (caller thread, not necessarily
        // UI), so this can't rely on "only ever touched from RunOnUiAsync" the way _albums/
        // _sources do.
        private readonly Dictionary<string, IVolumeAwareSource> _volumeAwareSources = new(StringComparer.Ordinal);

        // Serializes EnsureLoadedAsync so two callers racing on launch (App and a page, say)
        // don't both read every snapshot off disk and publish twice.
        private readonly SemaphoreSlim _loadGate = new(1, 1);

        // Written under _lock (DropMemoryIndex) but read under _loadGate
        // (EnsureLoadedAsync) - two different synchronization primitives, so volatile is
        // what actually guarantees the drop is visible to the next load attempt.
        private volatile bool _loaded;
        public bool IsIndexResident => _loaded && !_indexSuspended;
        private bool _disposed;
        // All residency commits are checked under _lock. A background transition
        // invalidates loads already past their first await, not only active crawls.
        private volatile bool _indexSuspended;
        private int _memoryGeneration;
        private CancellationTokenSource _residencyCancellation = new();

        private bool IsCurrentResidency(int generation, SourceEntry? entry = null)
        {
            lock (_lock)
                return !_disposed && !_indexSuspended && generation == _memoryGeneration &&
                    (entry == null || _entries.Contains(entry));
        }

        private bool IsCurrentCrawl(SourceEntry entry, CatalogOperation owner)
        {
            lock (_lock)
                return !_disposed && !_indexSuspended && entry.IsEnabled &&
                    _entries.Contains(entry) && ReferenceEquals(entry.Crawl, owner) &&
                    !owner.Token.IsCancellationRequested;
        }

        // R2 (All Songs) - GetSongsAsync's cache. Guarded by _lock, pointer-swap only, same
        // discipline as everything else _lock protects: never held across an await. See
        // GetOrBuildSongsAsync/InvalidateSongsCache.
        private List<Track>? _songsCache;
        private SongsBuild? _songsBuild;
        private int _songsGeneration;

        private LibraryRefreshState _state = LibraryRefreshState.Empty;

        /// <param name="uiScheduler">
        /// Must marshal onto the thread that owns the bound collections. In the app this is
        /// the CoreDispatcher-backed one from LibraryHost.cs, constructed where a
        /// CoreDispatcher actually exists - note that is NOT App's field initializers, which
        /// run before Window.Current does (see item 12's note in CHANGELOG.md's Phase 6.5 entry).
        /// </param>
        public MusicLibrary(IUiScheduler uiScheduler, ILibrarySnapshotStore store)
        {
            _ui = uiScheduler;
            _store = store;
            Albums = new ReadOnlyObservableCollection<Album>(_albums);
            Sources = new ReadOnlyObservableCollection<SourceStatus>(_sources);
        }

        /// <summary>
        /// The merged, ordered album view - what Phase 7's GridView binds to. Read-only by
        /// design: this collection is reconciled in place (see ApplyMerged) and an outside
        /// mutation would desynchronize it from the per-source lists that produce it.
        /// </summary>
        public ReadOnlyObservableCollection<Album> Albums { get; }

        /// <summary>Per-source status, for the filter chips. Order is registration order.</summary>
        public ReadOnlyObservableCollection<SourceStatus> Sources { get; }

        /// <summary>Aggregate of the per-source states - see ComputeAggregateState for the rules.</summary>
        public LibraryRefreshState State
        {
            get => _state;
            private set
            {
                if (_state == value) return;
                _state = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(State)));
            }
        }

        /// <summary>
        /// Human-readable progress for in-flight crawls ("Adding MINISERVER — 1,240 albums
        /// so far…"), empty when nothing is crawling. Companion to State's Refreshing - the
        /// incremental-publishing work's visible half: a grid filling up silently reads as
        /// "is it stuck?", this line is what says "no, working, and here's how far".
        /// Updated exclusively inside RunOnUiAsync (via UpdateDerivedState), same as State.
        /// </summary>
        public string RefreshProgressText
        {
            get => _refreshProgressText;
            private set
            {
                if (_refreshProgressText == value) return;
                _refreshProgressText = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RefreshProgressText)));
            }
        }
        private string _refreshProgressText = string.Empty;

        /// <summary>
        /// How many registered sources are NOT disabled (2026-08-08). Exists because "State ==
        /// Empty" alone can't tell a shell whether the app is actually working or simply has
        /// nothing to work with: zero configured sources, and every-source-disabled, both land
        /// on Empty, and parking a spinner + "Finding your music…" over either is a progress
        /// indicator for work that will never happen (Noah's report). Recomputed inside
        /// UpdateDerivedState so it can never go stale relative to State.
        /// </summary>
        public int EnabledSourceCount
        {
            get => _enabledSourceCount;
            private set
            {
                if (_enabledSourceCount == value) return;
                _enabledSourceCount = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EnabledSourceCount)));
            }
        }
        private int _enabledSourceCount;

        public event PropertyChangedEventHandler? PropertyChanged;

        // --- source registry ---

        /// <summary>
        /// Registers a source for browsing. Does NOT connect it and does NOT crawl it -
        /// authentication is the connect flow's job (item 11 wires CredentialVault in for
        /// silent reconnect on launch), and crawling is RefreshAsync's. A source registered
        /// but never connected simply fails its first crawl and lands in Offline, which is
        /// the correct display for "configured server we can't reach right now".
        /// </summary>
        public async Task AddSourceAsync(IMusicSource source)
        {
            var status = new SourceStatus(source.SourceId, source.DisplayName);
            lock (_lock)
            {
                foreach (var existing in _entries)
                {
                    if (existing.Source.SourceId == source.SourceId) return; // already registered - ignore, don't duplicate
                }
                _entries.Add(new SourceEntry(source, status));

                // Item 7 (§4.6): opt in to the reachability gate if this source knows what a
                // "volume" is. A plain `is` check, not a new IMusicSource member - see
                // IVolumeAwareSource's header for why.
                if (source is IVolumeAwareSource volumeAware) _volumeAwareSources[source.SourceId] = volumeAware;
            }

            await RunOnUiAsync(() =>
            {
                _sources.Add(status);
                UpdateDerivedState();
            }).ConfigureAwait(false);
        }

        /// <summary>
        /// Removes a source and everything it contributed - the merged view is rebuilt
        /// without it, and its snapshot is deleted (this is a user removing a server in
        /// Settings, not a transient failure; keeping the snapshot would resurrect the
        /// albums on next launch).
        /// </summary>
        public async Task RemoveSourceAsync(string sourceId)
        {
            SourceEntry? removed = null;
            CatalogOperation? retired = null;
            lock (_lock)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].Source.SourceId != sourceId) continue;
                    removed = _entries[i];
                    retired = removed.DetachCrawl();
                    _entries.RemoveAt(i);
                    break;
                }
                _volumeAwareSources.Remove(sourceId); // item 7 - mirror _entries' removal
            }
            if (removed == null) return;

            retired?.Retire();

            await RunOnUiAsync(() =>
            {
                _sources.Remove(removed.Status);
                ApplyMerged(BuildMerged());
                UpdateDerivedState();
            }).ConfigureAwait(false);

            await _store.DeleteAsync(sourceId).ConfigureAwait(false);
        }

        /// <summary>
        /// Resolves a previously-registered source by SourceId - Phase 7's album-detail view
        /// needs this as the resolveSource delegate for TrackListCache.GetMergedTracksAsync
        /// when a merged album's candidates span more than one source. Additive, read-only,
        /// same lock discipline as everywhere else _entries is touched (held only for the
        /// read, never across an await). Null for an unknown/removed SourceId - callers
        /// already treat that as "source unavailable right now" (GetMergedTracksAsync's own
        /// failure policy), the same as an unreachable candidate anywhere else in this file.
        /// </summary>
        public IMusicSource? TryGetSource(string sourceId)
        {
            lock (_lock)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Source.SourceId == sourceId) return entry.Source;
                }
                return null;
            }
        }

        /// <summary>
        /// Renames a registered source for display. Nothing about identity, credentials, the
        /// index, or the merge changes - <c>SourceId</c> is what every one of those is keyed
        /// on, and it is untouched. Persisting the new name is the caller's job (SettingsViewModel
        /// owns the SourceConfig set); this is the live half.
        ///
        /// <para>No-op for an unknown source, same policy as TryGetSource above.</para>
        /// </summary>
        public void SetSourceDisplayName(string sourceId, string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName)) return;

            SourceStatus? status = null;
            lock (_lock)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Status.SourceId != sourceId) continue;
                    status = entry.Status;
                    break;
                }
            }

            // Raised outside the lock: SourceStatus is bound, so this reaches XAML, and this
            // file's own threading note keeps notifications off the lock everywhere else too.
            if (status != null) status.DisplayName = displayName.Trim();
        }

        // --- load (disk only, never network) ---

        /// <summary>
        /// Populates the merged view from each source's persisted snapshot. **Issues no
        /// network calls at all** - this is the path that has to complete before the first
        /// frame, and it's what makes a cold launch show a populated grid with art before
        /// any server has answered (Phase 6.5's done-criterion). Idempotent: safe to call on
        /// every launch and after every DropMemoryIndex.
        /// </summary>
        public async Task EnsureLoadedAsync(CancellationToken ct = default)
        {
            int generation;
            CancellationTokenSource owner;
            lock (_lock)
            {
                if (_disposed || _indexSuspended) return;
                generation = _memoryGeneration;
                owner = CancellationTokenSource.CreateLinkedTokenSource(ct, _residencyCancellation.Token);
            }
            using var lifetime = owner;
            ct = lifetime.Token;
            await _loadGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_loaded || !IsCurrentResidency(generation)) return;

                SourceEntry[] entries;
                lock (_lock) entries = _entries.ToArray();

                foreach (var entry in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsCurrentResidency(generation)) return;

                    LibrarySnapshot? snapshot = null;
                    try
                    {
                        snapshot = await _store.LoadAsync(entry.Source.SourceId, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // LoadAsync is already best-effort/null-returning; this catch only
                        // covers a store implementation that throws anyway. A source that
                        // can't load its snapshot is just an uncached source.
                    }

                    if (snapshot == null) continue;

                    lock (_lock)
                    {
                        if (!IsCurrentResidency(generation)) return;
                        if (!_entries.Contains(entry)) continue;
                        entry.Albums = snapshot.Albums;
                    }
                    await RunOnUiAsync(() =>
                    {
                        if (!IsCurrentResidency(generation, entry)) return;
                        entry.Status.AlbumCount = snapshot.Albums.Count;
                        entry.Status.LastSuccessfulCrawlUtc = snapshot.GeneratedAtUtc;
                        // Must NOT clobber Disabled (2026-08-08). This method is idempotent and
                        // runs again after every DropMemoryIndex (see its own header), so a
                        // memory-trim -> LeavingBackground cycle would otherwise flip a
                        // user-disabled source's status back to Ready while SourceEntry.IsEnabled
                        // stayed false - the merged view would still (correctly) exclude it, but
                        // Settings' toggle binds to State and would visibly snap back ON. A
                        // toggle that lies about what the app is doing is worse than either
                        // behaviour on its own.
                        entry.Status.State = entry.IsEnabled ? LibraryRefreshState.Ready : LibraryRefreshState.Disabled;
                    }).ConfigureAwait(false);
                }

                await RunOnUiAsync(() =>
                {
                    if (!IsCurrentResidency(generation)) return;
                    ApplyMerged(BuildMerged());
                    UpdateDerivedState();
                    lock (_lock)
                    {
                        if (!IsCurrentResidency(generation)) return;
                        _loaded = true;
                    }
                    // Publish readiness only after the UI-facing catalog has been restored.
                    // This also covers a valid empty catalog (no CollectionChanged event).
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsIndexResident)));
                }).ConfigureAwait(false);
            }
            finally
            {
                _loadGate.Release();
            }
        }

        // --- refresh ---

        /// <summary>
        /// Crawls every registered source concurrently. Sources are independent, so one
        /// server being down must not delay or fail the others - hence concurrent rather
        /// than sequential, and hence per-source try/catch instead of one around the lot.
        /// Returns when every source has finished or failed.
        /// </summary>
        public Task RefreshAllAsync(CancellationToken ct = default)
        {
            SourceEntry[] entries;
            lock (_lock) entries = _entries.ToArray();

            var tasks = new List<Task>(entries.Length);
            foreach (var entry in entries)
            {
                if (!entry.IsEnabled) continue; // SetSourceEnabledAsync - never auto-crawl a disabled source
                tasks.Add(RefreshSourceAsync(entry, ct));
            }
            return Task.WhenAll(tasks);
        }

        /// <summary>
        /// PHILOSOPHY.md §5.5's foreground-return rule: refresh only if it's been more than
        /// ForegroundRefreshInterval since a source last crawled successfully. Deliberately
        /// not "refresh on every foreground transition" - on a console you switch in and out
        /// of a game constantly, and that would be a crawl every time you paused.
        /// </summary>
        public Task RefreshStaleAsync(CancellationToken ct = default)
        {
            SourceEntry[] entries;
            lock (_lock) entries = _entries.ToArray();

            var now = DateTimeOffset.UtcNow;
            var tasks = new List<Task>();
            foreach (var entry in entries)
            {
                if (!entry.IsEnabled) continue; // SetSourceEnabledAsync - never auto-crawl a disabled source
                var last = entry.Status.LastSuccessfulCrawlUtc;
                if (last.HasValue && now - last.Value < ForegroundRefreshInterval) continue;
                tasks.Add(RefreshSourceAsync(entry, ct));
            }
            return tasks.Count == 0 ? Task.CompletedTask : Task.WhenAll(tasks);
        }

        /// <summary>Crawls one source by id. No-op if that source isn't registered.</summary>
        public Task RefreshSourceAsync(string sourceId, CancellationToken ct = default)
        {
            SourceEntry? entry = null;
            lock (_lock)
            {
                foreach (var e in _entries)
                {
                    if (e.Source.SourceId != sourceId) continue;
                    entry = e;
                    break;
                }
            }
            return entry == null ? Task.CompletedTask : RefreshSourceAsync(entry, ct);
        }

        /// <summary>
        /// Settings-side per-source enable/disable (2026-08-08, HANDOFF's F5-pass punch
        /// list). No-op if the source isn't registered or is already at the requested state
        /// (the latter matters because ToggleSwitch.Toggled fires again when its bound IsOn
        /// is updated programmatically by the very state change this method causes - see
        /// SettingsPage.xaml.cs - so a second, redundant call must be cheap and harmless).
        ///
        /// DISABLING cancels any in-flight crawl and immediately drops the source from the
        /// merged view (BuildMerged/RefreshAllAsync/RefreshStaleAsync all key off
        /// SourceEntry.IsEnabled) - its SourceConfig/credential are untouched, unlike
        /// RemoveSourceAsync, which is the whole point: re-enabling needs no re-auth.
        ///
        /// ENABLING restores whatever this source last had cached (entry.Albums - either from
        /// EnsureLoadedAsync's cold-launch disk load or an earlier crawl this session)
        /// INSTANTLY, synchronously with this call, rather than blanking to empty and forcing
        /// the user to wait through a full network re-crawl (Noah's call, 2026-08-08 - see
        /// CHANGELOG). A background RefreshSourceAsync is then kicked off unawaited to bring
        /// it current; the row reads Ready-then-Refreshing rather than Empty-then-Ready.
        /// </summary>
        public async Task SetSourceEnabledAsync(string sourceId, bool enabled, CancellationToken ct = default)
        {
            CatalogOperation? retired = null;
            SourceEntry? entry = null;
            lock (_lock)
            {
                foreach (var e in _entries)
                {
                    if (e.Source.SourceId != sourceId) continue;
                    entry = e;
                    break;
                }
                if (entry == null || entry.IsEnabled == enabled) return;
                entry.IsEnabled = enabled;
                if (!enabled) retired = entry.DetachCrawl();
            }
            retired?.Retire();

            await RunOnUiAsync(() =>
            {
                entry.Status.State = enabled
                    ? (entry.Albums.Count > 0 ? LibraryRefreshState.Ready : LibraryRefreshState.Empty)
                    : LibraryRefreshState.Disabled;
                ApplyMerged(BuildMerged());
                UpdateDerivedState();
            }).ConfigureAwait(false);

            if (enabled) _ = RefreshSourceAsync(entry, ct); // unawaited - see this method's own header
        }

        private async Task RefreshSourceAsync(SourceEntry entry, CancellationToken ct)
        {
            // An explicit refresh while one is already running RESTARTS it rather than
            // joining it. That's the honest behaviour for the "Refresh library" button
            // (§5.5): a user who just added music to the server and pressed Refresh must not
            // be silently handed the result of a crawl that started before they added it.
            CatalogOperation? retired;
            CatalogOperation crawl;
            lock (_lock)
            {
                if (_disposed || _indexSuspended || !entry.IsEnabled ||
                    !_entries.Contains(entry) || ct.IsCancellationRequested) return;
                retired = entry.Crawl;
                crawl = new CatalogOperation(CancellationTokenSource.CreateLinkedTokenSource(ct));
                entry.Crawl = crawl;
            }
            retired?.Retire();

            try
            {
                await RunOnUiAsync(() =>
                {
                    if (!IsCurrentCrawl(entry, crawl)) return;
                    entry.Status.State = LibraryRefreshState.Refreshing;
                    entry.Status.CrawlProgressCount = 0;
                    UpdateDerivedState();
                }).ConfigureAwait(false);

                // Incremental publishing (Noah's ask, 2026-08-05): a large library must fill
                // the grid progressively while the crawl runs - playable as it lands - not
                // appear all at once minutes later. Each published page is UNIONed with the
                // albums this source was already serving (baseline), never a bare replace:
                // mid-crawl the crawled-so-far list is necessarily incomplete, and publishing
                // it alone would make a REFRESH of an existing source visibly delete most of
                // the library and re-grow it - the exact focus-destroying churn ApplyMerged
                // exists to avoid. New/updated rows win over baseline rows by Id; baseline
                // rows the crawl hasn't reached yet stay served untouched. Only the final
                // successful publish below replaces the list outright (that's what makes
                // server-side deletions actually disappear).
                if (!IsCurrentCrawl(entry, crawl)) return;
                var baseline = entry.Albums;
                var progressStopwatch = System.Diagnostics.Stopwatch.StartNew();
                long lastPublishMs = 0;
                bool everPublished = false;

                async Task PublishPageAsync(List<Album> crawledSoFar)
                {
                    // Throttle: at one publish per page a 60k-album library would run the
                    // full merge+reconcile 300 times, quadratic-ish at the tail. Once a
                    // second keeps the grid visibly filling without that cost. (The crawl
                    // awaits this callback, so reading/copying crawledSoFar here is safe -
                    // nothing mutates it until we return.)
                    //
                    // ⚠ "Have we published yet" is a BOOL, deliberately, not a sentinel
                    // value folded into the arithmetic below. This was `long lastPublishMs =
                    // long.MinValue`, and `elapsed - long.MinValue` is `elapsed + 2^63`,
                    // which overflows long - and since this csproj doesn't set
                    // CheckForOverflowUnderflow, it wrapped SILENTLY to `elapsed - 2^63`:
                    // negative for every possible elapsed, so the guard was always true. It
                    // returns before the assignment below, so lastPublishMs never advanced
                    // and this callback never published even once, for the entire crawl.
                    // Incremental publishing was therefore dead from the day it was written
                    // (2026-08-05) until 2026-08-08 - the grid did not fill progressively,
                    // it appeared all at once at the end, and the visible half of that was
                    // the crawl-progress line reading "0 albums so far…" for the whole
                    // crawl (Noah's report). Don't reintroduce a sentinel that has to
                    // survive arithmetic to stay correct.
                    if (!IsCurrentCrawl(entry, crawl)) return;
                    if (everPublished && progressStopwatch.ElapsedMilliseconds - lastPublishMs < 1000) return;
                    everPublished = true;
                    lastPublishMs = progressStopwatch.ElapsedMilliseconds;

                    var crawledIds = new HashSet<string>(StringComparer.Ordinal);
                    var union = new List<Album>(crawledSoFar.Count + baseline.Count);
                    foreach (var album in crawledSoFar)
                    {
                        crawledIds.Add(album.Id);
                        union.Add(album);
                    }
                    foreach (var album in baseline)
                    {
                        if (!crawledIds.Contains(album.Id)) union.Add(album);
                    }

                    int crawledCount = crawledSoFar.Count;
                    lock (_lock)
                    {
                        if (!IsCurrentCrawl(entry, crawl)) return;
                        entry.Albums = union;
                    }
                    await RunOnUiAsync(() =>
                    {
                        if (!IsCurrentCrawl(entry, crawl)) return;
                        entry.Status.AlbumCount = union.Count;
                        entry.Status.CrawlProgressCount = crawledCount;
                        ApplyMerged(BuildMerged());
                        UpdateDerivedState();
                    }).ConfigureAwait(false);
                }

                var albums = await CrawlSourceAsync(entry.Source, crawl.Token, PublishPageAsync).ConfigureAwait(false);

                crawl.Token.ThrowIfCancellationRequested();

                lock (_lock)
                {
                    if (!IsCurrentCrawl(entry, crawl)) return;
                    entry.Albums = albums;
                }
                await RunOnUiAsync(() =>
                {
                    if (!IsCurrentCrawl(entry, crawl)) return;
                    entry.Status.AlbumCount = albums.Count;
                    entry.Status.LastSuccessfulCrawlUtc = DateTimeOffset.UtcNow;
                    entry.Status.LastError = null;
                    entry.Status.State = LibraryRefreshState.Ready;
                    entry.Status.CrawlProgressCount = null;
                    ApplyMerged(BuildMerged());
                    UpdateDerivedState();
                }).ConfigureAwait(false);

                // Persist after publishing, not before: the user seeing fresh albums is the
                // point, and a failed write only costs a re-crawl next launch.
                if (IsCurrentCrawl(entry, crawl))
                    await _store.SaveAsync(entry.Source.SourceId, albums, crawl.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer crawl, or the app is shutting down. Leave whatever
                // is currently being served exactly as it is, and don't touch the status -
                // the crawl that replaced this one owns it now.
            }
            catch (Exception ex)
            {
                // The failure path that matters: keep serving the cached albums, mark this
                // source Offline. Never clear entry.Albums here. (With incremental publishing
                // above, "the cached albums" may legitimately include partial results from
                // this very crawl - the union construction guarantees that's baseline PLUS new
                // rows, never baseline minus anything, so keeping it is strictly better than
                // rolling back.)
                await RunOnUiAsync(() =>
                {
                    if (!IsCurrentCrawl(entry, crawl)) return;
                    entry.Status.LastError = $"{ex.GetType().Name}: {ex.Message}";
                    entry.Status.State = LibraryRefreshState.Offline;
                    entry.Status.CrawlProgressCount = null;
                    UpdateDerivedState();
                }).ConfigureAwait(false);
            }
            finally
            {
                lock (_lock)
                {
                    if (ReferenceEquals(entry.Crawl, crawl)) entry.Crawl = null;
                }
                crawl.Finish();
            }
        }

        /// <summary>
        /// Full crawl: loop the existing paged GetAlbumsAsync until the server runs out. The
        /// paged interface is fine FOR CRAWLING (it's only bad for caching, per §5.4) and
        /// the crawl runs in the background where paging costs nothing.
        ///
        /// ⚠ Termination is on an EMPTY page, deliberately NOT on a short one, and this is
        /// the single most important line of judgement in the method. "Asked for N, got
        /// fewer, so that was the last page" is the obvious rule and it is unsafe here:
        /// Subsonic's getAlbumList2 silently clamps `size` at 500, and a server free to clamp
        /// is a server free to clamp lower than we asked. Under the short-page rule a clamp
        /// makes the very FIRST page look like the last one, and the crawl quietly stops
        /// with a fraction of the library - a wrong answer that looks completely reasonable,
        /// because you do get albums, just not all of them, and nothing errors. Stopping only
        /// on an empty page costs exactly one extra request per crawl and cannot be fooled by
        /// a clamp at any size. Phase 3 already taught this lesson once, with a server that
        /// transcoded FLAC despite maxBitRate=0: do not assume a server honours the request
        /// it was given. PageSize is still kept under the known clamp anyway - belt and
        /// braces, since a clamp also costs round-trips.
        ///
        /// Two guards behind that:
        ///  - a page contributing no NEW ids ends the crawl: a server that ignores `offset`
        ///    serves page 1 forever, and this is what stops that being an infinite loop.
        ///    Free to check, because the id set is being built anyway to keep the result
        ///    duplicate-free;
        ///  - MaxPages is the backstop for a server that ignores offset AND rotates its
        ///    results, defeating the id check.
        ///
        /// onPageAsync (incremental publishing, Phase 7c follow-up): awaited after each page
        /// that contributed new rows, with the LIVE accumulating list. Awaited - not
        /// fire-and-forget - precisely so the callback can safely read/copy the list without
        /// racing the next page's mutations. The callback owns its own throttling; passing
        /// the live list keeps this method free of per-page defensive copies it usually
        /// wouldn't need.
        /// </summary>
        private static async Task<IReadOnlyList<Album>> CrawlSourceAsync(
            IMusicSource source, CancellationToken ct, Func<List<Album>, Task>? onPageAsync = null)
        {
            var all = new List<Album>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            int offset = 0;

            for (int page = 0; page < MaxPages; page++)
            {
                ct.ThrowIfCancellationRequested();

                var batch = await source.GetAlbumsAsync(offset, PageSize, ct).ConfigureAwait(false);
                if (batch == null || batch.Count == 0) break; // the end

                int added = 0;
                foreach (var album in batch)
                {
                    if (string.IsNullOrEmpty(album.Id)) continue; // unusable for identity/reconcile - drop the row, not the crawl
                    if (!seenIds.Add(album.Id)) continue;
                    all.Add(album);
                    added++;
                }

                if (added == 0) break; // server ignoring `offset` - see summary
                offset += batch.Count; // advance by what we actually got, not by what we asked for

                if (onPageAsync != null) await onPageAsync(all).ConfigureAwait(false);
            }

            return all;
        }

        // --- memory lifecycle (wired by item 10) ---

        /// <summary>
        /// Drops the in-memory index, keeping the on-disk snapshots. For
        /// EnteredBackground and for MemoryPressureManager's trim callback: in the
        /// background this index is pure dead weight against a 128MB ceiling that terminates
        /// rather than throttles (PHILOSOPHY.md §1), and it rebuilds from disk in
        /// milliseconds.
        ///
        /// Callable from any thread - MemoryPressureManager raises trim callbacks from
        /// whatever thread the platform delivered AppMemoryUsageLimitChanging on, and this
        /// clears XAML-bound collections. Fire-and-forget by necessity (the trim callback is
        /// a void Action); the marshalled clear runs promptly regardless.
        /// </summary>
        public void DropMemoryIndex() => DropMemoryIndex(suspend: false);

        public void DropMemoryIndex(bool suspend)
        {
            int generation;
            List<CatalogOperation> crawls;
            LocalFileSource[] localSources;
            CancellationTokenSource retired;
            lock (_lock)
            {
                if (_disposed) return;
                _indexSuspended = suspend || _indexSuspended;
                generation = ++_memoryGeneration;
                retired = _residencyCancellation;
                _residencyCancellation = new CancellationTokenSource();
                _songsCache = null;
                // Keep the draining build registered. The residency token below
                // cancels it; a new generation must wait for non-cancelable I/O.
                _songsGeneration++;
                _mergeProvenance = EmptyProvenance;
                crawls = DetachCrawlsLocked();
                foreach (var entry in _entries) entry.Albums = Array.Empty<Album>();
                _loaded = false;
                localSources = suspend ? _entries.Select(e => e.Source).OfType<LocalFileSource>().ToArray()
                    : Array.Empty<LocalFileSource>();
            }

            foreach (var local in localSources) local.ReleaseIndex();
            foreach (var crawl in crawls) crawl.Retire();
            CancellationCleanup.CancelAndDispose(retired);

            _ = RunOnUiAsync(() =>
            {
                lock (_lock)
                    if (generation != _memoryGeneration || _loaded) return;
                _albums.Clear();
                foreach (var status in _sources)
                {
                    status.AlbumCount = 0;
                    // Same "don't clobber Disabled" rule as EnsureLoadedAsync above (2026-08-08).
                    // A memory trim drops the INDEX, which says nothing about whether the user
                    // wants this source on - and Settings' toggle binds to State, so overwriting
                    // it here would silently flip a disabled source back on in the UI.
                    if (status.State != LibraryRefreshState.Disabled) status.State = LibraryRefreshState.Empty;
                    status.CrawlProgressCount = null; // its crawl was just cancelled above - don't leave a stale progress line
                }
                UpdateDerivedState();
            });
        }

        /// <summary>
        /// LeavingBackground counterpart: reload the index from disk, re-probe volume
        /// availability (item 7, §4.6), then refresh only the sources that are actually stale
        /// (§5.5). Reload first so browsing is instant even while the rest runs.
        ///
        /// The volume re-probe is separate from server freshness. Local sources release
        /// their file index on suspension but retain volume references for this check.
        /// </summary>
        public async Task OnLeavingBackgroundAsync(CancellationToken ct = default)
        {
            int generation;
            CancellationTokenSource owner;
            lock (_lock)
            {
                if (_disposed) return;
                _indexSuspended = false;
                generation = _memoryGeneration;
                owner = CancellationTokenSource.CreateLinkedTokenSource(ct, _residencyCancellation.Token);
            }

            // One lifetime for the whole restoration, including the delayed volume
            // probes and optional refresh. A later foreground event cannot make an
            // earlier restoration eligible again.
            using var lifetime = owner;
            ct = lifetime.Token;
            await EnsureLoadedAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentResidency(generation)) return;

            IVolumeAwareSource[] volumeAware;
            lock (_lock) volumeAware = _volumeAwareSources.Values.ToArray();

            bool anyProbed = false;
            foreach (var source in volumeAware)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await source.ProbeVolumesAsync(ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (!IsCurrentResidency(generation)) return;
                    anyProbed = true;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Best-effort, same as everything else in this class's failure policy - a
                    // failed probe just leaves the previous availability snapshot in force.
                }
            }

            // Re-rank immediately so a drive that came or went while backgrounded is
            // reflected without waiting for a network refresh that might not even run
            // (RefreshStaleAsync below is a no-op when nothing's actually stale).
            if (anyProbed)
            {
                await RunOnUiAsync(() =>
                {
                    if (!ct.IsCancellationRequested && IsCurrentResidency(generation))
                        ApplyMerged(BuildMerged());
                }).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
            if (IsCurrentResidency(generation))
                await RefreshStaleAsync(ct).ConfigureAwait(false);
        }

        // --- merge configuration ---

        /// <summary>
        /// PHILOSOPHY.md §3 - default ON. Off shows every copy from every source, unmerged:
        /// the deliberate escape hatch for when dedup heuristics guess wrong, per §3's "there
        /// must always be a way to see the unedited truth". Flipping this re-runs the merge
        /// (or un-merge) immediately against already-loaded data - no network call, no
        /// re-crawl, since every candidate is already sitting in each entry's Albums list.
        /// </summary>
        public bool MergeDuplicates
        {
            get => _mergeDuplicates;
            set
            {
                if (_mergeDuplicates == value) return;
                _mergeDuplicates = value;
                _ = RunOnUiAsync(() => ApplyMerged(BuildMerged()));
            }
        }
        private volatile bool _mergeDuplicates = true;

        /// <summary>Whether a reachable local copy outranks remote quality hints when duplicate albums merge.</summary>
        public MergedCopyPreference CopyPreference
        {
            get => _copyPreference;
            set
            {
                if (_copyPreference == value) return;
                _copyPreference = value;
                _ = RunOnUiAsync(() => ApplyMerged(BuildMerged()));
            }
        }
        private volatile MergedCopyPreference _copyPreference = MergedCopyPreference.PreferLocal;

        /// <summary>
        /// Rule 4's total-order tiebreak (§4.4) - most-preferred source first. A SourceId
        /// missing from this list sorts after every listed one rather than erroring, so a
        /// newly-registered source is still rankable before anything updates this list.
        ///
        /// Defaults to registration order (AddSourceAsync's call order) when left empty -
        /// NOT the "local-first" default §2 locks. That smarter default belongs to item 9
        /// (SourceRegistry), once sources carry an actual notion of "this one is local";
        /// until then, a caller that wants local-first has to say so explicitly by setting
        /// this list themselves.
        /// </summary>
        public IReadOnlyList<string> SourcePriorityOrder
        {
            get { lock (_lock) return _sourcePriorityOrder; }
            set
            {
                lock (_lock) _sourcePriorityOrder = value ?? Array.Empty<string>();
                _ = RunOnUiAsync(() => ApplyMerged(BuildMerged()));
            }
        }
        private IReadOnlyList<string> _sourcePriorityOrder = Array.Empty<string>();

        /// <summary>
        /// Full ranked candidate list per displayed album, keyed by the displayed Album's Id
        /// - lets a future consumer (item 13's "N sources" tile affordance, §4.7) look up
        /// provenance without re-running the merge. Empty when MergeDuplicates is off: every
        /// row already IS its own single-source entry in that mode, nothing to describe.
        /// </summary>
        public IReadOnlyDictionary<string, AlbumMergeResult> MergeProvenance => _mergeProvenance;
        private volatile IReadOnlyDictionary<string, AlbumMergeResult> _mergeProvenance = EmptyProvenance;
        private static readonly IReadOnlyDictionary<string, AlbumMergeResult> EmptyProvenance =
            new Dictionary<string, AlbumMergeResult>();

        /// <summary>
        /// Resolves an album's real, best-source-per-track list via TrackListCache - the
        /// exact MergeProvenance/SourcePriorityOrder/TryGetSource dance BrowsePage's "Play now"
        /// (X) and AlbumPage's own load both already did, each with their own copy. Promoted
        /// here 2026-08-05 (context-menu work) so BrowsePage's "Play now"/"Play next"/"Add to
        /// queue" and SearchPage's own context menu share one copy instead of three - this
        /// class already owns every piece the resolution needs.
        ///
        /// Returns the full TrackMergeResult per track (Phase B, HANDOFF.md), not just each
        /// slot's Primary - previously this method threw the ranked candidate list away
        /// right after TrackListCache computed it, which is the actual reason
        /// PlaybackEngine had no fallback data to work with for track-level failover.
        /// Callers that only ever wanted the winning Track can still get it via
        /// TrackMergeResult.Primary.
        /// </summary>
        public Task<IReadOnlyList<TrackMergeResult>> ResolveTracksAsync(Album album)
            => ResolveTracksAsync(album, CancellationToken.None);

        public async Task<IReadOnlyList<TrackMergeResult>> ResolveTracksAsync(Album album, CancellationToken ct)
        {
            var mergeResult = MergeProvenance.TryGetValue(album.Id, out var found)
                ? found
                : new AlbumMergeResult { Primary = album, Candidates = new[] { album } };

            return await TrackListCache.GetMergedTracksAsync(mergeResult, SourcePriorityOrder, TryGetSource, ct);
        }

        /// <summary>
        /// R3 (2026-08-16). Asks this artist's own sources, in configured priority order, for
        /// artist detail - the first one that actually has something wins.
        ///
        /// Deliberately takes a name plus the source ids rather than an ArtistSummary: that type
        /// lives in ViewModels, and Core does not depend upwards on it. The artist's own source
        /// list comes from ArtistSummary.SourceIds, which is already how the "N sources" badge
        /// is built, so this asks exactly the servers that actually hold this artist rather than
        /// every configured source.
        ///
        /// ⚠ Fails soft in every direction. A source that doesn't implement IArtistInfoSource
        /// (LocalFileSource, by design - see that interface's header) is skipped, a source that
        /// throws is skipped, and "nobody knew anything" is a null return. The Artist page has
        /// always rendered without this and must keep doing so; this is decoration over a page
        /// that already works, never a load-bearing fetch.
        ///
        /// Sequential rather than a parallel fan-out, unlike the track search below, and that is
        /// deliberate: this is a decorative panel where the FIRST good answer ends the work, so
        /// racing every source would spend N requests to use one result. The track search fans
        /// out because it genuinely merges all of them.
        /// </summary>
        public async Task<ArtistInfo?> GetArtistInfoAsync(
            string artistName,
            IReadOnlyList<string> sourceIds,
            int maxImageDimension,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(artistName) || sourceIds == null || sourceIds.Count == 0)
            {
                return null;
            }

            var priority = SourcePriorityOrder;
            var rank = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < priority.Count; i++) rank[priority[i]] = i;

            var ordered = new List<string>(sourceIds);
            ordered.Sort((a, b) =>
            {
                int ia = rank.TryGetValue(a, out var ra) ? ra : int.MaxValue;
                int ib = rank.TryGetValue(b, out var rb) ? rb : int.MaxValue;
                int byPriority = ia.CompareTo(ib);
                // Total order, same discipline as every other sort here - without the id
                // tiebreak two unranked sources could swap between calls.
                return byPriority != 0 ? byPriority : string.CompareOrdinal(a, b);
            });

            foreach (var sourceId in ordered)
            {
                ct.ThrowIfCancellationRequested();
                if (TryGetSource(sourceId) is not IArtistInfoSource capable) continue;

                try
                {
                    var info = await capable.GetArtistInfoAsync(artistName, maxImageDimension, ct).ConfigureAwait(false);
                    if (info != null && info.HasAnything) return info;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    // Next source. One unreachable server must not deny the panel entirely.
                }
            }

            return null;
        }

        // --- All Songs (R2, 2026-08-16) ---

        /// <summary>
        /// R2's fallback/correctness path - see <see cref="ISongEnumerationSource"/>'s own header
        /// for why this is the path that has to be right, not the optimisation. Walks the SAME
        /// merged, deduped Albums list every other browse view reads and resolves each album's
        /// tracks through ResolveTracksAsync/TrackListCache - exactly the aggregation
        /// ArtistAlbumsViewModel.LoadTracksAsync already does for one artist's albums, reused here
        /// for the whole library instead of a second copy.
        ///
        /// Deliberately does NOT dispatch to ISongEnumerationSource anywhere in this method. Doing
        /// that correctly means answering "how do per-source fast-path results combine into ONE
        /// globally-sorted, cross-source-deduped list" - a real design question, not a quiet
        /// shortcut, and not one this pass answers. LocalFileSource's and
        /// MediaBrowserSourceBase's own GetSongsAsync implementations are correct and available
        /// for whenever that question gets answered; nothing calls them yet. Every source type is
        /// still correctly served today because walking the album index never depended on the
        /// interface existing.
        ///
        /// CACHING: the built list is kept until the next merge/crawl publish (ApplyMerged calls
        /// InvalidateSongsCache), then rebuilt lazily on the NEXT call - never eagerly, so a crawl
        /// nobody is watching, or a page nobody has open, never pays this cost. A rebuild is not a
        /// full network re-fetch either: TrackListCache's own disk cache means only genuinely
        /// new/changed albums cost a round-trip after the first build.
        ///
        /// ⚠ NOT incremental in the sense docs/large-library-scalability-investigation.md flags as
        /// still-unsolved ("fetch the newest ~100, stop early" - needs an IMusicSource decision,
        /// not built). This resolves EVERY album's tracks on the first build after an
        /// invalidation, not just the page asked for - offset/limit slice the already-built list,
        /// they do not bound how much work that first call does. Correct at this app's current
        /// library sizes; flagged, not fixed, for the 20,000-album target.
        /// </summary>
        public async Task<IReadOnlyList<Track>> GetSongsAsync(int offset, int limit, CancellationToken ct = default)
        {
            var built = await GetOrBuildSongsAsync(null, ct).ConfigureAwait(false);
            offset = Math.Max(0, offset);
            if (offset >= built.Count) return Array.Empty<Track>();
            int take = Math.Min(limit, built.Count - offset);
            return built.GetRange(offset, take);
        }

        /// <summary>
        /// R2 follow-up (2026-08-16, Noah's render feedback): the same build as GetSongsAsync, but
        /// reports its own progress instead of handing back one result after resolving every
        /// album. Noah's ask was two-part - "songs appeared as they loaded" and "a smaller
        /// toast-style element" instead of the full-page spinner LibraryViewModel originally
        /// blocked on - both are this method's job, not the UI's: <paramref name="onProgress"/>
        /// fires throttled (same ~1s cadence as the album crawl's own PublishPageAsync, and the
        /// same reason - a 200-album-a-second stream of reconciliations would cost more than it's
        /// worth), each time with the accumulated-so-far list ALREADY re-sorted into final order -
        /// not raw arrival order - so the caller's reconciler only ever inserts rows at their real
        /// final position and never has to re-shuffle once the build finishes.
        ///
        /// ⚠ Progress is honoured ONLY by the call that actually STARTS a build. A caller that
        /// joins an already-in-flight build (GetOrBuildSongsAsync's cache-miss-but-task-exists
        /// branch) gets the final result and no incremental callbacks - acceptable today because
        /// this app has exactly one real caller (LibraryViewModel's Songs tab); a second concurrent
        /// subscriber would need a proper multicast, not built here.
        /// </summary>
        public async Task<IReadOnlyList<Track>> LoadAllSongsAsync(Action<IReadOnlyList<Track>>? onProgress, CancellationToken ct = default)
            => await GetOrBuildSongsAsync(onProgress, ct).ConfigureAwait(false);

        private async Task<List<Track>> GetOrBuildSongsAsync(Action<IReadOnlyList<Track>>? onProgress, CancellationToken ct)
        {
            int residency;
            lock (_lock) residency = _memoryGeneration;

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                SongsBuild build;
                lock (_lock)
                {
                    if (!IsCurrentResidency(residency))
                        throw new OperationCanceledException("The library is not resident.");
                    if (_songsCache != null) return _songsCache;

                    if (_songsBuild == null)
                    {
                        var next = new SongsBuild(_songsGeneration,
                            CancellationTokenSource.CreateLinkedTokenSource(ct, _residencyCancellation.Token));
                        _songsBuild = next;
                        next.Task = Task.Run(async () =>
                        {
                            try { return await BuildSongsAsync(next.Generation, onProgress, next.Token).ConfigureAwait(false); }
                            finally
                            {
                                lock (_lock)
                                    if (ReferenceEquals(_songsBuild, next)) _songsBuild = null;
                                next.Finish();
                            }
                        });
                        // A caller can stop waiting before native I/O drains. Observe
                        // any eventual fault even if no live caller remains.
                        _ = next.Task.ContinueWith(t => { _ = t.Exception; },
                            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted |
                            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    }
                    build = _songsBuild;
                }

                try
                {
                    var result = await WaitForSongsBuildAsync(build.Task, ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    lock (_lock)
                    {
                        if (!IsCurrentResidency(residency))
                            throw new OperationCanceledException("The library is not resident.");
                        if (build.Generation == _songsGeneration && !build.Token.IsCancellationRequested)
                            return result;
                    }
                }
                catch (OperationCanceledException)
                {
                    ct.ThrowIfCancellationRequested();
                    lock (_lock)
                    {
                        if (!IsCurrentResidency(residency)) throw;
                        // A joining caller can retry a retired build, but a
                        // dispatcher shutdown or unrelated failure is not a retry.
                        if (build.Generation == _songsGeneration &&
                            !build.Token.IsCancellationRequested) throw;
                    }
                }

                // Only a completed build can be replaced. Even an operation that
                // ignores cancellation cannot overlap a newer full Songs walk.
            }
        }

        private static async Task<List<Track>> WaitForSongsBuildAsync(Task<List<Track>> task, CancellationToken ct)
        {
            if (!task.IsCompleted && ct.CanBeCanceled)
            {
                var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using (ct.Register(() => canceled.TrySetResult(true)))
                {
                    await Task.WhenAny(task, canceled.Task).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                }
            }
            return await task.ConfigureAwait(false);
        }

        private void CheckSongsBuild(int generation, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (_lock)
                if (_disposed || _indexSuspended || generation != _songsGeneration)
                    throw new OperationCanceledException("The Songs build was retired.", ct);
        }

        private sealed class SongsBuild : CatalogOperation
        {
            public SongsBuild(int generation, CancellationTokenSource owner) : base(owner) => Generation = generation;
            public int Generation { get; }
            public Task<List<Track>> Task { get; set; } = null!;
        }

        // A crawl and a Songs build have the same ownership race. Retire requests
        // cancellation, while Finish runs when the asynchronous operation actually drains.
        private class CatalogOperation
        {
            private readonly CancellationTokenSource _owner;
            private readonly object _lifetimeLock = new();
            private bool _retired, _canceling, _finished;

            public CatalogOperation(CancellationTokenSource owner)
            {
                _owner = owner;
                Token = owner.Token;
            }

            public CancellationToken Token { get; }

            // Do not run cancellation callbacks under MusicLibrary._lock, and do
            // not dispose the source while another thread is calling Cancel.
            public void Retire()
            {
                lock (_lifetimeLock)
                {
                    if (_retired || _finished) return;
                    _retired = _canceling = true;
                }

                try { CancellationCleanup.Cancel(_owner); }
                finally
                {
                    bool dispose;
                    lock (_lifetimeLock)
                    {
                        _canceling = false;
                        dispose = _finished;
                    }
                    if (dispose) _owner.Dispose();
                }
            }

            public void Finish()
            {
                bool dispose;
                lock (_lifetimeLock)
                {
                    _finished = true;
                    dispose = !_canceling;
                }
                if (dispose) _owner.Dispose();
            }
        }

        /// <summary>Shared final-order comparer - Title first (the displayed collation), Id and source tiebreaks, same discipline as SortForDisplay and the collation LocalFileSource/MediaBrowserSourceBase's own GetSongsAsync fast paths use (see ISongEnumerationSource's header on why the paths must agree).</summary>
        private static int CompareSongs(Track a, Track b)
        {
            int byTitle = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            if (byTitle != 0) return byTitle;
            int byId = string.CompareOrdinal(a.Id, b.Id);
            return byId != 0 ? byId : string.CompareOrdinal(a.SourceId, b.SourceId);
        }

        /// <param name="generation">
        /// Snapshotted from _songsGeneration at the moment this build started. Committing the
        /// result checks this against the CURRENT generation under lock - if InvalidateSongsCache
        /// ran while this build was in flight, the generation has moved on and this build's
        /// result is a stale answer to a question that's since changed; it's discarded rather
        /// than overwriting whatever a newer build (or a newer merge) already published. Without
        /// this check a superseded build finishing late would silently resurrect pre-invalidation
        /// data - the exact "stale cache outlives the state it was built from" bug this cache
        /// exists to avoid, not fix.
        /// </param>
        /// <param name="onProgress">
        /// Optional, throttled (~1s, same cadence and "have we published yet is a bool, not a
        /// sentinel" discipline as the album crawl's own PublishPageAsync - see that method's
        /// comment on why a sentinel int overflowed silently once already). Each publish hands
        /// back the accumulated-so-far songs ALREADY sorted into final order via CompareSongs, so
        /// the caller's reconciler only ever inserts new rows at their real final position.
        /// </param>
        private async Task<List<Track>> BuildSongsAsync(int generation, Action<IReadOnlyList<Track>>? onProgress, CancellationToken ct)
        {
            IReadOnlyList<Album> albums = Array.Empty<Album>();
            await RunOnUiAsync(() =>
            {
                CheckSongsBuild(generation, ct);
                albums = _albums.ToList();
            }).ConfigureAwait(false);

            var songs = new List<Track>();
            var progressStopwatch = onProgress != null ? System.Diagnostics.Stopwatch.StartNew() : null;
            bool everPublished = false;
            long lastPublishMs = 0;

            foreach (var album in albums)
            {
                CheckSongsBuild(generation, ct);
                try
                {
                    var resolved = await ResolveTracksAsync(album, ct).ConfigureAwait(false);
                    CheckSongsBuild(generation, ct);
                    foreach (var slot in resolved) songs.Add(slot.Primary);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // One unreachable/failing album must not blank the whole list - same
                    // per-album failure policy ArtistAlbumsViewModel.LoadTracksAsync documents
                    // for the identical shape of aggregation, one artist's worth instead of the
                    // whole library's.
                    System.Diagnostics.Debug.WriteLine($"[AllSongs] {album.Id} FAILED: {ex.Message}");
                }

                CheckSongsBuild(generation, ct);
                if (onProgress == null) continue;
                if (everPublished && progressStopwatch!.ElapsedMilliseconds - lastPublishMs < 1000) continue;
                everPublished = true;
                lastPublishMs = progressStopwatch!.ElapsedMilliseconds;

                // Sorted here too (not just at the end) - a mid-build publish must already be in
                // final order, or the caller's reconciler would insert rows in arrival order now
                // and have to re-shuffle them into title order once the build finishes.
                var snapshot = new List<Track>(songs);
                snapshot.Sort(CompareSongs);
                CheckSongsBuild(generation, ct);
                onProgress(snapshot);
            }

            CheckSongsBuild(generation, ct);
            songs.Sort(CompareSongs);

            lock (_lock)
            {
                CheckSongsBuild(generation, ct);
                _songsCache = songs;
            }
            return songs;
        }

        /// <summary>
        /// Drops the All Songs cache so the next GetSongsAsync call rebuilds from the current
        /// Albums list - called from ApplyMerged, the same chokepoint that keeps every other
        /// projection (Artists grouping, jump bar) from outliving the album data it was built
        /// from. Bumps _songsGeneration so an already-in-flight build finishing AFTER this call
        /// discards its result instead of overwriting fresher state (see BuildSongsAsync's
        /// generation parameter). Cancel obsolete work but retain its owner until the
        /// current operation drains, so repeated catalog publications cannot overlap walks.
        /// </summary>
        private void InvalidateSongsCache()
        {
            SongsBuild? retired;
            lock (_lock)
            {
                _songsCache = null;
                _songsGeneration++;
                retired = _songsBuild;
            }
            retired?.Retire();
        }

        // --- track search fan-out (Phase E1, design/ui-plan-search-e1.md) ---

        /// <summary>
        /// Starts a track search on enabled sources, optionally restricted to the sources
        /// still outstanding after a background interruption. Returns one handle per source,
        /// each carrying its own in-flight Task. Deliberately does NOT await them: the caller
        /// (SearchViewModel) owns the §3 timing policy - render when all have answered or 800ms
        /// elapses, whichever is first, then let stragglers append without re-ranking. A method
        /// that awaited everything here would make that policy unimplementable.
        ///
        /// Lives on MusicLibrary rather than in the page because enumerating sources and
        /// honouring IsEnabled is this aggregate's job - the locked "MusicLibrary sits above
        /// IMusicSource" decision. A disabled source contributes nothing, exactly as it
        /// contributes nothing to the merge.
        ///
        /// Failures are captured per source, never thrown: one dead NAS must not blank a
        /// search whose album/artist/playlist sections are local and perfectly good.
        /// </summary>
        public IReadOnlyList<SourceTrackSearch> BeginTrackSearch(string query, CancellationToken ct = default,
            ISet<string>? sourceIds = null)
        {
            ct.ThrowIfCancellationRequested();
            SourceEntry[] entries;
            lock (_lock)
            {
                if (_disposed || _indexSuspended) return Array.Empty<SourceTrackSearch>();
                entries = _entries.ToArray();
            }

            var handles = new List<SourceTrackSearch>(entries.Length);
            foreach (var entry in entries)
            {
                if (!entry.IsEnabled || (sourceIds != null && !sourceIds.Contains(entry.Status.SourceId))) continue;
                ct.ThrowIfCancellationRequested();
                handles.Add(new SourceTrackSearch(entry.Status.SourceId, entry.Status.DisplayName,
                    RunOneAsync(entry.Source, query, ct)));
            }
            return handles;

            static async Task<SourceTrackSearchOutcome> RunOneAsync(IMusicSource source, string q, CancellationToken token)
            {
                var started = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var tracks = await source.SearchTracksAsync(q, token).ConfigureAwait(false);
                    started.Stop();
                    // §3's measurement plan: the only latency numbers this project has are for
                    // 200-album crawl pages, which say nothing about a 25-row search. Logged on
                    // every query so the first real run against real servers answers "how often
                    // do we actually hit the 800ms ceiling" with data instead of a guess.
                    System.Diagnostics.Debug.WriteLine(
                        $"[E1 search] {source.SourceId} ok {started.ElapsedMilliseconds}ms {tracks?.Count ?? 0} tracks");
                    return new SourceTrackSearchOutcome(tracks ?? Array.Empty<Track>(), null, started.ElapsedMilliseconds);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw; // a superseded query, not a failure - must not surface as an error row
                }
                catch (Exception ex)
                {
                    started.Stop();
                    System.Diagnostics.Debug.WriteLine(
                        $"[E1 search] {source.SourceId} FAILED {started.ElapsedMilliseconds}ms {ex.Message}");
                    return new SourceTrackSearchOutcome(Array.Empty<Track>(), ex.Message, started.ElapsedMilliseconds);
                }
            }
        }

        // --- reachability (item 7, §4.6) ---

        /// <summary>
        /// AlbumMerger's rule-0 reachability gate, sourced from whichever registered sources
        /// opted into IVolumeAwareSource (today: only LocalFileSource). Every other source's
        /// albums are always "reachable" here by construction (the dictionary lookup misses,
        /// so this returns true) - a down SERVER is a source-level Offline state, already
        /// surfaced on its own filter chip via SourceStatus, NOT a per-album exclusion; only
        /// a local volume being physically missing needs to hide ONE candidate while the rest
        /// of that source's albums keep displaying normally.
        ///
        /// Runs on the UI thread (every BuildMerged caller is inside RunOnUiAsync) and must
        /// stay zero-I/O - IVolumeAwareSource.IsReachable's own contract guarantees that, this
        /// is just the fan-out to the right source.
        /// </summary>
        private bool IsAlbumReachable(Album album)
        {
            IVolumeAwareSource? source;
            lock (_lock) _volumeAwareSources.TryGetValue(album.SourceId, out source);
            return source?.IsReachable(album) ?? true;
        }

        // --- merge + reconcile ---

        /// <summary>
        /// Builds the desired merged, ordered album list from every source's current list.
        /// AlbumKey + AlbumMerger do the actual grouping/ranking (items 4-5); this method's
        /// job is just gathering candidates, handing them off, and sorting the result for
        /// display - not its callers, and not ApplyMerged, which only cares that it's handed
        /// a list with unique Ids in final display order.
        /// </summary>
        private List<Album> BuildMerged()
        {
            if (_indexSuspended)
            {
                _mergeProvenance = EmptyProvenance;
                return new List<Album>();
            }
            SourceEntry[] entries;
            bool mergeDuplicates = _mergeDuplicates;
            bool preferLocal = _copyPreference == MergedCopyPreference.PreferLocal;
            IReadOnlyList<string> priorityOrder;
            HashSet<string> localSourceIds;
            lock (_lock)
            {
                entries = _entries.ToArray();
                priorityOrder = _sourcePriorityOrder.Count > 0
                    ? _sourcePriorityOrder
                    : entries.Select(e => e.Source.SourceId).ToArray(); // default: registration order - see SourcePriorityOrder's doc comment
                localSourceIds = new HashSet<string>(entries.Where(e => e.Source is LocalFileSource).Select(e => e.Source.SourceId), StringComparer.Ordinal);
            }

            var allCandidates = new List<Album>();
            foreach (var entry in entries)
            {
                if (!entry.IsEnabled) continue; // SetSourceEnabledAsync - a disabled source contributes nothing to the merge
                allCandidates.AddRange(entry.Albums);
            }

            if (!mergeDuplicates)
            {
                // §3's "off" mode: every copy, unmerged. Exactly the concatenation this
                // method used to always do, before AlbumMerger existed - still correct, now
                // conditional rather than the only path. Item 13: still stamp each row's own
                // Sources = [itself] - a consumer checks Sources.Count > 1 for the affordance,
                // not "is this the merge-off view," so every displayed Album should carry a
                // consistent, always-populated Sources list either way.
                _mergeProvenance = EmptyProvenance;
                return SortForDisplay(allCandidates.Select(a => WithSources(a, new[] { a.SourceId })).ToList());
            }

            var results = AlbumMerger.MergeAlbums(allCandidates, priorityOrder, IsAlbumReachable, preferLocal,
                album => localSourceIds.Contains(album.SourceId));
            var provenance = new Dictionary<string, AlbumMergeResult>(results.Count, StringComparer.Ordinal);
            var merged = new List<Album>(results.Count);
            foreach (var result in results)
            {
                // Item 13 (PHILOSOPHY.md §4.7): "merged entities keep their provenance" - every
                // DISTINCT SourceId among this group's candidates (AlbumMerger pools same-
                // source duplicates into one group too - see its own header - so Distinct()
                // is load-bearing here, not defensive filler). The displayed row is a NEW
                // Album carrying Sources, not result.Primary itself unmodified - Album has no
                // mutable setters (init-only, by design), so WithSources below is a full copy.
                var sources = result.Candidates.Select(c => c.SourceId).Distinct().ToList();
                var displayed = WithSources(result.Primary, sources);
                merged.Add(displayed);
                provenance[displayed.Id] = result;
            }
            _mergeProvenance = provenance;
            return SortForDisplay(merged);
        }

        // Album has no mutable setters (init-only properties, by design - see the class's own
        // comments), so "the same album with a different Sources list" has to be a full field-
        // by-field copy rather than a mutation. Kept as one place so a future field added to
        // Album doesn't quietly stop round-tripping through here - see this method's callers.
        private static Album WithSources(Album album, IReadOnlyList<string> sources) => new Album
        {
            Id = album.Id,
            SourceId = album.SourceId,
            Title = album.Title,
            Artist = album.Artist,
            Year = album.Year,
            ArtUri = album.ArtUri,
            TrackCount = album.TrackCount,
            Format = album.Format,
            BitDepth = album.BitDepth,
            SampleRate = album.SampleRate,
            Bitrate = album.Bitrate,
            SizeBytes = album.SizeBytes,
            Path = album.Path,
            Sources = sources,
        };

        /// <summary>
        /// The ordering must be a TOTAL order, hence the Id tiebreak after artist and title.
        /// Without it, two albums comparing equal could swap places between crawls under an
        /// unstable sort, and ApplyMerged would faithfully translate that into Move
        /// operations - which on a gamepad grid means the user's focus jumps for no reason.
        /// "Focus is sacred" (P5) has teeth this far down the stack. Shared by both the
        /// merged-on and merged-off paths above so display order is consistent either way.
        /// </summary>
        private static List<Album> SortForDisplay(List<Album> albums)
        {
            albums.Sort(static (a, b) =>
            {
                int byArtist = string.Compare(a.Artist, b.Artist, StringComparison.CurrentCultureIgnoreCase);
                if (byArtist != 0) return byArtist;
                int byTitle = string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase);
                if (byTitle != 0) return byTitle;
                return string.CompareOrdinal(a.Id, b.Id); // total order - see summary
            });
            return albums;
        }

        /// <summary>
        /// Reconciles the bound collection toward `desired` with the minimum number of edits,
        /// instead of Clear()+AddRange.
        ///
        /// This is not premature optimization, it's the difference between the app feeling
        /// right and feeling broken: Clear() raises a Reset, which drops every container in
        /// the GridView, which **destroys gamepad focus**. A refresh completing in the
        /// background while the user is three rows down a large library would yank them back
        /// to the top - a swallowed-input-shaped bug on a device where that reads as broken
        /// hardware (P1/P5), and one that would never show up on a mouse-driven PC test
        /// because you'd just scroll back. It also delivers §5.5's "no layout shift when
        /// fresh data lands" for free, since unchanged rows are never touched at all.
        ///
        /// Complexity: O(n) in the common case (a refresh that changed nothing walks the
        /// positional fast path and does zero edits). The linear probe degrades toward O(n²)
        /// only in proportion to how much actually MOVED, which for an alphabetical crawl of
        /// a home server is a handful of insertions. A wholesale reorder - a future
        /// sort-order change (§9.6) - should reset the collection instead of reconciling;
        /// that's a different operation with different focus semantics anyway (the user asked
        /// for it, so moving focus is correct there).
        ///
        /// MUST run on the UI thread. Every caller is already inside RunOnUiAsync.
        /// </summary>
        private void ApplyMerged(List<Album> desired)
        {
            var desiredIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var album in desired) desiredIds.Add(album.Id);

            // 1. Drop what's gone (backwards, so indices stay valid as we remove).
            for (int i = _albums.Count - 1; i >= 0; i--)
            {
                if (!desiredIds.Contains(_albums[i].Id)) _albums.RemoveAt(i);
            }

            // Membership of what survived step 1, kept current as rows are inserted below.
            // Without this, step 2's linear probe ran to the end of the collection to
            // conclude "absent" for every genuinely NEW album - and during an incremental
            // crawl that is every album on the page just published, i.e. a full scan a
            // couple of hundred times per publish. Cheap to maintain, and it keeps the
            // probe reserved for actual reorders. Same fix as LibraryViewModel.
            var presentIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var album in _albums) presentIds.Add(album.Id);

            // 2. Walk the target order, fixing position and content as we go.
            for (int i = 0; i < desired.Count; i++)
            {
                var want = desired[i];

                if (i < _albums.Count && string.Equals(_albums[i].Id, want.Id, StringComparison.Ordinal))
                {
                    if (!SameContent(_albums[i], want)) _albums[i] = want; // metadata changed server-side
                    continue;
                }

                if (!presentIds.Contains(want.Id))
                {
                    _albums.Insert(i, want);
                    presentIds.Add(want.Id);
                    continue;
                }

                int found = IndexOfId(want.Id, i);
                if (found < 0)
                {
                    _albums.Insert(i, want);
                    presentIds.Add(want.Id);
                }
                else
                {
                    _albums.Move(found, i);
                    if (!SameContent(_albums[i], want)) _albums[i] = want;
                }
            }

            // 3. Defensive tail trim. Step 1 should have made this unreachable; it survives
            //    a duplicate Id sneaking into the bound collection, which would otherwise
            //    leave a phantom row that no longer corresponds to anything.
            while (_albums.Count > desired.Count) _albums.RemoveAt(_albums.Count - 1);

            // R2 (All Songs) - the album data this method just reconciled is exactly what
            // BuildSongsAsync walks, so every call here (a crawl publish, a merge-toggle flip, a
            // source add/remove) can invalidate a now-stale song list. Cheap: this only drops a
            // cached pointer, it does not itself re-walk anything - see InvalidateSongsCache.
            InvalidateSongsCache();
        }

        private int IndexOfId(string id, int startAt)
        {
            for (int i = startAt; i < _albums.Count; i++)
            {
                if (string.Equals(_albums[i].Id, id, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        /// <summary>
        /// Value comparison over everything the grid actually renders. Album is a reference
        /// type with init-only members and no equality override, so without this every
        /// reconcile would replace every row with a freshly-parsed-but-identical instance -
        /// re-templating the whole grid and defeating the point of reconciling at all.
        ///
        /// Sources (item 13) is included deliberately, not an oversight - it's exactly as
        /// grid-visible as TrackCount (§4.7's "3 sources" affordance), and skipping it here
        /// would mean a source disconnecting or reconnecting mid-session changes WHICH
        /// candidates back a row without ever refreshing that row's displayed chip, since
        /// nothing else in this comparison would catch it (Id/Title/etc. can all stay
        /// identical while Sources shrinks from 2 to 1). SequenceEqual is correct, not
        /// order-sensitive-by-accident, because WithSources always builds Sources from the
        /// same Distinct() over Candidates in the same iteration order for a given merge.
        /// </summary>
        private static bool SameContent(Album a, Album b)
            => string.Equals(a.Id, b.Id, StringComparison.Ordinal)
            && string.Equals(a.SourceId, b.SourceId, StringComparison.Ordinal)
            && string.Equals(a.Title, b.Title, StringComparison.Ordinal)
            && string.Equals(a.Artist, b.Artist, StringComparison.Ordinal)
            && a.Year == b.Year
            && a.TrackCount == b.TrackCount
            && string.Equals(a.ArtUri?.ToString(), b.ArtUri?.ToString(), StringComparison.Ordinal)
            && a.Sources.SequenceEqual(b.Sources, StringComparer.Ordinal);

        // --- state machine ---

        /// <summary>
        /// Aggregates the per-source states into the one the shell binds to.
        ///
        /// ⚠ "Empty" keys off **whether anything has ever been indexed**, NOT off
        /// Albums.Count. Those come apart in a case that's easy to get wrong and hard to
        /// notice: a source that crawled successfully and legitimately has zero albums (a
        /// brand-new Jellyfin library, a USB stick with nothing picked yet). Keying on the
        /// count would report Empty there - i.e. park a spinner over a library that is
        /// fully, correctly loaded and simply has nothing in it, forever. Empty means "no
        /// answer yet"; it does not mean "the answer was none".
        ///
        /// Rules, in order:
        ///  - Nothing indexed yet AND a crawl running -> Empty. The first-ever crawl, and
        ///    the ONLY state that earns a spinner (§5.5): a thin progress line over a blank
        ///    grid would just be a worse spinner.
        ///  - Any source crawling -> Refreshing. Stale-while-revalidate over real data.
        ///  - EVERY source's last attempt failed -> Offline. Deliberately "every", not
        ///    "any": with three servers configured and one down, the library as a whole is
        ///    not offline, and saying so would be crying wolf. The one that IS down still
        ///    carries its own Offline marker on its own chip, which is exactly where §5.5
        ///    puts that information.
        ///  - Nothing indexed and nothing running -> Empty. Covers "no sources configured
        ///    at all", which Phase 7 renders as an add-a-server prompt rather than a spinner.
        ///  - Otherwise -> Ready.
        ///
        /// Disabled sources (2026-08-08) are excluded from every rule above, not just given
        /// their own bucket - a Disabled source is neither "crawling" nor "offline" nor
        /// "indexed", and counting it toward any of those would misreport the aggregate (most
        /// visibly: every OTHER source Ready but one disabled source would otherwise never
        /// let allOffline go true even in the all-genuinely-offline case, since Disabled !=
        /// Offline). The degenerate case - every configured source disabled - correctly falls
        /// through to Empty, same as zero sources configured; BuildMerged already reports an
        /// empty Albums list in that state, so State and Albums agree.
        ///
        /// MUST be called on the UI thread (it reads SourceStatus). Every caller is inside
        /// RunOnUiAsync.
        /// </summary>
        private LibraryRefreshState ComputeAggregateState()
        {
            bool anyRefreshing = false;
            bool allOffline = true;
            bool nothingIndexedYet = true;
            int enabledCount = 0;

            foreach (var status in _sources)
            {
                if (status.State == LibraryRefreshState.Disabled) continue;
                enabledCount++;
                if (status.State == LibraryRefreshState.Refreshing) anyRefreshing = true;
                if (status.State != LibraryRefreshState.Offline) allOffline = false;
                if (status.LastSuccessfulCrawlUtc.HasValue) nothingIndexedYet = false;
            }
            allOffline = allOffline && enabledCount > 0;

            // The _albums.Count check narrows Empty (never widens it), so the header rule -
            // "Empty keys off whether anything has EVER been indexed, not off the count" -
            // still holds where it matters (a successfully-crawled zero-album library is
            // Ready, unchanged). What it fixes is incremental publishing's new case: a
            // first-ever crawl now lands albums pages at a time BEFORE LastSuccessfulCrawlUtc
            // is stamped, and parking the Empty-state spinner overlay on top of a visibly
            // filling grid would hide exactly the progress the incremental path exists to
            // show. UI-thread only, like everything else here, so reading _albums is safe.
            if (nothingIndexedYet && anyRefreshing)
                return _albums.Count == 0 ? LibraryRefreshState.Empty : LibraryRefreshState.Refreshing;
            if (anyRefreshing) return LibraryRefreshState.Refreshing;
            if (allOffline) return LibraryRefreshState.Offline;
            if (nothingIndexedYet) return LibraryRefreshState.Empty;
            return LibraryRefreshState.Ready;
        }

        /// <summary>
        /// The one place State and RefreshProgressText are recomputed together - every
        /// status-touching RunOnUiAsync block ends with this instead of setting State
        /// directly, so the progress line can never go stale relative to the state machine.
        /// MUST be called on the UI thread (same contract as ComputeAggregateState).
        /// </summary>
        private void UpdateDerivedState()
        {
            State = ComputeAggregateState();
            RefreshProgressText = ComputeRefreshProgressText();

            int enabled = 0;
            foreach (var status in _sources)
            {
                if (status.State != LibraryRefreshState.Disabled) enabled++;
            }
            EnabledSourceCount = enabled;
        }

        private string ComputeRefreshProgressText()
        {
            int crawling = 0;
            int totalCrawled = 0;
            SourceStatus? single = null;
            foreach (var status in _sources)
            {
                if (!status.CrawlProgressCount.HasValue) continue;
                crawling++;
                totalCrawled += status.CrawlProgressCount.Value;
                single = status;
            }

            if (crawling == 0) return string.Empty;
            if (crawling == 1)
            {
                // First-ever crawl reads as "adding" (the add-source flow's own wording),
                // a re-crawl of a known source as "updating" - same number either way.
                return single!.LastSuccessfulCrawlUtc == null
                    ? $"Adding {single.DisplayName} — {totalCrawled:N0} albums so far…"
                    : $"Updating {single.DisplayName} — {totalCrawled:N0} albums…";
            }
            return $"Updating {crawling} sources — {totalCrawled:N0} albums…";
        }

        // --- threading helper ---

        /// <summary>
        /// The single chokepoint for touching bound state. Fast-paths when already on the UI
        /// thread so a UI-thread caller doesn't pay a dispatcher round-trip (and, more
        /// importantly, doesn't reorder its own writes behind a queued callback).
        /// </summary>
        private Task RunOnUiAsync(Action action)
            => _ui.HasAccess ? RunInline(action) : _ui.RunAsync(action);

        private static Task RunInline(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        // Detach under _lock to close publication immediately. Source callbacks may
        // re-enter the registry from another thread, so run them only after unlocking.
        private List<CatalogOperation> DetachCrawlsLocked()
        {
            var retired = new List<CatalogOperation>();
            foreach (var entry in _entries)
            {
                var crawl = entry.DetachCrawl();
                if (crawl != null) retired.Add(crawl);
            }
            return retired;
        }

        public void Dispose()
        {
            List<CatalogOperation> crawls;
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                crawls = DetachCrawlsLocked();
            }
            foreach (var crawl in crawls) crawl.Retire();
            CancellationCleanup.CancelAndDispose(_residencyCancellation);
            // A canceled in-flight loader still owns a final Release; keep the
            // managed gate alive until those tasks and this library are collectible.
        }

        private sealed class SourceEntry
        {
            public SourceEntry(IMusicSource source, SourceStatus status)
            {
                Source = source;
                Status = status;
            }

            public IMusicSource Source { get; }
            public SourceStatus Status { get; }

            /// <summary>
            /// SetSourceEnabledAsync's backing flag - true unless the user has explicitly
            /// disabled this source in Settings. WRITES happen under MusicLibrary._lock (same
            /// discipline as Crawl below), but unlike Crawl, READS do NOT all stay under the
            /// lock - BuildMerged/RefreshAllAsync/RefreshStaleAsync all take a snapshot array
            /// under the lock and then read entry.IsEnabled per-entry AFTER releasing it,
            /// exactly the same shape Albums (below) already has and is volatile for. Same
            /// fix, same reason: without volatile, a write from one thread has no guaranteed
            /// visibility to a later unlocked read on another.
            /// </summary>
            public volatile bool IsEnabled = true;

            /// <summary>This source's contribution to the merged view. Never cleared by a failed crawl - see the class's failure policy.</summary>
            public volatile IReadOnlyList<Album> Albums = Array.Empty<Album>();

            /// <summary>In-flight crawl, if any. Only touched under MusicLibrary._lock.</summary>
            public CatalogOperation? Crawl;

            public CatalogOperation? DetachCrawl()
            {
                var crawl = Crawl;
                Crawl = null;
                return crawl;
            }
        }
    }
}
