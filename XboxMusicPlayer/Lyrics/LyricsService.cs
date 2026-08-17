using System;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.Core.Sources;
using Lanternfish.Playback;
using Lanternfish.Player.Logic.Lyrics;

namespace Lanternfish.Lyrics
{
    internal enum LyricsLoadState
    {
        Idle,
        WaitingForStablePlayback,
        Loading,
        Available,
        NotFound,
        PausedForResources,
    }

    internal sealed class LyricsSnapshot
    {
        public LyricsSnapshot(string? trackId, LyricsLoadState state, LyricDocument? document)
        {
            TrackId = trackId;
            State = state;
            Document = document;
        }

        public string? TrackId { get; }
        public LyricsLoadState State { get; }
        public LyricDocument? Document { get; }
    }

    /// <summary>
    /// App-owned latest-request-wins lyric scheduler. It waits five seconds for playback to
    /// settle, checks memory/disk before network, and cancels on track/queue/background
    /// changes. The P4 playback-resource audit found no independent warm-next seam beneath
    /// MediaPlaybackList, so prefetch is deliberately current-track-only until measurement
    /// can prove next-two safe without contending with audio preparation.
    /// </summary>
    internal sealed class LyricsService : IDisposable
    {
        private static readonly TimeSpan StablePlaybackDelay = TimeSpan.FromSeconds(5);

        private readonly PlaybackEngine _engine;
        private readonly MusicLibrary _library;
        private readonly LyricsCache _cache;
        private readonly LrcLibLyricsProvider _externalProvider;
        private readonly LatestLyricRequestGate _requestGate = new();
        private readonly object _stateLock = new();
        private CancellationTokenSource? _requestCancellation;
        private bool _isForeground = true;
        private bool _disposed;
        private volatile LyricsSnapshot _current = new(null, LyricsLoadState.Idle, null);

        // R5's per-track "already tried the external fallback" guard - see
        // NotifyLyricsSurfaceVisible. Reset alongside every other per-track request state in
        // ScheduleCurrent, so a track change (not merely toggling the overlay) is what allows a
        // second attempt.
        private string? _externalAttemptTrackId;

        public LyricsService(
            PlaybackEngine engine,
            MusicLibrary library,
            LyricsCache cache,
            LrcLibLyricsProvider externalProvider)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _library = library ?? throw new ArgumentNullException(nameof(library));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
            _externalProvider = externalProvider ?? throw new ArgumentNullException(nameof(externalProvider));
            _engine.CurrentTrackChanged += OnPlaybackSelectionChanged;
            _engine.QueueChanged += OnPlaybackSelectionChanged;
            ScheduleCurrent(preserveAvailable: false);
        }

        public LyricsSnapshot Current => _current;
        public event EventHandler? Changed;

        /// <summary>Raised only after a successful EXTERNAL (LRCLIB) fetch - the surprising case worth a toast, never a routine source-native hit.</summary>
        public event EventHandler? ExternalLyricsFetched;

        public void EnterBackground()
        {
            lock (_stateLock)
            {
                _isForeground = false;
                CancelLocked();
            }
            _cache.TrimMemory();
        }

        public void LeaveBackground()
        {
            lock (_stateLock) _isForeground = true;
            ScheduleCurrent(preserveAvailable: true);
        }

        public void TrimMemoryAndCancel()
        {
            lock (_stateLock) CancelLocked();
            _cache.TrimMemory();
            var current = _current;
            if (current.State == LyricsLoadState.WaitingForStablePlayback ||
                current.State == LyricsLoadState.Loading)
            {
                Publish(new LyricsSnapshot(current.TrackId, LyricsLoadState.PausedForResources, null));
            }
        }

        public async Task ClearCacheAsync(CancellationToken ct = default)
        {
            lock (_stateLock) CancelLocked();
            await _cache.ClearAsync(ct).ConfigureAwait(false);
        }

        private void OnPlaybackSelectionChanged(object sender, EventArgs e)
            => ScheduleCurrent(preserveAvailable: false);

