using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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

        // A binder owns only its occurrence. It must not capture its own MediaPlaybackItem,
        // the engine or a queue full of siblings. Moving a slot preserves its identity even
        // when the very same TrackMergeResult occurs more than once.
        private const string ReplacedMessage = "The queue was replaced while loading.";
        private volatile TrackQueue _queue;
        private volatile QueueSlot? _currentSlot;

        private sealed class TrackQueue : IReadOnlyList<Track>
        {
            private readonly List<QueueSlot> _slots;
            public readonly QueueLifetime Lifetime;

            public TrackQueue(int capacity, ConcurrentDictionary<string, IMusicSource> sources)
            {
                _slots = new List<QueueSlot>(capacity);
                Lifetime = new QueueLifetime(sources);
            }

            // Native item changes can arrive on a media thread during UI edits.
            // Protect the bounds check and lookup together. Never call WinRT or
            // subscribers under this lock. The UI owns structural edits.
            public QueueSlot? At(int index)
            {
                lock (_slots) return index >= 0 && index < _slots.Count ? _slots[index] : null;
            }

            public void Insert(int index, QueueSlot slot)
            {
                lock (_slots) _slots.Insert(index, slot);
            }

            public void RemoveAt(int index)
            {
                lock (_slots) _slots.RemoveAt(index);
            }

            public bool Replace(int index, QueueSlot expected, QueueSlot replacement)
            {
                lock (_slots)
                {
                    if (index < 0 || index >= _slots.Count || _slots[index] != expected) return false;
                    _slots[index] = replacement;
                    return true;
                }
            }

            public int Count => _slots.Count;
            public Track this[int index] => _slots[index].Track;
            public IEnumerator<Track> GetEnumerator()
            {
                foreach (var slot in _slots) yield return slot.Track;
            }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        // Shared by this generation only. Replacing the queue or disposing the engine
        // retires all outstanding resolutions in O(1). Backgrounding does neither.
        private sealed class QueueLifetime
        {
            private volatile ConcurrentDictionary<string, IMusicSource>? _sources;
            public QueueLifetime(ConcurrentDictionary<string, IMusicSource> sources) => _sources = sources;
            public bool Retired => _sources == null;
            public void Retire() => _sources = null;

            public Task<Uri> ResolveAsync(Track track)
            {
                var sources = _sources;
                if (sources == null) throw new OperationCanceledException();
                if (!sources.TryGetValue(track.SourceId, out var source))
                    throw new InvalidOperationException($"No connected source for '{track.SourceId}'.");
                return source.ResolveStreamUriAsync(track);
            }
        }

        /// <summary>The actual winning track, including a later lazy resolution.</summary>
        public Track? CurrentTrack => _currentSlot?.Track;
        public event EventHandler? CurrentTrackChanged;

        /// <summary>Live queue in play order. Its identity changes on replacement.</summary>
        public IReadOnlyList<Track> Queue => _queue;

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

            _queue = new TrackQueue(0, _sourcesById);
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

            // Read the live index so a delayed event cannot revive an earlier item.
            var queue = _queue;
            var slot = queue.At(CurrentIndex);
            if (queue.Lifetime.Retired) return;
            _currentSlot = slot;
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

            var queue = new TrackQueue(tracks.Count, _sourcesById);
            _queue.Lifetime.Retire();
            _queue = queue;
            _currentSlot = null;
            _playbackList.Items.Clear();
            if (queue.Lifetime.Retired) return (0, ReplacedMessage);

            if (tracks.Count == 0)
            {
                QueueChanged?.Invoke(this, EventArgs.Empty);
                return (0, null);
            }

            startIndex = Math.Max(0, Math.Min(startIndex, tracks.Count - 1));

            string? firstError = null;
            var startEntry = tracks[startIndex];
            var (startItem, startTrack, startError) = await TryBuildItemAsync(queue.Lifetime, startEntry.Candidates, startEntry.Primary);
            int actualStartIndex = -1;

            for (int i = 0; i < tracks.Count; i++)
            {
                // Even synchronous native adds can invoke an app subscriber
                // that replaces the queue before this loop regains control.
                if (queue.Lifetime.Retired) return (0, ReplacedMessage);
                if (i == startIndex)
                {
                    if (startItem == null || startTrack == null)
                    {
                        firstError ??= startError;
                        continue; // this entry is simply absent from the built queue, same as any other failed entry below
                    }

                    InsertItem(queue, queue.Count, new QueueSlot(startTrack, startEntry.Candidates), startItem);
                    actualStartIndex = _playbackList.Items.Count - 1;
                    continue;
                }

                var entry = tracks[i];
                var slot = new QueueSlot(entry.Primary, entry.Candidates);
                InsertItem(queue, queue.Count, slot, slot.BuildLazyItem(queue.Lifetime));
            }

            if (queue.Lifetime.Retired) return (0, ReplacedMessage);
            if (actualStartIndex > 0)
            {
                _playbackList.MoveTo((uint)actualStartIndex);
            }

            if (queue.Lifetime.Retired) return (0, ReplacedMessage);
            QueueChanged?.Invoke(this, EventArgs.Empty);
            return (queue.Count, queue.Count == tracks.Count ? null : firstError);
        }

        private void InsertItem(TrackQueue queue, int index, QueueSlot slot, MediaPlaybackItem item)
        {
            // AutoPlay may raise CurrentItemChanged synchronously from Add or Insert.
            bool append = index == queue.Count;
            queue.Insert(index, slot);
            try
            {
                if (append) _playbackList.Items.Add(item);
                else _playbackList.Items.Insert(index, item);
            }
            catch
            {
                slot.Retire();
                queue.RemoveAt(index);
                throw;
            }
        }

        // Static metadata is installed immediately for SMTC. The platform controls
        // gapless look-ahead. Device tests must still verify deferral failure, local
        // files, gapless timing and effect negotiation with a binder-created source.
        private sealed class QueueSlot
        {
            private readonly IReadOnlyList<Track> _ranked;
            private volatile QueueLifetime? _binding;
            private volatile bool _exhausted;
            public volatile Track Track;
            public IReadOnlyList<Track> Candidates => _exhausted ? Array.Empty<Track>() : _ranked;

            public QueueSlot(Track track, IReadOnlyList<Track> candidates)
            {
                Track = track;
                _ranked = candidates;
            }

            public void Retire() => _binding = null;

            public MediaPlaybackItem BuildLazyItem(QueueLifetime lifetime)
            {
                _binding = lifetime;
                var binder = new MediaBinder();
                binder.Binding += OnBinding;
                return BuildPlaybackItem(MediaSource.CreateFromMediaBinder(binder), Track);
            }

            private async void OnBinding(MediaBinder sender, MediaBindingEventArgs args)
            {
                try
                {
                    var deferral = args.GetDeferral();
                    try
                    {
                        var lifetime = _binding;
                        if (lifetime == null) return;
                        // The original ranked list is needed if the platform retries.
                        // No candidate map, queue scan or mutable list access on this thread.
                        for (int i = 0; i < _ranked.Count; i++)
                        {
                            if (_binding == null || lifetime.Retired) return;
                            var candidate = _ranked[i];
                            Uri uri;
                            Windows.Storage.StorageFile? file = null;
                            try
                            {
                                uri = await lifetime.ResolveAsync(candidate);
                                if (_binding == null || lifetime.Retired) return;
                                if (LocalFileUri.TryGetRef(uri, out var fileRef))
                                    file = await fileRef.ResolveAsync();
                            }
                            catch (Exception) { continue; }

                            if (_binding == null || lifetime.Retired) return;
                            if (file != null) args.SetStorageFile(file);
                            else args.SetUri(uri);
                            Track = candidate;
                            _exhausted = false;
                            return;
                        }

                        // Do not walk the same failed candidates again on MediaFailed.
                        _exhausted = true;
                    }
                    finally { deferral.Complete(); }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("[Media binding] " + ex.GetType().Name);
                }
            }
        }

        // Start, explicit insert and runtime failover need a concrete item. Keep rank
        // order and the last error. Only a runtime failure needs the per-source report.
        private static async Task<(MediaPlaybackItem? Item, Track? ResolvedTrack, string? Error)> TryBuildItemAsync(
            QueueLifetime lifetime, IReadOnlyList<Track> candidates, Track primary, int start = 0,
            List<TrackFailoverFailure>? failures = null, Func<bool>? stillCurrent = null)
        {
            string? error = null;
            for (int i = start; i < candidates.Count; i++)
            {
                if (lifetime.Retired || stillCurrent?.Invoke() == false) break;
                var track = candidates[i];
                try
                {
                    var uri = await lifetime.ResolveAsync(track);
                    if (lifetime.Retired || stillCurrent?.Invoke() == false) break;
                    var source = await CreateMediaSourceAsync(uri);
                    if (lifetime.Retired || stillCurrent?.Invoke() == false) break;
                    return (BuildPlaybackItem(source, track), track, null);
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    failures?.Add(new TrackFailoverFailure(
                        new Personal.TrackReference { SourceId = track.SourceId, TrackId = track.Id }, error));
                }
            }
            return (null, null, error ?? $"No connected source for '{primary.SourceId}'.");
        }

        /// <summary>Apply the same display properties on both eager and lazy paths.</summary>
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
            var queue = _queue;
            if (queue.Count == 0) ApplyAudioEffects();

            atIndex = Math.Max(0, Math.Min(atIndex, queue.Count));
            string? firstError = null;
            int inserted = 0;

            foreach (var entry in tracks)
            {
                var (item, resolvedTrack, error) = await TryBuildItemAsync(queue.Lifetime, entry.Candidates, entry.Primary);
                if (queue.Lifetime.Retired) return (0, ReplacedMessage);
                if (item == null || resolvedTrack == null) { firstError ??= error; continue; }

                // Removals can shorten the same queue while a stream resolves.
                int index = Math.Min(atIndex + inserted, queue.Count);
                InsertItem(queue, index, new QueueSlot(resolvedTrack, entry.Candidates), item);
                if (queue.Lifetime.Retired) return (0, ReplacedMessage);
                inserted++;
            }

            QueueChanged?.Invoke(this, EventArgs.Empty);
            return (inserted, inserted == tracks.Count ? null : firstError);
        }

        /// <summary>"Add to queue" - insert at the end.</summary>
        public Task<(int QueuedCount, string? FirstError)> AppendAsync(IReadOnlyList<TrackMergeResult> tracks)
            => InsertTracksAsync(_queue.Count, tracks);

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
            if (index < 0 || index >= _queue.Count) return false;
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
            => _queue.At(index)?.Candidates ?? Array.Empty<Track>();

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
            var queue = _queue;
            var slot = queue.At(index);
            if (slot == null) return false;

            if (index == CurrentIndex)
            {
                if (index < queue.Count - 1) _playbackList.MoveNext();
                else if (index > 0) _playbackList.MovePrevious();
                else _player.Pause();
            }

            if (queue.Lifetime.Retired || slot != queue.At(index)) return false;
            RemoveItem(queue, index, slot);
            slot.Retire();
            if (ReferenceEquals(_currentSlot, slot)) _currentSlot = null;

            QueueChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        private void RemoveItem(TrackQueue queue, int index, QueueSlot slot)
        {
            queue.RemoveAt(index);
            try { _playbackList.Items.RemoveAt(index); }
            catch
            {
                queue.Insert(index, slot);
                throw;
            }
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
            var queue = _queue;
            var slot = queue.At(fromIndex);
            if (slot == null || toIndex < 0 || toIndex >= queue.Count) return false;
            if (fromIndex == toIndex || fromIndex == CurrentIndex) return false;

            var item = _playbackList.Items[fromIndex];
            RemoveItem(queue, fromIndex, slot);
            if (queue.Lifetime.Retired) return false;
            InsertItem(queue, toIndex, slot, item);
            if (queue.Lifetime.Retired) return false;

            QueueChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        // Returns MediaSource (not IMediaPlaybackSource) because the MediaPlaybackItem
        // constructor takes the concrete type. Async because resolving a local file's
        // token or path forces an await - this is why SetQueueAsync's loop awaits
        // this call now instead of treating it as synchronous (Phase 6).
        private static async Task<MediaSource> CreateMediaSourceAsync(Uri streamUri)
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
            var queue = _queue;
            string failure = DescribeMediaFailure(args);
            LastMediaFailure = failure;

            var failedItem = _playbackList.CurrentItem;
            int index = CurrentIndex;
            var slot = queue.At(index);
            if (queue.Lifetime.Retired) return;
            if (failedItem == null || slot == null)
            {
                PlaybackError?.Invoke(this, new PlaybackErrorEventArgs { Track = CurrentTrack, MediaFailure = failure });
                return;
            }

            var failedTrack = slot.Track;
            var candidates = slot.Candidates;
            bool StillCurrent() => !queue.Lifetime.Retired && CurrentIndex == index &&
                Equals(_playbackList.CurrentItem, failedItem) && queue.At(index) == slot &&
                ReferenceEquals(slot.Track, failedTrack);

            int next = 0;
            while (next < candidates.Count)
            {
                var candidate = candidates[next++];
                if (candidate.SourceId == failedTrack.SourceId && candidate.Id == failedTrack.Id) break;
            }

            IReadOnlyList<TrackFailoverFailure> failures = Array.Empty<TrackFailoverFailure>();
            if (next < candidates.Count)
            {
                var attempts = new List<TrackFailoverFailure>();
                var (item, winner, _) = await TryBuildItemAsync(queue.Lifetime, candidates, failedTrack, next, attempts, StillCurrent);
                if (!StillCurrent()) return;
                if (item != null && winner != null)
                {
                    var replacement = new QueueSlot(winner, candidates);
                    if (!queue.Replace(index, slot, replacement)) return;
                    try { _playbackList.Items[index] = item; }
                    catch
                    {
                        queue.Replace(index, replacement, slot);
                        throw;
                    }
                    slot.Retire();
                    if (ReferenceEquals(_currentSlot, slot)) _currentSlot = replacement;
                    QueueChanged?.Invoke(this, EventArgs.Empty);
                    return;
                }
                failures = attempts;
            }

            if (!StillCurrent()) return;
            PlaybackError?.Invoke(this, new PlaybackErrorEventArgs { Track = failedTrack, Failures = failures, MediaFailure = failure });

            // Every candidate exhausted - skip the track. Same direction-picking as
            // RemoveAt's own doc comment: MoveNext() alone silently no-ops on the last item
            // with no auto-repeat configured, which would leave the now-dead item current.
            if (!StillCurrent()) return;
            if (index < queue.Count - 1) _playbackList.MoveNext();
            else if (index > 0) _playbackList.MovePrevious();
            else _player.Pause();
        }

        public void Dispose()
        {
            _queue.Lifetime.Retire();
            _player.MediaFailed -= OnMediaFailed;
            _playbackList.CurrentItemChanged -= OnCurrentItemChanged;
            _player.Dispose();
        }
    }
}
