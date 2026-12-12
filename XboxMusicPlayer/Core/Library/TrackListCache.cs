using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Lanternfish.Core.Models;
using Lanternfish.Core.Sources;

namespace Lanternfish.Core.Library
{
    /// <summary>
    /// One track slot's ranked candidates within an opened album - the track-granularity
    /// analogue of AlbumMergeResult (AlbumMerger.cs). Candidates[0] == Primary, same contract.
    /// Not yet consumed by anything (PlaybackEngine's track-level failover isn't built) - this
    /// produces the ranked list a future failover fails over THROUGH, same division of labour
    /// AlbumMergeResult already documents for albums.
    /// </summary>
    public sealed class TrackMergeResult
    {
        public Track Primary { get; init; } = null!;

        /// <summary>All copies of this track found across the opened album's candidate sources, ranked best-first. Always contains at least Primary.</summary>
        public IReadOnlyList<Track> Candidates { get; init; } = Array.Empty<Track>();

        public bool HasMultipleSources => Candidates.Count > 1;
    }

    /// <summary>
    /// Phase 6.5 item 8 (see CHANGELOG.md / PHILOSOPHY.md §5.2-§5.3 and §4.7's "track-level lazily
    /// inside an opened album"). Two responsibilities sharing one file, same as LibraryIndex.cs
    /// - there's no UI-thread/dispatcher entanglement here to force the MusicLibrary/LibraryHost
    /// style split, so mixing WinRT persistence with plain logic in one file is the simpler
    /// correct shape, not a shortcut.
    ///
    /// 1. DISK CACHE - one small JSON file per (sourceId, albumId), written the first time that
    ///    source's copy of an album is opened. This is §5.2's sizing argument put into practice:
    ///    a 60k-track library is ~18MB of JSON, too much to snapshot eagerly the way LibraryIndex
    ///    snapshots the (much smaller) album index - so track lists are cached lazily, one album
    ///    at a time, only for albums a user actually opens. "A few hundred albums is plenty"
    ///    (§5.3) - DiskCacheMaxEntries below, count-based LRU exactly like ArtCache's disk tier
    ///    (§0/§5.3), evicted on write by last-write time.
    /// 2. TRACK-LEVEL MERGE - the grid only ever shows ONE tile for a merged album no matter how
    ///    many servers have a copy (AlbumMerger, album granularity). Opening that tile is where
    ///    §4.7's "playback fails over" and "queue never contains two copies of the same track"
    ///    actually need a per-TRACK ranked candidate list: if track 5 fails to stream from the
    ///    chosen source, a future PlaybackEngine needs to know which OTHER candidate source also
    ///    has a matching track 5 before it can fail over to it. This class produces that ranked
    ///    list - the actual failover mechanism is PlaybackEngine's job, not built yet, same
    ///    division of labour AlbumMerger's own header comment describes for albums.
    ///
    /// AlbumMerger.TracksMatch (title + §4.3's ±3s duration guard) is this class's tool for (2) -
    /// built ahead of time in item 5 specifically so the duration guard has exactly ONE
    /// implementation, not a second one written under deadline here. CompareQuality and
    /// BuildPriorityIndex are reused too (the latter made internal for exactly this), so a track
    /// and an album are ranked by the literal same §4.4 rules 1-4, just with QualityProfile
    /// extracted from a Track instead of an Album - "which copy of THIS TRACK wins" answers the
    /// same way "which copy of the ALBUM wins" already does, not a parallel set of rules that
    /// could drift from it.
    ///
    /// PERSISTED FIELDS, deliberately narrower than Track's full shape: Id/SourceId/Title/
    /// Artist/Album/DiscNumber/TrackNumber/Duration/Format/BitDepth/SampleRate/Bitrate/SizeBytes/
    /// PreferDirectStream round-trip. StreamUri, ArtUri, and Path do NOT - same "session-live,
    /// not persisted" precedent items 6/7 already set for Album.Path/quality hints, for a
    /// concrete reason each:
    ///   - StreamUri is exactly what Track.cs's own doc comment already warns about
    ///     ("remote sources may embed short-lived tokens... don't cache these long-term,
    ///     re-resolve per playback session") - and PlaybackEngine already never trusts a
    ///     Track's own StreamUri anyway, it always calls source.ResolveStreamUriAsync(track)
    ///     fresh before playing (see PlaybackEngine.cs). A cache-hit Track's StreamUri being
    ///     null costs nothing.
    ///   - ArtUri is the field the art-cache-key bug (fixed 2026-08-04 - see CHANGELOG.md) was ABOUT: Subsonic's
    ///     t=/s= and MediaBrowser's api_key rotate per session, so a URI persisted today could
    ///     be a dead/expired link next launch. Unlike StreamUri, today's UI code (BrowsePage's
    ///     LoadArtAsync) reads track.ArtUri directly rather than re-resolving it - flagging this
    ///     for whoever wires a cache-hit Track into an art-displaying view: call
    ///     source.ResolveArtUriAsync(track, cap) again rather than trusting a loaded Track's
    ///     ArtUri, which this class deliberately leaves null.
    ///   - Path is local-only and only ever used for volume-reachability grouping, which already
    ///     happens at ALBUM granularity via LocalFileSource.BuildIndexAsync/Album.Path - nothing
    ///     needs it at track granularity, so persisting it would be a schema bump for zero
    ///     behavioural benefit, the same call items 6/7 already made for the album snapshot.
    ///
    /// WHAT THIS CLASS DOES NOT DO: fetch anything on its own initiative, or decide WHICH
    /// candidate sources exist for an album - both come from the caller (an AlbumMergeResult
    /// plus a source-lookup delegate), the same seam style as ILibrarySnapshotStore/IUiScheduler
    /// in MusicLibrary.cs. That keeps MergeTracks itself (close to the parts of this codebase
    /// most prone to plausible-looking wrong code if rushed - PHILOSOPHY.md §4.4-4.5's merge
    /// comparer, MusicLibrary.cs's own threading note) pure and exercisable against fake Track lists with no
    /// Windows.Storage or live server involved - only LoadAsync/SaveAsync/DeleteAsync touch
    /// ApplicationData, exactly the same split LibraryIndex.cs already draws internally.
    /// GetMergedTracksAsync's resolveSource delegate means a caller with only one source in hand
    /// (no MusicLibrary registry involved at all - e.g. this item's own spike button) can pass
    /// `_ => mySource` just as easily as a real per-SourceId lookup; item 9 (SourceRegistry) is
    /// what will eventually give the real app a registry to build that delegate from.
    /// </summary>
    public static class TrackListCache
    {
        // Bump on ANY change to WriteTrack/ReadTrack's field set or the envelope fields below -
        // same self-invalidating contract as LibraryIndex.CurrentSchemaVersion, same reasoning.
        // v2 invalidates v1's MediaBrowser rows after Opus gained codec-aware mapping. Emby
        // can call the container "ogg" while MediaStreams[0].Codec is "opus"; keeping a v1
        // row would preserve AudioFormat.Ogg and silently bypass the Xbox transcode fallback.
        // This is disposable cache data, so a refetch is the migration.
        // v3 adds artItemId. A v2 row would have no art id, so a MediaBrowser track from it
        // would keep resolving art against its own song id - the 404 that left Now Playing
        // blank (2026-08-15). Refetching is what repairs it.
        // v4 adds discNumber. Refetch rather than flattening a multi-disc album from an old cache.
        private const int CurrentSchemaVersion = 4;