        /// <summary>
        /// R5's trigger site (glm-work.md §4.1): the LRCLIB fallback attempt is gated on the
        /// lyrics overlay actually becoming visible for the CURRENT track, never on the existing
        /// 5-second/every-track schedule that source-native lookups use. Call this exactly where
        /// <c>PlayerSurfaceState.LyricsVisible</c> flips false→true (<c>PlayerViewModel.Dispatch</c>).
        ///
        /// A no-op unless every one of these holds: the source-native lookup already finished
        /// AND came back negative (<see cref="LyricsLoadState.NotFound"/> - if it's still loading
        /// or already found something, there's nothing to fall back from); the currently playing
        /// track still matches what's published; this exact track hasn't already been attempted
        /// this session; and the Settings toggle is on. <see cref="LrcLibLyricsProvider"/> itself
        /// owns the network-reachability and rate/error handling, so a genuine miss (offline,
        /// LRCLIB down, no match) degrades silently - no toast, no error text, see
        /// <see cref="LoadExternalFallbackAsync"/>.
        /// </summary>
        public void NotifyLyricsSurfaceVisible()
        {
            if (!ExternalLyricsSettings.Enabled) return;

            Track? track;
            CancellationToken token;
            long generation;
            lock (_stateLock)
            {
                if (_disposed || !_isForeground) return;
                if (_current.State != LyricsLoadState.NotFound) return;
                track = _engine.CurrentTrack;
                if (track == null || !string.Equals(track.Id, _current.TrackId, StringComparison.Ordinal)) return;
                if (string.Equals(_externalAttemptTrackId, track.Id, StringComparison.Ordinal)) return;
                if (_requestCancellation == null) return;

                _externalAttemptTrackId = track.Id;
                token = _requestCancellation.Token;

                // Reuses the same generation gate the source-native lookup already runs on -
                // a track/queue change still invalidates this attempt via CancelLocked, exactly
                // like it would for a still-in-flight source lookup.
                generation = _requestGate.Begin();
            }

            PublishIfCurrent(generation, new LyricsSnapshot(track.Id, LyricsLoadState.Loading, null));
            _ = LoadExternalFallbackAsync(track, generation, token);
        }

        private async Task LoadExternalFallbackAsync(Track scheduledTrack, long generation, CancellationToken ct)
        {
            try
            {
                var cached = await _cache.TryGetAsync(
                    scheduledTrack,
                    _externalProvider.LyricsProviderId,
                    _externalProvider.LyricsProviderVersion,
                    ct).ConfigureAwait(false);
                if (cached.IsHit)
                {
                    PublishIfCurrent(
                        generation,
                        new LyricsSnapshot(
                            scheduledTrack.Id,
                            cached.IsNegative ? LyricsLoadState.NotFound : LyricsLoadState.Available,
                            cached.Document));
                    // Deliberately no toast here: a cache hit isn't a fresh network fetch, and
                    // firing it every time the overlay reopens for the same track would turn a
                    // "surprising, worth telling you" event into routine noise.
                    return;
                }

                var document = await _externalProvider.GetLyricsAsync(scheduledTrack, ct).ConfigureAwait(false);
                if (document == null || document.Lines.Count == 0)
                {
                    await _cache.PutNegativeAsync(
                        scheduledTrack,
                        _externalProvider.LyricsProviderId,
                        _externalProvider.LyricsProviderVersion,
                        ct).ConfigureAwait(false);
                    PublishIfCurrent(
                        generation,
                        new LyricsSnapshot(scheduledTrack.Id, LyricsLoadState.NotFound, null));
                    return;
                }

                await _cache.PutPositiveAsync(
                    scheduledTrack,
                    _externalProvider.LyricsProviderId,
                    _externalProvider.LyricsProviderVersion,
                    document,
                    ct).ConfigureAwait(false);
                PublishIfCurrent(
                    generation,
                    new LyricsSnapshot(scheduledTrack.Id, LyricsLoadState.Available, document));
                RaiseExternalLyricsFetched();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Latest request wins; cancellation is an expected state transition.
            }
            catch
            {
                // Provider/cache failures are lyric misses, never playback failures - same
                // contract as the source-native path in LoadCurrentAsync.
                PublishIfCurrent(
                    generation,
                    new LyricsSnapshot(scheduledTrack.Id, LyricsLoadState.NotFound, null));
            }
        }

        private void RaiseExternalLyricsFetched() => ExternalLyricsFetched?.Invoke(this, EventArgs.Empty);

