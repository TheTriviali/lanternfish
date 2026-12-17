using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.AccessCache;
using Windows.Storage.Streams;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.Core.Sources;
using Lanternfish.Personal;

namespace Lanternfish.Playback
{
    /// <summary>Raised when a queue entry could not be played (build-time or mid-playback, all candidates exhausted) - Phase B's (HANDOFF.md) new error seam, consumed from Phase D by NowPlayingPage.</summary>
    public sealed class PlaybackErrorEventArgs : EventArgs
    {
        public Track? Track { get; init; }
        public IReadOnlyList<TrackFailoverFailure> Failures { get; init; } = Array.Empty<TrackFailoverFailure>();

        /// <summary>
        /// What MediaPlayer said, when this came from MediaFailed rather than from build-time
        /// resolution. Null for the resolution path.
        ///
        /// ⚠ Added 2026-08-09 because OnMediaFailed took a MediaPlayerFailedEventArgs and used
        /// NONE of it. The one place in the app that knows WHY a stream refused to open was
        /// discarding the HRESULT and the platform's own message, so "server tracks queue but
        /// never play" was undiagnosable from the app - the exact situation Noah hit. The
        /// distinction matters: MediaPlayerError.Unknown with 0x80072EE7 is a name that would not
        /// resolve, 0xC00D36C4 is a container/codec the console cannot decode (relevant here,
        /// since v1 always streams static=true and never transcodes), and an auth rejection looks
        /// different again.
        /// </summary>
        public string? MediaFailure { get; init; }
    }

    /// <summary>
    /// Phase D (COMBINED-PLAN.md: "expose visible shuffle and repeat controls in Now Playing
    /// as part of the playlist listening flow"). Three states rather than a bool pair,
    /// because Off/All/One is what the single Repeat affordance cycles through and modelling
    /// it as two independent bools would admit a meaningless fourth combination.
    /// </summary>
    public enum RepeatMode
    {
        /// <summary>Stop at the end of the queue.</summary>
        Off,

        /// <summary>Wrap to the start of the queue.</summary>
        All,

        /// <summary>Loop the current track forever.</summary>
        One,
    }

    /// <summary>
    /// Wraps MediaPlayer + MediaPlaybackList in the single-process background-audio model.
    /// This requires the backgroundMediaPlayback capability in Package.appxmanifest (see
    /// manifest/Package.appxmanifest.snippet.xml) and, per Microsoft's UWP background-audio
    /// docs, App.xaml.cs needs to subscribe to EnteredBackground/LeavingBackground so the
    /// app doesn't get suspended while the player is meant to keep running:
    ///
    ///   public App() {
    ///       this.InitializeComponent();
    ///       this.EnteredBackground += App_EnteredBackground;
    ///       this.LeavingBackground += App_LeavingBackground;
    ///   }
    ///
    /// SystemMediaTransportControls (SMTC) integration - the thing that makes hardware
    /// buttons, the Xbox Guide, and Bluetooth controls work - happens automatically once
    /// you set DisplayProperties on each MediaPlaybackItem; you don't have to hand-wire
    /// SMTC callbacks in the modern single-process model.
    /// </summary>
    public sealed class PlaybackEngine : IDisposable
    {
        private readonly MediaPlayer _player = new();
        private readonly MediaPlaybackList _playbackList = new();
        private readonly ConcurrentDictionary<string, IMusicSource> _sourcesById;

        // Phase 7b - kept in lockstep with _playbackList.Items (same successful-resolve
        // filter, same order, see SetQueueAsync) so CurrentTrack can recover the actual Track
        // (SourceId/Id/ArtUri) behind whichever MediaPlaybackItem is currently playing.
        // MediaPlaybackItem/its DisplayProperties carry title/artist/album for SMTC, but not
        // enough identity for ArtCache.GetAsync's stable (sourceId, itemId) key - this is the
        // only real bridge back to that from NowPlayingPage.
        private List<Track> _queueTracks = new();

        // Queue edits originate on the UI thread, but source resolution yields and
        // MediaBinder callbacks run independently. A new queue retires both kinds of
        // outstanding work. Backgrounding alone must never retire playback.
        private int _queueGeneration;
        private bool IsCurrentQueue(int generation) => generation == Volatile.Read(ref _queueGeneration);

        // Phase B (HANDOFF.md) - kept in lockstep with _queueTracks/_playbackList.Items the
        // same way those two are kept in lockstep with each other. Every external reader
        // (Queue, CurrentTrack, the queue panel, ArtCache lookups) only ever needs the
        // winning Track, so this parallel list is private and exists purely to give
        // OnMediaFailed something to fail over into once the winning candidate stops
        // working mid-playback.
        private List<IReadOnlyList<Track>> _queueCandidates = new();

        /// <summary>The real Track behind whatever's currently playing - null before anything's queued. Raises CurrentTrackChanged, not PropertyChanged (this class isn't INotifyPropertyChanged elsewhere either).</summary>
        public Track? CurrentTrack { get; private set; }
        public event EventHandler? CurrentTrackChanged;

        /// <summary>The live queue, in play order - read-only view of _queueTracks for the Now Playing queue panel (2026-08-05). Same identity/order guarantee the field header above already documents.</summary>
        public IReadOnlyList<Track> Queue => _queueTracks;

        /// <summary>Use the native list's current index; no scan on transport polling.</summary>
        public int CurrentIndex
        {
            get
            {
                if (_playbackList.CurrentItem == null) return -1;
                uint index = _playbackList.CurrentItemIndex;
                return index < (uint)_playbackList.Items.Count ? (int)index : -1;
            }
        }

        /// <summary>Fired after RemoveAt/Move/SetQueueAsync change the queue's contents or order - the queue panel's own resync signal, separate from CurrentTrackChanged (which fires for a track advance that doesn't change the queue's shape at all).</summary>
        public event EventHandler? QueueChanged;

        /// <summary>
        /// Phase B (HANDOFF.md) - fired when a queue entry could not be played at all
        /// (every candidate failed, whether at build time or after MediaFailed fired mid-
        /// playback). HANDOFF/COMBINED-PLAN both flag "no central retry/error path" as the gap
        /// this closes.
        ///
        /// ⚠ This comment used to end "no page subscribes yet, that's a later phase's UI work."
        /// That went stale at Phase D and misled a diagnosis on 2026-08-09: NowPlayingPage has
        /// subscribed since then (OnPlaybackError), so a failure IS on screen. What was actually
        /// missing was the CAUSE - see PlaybackErrorEventArgs.MediaFailure.
        /// </summary>
        public event EventHandler<PlaybackErrorEventArgs>? PlaybackError;

