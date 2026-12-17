using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;
using Windows.Storage.Search;
using Windows.Storage.Streams;
using Lanternfish.Player.Logic.Player;
using Lanternfish.Playback;
using Lanternfish.Core.Models;
using Lanternfish.Player.Logic.Lyrics;
using Lanternfish.Player.Logic.Library;

namespace Lanternfish.Core.Sources
{
    /// <summary>
    /// Local/USB files. IMPORTANT Xbox constraint: FolderPicker is blocked on Xbox, only
    /// FileOpenPicker works. So "browse this USB drive" has to be implemented as
    /// "select all the files you want" via multi-select FileOpenPicker, not a folder walk.
    ///
    /// Picks are persisted in StorageApplicationPermissions.FutureAccessList so the user
    /// doesn't have to re-pick every session (that list has a ~1000 item cap - fine for
    /// "my USB drive of albums", but don't assume it scales to tens of thousands of files).
    ///
    /// AUTO-DISCOVERY (2026-08-08, Noah's call - the picker is friction he'd already paid once
    /// by loading the files onto the drive): every index build ALSO walks
    /// KnownFolders.RemovableDevices directly, so a plugged-in USB drive needs no picker trip at
    /// all. That walk needs the removableStorage capability AND at least one file-type
    /// association in the manifest - the capability alone throws access-denied, and access is
    /// scoped to exactly the declared extensions, which is what keeps this clear of Store Policy
    /// 10.13.4 (unlike broadFileSystemAccess, which stays rejected). ⚠ This RETIRES
    /// PHILOSOPHY.md §4.6's "deliberately no new manifest capability" note - that call was made
    /// speculatively before any hardware existed, and the first real Xbox run showed the picker
    /// landing on an empty "Recent" with no way to aim it at a drive (PickerLocationId has no
    /// removable-devices value). §4.6 was updated in the same commit rather than left to
    /// contradict this file.
    ///
    /// Auto-discovered files are identified by PATH, not by a FutureAccessList token
    /// (LocalFileRef carries both forms) - the list's ~1000-entry cap is roughly 70 albums,
    /// which a real music drive blows straight through, and a path has no ceiling. Picked files
    /// keep using tokens, because a token is the only durable handle to a file from somewhere
    /// the capability doesn't cover.
    ///
    /// Tag reading uses the built-in MusicProperties API, which pulls from the Windows
    /// property system (including FLAC/Vorbis comments on modern Windows) - test this
    /// against your actual FLAC library before relying on it for tricky tags like
    /// multi-artist or disc-number, since coverage isn't guaranteed to be 100%.
    ///
    /// INDEXING (Phase 6, extended Phase 6.5 item 6): every FutureAccessList entry requires
    /// THREE awaits to learn everything about it - GetFileAsync, GetMusicPropertiesAsync
    /// (tags: title/artist/album/track/duration), then RetrievePropertiesAsync (the property-
    /// system keys MusicProperties doesn't expose: bit depth/sample rate/bitrate/size, per
    /// PHILOSOPHY.md §4.5's table) - at the ~1000-item cap that's thousands of awaits if
    /// repeated per screen. GetOrBuildIndexAsync resolves each entry exactly once and caches
    /// the result as managed metadata and album groups; GetAlbumsAsync/GetAlbumTracksAsync/
    /// SearchAlbumsAsync read from that same cache instead of re-walking the list. Invalidated
    /// on ConnectAsync, after PickFilesAsync, and when background residency is released.
    ///
    /// Per PHILOSOPHY.md §4.5: without the third await, BitDepth/SampleRate/Bitrate/SizeBytes
    /// stayed null on every local Track/Album, and AlbumMerger.CompareQuality's rules 2-3
    /// (bit depth, sample rate, bitrate/size) could never fire for local files at all -
    /// invisible in testing because skip-on-unknown (item 5) already made that degrade
    /// gracefully to "local wins the tie via source priority" rather than losing outright.
    /// This item is what lets rules 2-3 actually DECIDE something for local files, e.g. a
    /// 320kbps MP3 on USB correctly outranking a 128kbps MP3 on the same drive.
    ///
    /// Once fetched, these SAME per-file values also populate the Album built from this
    /// file's group (see BuildAlbum) - mirroring how Title/Artist/Year/ArtUri already flow
    /// from a group's first track onto its Album, and completing the additive Album model
    /// change item 5 started (Format was free then; the other four needed this fetch).
    ///
    /// VOLUME AVAILABILITY (Phase 6.5 item 7, PHILOSOPHY.md §4.6): implements
    /// IVolumeAwareSource so AlbumMerger's rule-0 reachability gate can exclude a copy that
    /// lives on an unplugged USB stick instead of ranking it (wrongly) as merely worse. The
    /// reframe that makes this cheap: never ask "is this FILE present," ask "is its VOLUME
    /// present" - a thousand tracks typically live on one or two volumes, so this is one
    /// probe, not a thousand. Two code paths populate _availableVolumes:
    ///   - BuildIndexAsync gets it for free: every file it successfully resolves via
    ///     GetFileAsync just proved its own volume reachable, so the volume-root set is
    ///     accumulated inline as the existing per-file loop runs, at zero extra awaits.
    ///   - ProbeVolumesAsync is the CHEAP re-probe (one resolve per DISTINCT volume,
    ///     using a ref already sitting in the in-memory index) for when a full rebuild
    ///     isn't warranted - specifically MusicLibrary.OnLeavingBackgroundAsync, since
    ///     backgrounding releases the heavy metadata index but retains one lightweight
    ///     reference per known volume for the return-to-foreground probe.
    /// Still deliberately NOT built on a DeviceWatcher/PortableStorageDevice. Half of §4.6's
    /// original reasoning is spent now (the capability IS declared, see the auto-discovery note
    /// above), but the other half stands on its own: probe-plus-LeavingBackground is correct
    /// without a watcher, and a watcher would only be an optimization - one whose Xbox behaviour
    /// is still unverified.
    /// </summary>
    public sealed class LocalFileSource : IMusicSource, IVolumeAwareSource, ILyricsSource, ISongEnumerationSource
    {
        private const string FutureAccessListPrefix = "usb-track-";
        private static readonly string[] SupportedExtensions = { ".flac", ".mp3", ".m4a", ".aac", ".ogg", ".opus", ".wav", ".alac" };