        private const string FolderName = "TrackListCache";

        // "A few hundred albums is plenty" (§5.3). Counts (sourceId, albumId) FILES, not
        // logical albums - a merged album opened with 3 live candidate sources costs up to 3
        // entries here in one open, the same per-item multiplication ArtCache's cap already
        // accounts for across its 2 decode caps.
        private const int DiskCacheMaxEntries = 300;

        // Evict down to this fraction of the cap rather than back to exactly the cap - see
        // ArtCache's identical constant for why (avoids re-sweeping the folder on every write
        // once the cache is sitting near the ceiling).
        private const double DiskCacheEvictToFraction = 0.9;

        // --- disk cache: one file per (sourceId, albumId) ---

        /// <summary>
        /// Null means "no usable cache entry" - never cached, corrupt file, or a schemaVersion
        /// from a different build. All three are a cache miss to the caller, never an error -
        /// same contract as LibraryIndex.LoadAsync.
        /// </summary>
        public static async Task<IReadOnlyList<Track>?> LoadAsync(string sourceId, string albumId, CancellationToken ct = default)
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                var folder = await GetFolderAsync();
                ct.ThrowIfCancellationRequested();
                string fileName = FileName(sourceId, albumId);
                if (!(await folder.TryGetItemAsync(fileName) is StorageFile file)) return null;