        public PlaybackEngine(IEnumerable<IMusicSource> sources)
        {
            _sourcesById = new ConcurrentDictionary<string, IMusicSource>(StringComparer.Ordinal);
            foreach (var s in sources) _sourcesById[s.SourceId] = s;

            _player.AutoPlay = true;
            _player.Source = _playbackList;
            _player.CommandManager.IsEnabled = true; // hands SMTC wiring to the platform
            _playbackList.CurrentItemChanged += OnCurrentItemChanged;

            // Phase B (HANDOFF.md) - closes "no app-owned MediaFailed subscription" (flagged
            // by name in HANDOFF/COMBINED-PLAN as the mid-playback half of track-level
            // failover that was missing). Without this, a stream that fails after playback
            // has already started had no recovery path at all.
            _player.MediaFailed += OnMediaFailed;
        }

        private void OnCurrentItemChanged(MediaPlaybackList sender, Windows.Media.Playback.CurrentMediaPlaybackItemChangedEventArgs args)
        {
            // Both are per-item state and MUST be dropped here: a stale _lastKnownDuration
            // would let a forward seek into a not-yet-measured track clamp against the
            // PREVIOUS track's length, and a stale _seekTarget would make the first seek
            // after an advance accumulate from the old track's playhead. See Seek.
            _lastKnownDuration = TimeSpan.Zero;
            _seekTargetAt = DateTimeOffset.MinValue;

            int index = args.NewItem != null ? _playbackList.Items.IndexOf(args.NewItem) : -1;
            CurrentTrack = index >= 0 && index < _queueTracks.Count ? _queueTracks[index] : null;
            CurrentTrackChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Registers (or replaces) a source so SetQueueAsync can resolve tracks that carry
        /// its SourceId. Sources were originally only settable via the constructor, which
        /// only works when every server is known at startup - not true once configuration
        /// is added at runtime (Phase 5/7), so this is the general form of the same thing.
        /// </summary>
        public void AddSource(IMusicSource source) => _sourcesById[source.SourceId] = source;

        /// <summary>
        /// Replaces the queue. Each entry is a TrackMergeResult (Phase B, HANDOFF.md) -
        /// Primary plus its ranked fallback candidates - not a flat Track, so a
        /// build-time resolution failure can fail over to the next candidate instead of
        /// just skipping the track outright.
        ///
        /// R7 (2026-08-16): every entry lands in <see cref="_playbackList"/> up front -
        /// nothing is capped and nothing is added later on a timer/scroll trigger. What used
        /// to make a long queue a multi-second freeze was resolving every entry's stream URI
        /// (a network round trip per remote track) SEQUENTIALLY before returning. Only the
        /// entry at startIndex is still resolved eagerly here, for two reasons: playback of
        /// THAT entry has to actually start the instant Play() is called (not wait on the
        /// platform's own look-ahead timing), and a queue whose every source is dead needs to
        /// report that immediately rather than starting a cascade of MediaFailed skips. Every
        /// other entry gets a Windows.Media.Core.MediaBinder-backed MediaSource instead - see
        /// BuildLazyItem - so the platform (not this method) decides when each one is
        /// actually worth resolving, via its own gapless look-ahead. This is what keeps
        /// Shuffle/Repeat/CurrentIndex/the queue panel all describing the REAL, full-length
        /// queue (see PlaybackEngine's class header and ROADMAP's "R7's invariants") instead
        /// of a partially-materialized window that would silently break all four.
        ///
        /// Returns how many entries made it into the queue (including not-yet-resolved lazy
        /// ones - resolution success for those is only known once the platform actually asks
        /// for them, so this is optimistic by construction) and the error for startIndex's
        /// entry specifically, if that one failed synchronously. A lazy entry's eventual
        /// failure surfaces later via OnMediaFailed / PlaybackError, not through this return
        /// value - callers that want to react to those need PlaybackError, not this tuple.
        /// </summary>
        public async Task<(int QueuedCount, string? FirstError)> SetQueueAsync(IReadOnlyList<TrackMergeResult> tracks, int startIndex = 0)
        {
            // Register the tap BEFORE any item lands in the list. AutoPlay=true means the
            // instant the first item is added below, MediaPlayer can start opening and
            // playing it - callers used to call EnableVisualizerTap() *after* Play(), which
            // raced that autoplay. An HTTP source's connect+buffer latency was large enough
            // to usually win the race, masking the bug; a local StorageFile-backed source
            // opens near-instantly and reliably lost it - observed live as local FLAC
            // playback with a permanently silent tap (NegotiationCount stuck at 0) while the
            // identical call sequence worked fine for Subsonic/Jellyfin/HTTP streams.
            // Registering here, before the list has any items, removes the race for every
            // caller instead of relying on each one getting call order right - see
            // CHANGELOG.md's Phase 6 entry for the local-file repro this fixes. Now installs the
            // whole chain (EQ + tap), not just the tap - see ApplyAudioEffects.
            ApplyAudioEffects();

            int generation = Interlocked.Increment(ref _queueGeneration);
            _playbackList.Items.Clear();
            _queueTracks = new List<Track>(tracks.Count); // fresh list - see field header on why it must stay in lockstep with Items
            _queueCandidates = new List<IReadOnlyList<Track>>(tracks.Count);

            if (tracks.Count == 0)
            {
                QueueChanged?.Invoke(this, EventArgs.Empty);
                return (0, null);
            }

            startIndex = Math.Max(0, Math.Min(startIndex, tracks.Count - 1));

            string? firstError = null;
            var startEntry = tracks[startIndex];
            var (startItem, startTrack, startError) = await TryBuildItemAsync(startEntry);
            if (!IsCurrentQueue(generation)) return (0, "The queue was replaced while loading.");
            int actualStartIndex = -1;

            for (int i = 0; i < tracks.Count; i++)
            {
                if (i == startIndex)
                {
                    if (startItem == null || startTrack == null)
                    {
                        firstError ??= startError;
                        continue; // this entry is simply absent from the built queue, same as any other failed entry below
                    }

                    _playbackList.Items.Add(startItem);
                    _queueTracks.Add(startTrack);
                    _queueCandidates.Add(startEntry.Candidates);
                    actualStartIndex = _playbackList.Items.Count - 1;
                    continue;
                }

                var entry = tracks[i];
                var lazyItem = BuildLazyItem(entry, generation);
                _playbackList.Items.Add(lazyItem);
                _queueTracks.Add(entry.Primary); // best-known guess until BuildLazyItem's Binding resolves the real winner - see its own comment
                _queueCandidates.Add(entry.Candidates);
            }

            if (actualStartIndex > 0)
            {
                _playbackList.MoveTo((uint)actualStartIndex);
            }

            QueueChanged?.Invoke(this, EventArgs.Empty);
            return (_playbackList.Items.Count, _playbackList.Items.Count == tracks.Count ? null : firstError);
        }

        /// <summary>
        /// R7: builds a MediaPlaybackItem whose real content is resolved lazily by the
        /// platform, via Windows.Media.Core.MediaBinder + MediaSource.CreateFromMediaBinder -
        /// available since Windows 10 1607, comfortably under this app's 10.0.17763 floor.
        /// The platform raises Binding only when it genuinely needs this item's content (its
        /// own gapless look-ahead), with a deferral so the handler can be the same async
        /// candidate-failover walk TryBuildItemAsync does eagerly for the start item.
        ///
        /// Display properties (title/artist/album/SMTC thumbnail) are set immediately from
        /// entry.Primary - that's static metadata the app already has, no network needed - so
        /// the queue panel and SMTC show real info for a not-yet-resolved row instead of a
        /// blank one.
        ///
        /// `item` is captured by the Binding closure below and assigned right after
        /// construction, before this method returns - the event can only fire once the
        /// platform actually needs the source, which is strictly later, so it's always
        /// non-null by the time the handler runs.
        ///
        /// ⚠ UNVERIFIED (see glm-work.md/ROADMAP's R7 open questions): whether MediaFailed
        /// actually fires for an item whose Binding handler completed its deferral without
        /// calling SetStorageFile/SetUri (the total-failure branch below), whether Binding
        /// fires early enough to preserve gapless, and whether the visualizer tap still
        /// negotiates against a binder-created source. None of these are testable without
        /// real hardware and real network sources - build-clean only until a hands-on pass.
        /// </summary>
        private MediaPlaybackItem BuildLazyItem(TrackMergeResult entry, int generation)
        {
            var binder = new MediaBinder();
            MediaPlaybackItem? item = null;

            binder.Binding += async (sender, args) =>
            {
                try
                {
                    var deferral = args.GetDeferral();
                    try
                    {
                        if (!IsCurrentQueue(generation)) return;
                        var (file, uri, resolvedTrack, _) = await TryResolveBindingTargetAsync(entry);
                        if (!IsCurrentQueue(generation)) return;

                        if (file != null && resolvedTrack != null) args.SetStorageFile(file);
                        else if (uri != null && resolvedTrack != null) args.SetUri(uri);
                        else resolvedTrack = null;

                        // A successful sole candidate is already in the parallel track list.
                        // Never cache a numeric slot across a queue edit or a WinRT call.
                        if (resolvedTrack != null && entry.Candidates.Count == 1 &&
                            ReferenceEquals(resolvedTrack, entry.Primary)) return;
                        if (!IsCurrentQueue(generation)) return;
                        int idx = item != null ? _playbackList.Items.IndexOf(item) : -1;
                        if (idx < 0 || !IsCurrentQueue(generation)) return;
                        if (resolvedTrack != null)
                        {
                            if (idx < _queueTracks.Count) _queueTracks[idx] = resolvedTrack;
                        }
                        else if (idx < _queueCandidates.Count)
                        {
                            // Every candidate already failed here, at bind time - clear this
                            // slot's remaining candidates so OnMediaFailed (if the platform
                            // raises it for a source that was never set) doesn't repeat the same
                            // network attempts; it falls straight to the "candidates exhausted"
                            // branch and skips the track instead.
                            _queueCandidates[idx] = Array.Empty<Track>();
                        }
                    }
                    finally { deferral.Complete(); }
                }
                catch (Exception ex)
                {
                    // Guard the entire async-void event, including deferral acquisition
                    // and completion if the platform retired the request meanwhile.
                    System.Diagnostics.Debug.WriteLine("[Media binding] " + ex.GetType().Name);
                }
            };

            var lazySource = MediaSource.CreateFromMediaBinder(binder);
            item = BuildPlaybackItem(lazySource, entry.Primary);
            return item;
        }

        /// <summary>
        /// Resolves one queue entry into a ready-to-queue MediaPlaybackItem, EAGERLY (i.e.
        /// this awaits the real stream-URI resolution before returning). Used only for
        /// SetQueueAsync's startIndex entry and for InsertTracksAsync's synchronous
        /// insertions - see TryResolveBindingTargetAsync/BuildLazyItem for the R7 lazy path
        /// everything else takes. Failure (every candidate exhausted) is returned, not
        /// thrown - see SetQueueAsync's own doc comment on why a bad entry degrades to "skip
        /// it." Returns the Track that actually won (may not be entry.Primary if it fell
        /// back) alongside the built item, so callers can keep _queueTracks accurate.
        /// </summary>
        private async Task<(MediaPlaybackItem? Item, Track? ResolvedTrack, string? Error)> TryBuildItemAsync(TrackMergeResult entry)
        {
            var (source, resolvedTrack, _, error) = await TryResolveMediaSourceAsync(entry);
            if (source == null || resolvedTrack == null) return (null, null, error);
            return (BuildPlaybackItem(source, resolvedTrack), resolvedTrack, null);
        }

        /// <summary>
        /// Walks entry.Candidates in rank order via TrackFailoverResolver until one resolves
        /// to a real MediaSource, or all are exhausted. Used by TryBuildItemAsync's eager
        /// path only - factored out of the old BuildItemForReferenceAsync for R7 so a
        /// MediaSource can be produced without also building a MediaPlaybackItem (the lazy
        /// path, TryResolveBindingTargetAsync, needs the same candidate walk but resolves to
        /// a StorageFile/Uri instead, since MediaBindingEventArgs has no way to accept a
        /// ready-made MediaSource - see that method's own header).
        /// </summary>
        private async Task<(MediaSource? Source, Track? ResolvedTrack, IReadOnlyList<TrackFailoverFailure> Failures, string? Error)> TryResolveMediaSourceAsync(TrackMergeResult entry)
        {
            var candidatesByReference = new Dictionary<(string, string), Track>();
            var candidateRefs = new List<Personal.TrackReference>(entry.Candidates.Count);
            foreach (var candidate in entry.Candidates)
            {
                var reference = new Personal.TrackReference { SourceId = candidate.SourceId, TrackId = candidate.Id };
                candidateRefs.Add(reference);
                candidatesByReference[(candidate.SourceId, candidate.Id)] = candidate;
            }

            var result = await TrackFailoverResolver.ResolveAsync(candidateRefs, reference => ResolveMediaSourceForReferenceAsync(reference, candidatesByReference));

            if (result.Succeeded && result.Value != null)
            {
                return (result.Value, candidatesByReference[(result.Resolved!.SourceId, result.Resolved.TrackId)], result.Failures, null);
            }

            // Every candidate failed - report the last one's message (matches the previous
            // single-candidate behavior's error shape); the full per-candidate breakdown is
            // available via result.Failures for a future UI that wants it (PlaybackError
            // carries the same shape for the mid-playback case, below).
            string? lastError = result.Failures.Count > 0 ? result.Failures[result.Failures.Count - 1].Error : $"No connected source for '{entry.Primary.SourceId}'.";
            return (null, null, result.Failures, lastError);
        }

        private async Task<MediaSource> ResolveMediaSourceForReferenceAsync(Personal.TrackReference reference, IReadOnlyDictionary<(string, string), Track> candidatesByReference)
        {
            var (streamUri, track) = await ResolveStreamUriForReferenceAsync(reference, candidatesByReference);
            return await CreateMediaSourceAsync(streamUri, track);
        }

        /// <summary>
        /// Mid-playback swap (OnMediaFailed's runtime failover) still needs a whole
        /// MediaPlaybackItem, not a lazy binder - the failed slot is live NOW, there is
        /// nothing to defer. Thin wrapper kept for that one caller.
        /// </summary>
        private async Task<MediaPlaybackItem> BuildItemForReferenceAsync(Personal.TrackReference reference, IReadOnlyDictionary<(string, string), Track> candidatesByReference)
        {
            var (streamUri, track) = await ResolveStreamUriForReferenceAsync(reference, candidatesByReference);
            var mediaSource = await CreateMediaSourceAsync(streamUri, track);
            return BuildPlaybackItem(mediaSource, track);
        }

        private async Task<(Uri StreamUri, Track Track)> ResolveStreamUriForReferenceAsync(Personal.TrackReference reference, IReadOnlyDictionary<(string, string), Track> candidatesByReference)
        {
            var track = candidatesByReference[(reference.SourceId, reference.TrackId)];
            return (await ResolveStreamUriAsync(track), track);
        }

        private Task<Uri> ResolveStreamUriAsync(Track track)
        {
            if (!_sourcesById.TryGetValue(track.SourceId, out var source))
            {
                // Orphaned candidate (source removed/disconnected, or never registered with
                // THIS PlaybackEngine) - throwing here is what lets TrackFailoverResolver
                // move on to the next candidate instead of aborting the whole entry.
                throw new InvalidOperationException($"No connected source for '{track.SourceId}'.");
            }

            return source.ResolveStreamUriAsync(track);
        }

        /// <summary>
        /// R7's lazy path resolves down to a StorageFile-or-Uri, not a MediaSource - unlike
        /// ResolveMediaSourceForReferenceAsync, because MediaBindingEventArgs has no
        /// SetMediaSource overload (checked against the real projected type; only
        /// SetStorageFile/SetStream/SetStreamReference/SetUri/SetAdaptiveMediaSource exist).
        /// The binder builds its own MediaSource internally from whichever Set* the handler
        /// calls, so BuildLazyItem's Binding handler needs the file-or-uri split
        /// CreateMediaSourceAsync already does, one level earlier than usual.
        /// </summary>
        private async Task<(Windows.Storage.StorageFile? File, Uri? Uri)> ResolveBindingTargetAsync(Track track)
        {
            var streamUri = await ResolveStreamUriAsync(track);
            if (LocalFileUri.TryGetRef(streamUri, out var fileRef))
            {
                var file = await fileRef.ResolveAsync();
                return (file, null);
            }

            return (null, streamUri);
        }

        /// <summary>Same candidate-walk as TryResolveMediaSourceAsync, but resolving to a StorageFile/Uri pair for BuildLazyItem's Binding handler instead of a MediaSource - see ResolveBindingTargetAsync's own header.</summary>
        private async Task<(Windows.Storage.StorageFile? File, Uri? Uri, Track? ResolvedTrack, string? Error)> TryResolveBindingTargetAsync(TrackMergeResult entry)
        {
            // A sole candidate needs no rank walk or per-candidate failure list.
            if (entry.Candidates.Count == 1)
            {
                var only = entry.Candidates[0];
                try
                {
                    var target = await ResolveBindingTargetAsync(only);
                    return (target.File, target.Uri, only, null);
                }
                catch (Exception ex) { return (null, null, null, ex.Message); }
            }

            var candidatesByReference = new Dictionary<(string, string), Track>();
            var candidateRefs = new List<Personal.TrackReference>(entry.Candidates.Count);
            foreach (var candidate in entry.Candidates)
            {
                var reference = new Personal.TrackReference { SourceId = candidate.SourceId, TrackId = candidate.Id };
                candidateRefs.Add(reference);
                candidatesByReference[(candidate.SourceId, candidate.Id)] = candidate;
            }

            var result = await TrackFailoverResolver.ResolveAsync(candidateRefs, reference =>
                ResolveBindingTargetAsync(candidatesByReference[(reference.SourceId, reference.TrackId)]));

            if (result.Succeeded)
            {
                return (result.Value.File, result.Value.Uri, candidatesByReference[(result.Resolved!.SourceId, result.Resolved.TrackId)], null);
            }

            string? lastError = result.Failures.Count > 0 ? result.Failures[result.Failures.Count - 1].Error : $"No connected source for '{entry.Primary.SourceId}'.";
            return (null, null, null, lastError);
        }

        /// <summary>
        /// Wraps an already-resolved (or lazily-binder-backed - see BuildLazyItem)
        /// MediaSource into a MediaPlaybackItem with SMTC display properties, factored out of
        /// the old BuildItemForReferenceAsync for R7 so both the eager and lazy paths share
        /// it. `track` supplies title/artist/album/thumbnail - for the lazy path this is
        /// entry.Primary (best-known guess), which is fine because SMTC metadata is display
        /// text, not identity, and gets no worse than it already was pre-resolution.
        /// </summary>
        private static MediaPlaybackItem BuildPlaybackItem(MediaSource mediaSource, Track track)
        {
            var item = new MediaPlaybackItem(mediaSource);

            var props = item.GetDisplayProperties();
            props.Type = Windows.Media.MediaPlaybackType.Music;
            props.MusicProperties.Title = track.Title;
            props.MusicProperties.Artist = track.Artist;
            props.MusicProperties.AlbumTitle = track.Album;
            // RandomAccessStreamReference.CreateFromUri only works for genuinely
            // resolvable URIs (http(s), ms-appx, file, ...) - ArtCache's local-file
            // thumbnail scheme isn't one (SMTC would try to resolve it itself, outside
            // our ArtCache, and silently fail). Skip SMTC/lock-screen art for local
            // tracks rather than wiring a URI that can't actually be fetched; the
            // in-app art (BrowsePage's ArtCache.GetAsync calls) is unaffected either way.
            if (track.ArtUri != null && !ArtCache.IsLocalThumbnailUri(track.ArtUri))
            {
                props.Thumbnail = RandomAccessStreamReference.CreateFromUri(track.ArtUri);
            }
            item.ApplyDisplayProperties(props);

            return item;
        }

        /// <summary>
        /// Shared insert body for AppendAsync/InsertNextAsync (design/ui-plan-context-menu.html,
        /// 2026-08-05's "Add to queue"/"Play next"). Same first-item visualizer-tap-
        /// registration care SetQueueAsync's own comment documents - only relevant when
        /// inserting into a genuinely empty queue, since that's the only case where the
        /// newly-added item could be the one AutoPlay/MediaPlaybackList opens immediately.
        /// Does NOT call Play() - queuing is not the same as pressing play (matches "add to
        /// queue" everywhere else: it queues, it doesn't start anything for you).
        /// </summary>
        public async Task<(int QueuedCount, string? FirstError)> InsertTracksAsync(int atIndex, IReadOnlyList<TrackMergeResult> tracks)
        {
            int generation = Volatile.Read(ref _queueGeneration);
            if (_queueTracks.Count == 0) ApplyAudioEffects();

            atIndex = Math.Max(0, Math.Min(atIndex, _queueTracks.Count));
            string? firstError = null;
            int inserted = 0;

            foreach (var entry in tracks)
            {
                var (item, resolvedTrack, error) = await TryBuildItemAsync(entry);
                if (!IsCurrentQueue(generation)) return (0, "The queue was replaced while loading.");
                if (item == null || resolvedTrack == null) { firstError ??= error; continue; }

                // Removals can shorten the same queue while a stream resolves.
                int slot = Math.Min(atIndex + inserted, _queueTracks.Count);
                _playbackList.Items.Insert(slot, item);
                _queueTracks.Insert(slot, resolvedTrack);
                _queueCandidates.Insert(slot, entry.Candidates);
                inserted++;
            }

            QueueChanged?.Invoke(this, EventArgs.Empty);
            return (inserted, inserted == tracks.Count ? null : firstError);
        }

        /// <summary>"Add to queue" - insert at the end.</summary>
        public Task<(int QueuedCount, string? FirstError)> AppendAsync(IReadOnlyList<TrackMergeResult> tracks)
            => InsertTracksAsync(_queueTracks.Count, tracks);

        /// <summary>
        /// "Play next" - insert right after CurrentIndex. CurrentIndex is -1 on an empty
        /// queue, so CurrentIndex+1 naturally lands at 0 either way - no special-casing
        /// needed for "next" on an empty queue vs. a playing one.
        /// </summary>
        public Task<(int QueuedCount, string? FirstError)> InsertNextAsync(IReadOnlyList<TrackMergeResult> tracks)
            => InsertTracksAsync(CurrentIndex + 1, tracks);

        /// <summary>Queue panel's A: jump straight to and play a specific row, past or upcoming.</summary>
        public bool JumpTo(int index)
        {
            if (index < 0 || index >= _queueTracks.Count) return false;
            _playbackList.MoveTo((uint)index);
            return true;
        }

        /// <summary>
        /// The full failover candidate list backing a queue row, ranked best-first, or empty
        /// for an out-of-range index.
        ///
        /// Player vNext P3 needs this because a like or a playlist entry persists CANDIDATES,
        /// not the one winning track (Phase B) - a row saved from only its current winner
        /// stops resolving as soon as that source is disconnected, which is exactly the case
        /// failover exists to survive. <see cref="Queue"/> deliberately exposes only the
        /// resolved winners, so persisting from it would silently discard the alternates.
        /// </summary>
        public IReadOnlyList<Track> CandidatesAt(int index)
            => index >= 0 && index < _queueCandidates.Count
                ? _queueCandidates[index]
                : Array.Empty<Track>();

        /// <summary>
        /// Queue panel's X. Removing the currently-playing row needs care: MediaPlaybackList
        /// doesn't auto-advance off a RemoveAt the way it does off a natural end-of-track, so
        /// leaving the current item in place while its own slot disappears out from under it
        /// is the failure mode to avoid. Step off it first, in whichever direction actually
        /// has somewhere to go - MoveNext() alone isn't enough: at the last item, with no
        /// auto-repeat configured, MoveNext() silently no-ops and CurrentItem stays exactly
        /// where it is, which is the one case that would still leave the doomed item current
        /// at the moment of removal. Only a genuinely single-item queue falls back to pausing.
        /// Not yet hardware-verified - see HANDOFF.md.
        /// </summary>
        public bool RemoveAt(int index)
        {
            if (index < 0 || index >= _queueTracks.Count) return false;

            if (index == CurrentIndex)
            {
                if (index < _queueTracks.Count - 1) _playbackList.MoveNext();
                else if (index > 0) _playbackList.MovePrevious();
                else _player.Pause();
            }

            _playbackList.Items.RemoveAt(index);
            _queueTracks.RemoveAt(index);
            _queueCandidates.RemoveAt(index);
            QueueChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>
        /// Queue panel's LB/RB. Reordering the currently-playing row is deliberately
        /// unsupported for v1 - removing the live CurrentItem to reinsert it elsewhere risks
        /// an audible glitch or an unwanted auto-advance (MediaPlaybackList's documented
        /// behavior here is thin), and there's no real user need to reorder the one track
        /// that's already "first" in effect. Every other row is a plain
        /// remove-then-reinsert-at-the-same-target-index, which is correct for a
        /// single-element move regardless of direction (the same trick
        /// ObservableCollection.Move uses internally) - no extra index-shift math needed.
        /// Not yet hardware-verified - see HANDOFF.md.
        /// </summary>
        public bool Move(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= _queueTracks.Count) return false;
            if (toIndex < 0 || toIndex >= _queueTracks.Count) return false;
            if (fromIndex == toIndex) return false;
            if (fromIndex == CurrentIndex) return false;

            var item = _playbackList.Items[fromIndex];
            var track = _queueTracks[fromIndex];
            var candidates = _queueCandidates[fromIndex];

            _playbackList.Items.RemoveAt(fromIndex);
            _queueTracks.RemoveAt(fromIndex);
            _queueCandidates.RemoveAt(fromIndex);

            _playbackList.Items.Insert(toIndex, item);
            _queueTracks.Insert(toIndex, track);
            _queueCandidates.Insert(toIndex, candidates);

            QueueChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        // Returns MediaSource (not IMediaPlaybackSource) because the MediaPlaybackItem
        // constructor takes the concrete type. Async because resolving a local file's
        // token or path forces an await - this is why SetQueueAsync's loop awaits
        // this call now instead of treating it as synchronous (Phase 6).
        private static async Task<MediaSource> CreateMediaSourceAsync(Uri streamUri, Track track)
        {
            // Local files come back from LocalFileSource as a synthetic winrt-storage-file
            // URI (see LocalFileUri.cs) because MediaPlayer wants a StorageFile object, not
            // an http(s) URI, for local content.
            if (LocalFileUri.TryGetRef(streamUri, out var fileRef))
            {
                var file = await fileRef.ResolveAsync();
                return MediaSource.CreateFromStorageFile(file);
            }

            return MediaSource.CreateFromUri(streamUri);
        }

        public void Play() => _player.Play();
        public void Pause() => _player.Pause();
        /// <summary>
        /// ⚠ MoveNext/MovePrevious are NOT safe to call unguarded: with no valid current
        /// item they throw System.Exception 0xC00D36BF (MF_E_INVALIDINDEX, "Invalid index")
        /// straight out of the COM call, which lands unhandled in whatever KeyDown handler
        /// pressed RB/LB. Two states get you there - an empty queue, and (the one actually
        /// hit on 2026-08-09) a queue that has run off its end, since MediaPlaybackList
        /// nulls CurrentItem when the last item finishes with AutoRepeat off. That second
        /// state is reachable just by letting the last track play out, so this is not an
        /// exotic path. RemoveAt's calls are fine unguarded because they only run when
        /// index == CurrentIndex, which already proves CurrentItem isn't null.
        ///
        /// Recovery when the list has ended: re-enter it at the appropriate end rather than
        /// no-op, so RB/LB still do something comprehensible instead of nothing at all.
        /// </summary>
        public void Next()
        {
            if (_playbackList.Items.Count == 0) return;
            if (_playbackList.CurrentItem == null) { _playbackList.MoveTo(0); return; }
            _playbackList.MoveNext();
        }

        /// <summary>See Next() - same MF_E_INVALIDINDEX guard, mirrored.</summary>
        public void Previous()
        {
            if (_playbackList.Items.Count == 0) return;
            if (_playbackList.CurrentItem == null) { _playbackList.MoveTo((uint)(_playbackList.Items.Count - 1)); return; }
            _playbackList.MovePrevious();
        }

        // --- shuffle / repeat (Phase D) ---

        /// <summary>Fired when Shuffle or Repeat changes, so Now Playing's state indicators can refresh without polling. Separate from QueueChanged: shuffling doesn't change the queue's contents or its index order, only the order MediaPlaybackList walks them in.</summary>
        public event EventHandler? PlayModeChanged;

        /// <summary>
        /// Delegates to MediaPlaybackList.ShuffleEnabled rather than reordering the queue
        /// ourselves, deliberately. The platform keeps its own shuffled traversal order
        /// behind the same Items collection, which means Queue/CurrentIndex/RemoveAt/Move -
        /// and the queue panel built on them - keep describing the queue in its real,
        /// user-visible order instead of a scrambled one. Rolling our own shuffle would mean
        /// either mutating Items (destroying the user's actual ordering, unrecoverable when
        /// they switch shuffle back off) or maintaining a second index mapping that every
        /// one of those members would then have to translate through.
        /// </summary>
        public bool Shuffle
        {
            get => _playbackList.ShuffleEnabled;
            set
            {
                if (_playbackList.ShuffleEnabled == value) return;
                _playbackList.ShuffleEnabled = value;
                PlayModeChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// Off/All/One, mapped onto the two independent platform knobs it actually takes:
        /// MediaPlaybackList.AutoRepeatEnabled wraps the LIST, MediaPlayer.IsLoopingEnabled
        /// loops the CURRENT ITEM. They're separate properties on separate objects, and
        /// setting both at once would loop one track forever inside a wrapping list - the
        /// combination that has no user-facing meaning, which is why this is an enum rather
        /// than two bools exposed straight through (see RepeatMode's own header).
        /// </summary>
        public RepeatMode Repeat
        {
            get => _repeat;
            set
            {
                if (_repeat == value) return;
                _repeat = value;
                _playbackList.AutoRepeatEnabled = value == RepeatMode.All;
                _player.IsLoopingEnabled = value == RepeatMode.One;
                PlayModeChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private RepeatMode _repeat = RepeatMode.Off;

        /// <summary>Cycles Off -> All -> One -> Off, the single Repeat affordance's whole behaviour.</summary>
        public RepeatMode CycleRepeat()
        {
            Repeat = Repeat switch
            {
                RepeatMode.Off => RepeatMode.All,
                RepeatMode.All => RepeatMode.One,
                _ => RepeatMode.Off,
            };
            return Repeat;
        }

        private static readonly TimeSpan EndOfTrackGuard = TimeSpan.FromMilliseconds(500);

        /// <summary>
        /// How long a just-issued seek stays authoritative over MediaPlaybackSession.Position.
        /// A held D-pad autorepeats far faster than the media engine completes seeks, so the
        /// session's Position is stale for most of a held scrub - see Seek's header.
        /// </summary>
        private static readonly TimeSpan SeekCoalesceWindow = TimeSpan.FromMilliseconds(900);

        private TimeSpan _seekTarget;
        private DateTimeOffset _seekTargetAt = DateTimeOffset.MinValue;

        /// <summary>
        /// Last NaturalDuration this item reported as non-zero. Reset per item in
        /// OnCurrentItemChanged. Exists because NaturalDuration transiently reads
        /// TimeSpan.Zero while the engine is seeking or re-buffering - see Seek.
        /// </summary>
        private TimeSpan _lastKnownDuration;

        /// <summary>
        /// Coarse seek by a relative offset, clamped to just short of the end - v1's whole
        /// seek surface per HANDOFF's Now Playing design (bound ±10s jumps, not a focusable
        /// scrub slider - see NowPlayingPage's D-pad binding). Negative delta seeks backward.
        ///
        /// ⚠ **A held D-pad autorepeats, and this method used to be wrong in two ways that
        /// only a held key could reach** (Noah, 2026-08-09, after the single-press case was
        /// already fixed - the track still ran off its end while scrubbing):
        ///
        /// 1. `session.NaturalDuration` transiently reads **Zero** while the engine is
        ///    seeking/re-buffering, and the clamp was written as
        ///    `duration > TimeSpan.Zero && ...` - so an unknown duration didn't clamp to
        ///    something safe, it **skipped the clamp entirely** and seeked unbounded past the
        ///    end. Under autorepeat that read is hit constantly. A guard whose condition is
        ///    "do I know enough to clamp" must fail CLOSED; this one failed open.
        /// 2. `session.Position` lags a pending seek by design (setting it starts an async
        ///    operation), so every repeat computed its target from a position two or three
        ///    seeks old - the accumulated scrub was neither 10s per press nor reproducible.
        ///
        /// So: the target accumulates locally within SeekCoalesceWindow instead of re-reading
        /// a lagging Position, and duration falls back to the last non-zero value this item
        /// reported. If no duration has EVER been seen for this item, a forward seek is
        /// refused outright rather than issued unclamped - backward is always safe.
        /// </summary>
        public void Seek(TimeSpan delta)
        {
            var session = _player.PlaybackSession;

            var duration = session.NaturalDuration;
            if (duration > TimeSpan.Zero) _lastKnownDuration = duration;
            else duration = _lastKnownDuration;

            var now = DateTimeOffset.UtcNow;
            var basis = now - _seekTargetAt <= SeekCoalesceWindow ? _seekTarget : session.Position;
            var target = basis + delta;

            if (target < TimeSpan.Zero)
            {
                target = TimeSpan.Zero;
            }
            else if (duration > TimeSpan.Zero)
            {
                // ⚠ Do NOT clamp to `duration` exactly. Seeking to the very end ENDS the
                // track, and on the last queue item that ends the whole list - CurrentItem
                // goes null, Now Playing falls back to "Nothing playing", and the next RB
                // used to throw MF_E_INVALIDINDEX out of MoveNext (see Next()'s header).
                // A ±10s nudge is a scrub gesture, not a "stop playing" gesture, so it parks
                // just short of the end and lets the track finish on its own.
                var ceiling = duration - EndOfTrackGuard;
                if (ceiling < TimeSpan.Zero) ceiling = TimeSpan.Zero;
                if (target > ceiling) target = ceiling;
            }
            else if (delta > TimeSpan.Zero)
            {
                // Duration genuinely unknown (never reported non-zero for this item). There
                // is no safe forward target, so don't invent one - see this method's header.
                return;
            }

            _seekTarget = target;
            _seekTargetAt = now;
            session.Position = target;
        }

        /// <summary>
        /// Player vNext's primary seek-bar path. Unlike <see cref="Seek"/>, the supplied
        /// value is an absolute position, so it never compounds from a lagging platform
        /// getter. The same fail-closed unknown-duration and end-of-track guard apply: a
        /// scrubber drag must not terminate the list merely because its thumb reached 100%.
        /// </summary>
        public void SeekTo(TimeSpan target)
        {
            if (_playbackList.CurrentItem == null) return;

            var session = _player.PlaybackSession;
            var duration = session.NaturalDuration;
            if (duration > TimeSpan.Zero) _lastKnownDuration = duration;
            else duration = _lastKnownDuration;
            if (duration <= TimeSpan.Zero) return;

            if (target < TimeSpan.Zero) target = TimeSpan.Zero;
            var ceiling = duration - EndOfTrackGuard;
            if (ceiling < TimeSpan.Zero) ceiling = TimeSpan.Zero;
            if (target > ceiling) target = ceiling;

            _seekTarget = target;
            _seekTargetAt = DateTimeOffset.UtcNow;
            session.Position = target;
        }

        /// <summary>
        /// THE single owner of this player's audio-effect chain (design/player-vnext-spec.md §10.1).
        /// Replaces the old EnableVisualizerTap(); nothing else in the app may call
        /// AddAudioEffect/RemoveAllEffects, because "changing EQ must not accidentally remove the
        /// visualizer tap, and enabling visualization must not reset EQ" is only guaranteed by
        /// there being one path that installs both.
        ///
        /// Order is deliberate and load-bearing: EQ first, tap second, so the tap analyses POST-EQ
        /// audio and the bars show what you actually hear. That is decision Q-EQTAP in ROADMAP,
        /// which spec §10.1 already answers this way.
        ///
        /// ⚠ BOTH effects are added UNCONDITIONALLY, including when the user has EQ switched off.
        /// This deviates from docs/eq-scaffolding.md §4.6, which gated the EQ add on
        /// EqSettingsService.Current.Enabled, and the reason is a real behavioural bug in that
        /// shape: MediaPlayer's effect chain is fixed once a source is opened, so a chain rebuild
        /// only takes effect on the NEXT track. Gating the add on Enabled would mean flipping the
        /// EQ switch mid-song did nothing until the song changed. Enabled instead travels through
        /// EqState, which the audio thread re-reads per frame, so the toggle is immediate — and a
        /// bypassed EqualizerAudioEffect is a raw buffer copy with no gain stage, which is what
        /// makes bypass bit-transparent (spec §15.6) rather than merely quiet.
        /// The cost is one ~4 KB memcpy per audio buffer while EQ is off. If a hardware pass ever
        /// shows that mattering, gating the add here is a one-line change whose price is stated
        /// above — do not make it silently.
        ///
        /// Both use effectOptional=true, so playback proceeds untouched if either fails to load;
        /// neither the visualizer nor the EQ is ever allowed to take down audio. ⚠ The flip side is
        /// that a format missing from an effect's SupportedEncodingProperties drops that effect
        /// SILENTLY — see AudioTapEffect's own header, and keep both lists identical.
        ///
        /// Safe to call per track, which callers should do: the effects do not reliably survive a
        /// Source change. The RemoveAllEffects() first is what makes repeat calls idempotent —
        /// without it each call stacks another live instance on the player, and they all write the
        /// same static SampleBus/EqState while the Close() of any one of them retracts the
        /// published state out from under the others.
        /// </summary>
        public void ApplyAudioEffects()
        {
            _player.RemoveAllEffects();
            _player.AddAudioEffect("TrivialiVisualizerEffect.EqualizerAudioEffect", true, null);
            _player.AddAudioEffect("TrivialiVisualizerEffect.AudioTapEffect", true, null);
        }

        public MediaPlayer NativePlayer => _player; // escape hatch for diagnostics / future taps

        /// <summary>
        /// The most recent MediaFailed description this process has seen, or null. Survives the
        /// event, so a page that wasn't listening at the moment of failure (or that was still
        /// navigating) can still show what happened. Diagnostic only - the event is the real
        /// signal.
        /// </summary>
        public string? LastMediaFailure { get; private set; }

        /// <summary>
        /// Turns MediaPlayerFailedEventArgs into one line worth putting in front of a user, with
        /// the raw HRESULT kept verbatim.
        ///
        /// The HRESULT is deliberately shown rather than mapped to friendly prose for the
        /// unrecognized cases: this app streams from self-hosted servers whose failure modes are
        /// open-ended (certs, reverse proxies, transcoding profiles), and "0xC00D36C4" pasted
        /// into an issue is worth more than "something went wrong". The named cases below are the
        /// ones with an ACTIONABLE answer, so they get plain language plus the code.
        /// </summary>
        private static string DescribeMediaFailure(MediaPlayerFailedEventArgs args)
        {
            uint hr = unchecked((uint)(args.ExtendedErrorCode?.HResult ?? 0));

            string cause = hr switch
            {
                // MF_E_UNSUPPORTED_BYTESTREAM_TYPE / MF_E_UNSUPPORTED_FORMAT. Very much live for
                // this app: the locked v1 decision is static=true, i.e. direct stream with no
                // transcoding, so the console has to decode the server's original file itself -
                // and an Xbox decodes a narrower set of containers/codecs than a PC does.
                0xC00D36C4 or 0xC00D5212 => "this console can't decode that file (the server is streaming it without transcoding)",
                0x80072EE7 => "the server's name couldn't be resolved",
                0x80072EFD or 0x80072EFE => "the console couldn't reach the server",
                0x80072F8F or 0x800B0109 or 0x800B010F => "the server's HTTPS certificate wasn't accepted",
                0x80190191 => "the server rejected the credentials",
                0x80190194 => "the server returned 404 for that stream",
                _ => args.Error.ToString(),
            };

            string code = hr == 0 ? "no HRESULT" : "0x" + hr.ToString("X8");
            return cause + " [" + code + "]";
        }

        /// <summary>
        /// Phase B (HANDOFF.md) - the mid-playback half of track-level failover. Fires when
        /// whatever's currently open fails after having already started (network drop,
        /// server going offline mid-stream, ...) - the build-time half (TryBuildItemAsync)
        /// only covers a candidate failing to resolve/open BEFORE it's queued. Tries every
        /// remaining (untried) candidate for the current entry in rank order; if one
        /// resolves, swaps it into the live queue slot in place; if the whole entry is
        /// exhausted, skips the track (same step-off-before-advance logic RemoveAt already
        /// uses for the doomed-current-item case) and raises PlaybackError.
        ///
        /// Replacing `_playbackList.Items[index]` while that slot is (or just was) the
        /// CurrentItem is reasoned from the WinRT docs, same category as RemoveAt/Move's own
        /// "not yet hardware-verified" notes elsewhere in this file - MediaPlaybackList's
        /// documented behavior for mutating the current slot in response to MediaFailed is
        /// thin. Flag this for the same real-hardware pass those need.
        /// </summary>
        private async void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            // The native callback is async void: exceptions must not escape the
            // event handler and terminate background playback's process.
            try { await HandleMediaFailedAsync(args); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Playback failover] " + ex.GetType().Name);
            }
        }

        private async Task HandleMediaFailedAsync(MediaPlayerFailedEventArgs args)
        {
            // Captured FIRST and unconditionally: every early return below used to throw this
            // away, including the "index < 0" one that fires when the very first item of a fresh
            // queue fails to open - which is the most common real case and was the least
            // diagnosable. The HRESULT is the whole diagnosis; see PlaybackErrorEventArgs.
            int generation = Volatile.Read(ref _queueGeneration);
            string failure = DescribeMediaFailure(args);
            LastMediaFailure = failure;

            var failedItem = _playbackList.CurrentItem;
            int index = CurrentIndex;
            if (failedItem == null || index < 0 || index >= _queueCandidates.Count ||
                index >= _queueTracks.Count)
            {
                PlaybackError?.Invoke(this, new PlaybackErrorEventArgs { Track = CurrentTrack, MediaFailure = failure });
                return;
            }

            var failedTrack = _queueTracks[index];
            var fullCandidates = _queueCandidates[index];

            // A provider resolve can outlive a skip, a reorder, or a replaced
            // queue. Never apply the result to an unrelated occurrence.
            bool StillCurrent() => IsCurrentQueue(generation) && CurrentIndex == index &&
                Equals(_playbackList.CurrentItem, failedItem) &&
                index < _queueTracks.Count && index < _queueCandidates.Count &&
                ReferenceEquals(_queueTracks[index], failedTrack);

            // Everything up to and including the currently-playing candidate has already
            // been tried (either at build time, or by a previous call to this handler) -
            // only what's ranked after it is worth attempting now.
            var remaining = new List<Track>();
            bool passedFailed = false;
            foreach (var candidate in fullCandidates)
            {
                if (!passedFailed)
                {
                    if (candidate.SourceId == failedTrack.SourceId && candidate.Id == failedTrack.Id) passedFailed = true;
                    continue;
                }
                remaining.Add(candidate);
            }

            if (remaining.Count > 0)
            {
                var candidatesByReference = new Dictionary<(string, string), Track>();
                var candidateRefs = new List<Personal.TrackReference>(remaining.Count);
                foreach (var candidate in remaining)
                {
                    var reference = new Personal.TrackReference { SourceId = candidate.SourceId, TrackId = candidate.Id };
                    candidateRefs.Add(reference);
                    candidatesByReference[(candidate.SourceId, candidate.Id)] = candidate;
                }

                var result = await TrackFailoverResolver.ResolveAsync(candidateRefs, reference => BuildItemForReferenceAsync(reference, candidatesByReference));

                if (!StillCurrent()) return;
                if (result.Succeeded && result.Value != null)
                {
                    _playbackList.Items[index] = result.Value;
                    _queueTracks[index] = candidatesByReference[(result.Resolved!.SourceId, result.Resolved.TrackId)];
                    QueueChanged?.Invoke(this, EventArgs.Empty);
                    return;
                }

                PlaybackError?.Invoke(this, new PlaybackErrorEventArgs { Track = failedTrack, Failures = result.Failures, MediaFailure = failure });
            }
            else
            {
                PlaybackError?.Invoke(this, new PlaybackErrorEventArgs { Track = failedTrack, Failures = Array.Empty<TrackFailoverFailure>(), MediaFailure = failure });
            }

            // Every candidate exhausted - skip the track. Same direction-picking as
            // RemoveAt's own doc comment: MoveNext() alone silently no-ops on the last item
            // with no auto-repeat configured, which would leave the now-dead item current.
            if (!StillCurrent()) return;
            if (index < _queueTracks.Count - 1) _playbackList.MoveNext();
            else if (index > 0) _playbackList.MovePrevious();
            else _player.Pause();
        }

        public void Dispose()
        {
            Interlocked.Increment(ref _queueGeneration);
            _player.MediaFailed -= OnMediaFailed;
            _playbackList.CurrentItemChanged -= OnCurrentItemChanged;
            _player.Dispose();
        }
    }
}