        // PHILOSOPHY.md §4.5's property-key table - fetched together in one
        // RetrievePropertiesAsync call per file (the "third await" in the class header).
        private static readonly string[] ExtendedPropertyKeys =
        {
            "System.Audio.SampleSize",
            "System.Audio.SampleRate",
            "System.Audio.EncodingBitrate",
            "System.Size",
        };

        public string SourceId { get; }
        public string DisplayName { get; }
        public string LyricsProviderId => "local-sidecar";
        public string LyricsProviderVersion => "1";

        private sealed class IndexedTrack
        {
            // Token for a picked file, path for an auto-discovered one - see LocalFileRef.
            public LocalFileRef Ref;
            // Copy the metadata needed by the browse projection once. Keeping
            // StorageFile and MusicProperties here pins WinRT objects for every file,
            // defeats paged enumeration's residency bound, and repeats property reads.
            public string Title = string.Empty;
            public string Artist = string.Empty;
            public string Album = string.Empty;
            public uint Year;
            public uint TrackNumber;
            public TimeSpan Duration;
            public AudioFormat Format;

            // From ExtendedPropertyKeys - independently nullable per field because a real
            // file can have some of these missing from the property system even when others
            // are present (e.g. a format Windows can size but not bit-rate-tag), and
            // AlbumMerger's skip-on-unknown is written per-field for exactly this reason.
            public int? BitDepth;
            public int? SampleRate;
            public int? Bitrate;
            public long? SizeBytes;

            // Item 7 (§4.6): StorageFile.Path, captured once here (it's already in hand from
            // the GetFileAsync above) rather than re-read from File.Path everywhere it's
            // needed. Null on the rare provider that doesn't expose a real filesystem path.
            public string? Path;

            // Phase 7a - backs Album.DateCreated ("Recently Added" sort). StorageFile.DateCreated
            // is a plain synchronous property (no extra await beyond the GetFileAsync already
            // done above), so unlike BitDepth/SampleRate/Bitrate this costs nothing extra to
            // capture. Semantically "when this file was created on this filesystem" - for a
            // USB drive that's normally "when it was copied/ripped onto it," a reasonable
            // proxy for "recently added" in the absence of the app maintaining its own
            // first-seen bookkeeping.
            public DateTimeOffset DateCreated;
        }

        // Built once by GetOrBuildIndexAsync, reused by every other method. _indexBuild
        // coalesces concurrent callers onto the same in-flight build rather than each
        // kicking off its own redundant walk of the FutureAccessList.
        private sealed class LocalIndex
        {
            public LocalIndex(List<IndexedTrack> tracks, Dictionary<string, List<IndexedTrack>> albums)
            {
                Tracks = tracks;
                Albums = albums;
            }

            public List<IndexedTrack> Tracks { get; }
            public Dictionary<string, List<IndexedTrack>> Albums { get; }
        }

        private sealed class IndexBuild
        {
            public IndexBuild(Task<LocalIndex> task) => Task = task;
            public Task<LocalIndex> Task { get; }
            public int Waiters; // guarded by _indexLock
        }