                ct.ThrowIfCancellationRequested();
                var buffer = await FileIO.ReadBufferAsync(file);
                ct.ThrowIfCancellationRequested();
                var raw = new byte[buffer.Length];
                using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(raw);

                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;

                if (!root.TryGetProperty("schemaVersion", out var versionEl) ||
                    versionEl.ValueKind != JsonValueKind.Number ||
                    versionEl.GetInt32() != CurrentSchemaVersion)
                {
                    // Shape changed since this file was written (or it's simply garbage) -
                    // delete it, same reasoning as LibraryIndex: a file this build can never
                    // re-validate shouldn't sit around forever counting against the LRU cap.
                    await TryDeleteAsync(folder, fileName);
                    return null;
                }

                ct.ThrowIfCancellationRequested();

                var tracks = new List<Track>();
                if (root.TryGetProperty("tracks", out var tracksEl) && tracksEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in tracksEl.EnumerateArray())
                    {
                        ct.ThrowIfCancellationRequested();
                        var track = ReadTrack(el);
                        if (track != null) tracks.Add(track); // skip just this row, not the whole cache entry - see ReadTrack
                    }
                }

                ct.ThrowIfCancellationRequested();
                return tracks;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                ct.ThrowIfCancellationRequested();
                return null; // any parse/read failure = treat as never-cached; the caller just re-fetches from the source
            }
        }

        /// <summary>
        /// Overwrites this (sourceId, albumId)'s cache entry wholesale. Best-effort: a failed
        /// write just means this album re-fetches from its source next time it's opened, same
        /// tradeoff as LibraryIndex.SaveAsync/ArtCache.WriteDiskAsync.
        /// </summary>
        public static async Task SaveAsync(string sourceId, string albumId, IReadOnlyList<Track> tracks, CancellationToken ct = default)
        {
            try
            {
                ct.ThrowIfCancellationRequested();

                var folder = await GetFolderAsync();
                using var ms = new MemoryStream();
                using (var writer = new Utf8JsonWriter(ms))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("schemaVersion", CurrentSchemaVersion);
                    writer.WriteString("sourceId", sourceId);
                    writer.WriteString("albumId", albumId);
                    writer.WriteString("generatedAtUtc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    writer.WriteStartArray("tracks");
                    foreach (var track in tracks)
                    {
                        ct.ThrowIfCancellationRequested();
                        WriteTrack(writer, track);
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                ct.ThrowIfCancellationRequested();
                // Once the destination is created, finish its write; cancellation must
                // not deliberately leave a truncated cache entry.
                var file = await folder.CreateFileAsync(FileName(sourceId, albumId), CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBytesAsync(file, ms.ToArray());
                ct.ThrowIfCancellationRequested();
                await EvictIfOverCapAsync(folder, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Best-effort - see summary above.
            }
        }

        /// <summary>Explicit invalidation for when a source is removed (mirrors LibraryIndex.DeleteAsync) - not called by anything yet.</summary>
        public static async Task DeleteAsync(string sourceId, string albumId)
        {
            try
            {
                var folder = await GetFolderAsync();
                await TryDeleteAsync(folder, FileName(sourceId, albumId));
            }
            catch
            {
                // Best-effort - an orphaned cache file just sits unread until this exact (sourceId, albumId) is opened again.
            }
        }

        // --- envelope helpers ---

        private static async Task<StorageFolder> GetFolderAsync()
            => await ApplicationData.Current.LocalCacheFolder.CreateFolderAsync(FolderName, CreationCollisionOption.OpenIfExists);

        // MD5-hashed, not escaped-and-concatenated like LibraryIndex's sourceId-only filename -
        // albumId is unbounded user data (an artist/title pair, or a local FutureAccessList
        // token) rather than a short controlled string, so a raw EscapeDataString could produce
        // a filename long enough to trip Windows path-length limits. Same non-security MD5 use
        // as ArtCache.DiskFileNameBase; length-prefixing both fields before hashing rules out a
        // sourceId/albumId pair concatenating to the same string as a different pair, the same
        // collision-avoidance ArtCache's BuildIdentityKey already relies on.
        private static string FileName(string sourceId, string albumId)
        {
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(Encoding.UTF8.GetBytes($"{sourceId.Length}:{sourceId}/{albumId.Length}:{albumId}"));
            var sb = new StringBuilder(hash.Length * 2 + 5);
            foreach (var b in hash) sb.Append(b.ToString("x2"));
            sb.Append(".json");
            return sb.ToString();
        }

        private static async Task TryDeleteAsync(StorageFolder folder, string fileName)
        {
            if (await folder.TryGetItemAsync(fileName) is StorageFile file) await file.DeleteAsync();
        }

        /// <summary>
        /// Count-based LRU sweep, run after every write (i.e. every cache miss) - identical
        /// shape to ArtCache.EvictDiskIfOverCapAsync, just against this folder/cap. Recency is
        /// last-WRITE time, not last-access time, for the same reason ArtCache uses it: a hit
        /// never re-touches the file, so "least recently (re)cached" is what's actually cheap to
        /// track, and an album still being opened regularly just never needs a fresh write in
        /// the first place.
        /// </summary>
        private static async Task EvictIfOverCapAsync(StorageFolder folder, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var files = await folder.GetFilesAsync();
            ct.ThrowIfCancellationRequested();
            if (files.Count <= DiskCacheMaxEntries) return;

            var withDates = new List<(StorageFile File, DateTimeOffset Modified)>(files.Count);
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var props = await file.GetBasicPropertiesAsync();
                    withDates.Add((file, props.DateModified));
                }
                catch
                {
                    // Can't read this file's properties - skip it this sweep rather than fail the whole pass over one bad entry.
                }
            }
            withDates.Sort((a, b) => a.Modified.CompareTo(b.Modified));

            int targetCount = (int)(DiskCacheMaxEntries * DiskCacheEvictToFraction);
            int toDelete = withDates.Count - targetCount;
            for (int i = 0; i < toDelete; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await withDates[i].File.DeleteAsync();
                }
                catch
                {
                    // Best-effort: a stray undeleted file just counts against the cap again next sweep.
                }
            }
        }

        // --- per-track (de)serialization ---

        private static void WriteTrack(Utf8JsonWriter writer, Track track)
        {
            writer.WriteStartObject();
            writer.WriteString("id", track.Id);
            writer.WriteString("sourceId", track.SourceId);
            writer.WriteString("title", track.Title);
            writer.WriteString("artist", track.Artist);
            writer.WriteString("album", track.Album);
            if (track.DiscNumber.HasValue) writer.WriteNumber("discNumber", track.DiscNumber.Value);
            if (track.TrackNumber.HasValue) writer.WriteNumber("trackNumber", track.TrackNumber.Value);
            writer.WriteNumber("durationTicks", track.Duration.Ticks);
            writer.WriteString("format", track.Format.ToString());
            if (track.BitDepth.HasValue) writer.WriteNumber("bitDepth", track.BitDepth.Value);
            if (track.SampleRate.HasValue) writer.WriteNumber("sampleRate", track.SampleRate.Value);
            if (track.Bitrate.HasValue) writer.WriteNumber("bitrate", track.Bitrate.Value);
            if (track.SizeBytes.HasValue) writer.WriteNumber("sizeBytes", track.SizeBytes.Value);
            writer.WriteBoolean("preferDirectStream", track.PreferDirectStream);
            // ArtItemId IS persisted, unlike ArtUri: it is a plain backend item id with no
            // session token in it and no expiry, so a cache-hit Track can still resolve fresh
            // art through ResolveArtUriAsync. That is the whole reason it exists as an id
            // rather than a URI - see Track.ArtItemId.
            if (!string.IsNullOrEmpty(track.ArtItemId)) writer.WriteString("artItemId", track.ArtItemId);
            // StreamUri / ArtUri / Path deliberately omitted - see class header.
            writer.WriteEndObject();
        }

        // Id/SourceId are the load-bearing identity fields (Track.Id composition, playback
        // resolution) - a row missing either is unusable, so it's dropped rather than defaulted,
        // same "skip just this row" philosophy LibraryIndex.ReadAlbum already uses.
        private static Track? ReadTrack(JsonElement el)
        {
            if (!el.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) return null;
            if (!el.TryGetProperty("sourceId", out var sourceIdEl) || sourceIdEl.ValueKind != JsonValueKind.String) return null;

            AudioFormat format = AudioFormat.Unknown;
            if (el.TryGetProperty("format", out var fmtEl) && fmtEl.ValueKind == JsonValueKind.String &&
                Enum.TryParse<AudioFormat>(fmtEl.GetString() ?? string.Empty, out var parsedFormat))
            {
                format = parsedFormat;
            }

            return new Track
            {
                Id = idEl.GetString()!,
                SourceId = sourceIdEl.GetString()!,
                Title = el.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String
                    ? t.GetString()! : "(unknown track)",
                Artist = el.TryGetProperty("artist", out var a) && a.ValueKind == JsonValueKind.String
                    ? a.GetString()! : string.Empty,
                Album = el.TryGetProperty("album", out var al) && al.ValueKind == JsonValueKind.String
                    ? al.GetString()! : string.Empty,
                DiscNumber = el.TryGetProperty("discNumber", out var disc) && disc.ValueKind == JsonValueKind.Number
                    ? disc.GetInt32() : (int?)null,
                TrackNumber = el.TryGetProperty("trackNumber", out var tn) && tn.ValueKind == JsonValueKind.Number
                    ? tn.GetInt32() : (int?)null,
                Duration = el.TryGetProperty("durationTicks", out var d) && d.ValueKind == JsonValueKind.Number
                    ? TimeSpan.FromTicks(d.GetInt64()) : TimeSpan.Zero,
                Format = format,
                BitDepth = el.TryGetProperty("bitDepth", out var bd) && bd.ValueKind == JsonValueKind.Number
                    ? bd.GetInt32() : (int?)null,
                SampleRate = el.TryGetProperty("sampleRate", out var sr) && sr.ValueKind == JsonValueKind.Number
                    ? sr.GetInt32() : (int?)null,
                Bitrate = el.TryGetProperty("bitrate", out var br) && br.ValueKind == JsonValueKind.Number
                    ? br.GetInt32() : (int?)null,
                SizeBytes = el.TryGetProperty("sizeBytes", out var sz) && sz.ValueKind == JsonValueKind.Number
                    ? sz.GetInt64() : (long?)null,
                PreferDirectStream = !(el.TryGetProperty("preferDirectStream", out var pds) && pds.ValueKind == JsonValueKind.False),
                ArtItemId = el.TryGetProperty("artItemId", out var ai) && ai.ValueKind == JsonValueKind.String
                    ? ai.GetString() : null,
                // StreamUri/ArtUri/Path stay at Track's own defaults (null) - never persisted, see class header.
            };
        }

        // --- track-level merge (item 8's use of AlbumMerger.TracksMatch) ---

        /// <summary>
        /// Merges already-fetched track lists from an opened album's candidate sources into a
        /// ranked-per-slot result, in PRIMARY's track order - the primary candidate defines
        /// "what track 1 is" for display purposes, other sources only ever contribute fallback
        /// copies of tracks primary already has. Pure function: no I/O, no Windows dependency,
        /// exercisable against fake Track lists.
        ///
        /// For each of primary's tracks, every OTHER source's list is scanned once for an
        /// AlbumMerger.TracksMatch hit (title + §4.3's ±3s duration guard). A match becomes a
        /// candidate, ranked alongside primary's own copy by the identical §4.4 rules 1-4
        /// AlbumMerger already uses for albums (CompareQuality + BuildPriorityIndex, reused
        /// rather than re-derived). A track with no match anywhere else is still returned as a
        /// singleton TrackMergeResult (Candidates.Count == 1) - "still show it", the same policy
        /// AlbumMerger's all-unreachable case uses, not an exclusion.
        /// </summary>
        public static IReadOnlyList<TrackMergeResult> MergeTracks(
            IReadOnlyList<Track> primaryTracks,
            IReadOnlyDictionary<string, IReadOnlyList<Track>> otherTracksBySourceId,
            IReadOnlyList<string> sourcePriorityOrder)
        {
            var priorityIndex = AlbumMerger.BuildPriorityIndex(sourcePriorityOrder);
            var results = new List<TrackMergeResult>(primaryTracks.Count);

            foreach (var primaryTrack in primaryTracks)
            {
                var slot = new List<Track> { primaryTrack };

                foreach (var kvp in otherTracksBySourceId)
                {
                    if (kvp.Key == primaryTrack.SourceId) continue; // that IS primary's own list - never double-add it

                    Track? match = null;
                    foreach (var candidate in kvp.Value)
                    {
                        if (!AlbumMerger.TracksMatch(primaryTrack, candidate)) continue;
                        match = candidate;
                        break; // first match wins - one source listing the same title/duration twice within an album is a data problem this isn't trying to solve
                    }
                    if (match != null) slot.Add(match);
                }

                slot.Sort((a, b) => CompareTracksBestFirst(a, b, priorityIndex));
                results.Add(new TrackMergeResult { Primary = slot[0], Candidates = slot });
            }

            return results;
        }

        // Identical shape to AlbumMerger.CompareAlbumsBestFirst, just with QualityProfile
        // extracted from a Track instead of an Album - see the class header for why that's
        // reuse, not a parallel rule set.
        private static int CompareTracksBestFirst(Track a, Track b, IReadOnlyDictionary<string, int> priorityIndex)
        {
            int quality = AlbumMerger.CompareQuality(QualityProfile.FromTrack(a), QualityProfile.FromTrack(b));
            if (quality != 0) return -quality; // higher quality sorts first -> negate for ascending sort

            int pa = priorityIndex.TryGetValue(a.SourceId, out var ia) ? ia : int.MaxValue;
            int pb = priorityIndex.TryGetValue(b.SourceId, out var ib) ? ib : int.MaxValue;
            if (pa != pb) return pa.CompareTo(pb);

            return string.CompareOrdinal(a.Id, b.Id); // total order safety net, same reasoning as AlbumMerger
        }

        // --- orchestration: cache-first fetch + merge for one opened album ---

        /// <summary>
        /// Top-level entry point for "the user opened this album". For PRIMARY plus every other
        /// candidate source in albumMergeResult, loads that source's track list from the disk
        /// cache above, falling back to resolveSource(sourceId).GetAlbumTracksAsync(albumId) on
        /// a miss and caching the result before returning. Then merges via MergeTracks.
        ///
        /// FAILURE POLICY, deliberately asymmetric: PRIMARY's fetch failing PROPAGATES - there's
        /// nothing to show for this album if the copy the grid is actually pointing at can't be
        /// listed, and the caller (an album-detail view) needs that exception to render its own
        /// error state rather than silently showing an empty list. Every OTHER candidate's fetch
        /// failing (including resolveSource returning null for it) is swallowed and that source
        /// is simply excluded from this round's merge - a second or third server being
        /// unreachable right now must not block opening the album at all (§1's P1), it only
        /// costs that source's tracks not being available as fallback candidates until it's
        /// reachable again.
        /// </summary>
        public static async Task<IReadOnlyList<TrackMergeResult>> GetMergedTracksAsync(
            AlbumMergeResult albumMergeResult,
            IReadOnlyList<string> sourcePriorityOrder,
            Func<string, IMusicSource?> resolveSource,
            CancellationToken ct = default)
        {
            var primaryAlbum = albumMergeResult.Primary;
            var primarySource = resolveSource(primaryAlbum.SourceId)
                ?? throw new InvalidOperationException($"No source registered for '{primaryAlbum.SourceId}' - can't open its primary album.");
            var primaryTracks = await GetOrFetchAsync(primarySource, primaryAlbum, ct).ConfigureAwait(false);

            var others = new Dictionary<string, IReadOnlyList<Track>>(StringComparer.Ordinal);
            foreach (var candidateAlbum in albumMergeResult.Candidates)
            {
                if (candidateAlbum.SourceId == primaryAlbum.SourceId) continue; // that's primaryTracks already (AlbumMergeResult guarantees Candidates[0] == Primary)
                if (others.ContainsKey(candidateAlbum.SourceId)) continue; // defensive - AlbumMerger never emits two Candidates from the same source for one group

                var source = resolveSource(candidateAlbum.SourceId);
                if (source == null) continue; // unresolvable - excluded, not fatal, see summary

                try
                {
                    others[candidateAlbum.SourceId] = await GetOrFetchAsync(source, candidateAlbum, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // This candidate's source is down right now - it just isn't available as a fallback for this round, see summary above.
                }
            }

            return MergeTracks(primaryTracks, others, sourcePriorityOrder);
        }

        private static async Task<IReadOnlyList<Track>> GetOrFetchAsync(IMusicSource source, Album album, CancellationToken ct)
        {
            var cached = await LoadAsync(source.SourceId, album.Id, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (cached != null) return cached;

            var fetched = await source.GetAlbumTracksAsync(album.Id, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            await SaveAsync(source.SourceId, album.Id, fetched, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return fetched;
        }
    }
}