        private void ScheduleCurrent(bool preserveAvailable)
        {
            Track? track;
            CancellationToken token;
            long generation;
            lock (_stateLock)
            {
                if (_disposed || !_isForeground) return;
                CancelLocked();
                _externalAttemptTrackId = null;
                track = _engine.CurrentTrack;
                if (track == null)
                {
                    Publish(new LyricsSnapshot(null, LyricsLoadState.Idle, null));
                    return;
                }

                _requestCancellation = new CancellationTokenSource();
                token = _requestCancellation.Token;
                generation = _requestGate.Begin();
            }

            if (!preserveAvailable ||
                _current.State != LyricsLoadState.Available ||
                !string.Equals(_current.TrackId, track.Id, StringComparison.Ordinal))
            {
                PublishIfCurrent(
                    generation,
                    new LyricsSnapshot(track.Id, LyricsLoadState.WaitingForStablePlayback, null));
            }

            _ = LoadCurrentAsync(track, generation, token);
        }

        private async Task LoadCurrentAsync(Track scheduledTrack, long generation, CancellationToken ct)
        {
            try
            {
                await Task.Delay(StablePlaybackDelay, ct).ConfigureAwait(false);

                // Route through the pure policy even while lookahead is disabled so enabling
                // it later is one measured policy change, not a second scheduler.
                var plan = LyricRequestPolicy.BuildPrefetchPlan(
                    _engine.Queue,
                    _engine.CurrentIndex,
                    allowNextTracks: false);
                if (plan.Count == 0 || !SameTrack(plan[0], scheduledTrack)) return;
                PublishIfCurrent(
                    generation,
                    new LyricsSnapshot(scheduledTrack.Id, LyricsLoadState.Loading, null));

                var source = _library.TryGetSource(scheduledTrack.SourceId) as ILyricsSource;
                if (source == null)
                {
                    PublishIfCurrent(
                        generation,
                        new LyricsSnapshot(scheduledTrack.Id, LyricsLoadState.NotFound, null));
                    return;
                }

                var cached = await _cache.TryGetAsync(
                    scheduledTrack,
                    source.LyricsProviderId,
                    source.LyricsProviderVersion,
                    ct).ConfigureAwait(false);
                if (cached.IsHit)
                {
                    PublishIfCurrent(
                        generation,
                        new LyricsSnapshot(
                            scheduledTrack.Id,
                            cached.IsNegative ? LyricsLoadState.NotFound : LyricsLoadState.Available,
                            cached.Document));
                    return;
                }

                var document = await source.GetLyricsAsync(scheduledTrack, ct).ConfigureAwait(false);
                if (document == null || document.Lines.Count == 0)
                {
                    await _cache.PutNegativeAsync(
                        scheduledTrack,
                        source.LyricsProviderId,
                        source.LyricsProviderVersion,
                        ct).ConfigureAwait(false);
                    PublishIfCurrent(
                        generation,
                        new LyricsSnapshot(scheduledTrack.Id, LyricsLoadState.NotFound, null));
                    return;
                }

                await _cache.PutPositiveAsync(
                    scheduledTrack,
                    source.LyricsProviderId,
                    source.LyricsProviderVersion,
                    document,
                    ct).ConfigureAwait(false);
                PublishIfCurrent(
                    generation,
                    new LyricsSnapshot(scheduledTrack.Id, LyricsLoadState.Available, document));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Latest request wins; cancellation is an expected state transition.
            }
            catch
            {
                // Provider/cache failures are lyric misses, never playback failures.
                PublishIfCurrent(
                    generation,
                    new LyricsSnapshot(scheduledTrack.Id, LyricsLoadState.NotFound, null));
            }
        }

        private void PublishIfCurrent(long generation, LyricsSnapshot snapshot)
        {
            if (!_requestGate.IsCurrent(generation)) return;
            lock (_stateLock)
            {
                if (_disposed || !_isForeground || !_requestGate.IsCurrent(generation)) return;
                _current = snapshot;
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void Publish(LyricsSnapshot snapshot)
        {
            lock (_stateLock)
            {
                if (_disposed) return;
                _current = snapshot;
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void CancelLocked()
        {
            _requestGate.Invalidate();
            var cancellation = _requestCancellation;
            _requestCancellation = null;
            if (cancellation == null) return;
            cancellation.Cancel();
            cancellation.Dispose();
        }

        private static bool SameTrack(Track left, Track right)
            => string.Equals(left.SourceId, right.SourceId, StringComparison.Ordinal) &&
               string.Equals(left.Id, right.Id, StringComparison.Ordinal);

        public void Dispose()
        {
            lock (_stateLock)
            {
                if (_disposed) return;
                _disposed = true;
                CancelLocked();
            }
            _engine.CurrentTrackChanged -= OnPlaybackSelectionChanged;
            _engine.QueueChanged -= OnPlaybackSelectionChanged;
            _cache.TrimMemory();
        }
    }
}