        private readonly object _indexLock = new();
        // A retired WinRT request may ignore cancellation until it completes.
        // Keep new builds behind this gate even after invalidating the task handle.
        private readonly SemaphoreSlim _indexBuildGate = new(1, 1);
        private LocalIndex? _index;
        private IndexBuild? _indexBuild;
        private CancellationTokenSource _indexLifetime = new();
        private int _indexGeneration;
        // Keep only lightweight references for the foreground reachability probe.
        private Dictionary<string, LocalFileRef>? _volumeReferences;
        private int _probeGeneration;

        // Item 7 (§4.6): the volume-root set as of the last successful BuildIndexAsync or
        // ProbeVolumesAsync, whichever ran more recently. Null means "never determined this
        // session" - IsReachable treats that as optimistic-true (§4.4's skip-on-unknown
        // principle), not as "nothing is reachable". Always atomically replaced wholesale,
        // never mutated in place once published - the same pattern SourceEntry.Albums uses
        // in MusicLibrary.cs, and for the same reason: a plain volatile reference swap is
        // enough synchronization when readers only ever see a fully-built set.
        private volatile HashSet<string>? _availableVolumes;

        public LocalFileSource(string sourceId = "usb", string displayName = "USB / Local Files")
        {
            SourceId = sourceId;
            DisplayName = displayName;
        }

        /// <summary>
        /// Call from a UI action (e.g. "Add music from USB" button) - this is the actual
        /// picker flow, not something you can trigger silently in the background.
        /// </summary>
        public async Task<int> PickFilesAsync()
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.List,
                SuggestedStartLocation = PickerLocationId.ComputerFolder,
            };
            foreach (var ext in SupportedExtensions) picker.FileTypeFilter.Add(ext);

            var picked = await picker.PickMultipleFilesAsync();
            var added = 0;
            foreach (var file in picked)
            {
                var token = FutureAccessListPrefix + Guid.NewGuid().ToString("N");
                StorageApplicationPermissions.FutureAccessList.Add(file, token);
                added++;
            }

            if (added > 0) InvalidateIndex(); // new files won't show up until the next rebuild
            return added;
        }

        public Task<bool> ConnectAsync(CancellationToken ct = default)
        {
            InvalidateIndex(); // picks may have changed (or a drive may have been unplugged) since last connect
            return Task.FromResult(true);
        }

        public async Task<IReadOnlyList<Album>> GetAlbumsAsync(int offset, int limit, CancellationToken ct = default)
        {
            var index = await GetOrBuildIndexAsync(ct);
            // Group once per index, and materialize only the requested album page.
            return index.Albums.Skip(offset).Take(limit)
                .Select(g => BuildAlbum(g.Key, g.Value)).ToList();
        }

        public async Task<IReadOnlyList<Track>> GetAlbumTracksAsync(string albumId, CancellationToken ct = default)
        {
            var targetKey = Uri.UnescapeDataString(albumId.Substring(SourceId.Length + 1));
            var index = await GetOrBuildIndexAsync(ct);

            if (!index.Albums.TryGetValue(targetKey, out var tracks)) return Array.Empty<Track>();
            return tracks.Select(BuildTrack)
                .OrderBy(t => t.TrackNumber ?? 0)
                .ToList();
        }

        // Naive linear scan over the (now cached) full index - fine for a few hundred
        // local albums; revisit if this ever needs to scale further.
        public async Task<IReadOnlyList<Album>> SearchAlbumsAsync(string query, CancellationToken ct = default)
        {
            var all = await GetAlbumsAsync(0, int.MaxValue, ct);
            if (string.IsNullOrWhiteSpace(query)) return all;
            return all.Where(a =>
                a.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                a.Artist.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
            ).ToList();
        }

        /// <summary>
        /// Phase E1 - the same naive scan as SearchAlbumsAsync above, one level down. Capped at
        /// 25 to match what the remote sources return, so the search surface gets a comparable
        /// slice from every source rather than a local one that dwarfs the others.
        ///
        /// Filters on IndexedTrack, not on a built Track, so an untagged library doesn't
        /// allocate a full Track per file just to discard it. The title comparison repeats
        /// BuildTrack's DisplayName fallback deliberately: a file with no Title tag is matched
        /// on the filename the user will actually see in the results, and filtering on the raw
        /// (empty) tag instead would make exactly those files unfindable - the ones most likely
        /// to be searched for by name.
        /// </summary>
        public async Task<IReadOnlyList<Track>> SearchTracksAsync(string query, CancellationToken ct = default)
        {
            var index = await GetOrBuildIndexAsync(ct);
            if (string.IsNullOrWhiteSpace(query)) return Array.Empty<Track>();

            // Pattern rather than string.IsNullOrEmpty deliberately: on this target's
            // netstandard2.0 surface IsNullOrEmpty has no [NotNullWhen(false)] annotation, so it
            // does not narrow null-state and the IndexOf below warns CS8602. Don't "simplify"
            // this back - the pattern is what makes the nullable analysis correct here.
            static bool Contains(string? haystack, string needle) =>
                haystack is { Length: > 0 } && haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

            var matches = new List<Track>();
            foreach (var t in index.Tracks)
            {
                ct.ThrowIfCancellationRequested();

                if (Contains(t.Title, query) || Contains(t.Artist, query) || Contains(t.Album, query))
                {
                    matches.Add(BuildTrack(t));
                    if (matches.Count >= 25) break;
                }
            }
            return matches;
        }

        /// <summary>
        /// R2's fast path (ISongEnumerationSource) - the in-memory index is already fully built
        /// by GetOrBuildIndexAsync, so this is a sort plus a page with no extra I/O, same shape as
        /// SearchAlbumsAsync's "load once, filter/slice in memory" pattern above.
        ///
        /// Sorted by Title (OrdinalIgnoreCase) then Id (Ordinal) - the same tiebreak discipline as
        /// every other sort in this app, and the collation MusicLibrary's fallback projection and
        /// MediaBrowserSourceBase.GetSongsAsync's server-side SortName both use. See
        /// ISongEnumerationSource's header: the two paths must agree, or a library's Songs tab
        /// would order rows differently depending on which one served it.
        /// </summary>
        public async Task<IReadOnlyList<Track>> GetSongsAsync(int offset, int limit, CancellationToken ct = default)
        {
            var index = await GetOrBuildIndexAsync(ct);
            var sorted = index.Tracks
                .Select(BuildTrack)
                .OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.Id, StringComparer.Ordinal)
                .ToList();
            return sorted.Skip(offset).Take(limit).ToList();
        }

        // No file resolution needed here anymore (Phase 6) - PlaybackEngine.CreateMediaSourceAsync
        // resolves the actual StorageFile itself when it's ready to build the MediaSource, so
        // this just needs to hand back a Uri carrying the token, synchronously.
        public Task<Uri> ResolveStreamUriAsync(Track track, CancellationToken ct = default)
            => Task.FromResult(LocalFileUri.Build(RefFromTrackId(track.Id)));

        // A local file is always played as itself - no server in the loop to transcode it.
        public StreamFormatInfo DescribeStreamFormat(Track track)
            => new StreamFormatInfo(false, $"{StreamFormatInfo.FormatLabel(track.Format)} (original file)");

        public Task<Uri?> ResolveArtUriAsync(Track track, int maxDimension, CancellationToken ct = default)
            => Task.FromResult<Uri?>(ArtCache.BuildLocalThumbnailUri(RefFromTrackId(track.Id)));

        /// <summary>
        /// Reads same-stem enhanced LRC, LRC, or plain-text lyrics beside the selected audio
        /// file. A picked token may not grant sibling access; that is a normal no-result, not
        /// a reason to widen filesystem capabilities or interfere with playback.
        /// </summary>
        public async Task<LyricDocument?> GetLyricsAsync(Track track, CancellationToken ct = default)
        {
            try
            {
                var audioFile = await RefFromTrackId(track.Id).ResolveAsync(ct);
                var folder = await audioFile.GetParentAsync().AsTask(ct);
                if (folder == null) return null;

                var extensions = new[] { ".lrc", ".elrc", ".txt" };
                foreach (var extension in extensions)
                {
                    ct.ThrowIfCancellationRequested();
                    StorageFile sidecar;
                    try
                    {
                        sidecar = await folder.GetFileAsync(audioFile.DisplayName + extension).AsTask(ct);
                    }
                    catch (System.IO.FileNotFoundException)
                    {
                        continue;
                    }

                    var buffer = await FileIO.ReadBufferAsync(sidecar).AsTask(ct);
                    var bytes = new byte[buffer.Length];
                    using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(bytes);
                    var document = LrcParser.ParseUtf8(
                        bytes,
                        new LrcParseOptions(
                            track.SourceId + "\n" + track.Id,
                            LyricsProviderId,
                            LyricsProviderVersion,
                            displayTitle: track.Title));
                    return document.Lines.Count > 0 ? document : null;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                // File-picker access can be scoped to the selected audio file only.
            }
            catch (System.IO.IOException)
            {
                // Removed drive or a sidecar disappearing between lookup and read.
            }
            catch (DecoderFallbackException)
            {
                // Sidecars are UTF-8 by contract; malformed bytes are a clean miss.
            }

            return null;
        }

        // --- IVolumeAwareSource (item 7, §4.6) ---

        /// <summary>
        /// The cheap re-probe: one GetFileAsync per DISTINCT volume already known from the
        /// in-memory index, not per file. Deliberately does NOT touch MusicProperties or the
        /// extended property set - this is "is the volume still there", not "re-read every
        /// tag", and the two must stay different costs or MusicLibrary.OnLeavingBackgroundAsync
        /// (which calls this on every foreground return) would be re-doing a full crawl's
        /// worth of work just to answer a yes/no question.
        ///
        /// No-op if BuildIndexAsync hasn't run successfully this session -
        /// there's nothing to group by volume yet, so IsReachable's optimistic default stays
        /// in force until a real crawl populates the index for the first time.
        /// </summary>
        public async Task ProbeVolumesAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Dictionary<string, LocalFileRef>? representative;
            int generation, probe;
            lock (_indexLock)
            {
                representative = _volumeReferences;
                generation = _indexGeneration;
                probe = ++_probeGeneration;
            }
            if (representative == null || representative.Count == 0) return;

            var available = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in representative)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    // Re-resolve via the reference, not a cached StorageFile - the whole
                    // point is to find out whether THAT still works right now, not to trust
                    // an object we resolved possibly hours ago.
                    await kvp.Value.ResolveAsync();
                    available.Add(kvp.Key);
                }
                catch
                {
                    // This volume's representative file is gone - excluded, not added. If
                    // it's back by the next probe (or the next full index rebuild), it's
                    // simply re-added then. Playback failover is the real safety net for any
                    // staleness in between (§4.6).
                }
            }

            ct.ThrowIfCancellationRequested();
            // A new index can publish during the same foreground generation. Its
            // successful file resolves (or a newer probe) supersede this observation.
            lock (_indexLock)
                if (generation == _indexGeneration && probe == _probeGeneration &&
                    ReferenceEquals(representative, _volumeReferences))
                    _availableVolumes = available;
        }

        /// <summary>
        /// Zero-I/O by construction - a HashSet lookup, per §4.6 ("Ranking asks a HashSet
        /// lookup. Zero I/O."). Called from MusicLibrary.BuildMerged, which runs on the UI
        /// thread; an await here would be a real bug, not just a style nit.
        /// </summary>
        public bool IsReachable(Album album)
        {
            if (string.IsNullOrEmpty(album.Path)) return true; // no path recorded - can't gate on a volume, default reachable
            var available = _availableVolumes;
            if (available == null) return true; // never probed this session - optimistic default, see field comment

            var root = System.IO.Path.GetPathRoot(album.Path);
            return string.IsNullOrEmpty(root) || available.Contains(root);
        }

        // --- internals ---

        // Track.Id is "{SourceId}:{encoded ref}". Ids written before the path form existed are
        // bare tokens and decode as such - LocalFileRef's encoding is append-only for exactly
        // this reason, since TrackListCache has these on disk already.
        private LocalFileRef RefFromTrackId(string trackId) => LocalFileRef.Decode(trackId.Substring(SourceId.Length + 1));

        internal void ReleaseIndex() => InvalidateIndex();

        private void InvalidateIndex()
        {
            CancellationTokenSource retired;
            lock (_indexLock)
            {
                _index = null;
                _indexBuild = null;
                _indexGeneration++;
                retired = _indexLifetime;
                _indexLifetime = new CancellationTokenSource();
            }
            CancellationCleanup.CancelAndDispose(retired);
        }

        private async Task<LocalIndex> GetOrBuildIndexAsync(CancellationToken ct)
        {
            IndexBuild build;
            int generation;
            lock (_indexLock)
            {
                ct.ThrowIfCancellationRequested();
                if (!AppForegroundState.IsForeground)
                    throw new OperationCanceledException("Local index is not resident.");
                if (_index != null) return _index;
                generation = _indexGeneration;
                if (_indexBuild == null || _indexBuild.Task.IsCompleted)
                {
                    // The first caller is not the owner of shared work. Cancel the
                    // builder only on invalidation or when its last waiter detaches.
                    var task = BuildIndexAsync(generation,
                        CancellationTokenSource.CreateLinkedTokenSource(_indexLifetime.Token));
                    _indexBuild = new IndexBuild(task);
                    // All callers may detach before a non-cancelable request fails.
                    _ = task.ContinueWith(t => { _ = t.Exception; },
                        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted |
                        TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
                build = _indexBuild;
                build.Waiters++;
            }

            try
            {
                var task = build.Task;
                if (!task.IsCompleted && ct.CanBeCanceled)
                {
                    var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using (ct.Register(() => canceled.TrySetResult(true)))
                    {
                        await Task.WhenAny(task, canceled.Task);
                        ct.ThrowIfCancellationRequested();
                    }
                }

                var result = await task;
                ct.ThrowIfCancellationRequested();
                lock (_indexLock)
                {
                    if (generation != _indexGeneration || !AppForegroundState.IsForeground)
                        throw new OperationCanceledException("Local index was retired.");
                }
                return result;
            }
            finally
            {
                CancellationTokenSource? retired = null;
                lock (_indexLock)
                {
                    build.Waiters--;
                    if (build.Waiters == 0 && ReferenceEquals(_indexBuild, build))
                    {
                        _indexBuild = null;
                        if (!build.Task.IsCompleted && _index == null)
                        {
                            // No one needs this scan anymore. Preserve the draining
                            // gate, but a later caller must get a fresh generation.
                            _indexGeneration++;
                            retired = _indexLifetime;
                            _indexLifetime = new CancellationTokenSource();
                        }
                    }
                }
                CancellationCleanup.CancelAndDispose(retired);
            }
        }

        private async Task<LocalIndex> BuildIndexAsync(int generation, CancellationTokenSource lifetime)
        {
            using var owner = lifetime;
            var ct = lifetime.Token;
            await _indexBuildGate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                lock (_indexLock)
                    if (generation != _indexGeneration || !AppForegroundState.IsForeground)
                        throw new OperationCanceledException("Local index was retired.");
                return await BuildIndexCoreAsync(generation, ct);
            }
            finally { _indexBuildGate.Release(); }
        }

        private async Task<LocalIndex> BuildIndexCoreAsync(int generation, CancellationToken ct)
        {
            var index = new List<IndexedTrack>();

            // Item 7 (§4.6): accumulated for free as the loops below already resolve every
            // file - a successful resolve IS proof that file's volume is
            // reachable right now, so there's no separate probe pass needed for a full build.
            var volumes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Dedup key across BOTH acquisition paths. A file the user picked through the
            // picker AND that also sits on a plugged-in removable drive would otherwise be
            // indexed twice, which is not a harmless duplicate: it becomes two tracks on an
            // album, and AlbumMerger can't cull it because both copies are from the same
            // source. Picked files win, because their token keeps working when the capability
            // path doesn't.
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in StorageApplicationPermissions.FutureAccessList.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (!entry.Metadata.StartsWith(FutureAccessListPrefix, StringComparison.Ordinal)) continue;

                StorageFile file;
                try
                {
                    file = await StorageApplicationPermissions.FutureAccessList.GetFileAsync(entry.Token);
                }
                catch
                {
                    continue; // token stale (drive unplugged) - skip rather than take down the whole index
                }

                await AddToIndexAsync(index, volumes, seenPaths, file, LocalFileRef.ForToken(entry.Token), ct);
            }

            // Auto-discovery, second so the dedup above is already populated with every picked
            // file. Re-walked on every build rather than remembered: the whole point is that
            // plugging a different drive in and refreshing Just Works, and a remembered list
            // would go stale the moment the drive's contents changed.
            await ScanRemovableDevicesAsync(MaxAutoScanFiles,
                file => AddToIndexAsync(index, volumes, seenPaths, file, LocalFileRef.ForPath(file.Path), ct), ct);

            var representative = new Dictionary<string, LocalFileRef>(StringComparer.OrdinalIgnoreCase);
            foreach (var track in index)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(track.Path)) continue;
                var root = System.IO.Path.GetPathRoot(track.Path);
                if (!string.IsNullOrEmpty(root) && !representative.ContainsKey(root))
                    representative[root] = track.Ref;
            }

            // This keeps one reference per track in its album group, rather than
            // reconstructing the entire grouping for every page/album lookup.
            var result = new LocalIndex(index, GroupByAlbum(index, ct));
            lock (_indexLock)
            {
                ct.ThrowIfCancellationRequested();
                if (generation != _indexGeneration || !AppForegroundState.IsForeground)
                    throw new OperationCanceledException("Local index was retired.");
                _index = result;
                _volumeReferences = representative;
                _availableVolumes = volumes;
                _indexBuild = null;
            }
            return result;
        }

        /// <summary>
        /// The per-file half of a build, shared by both acquisition paths so the tag-reading and
        /// failure policy can't drift between "picked" and "auto-discovered" files. Everything
        /// here was previously inline in BuildIndexAsync; the comments are its comments.
        /// </summary>
        private static async Task AddToIndexAsync(
            List<IndexedTrack> index,
            HashSet<string> volumes,
            HashSet<string> seenPaths,
            StorageFile file,
            LocalFileRef fileRef, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            // Captured and folded into `volumes` HERE, before any of the per-file
            // failures below might return past adding this file to the index. A file
            // that fails its music-property read below is still real and sitting on a
            // real, currently-present volume - excluding IT from the index must not also
            // throw away that reachability signal for its volume.
            string? path = string.IsNullOrEmpty(file.Path) ? null : file.Path;
            if (path != null)
            {
                if (!seenPaths.Add(path)) return; // already indexed via the other acquisition path
                var root = System.IO.Path.GetPathRoot(path);
                if (!string.IsNullOrEmpty(root)) volumes.Add(root);
            }

            MusicProperties props;
            try
            {
                props = await file.Properties.GetMusicPropertiesAsync();
            }
            catch
            {
                return; // unreadable/corrupt file - same treatment
            }

            ct.ThrowIfCancellationRequested();

            // Best-effort and separately caught from the await above: a file that
            // has normal tags but, for whatever reason, chokes on the raw property-system
            // query still belongs in the index - it just carries null quality hints,
            // which skip-on-unknown (item 5) already handles correctly. This must NOT
            // `return` past adding the track the way the failures above do.
            IDictionary<string, object> extended;
            try
            {
                extended = await file.Properties.RetrievePropertiesAsync(ExtendedPropertyKeys);
            }
            catch
            {
                extended = EmptyExtendedProperties;
            }

            ct.ThrowIfCancellationRequested();
            IndexedTrack track;
            try
            {
                var title = props.Title;
                track = new IndexedTrack
                {
                    Ref = fileRef,
                    Title = string.IsNullOrEmpty(title) ? file.DisplayName : title,
                    Artist = props.Artist,
                    Album = props.Album,
                    Year = props.Year,
                    TrackNumber = props.TrackNumber,
                    Duration = props.Duration,
                    Format = ExtensionToFormat(file.FileType),
                    BitDepth = GetInt32(extended, "System.Audio.SampleSize"),
                    SampleRate = GetInt32(extended, "System.Audio.SampleRate"),
                    Bitrate = GetInt32(extended, "System.Audio.EncodingBitrate"),
                    SizeBytes = GetInt64(extended, "System.Size"),
                    Path = path,
                    DateCreated = file.DateCreated,
                };
            }
            catch
            {
                // A projected property getter can itself fail after the async
                // query succeeds (e.g. the drive is unplugged). Skip this file.
                ct.ThrowIfCancellationRequested();
                return;
            }

            ct.ThrowIfCancellationRequested();
            index.Add(track);
        }

        // --- removable-device auto-discovery ---

        /// <summary>
        /// Bounds the walk. Not a product limit anyone should hit - it's a guard against a
        /// pathological drive (a symlink loop, a backup of another machine's whole disk) turning
        /// launch into an unbounded enumeration. Well clear of the ~1000-entry FutureAccessList
        /// cap this path exists to escape.
        /// </summary>
        private const int MaxAutoScanFiles = 20000;

        /// <summary>Same guard, one axis over. A music drive is nowhere near this deep.</summary>
        private const int MaxAutoScanDepth = 12;

        /// <summary>
        /// Cheap "should the app configure a local source at all?" probe, for App's first-launch
        /// path - stops at the first audio file it finds rather than walking the drive, so it
        /// costs a directory listing or two, not a crawl. The real enumeration happens later,
        /// inside the index build, where it belongs.
        /// </summary>
        public static async Task<bool> HasRemovableMusicAsync(CancellationToken ct = default)
            => await ScanRemovableDevicesAsync(1, _ => Task.CompletedTask, ct) > 0;

        // Bound file and child-folder lists before WinRT materializes them.
        // The original accepted-file cap and per-device depth remain unchanged.
        private const uint AutoScanPageSize = 128;

        private static async Task<int> ScanRemovableDevicesAsync(int maxFiles, Func<StorageFile, Task> visit, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            StorageFolder root;
            try { root = KnownFolders.RemovableDevices; }
            catch
            {
                ct.ThrowIfCancellationRequested();
                return 0; // unavailable capability, or device family without removable storage
            }

            return await PagedDirectoryWalk.VisitAsync<StorageFolder, StorageFile>(
                root, maxFiles, MaxAutoScanDepth, AutoScanPageSize,
                async (folder, offset, limit) => await folder.GetFoldersAsync(CommonFolderQuery.DefaultQuery, offset, limit),
                async (folder, offset, limit) => await folder.GetFilesAsync(CommonFileQuery.DefaultQuery, offset, limit),
                file => !string.IsNullOrEmpty(file.Path) &&
                    Array.IndexOf(SupportedExtensions, file.FileType.ToLowerInvariant()) >= 0,
                visit, ct);
        }

        private static readonly IDictionary<string, object> EmptyExtendedProperties = new Dictionary<string, object>();

        // RetrievePropertiesAsync hands back boxed values whose exact numeric CLR type isn't
        // guaranteed by the docs (observed as UInt32/UInt64 in practice) - Convert.ToInt32/64
        // goes through IConvertible rather than an unsafe cast, so any boxed integral type
        // converts correctly instead of throwing InvalidCastException on a type that wasn't
        // exactly the one guessed. A missing key or a genuinely null value both mean "unknown
        // for this file", not an error - same treatment as every other optional field here.
        //
        // The try/catch here (not just around the RetrievePropertiesAsync call above) matters:
        // this runs OUTSIDE that call's own try/catch, while building the IndexedTrack for
        // THIS file. An overflow or a genuinely uncoercible type on ONE property of ONE file
        // must degrade to "unknown", not throw out of the per-file loop and take the rest of
        // the index down with it - the same "one bad file doesn't cost you the whole scan"
        // rule GetFileAsync/GetMusicPropertiesAsync's own try/catches already enforce above.
        private static int? GetInt32(IDictionary<string, object> props, string key)
        {
            if (!props.TryGetValue(key, out var v) || v == null) return null;
            try { return Convert.ToInt32(v); }
            catch { return null; }
        }

        private static long? GetInt64(IDictionary<string, object> props, string key)
        {
            if (!props.TryGetValue(key, out var v) || v == null) return null;
            try { return Convert.ToInt64(v); }
            catch { return null; }
        }

        private static Dictionary<string, List<IndexedTrack>> GroupByAlbum(List<IndexedTrack> index, CancellationToken ct)
        {
            var grouped = new Dictionary<string, List<IndexedTrack>>();
            foreach (var t in index)
            {
                ct.ThrowIfCancellationRequested();
                // Retain the exact historical key, including raw untagged values.
                var key = $"{t.Artist}::{t.Album}";
                if (!grouped.TryGetValue(key, out var list))
                {
                    list = new List<IndexedTrack>();
                    grouped[key] = list;
                }
                list.Add(t);
            }
            return grouped;
        }

        private Album BuildAlbum(string albumKey, List<IndexedTrack> tracks)
        {
            var first = tracks[0];
            return new Album
            {
                Id = $"{SourceId}:{Uri.EscapeDataString(albumKey)}",
                SourceId = SourceId,
                Title = string.IsNullOrEmpty(first.Album) ? "(unknown album)" : first.Album,
                Artist = string.IsNullOrEmpty(first.Artist) ? "(unknown artist)" : first.Artist,
                Year = first.Year > 0 ? (int)first.Year : (int?)null,
                ArtUri = ArtCache.BuildLocalThumbnailUri(tracks[0].Ref), // first track's embedded art stands in for the album's
                TrackCount = tracks.Count, // was always 0 before Phase 6 - every call re-walked the list without ever counting
                // The extension was always free; the other three needed item 6's third
                // await per file (see class header) - all four now flow from this group's
                // first track, the same way Title/Artist/Year/ArtUri already do.
                Format = first.Format,
                BitDepth = tracks[0].BitDepth,
                SampleRate = tracks[0].SampleRate,
                Bitrate = tracks[0].Bitrate,
                SizeBytes = tracks[0].SizeBytes,
                Path = tracks[0].Path, // item 7 (§4.6) - volume-availability grouping, not a display field
                // Min, not tracks[0] like the fields above - GroupByAlbum's list order is just
                // FutureAccessList enumeration order, not meaningful, and an album's earliest
                // track's timestamp is the more defensible "when this album was added" signal
                // than an arbitrary one track's.
                DateCreated = tracks.Min(t => t.DateCreated),
            };
        }

        private Track BuildTrack(IndexedTrack t) => new Track
        {
            Id = $"{SourceId}:{t.Ref.Encode()}",
            SourceId = SourceId,
            Title = t.Title,
            Artist = t.Artist,
            Album = t.Album,
            TrackNumber = (int)t.TrackNumber,
            Duration = t.Duration,
            Format = t.Format,
            BitDepth = t.BitDepth,
            SampleRate = t.SampleRate,
            Bitrate = t.Bitrate,
            SizeBytes = t.SizeBytes,
            Path = t.Path,
            StreamUri = LocalFileUri.Build(t.Ref),
            ArtUri = ArtCache.BuildLocalThumbnailUri(t.Ref),
        };

        private static AudioFormat ExtensionToFormat(string ext) => ext.ToLowerInvariant() switch
        {
            ".flac" => AudioFormat.Flac,
            ".mp3" => AudioFormat.Mp3,
            ".m4a" or ".aac" => AudioFormat.Aac,
            ".ogg" => AudioFormat.Ogg,
            ".opus" => AudioFormat.Opus,
            ".wav" => AudioFormat.Wav,
            ".alac" => AudioFormat.Alac,
            _ => AudioFormat.Unknown,
        };
    }
}
