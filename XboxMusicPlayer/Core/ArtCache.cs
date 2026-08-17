using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media.Imaging;
using Lanternfish.Playback;

namespace Lanternfish.Core
{
    /// <summary>
    /// Two-tier album-art cache per CLAUDE.md's locked-decisions table: an in-memory LRU of
    /// decoded bitmaps (registered with MemoryPressureManager - cleared entirely on any
    /// pressure signal, since re-decoding from the disk tier is cheap) on top of a disk tier
    /// of raw downloaded bytes in ApplicationData.Current.LocalCacheFolder. Art is the #1
    /// background-memory consumer on Xbox (see PHILOSOPHY.md §1's two-regime model), so
    /// every decode goes through a capped BitmapImage.DecodePixelWidth - never decode at
    /// native resolution.
    ///
    /// KEYING (fixed 2026-08-04 - see CHANGELOG.md - was a live bug): both tiers key on
    /// caller-supplied STABLE IDENTITY (sourceId + itemId + decode cap), never on the art
    /// URI itself. Subsonic's URIs carry a t=/s= token salted with a fresh GUID every
    /// launch; MediaBrowser's carry api_key=AccessToken, which changes on
    /// re-authentication. Keying on the URI string meant the disk tier's hash differed
    /// every session, so it NEVER hit across launches - every album's art re-downloaded on
    /// every cold start, and because eviction didn't exist yet either, each launch wrote a
    /// second complete copy of the library's art under new filenames. Unbounded growth,
    /// invisible unless you went and counted files in LocalCacheFolder\ArtCache. The URI
    /// stays credential-bearing (it has to be, to actually download); only the cache key
    /// stopped being. Local embedded-art callers still pass identity too, even though that
    /// branch skips both tiers entirely (see IsLocalThumbnailUri) - keeps the signature
    /// uniform rather than making disk-tier participation implicit in which overload you
    /// happened to call.
    ///
    /// The disk tier now keys on (sourceId, itemId, cap) rather than sharing one raw-bytes
    /// file across both decode caps - a grid thumbnail and a now-playing image of the same
    /// album's art are stored as two files. That's the locked shape per CLAUDE.md's
    /// locked-decisions table ("SourceId + raw item id + cap"), not an oversight: it keeps the disk key's shape
    /// identical to the memory tier's, and the duplication is cheap (bounded by the LRU
    /// below) next to the correctness win of never-hitting going away.
    ///
    /// THREAD AFFINITY: BitmapImage is a XAML DependencyObject; GetAsync must be called
    /// from the UI thread (an event handler, a bound property getter, etc.) and nothing in
    /// this file uses ConfigureAwait(false) - that's deliberate. The network/disk work
    /// underneath is genuinely async, but only the final decode step actually needs UI-
    /// thread affinity, and keeping every await on the default (context-capturing) path is
    /// what makes that automatic instead of a source of RPC_E_WRONG_THREAD bugs later.
    ///
    /// Disk tier now has count-based LRU eviction (§0/§5.3 - "given eviction" once the key
    /// is stable). Recency is approximated by each file's last-WRITE time, not last-access
    /// time: touching every file on every cache HIT would mean extra disk I/O on the common
    /// path just to maintain an ordering, and NTFS doesn't reliably track last-access-time
    /// by default anyway. So this evicts "least recently (re)downloaded," not "least
    /// recently viewed" - a fine approximation, since an item that's still being viewed
    /// keeps getting served from disk without ever needing a fresh download/write in the
    /// first place. The entry count is tracked incrementally in memory (_diskEntryCount),
    /// NOT by re-listing the folder on every write - a real 4,288-album Emby crawl proved
    /// that was catastrophic (2026-08-05, see EvictDiskIfOverCapAsync's own header for the
    /// full story). A full listing only happens once per process (to seed the count) and
    /// again only when a sweep actually runs (over cap), and at most one sweep runs at a
    /// time. The sweep evicts down to a margin below the cap rather than back to exactly
    /// the cap, so crossing the cap once doesn't force another full listing on every
    /// subsequent write while the library's art settles near the ceiling.
    /// </summary>
    public sealed class ArtCache
    {
        public const int GridDecodeCap = 300;        // §2: 300px grid
        public const int NowPlayingDecodeCap = 1080;  // §2: 1080px now-playing

        // ~24MB of decoded pixels. Placeholder - tune against real telemetry in Phase 8
        // (Xbox Device Portal memory graphs), not guessed here.
        private const long MemoryBudgetBytes = 24 * 1024 * 1024;

        // Count-based, not byte-based, per HANDOFF §2's "count-LRU evicted" phrasing -
        // simpler than tracking per-file size for a real budget, and disk isn't the scarce
        // resource here the way RAM is (see the class header). Placeholder like the memory
        // budget above - tune against real telemetry once a real library has run for a
        // while, not guessed precisely here. 3000 files at 2 caps/item is room for ~1500
        // distinct items' art resident at once, comfortably more than one screen's worth.
        private const int DiskCacheMaxEntries = 3000;

        // Sweep evicts down to this fraction of the cap, not back to exactly the cap - see
        // the class header's eviction paragraph for why (avoids re-sweeping every write).
        private const double DiskCacheEvictToFraction = 0.9;

        // Embedded local-file art (Phase 6) has no natural URL the way Subsonic/Jellyfin/
        // Emby art does - LocalFileSource still needs to hand back a Uri to satisfy
        // IMusicSource.ResolveArtUriAsync's contract, so this scheme is that stand-in.
        // GetAsync recognizes it and skips the disk-download tiers entirely (see below);
        // only ArtCache builds/reads this scheme, mirroring how only PlaybackEngine reads
        // LocalFileUri's streaming equivalent.
        private const string LocalThumbnailScheme = "winrt-local-thumbnail";

        public static Uri BuildLocalThumbnailUri(LocalFileRef fileRef)
            => new Uri($"{LocalThumbnailScheme}:///{Uri.EscapeDataString(fileRef.Encode())}");

        /// <summary>
        /// Lets other components (PlaybackEngine, for SMTC thumbnail wiring) recognize this
        /// scheme without needing to know its literal string or how to parse it.
        /// </summary>
        public static bool IsLocalThumbnailUri(Uri uri) => uri.Scheme == LocalThumbnailScheme;

        private readonly HttpClient _http;
        private readonly LinkedList<string> _lruOrder = new();
        private readonly Dictionary<string, LinkedListNode<string>> _lruNodes = new();
        private readonly Dictionary<string, (BitmapImage Bitmap, long ApproxBytes)> _memory = new();
        private long _memoryBytes;

        // Disk-tier entry count, tracked in memory instead of re-listing the folder on
        // every write (see EvictDiskIfOverCapAsync's own header for why that used to be
        // catastrophic at scale). Null until the first disk write of this process's
        // lifetime, which seeds it with ONE cheap GetFilesAsync().Count (no per-file
        // property reads - see EnsureDiskEntryCountAsync). Every UI-thread-affine method in
        // this class already assumes single-threaded reentrancy (see _memory/_lruOrder
        // above), so a plain nullable long and bool are fine here too - no lock needed.
        private long? _diskEntryCount;
        private bool _evictionInProgress;

        // Caps how many art downloads are in flight at once. Before this, every art load
        // fired its own GET the instant it was asked for, with nothing anywhere in the app
        // bounding the total - a 4,288-album Emby crawl (2026-08-05) therefore opened
        // thousands of concurrent connections against a home-bandwidth server. That is the
        // measured cause of the 1,535 zero-byte files found in this cache: connections that
        // returned a 200 and then truncated, which DownloadAsync now also rejects
        // defensively. Six is chosen to sit near a browser's classic per-host limit - high
        // enough that art still fills in faster than a person can scan a grid, low enough
        // that each connection gets real bandwidth instead of thousands splitting it into
        // uselessly thin, timeout-prone slices.
        //
        // This bounds CONCURRENCY, not TOTAL WORK. Nothing here stops all 4,288 downloads
        // from eventually completing, because AlbumTileViewModel starts a load in its
        // constructor for every album in the library rather than only for on-screen tiles -
        // see HANDOFF.md's large-library entry. Fixing that is a separate change; this one
        // is about not melting the connection.
        private const int MaxConcurrentDownloads = 6;
        private readonly SemaphoreSlim _downloadGate = new(MaxConcurrentDownloads, MaxConcurrentDownloads);

        public ArtCache(HttpClient? httpClient = null)
        {
            _http = httpClient ?? new HttpClient();
        }

        /// <summary>Wires this cache's memory tier into the app-wide pressure manager.</summary>
        public void RegisterWith(MemoryPressureManager manager) => manager.RegisterTrimCallback(Trim);

        /// <summary>
        /// sourceId/itemId identify the owning IMusicSource and the track/album whose art
        /// this is - the STABLE cache key (see class header). artUri is only ever used to
        /// actually fetch the bytes (network GET or local-thumbnail token), never as a key.
        /// </summary>
        public async Task<BitmapImage?> GetAsync(Uri? artUri, int maxDimension, string sourceId, string itemId, CancellationToken ct = default)
        {
            if (artUri == null) return null;

            string memKey = BuildIdentityKey(sourceId, itemId, maxDimension);
            if (_memory.TryGetValue(memKey, out var hit))
            {
                Touch(memKey);
                return hit.Bitmap;
            }

            // Local embedded art skips the disk/download tiers entirely - the source file
            // is already sitting on disk, so caching a second raw copy of its embedded
            // picture would just be wasted space for zero benefit (nothing to amortize;
            // there's no network round-trip to save).
            var bitmap = IsLocalThumbnailUri(artUri)
                ? await DecodeLocalThumbnailAsync(artUri, maxDimension)
                : await DecodeRemoteAsync(artUri, maxDimension, sourceId, itemId, ct);
            if (bitmap == null) return null;

            StoreInMemory(memKey, bitmap, maxDimension);
            return bitmap;
        }

        // Length-prefixes each field before joining so two different (sourceId, itemId)
        // pairs can never concatenate to the same string - e.g. sourceId="a"+itemId="b1"
        // vs sourceId="ab"+itemId="1" would otherwise collide. Shared by the memory-tier
        // key and the disk-tier filename hash below.
        private static string BuildIdentityKey(string sourceId, string itemId, int maxDimension)
            => $"{sourceId.Length}:{sourceId}/{itemId.Length}:{itemId}/{maxDimension}";

        /// <summary>
        /// Read-only lookup for a caller that must never trigger a network fetch - built for
        /// TrackInfoPage (ROADMAP.md's former Delegate-now #1 / spec §5.6's deviation note),
        /// whose own header promises it "deliberately performs no lookup." Checks the memory
        /// tier, then the disk tier (local file read only - no DownloadAsync call); returns
        /// null on a genuine miss rather than reaching the network. A disk hit is promoted
        /// into the memory tier exactly like GetAsync, so a second call for the same identity
        /// doesn't pay disk I/O twice. artUri is deliberately not a parameter: the whole point
        /// is this never downloads, so there is nothing to fetch a miss with.
        /// </summary>
        public async Task<BitmapImage?> TryGetCachedAsync(int maxDimension, string sourceId, string itemId)
        {
            string memKey = BuildIdentityKey(sourceId, itemId, maxDimension);
            if (_memory.TryGetValue(memKey, out var hit))
            {
                Touch(memKey);
                return hit.Bitmap;
            }

            byte[]? raw = await ReadDiskAsync(sourceId, itemId, maxDimension);
            if (raw == null) return null;

            var bitmap = await DecodeCappedAsync(raw, maxDimension);
            if (bitmap == null) return null;

            StoreInMemory(memKey, bitmap, maxDimension);
            return bitmap;
        }

        private async Task<BitmapImage?> DecodeRemoteAsync(Uri artUri, int maxDimension, string sourceId, string itemId, CancellationToken ct)
        {
            byte[]? raw = await ReadDiskAsync(sourceId, itemId, maxDimension);
            if (raw == null)
            {
                raw = await DownloadAsync(artUri, ct);
                if (raw == null) return null;
                await WriteDiskAsync(sourceId, itemId, maxDimension, raw);
            }
            return await DecodeCappedAsync(raw, maxDimension);
        }

        // GetThumbnailAsync(ThumbnailMode.MusicView, ...) taps the same Windows shell
        // property/thumbnail providers LocalFileSource's MusicProperties reading already
        // relies on (see that class's header) - works for embedded FLAC/ID3 pictures.
        // Absent embedded art, Windows can hand back a generic placeholder glyph instead of
        // failing outright, so Type/Size are checked explicitly rather than treating "got a
        // thumbnail object back" as "found real art."
        private static async Task<BitmapImage?> DecodeLocalThumbnailAsync(Uri artUri, int maxDimension)
        {
            try
            {
                var fileRef = LocalFileRef.Decode(Uri.UnescapeDataString(artUri.AbsolutePath.TrimStart('/')));
                var file = await fileRef.ResolveAsync();
                var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.MusicView, (uint)maxDimension);
                if (thumbnail == null || thumbnail.Type != ThumbnailType.Image || thumbnail.Size == 0)
                {
                    return null; // no embedded art - not an error, just nothing to show
                }

                var bitmap = new BitmapImage
                {
                    DecodePixelType = DecodePixelType.Physical,
                    DecodePixelWidth = maxDimension,
                };
                await bitmap.SetSourceAsync(thumbnail);
                return bitmap;
            }
            catch
            {
                return null; // stale token / vanished path (drive unplugged) or unreadable file - just no art
            }
        }

        // --- memory tier (LRU by approximate decoded byte size) ---

        private void StoreInMemory(string key, BitmapImage bitmap, int maxDimension)
        {
            // RGBA estimate at the cap - actual dimensions may be smaller for non-square
            // art (only the width is capped; see DecodeCappedAsync), so this slightly
            // overestimates. Fine for a trim budget - exactness isn't the point.
            long approxBytes = (long)maxDimension * maxDimension * 4;
            _memory[key] = (bitmap, approxBytes);
            _memoryBytes += approxBytes;
            Touch(key);

            while (_memoryBytes > MemoryBudgetBytes && _lruOrder.Last != null)
            {
                EvictOldest();
            }
        }

        private void Touch(string key)
        {
            if (_lruNodes.TryGetValue(key, out var node)) _lruOrder.Remove(node);
            _lruNodes[key] = _lruOrder.AddFirst(key);
        }

        private void EvictOldest()
        {
            var last = _lruOrder.Last;
            if (last == null) return;
            _lruOrder.RemoveLast();
            _lruNodes.Remove(last.Value);
            if (_memory.TryGetValue(last.Value, out var evicted))
            {
                _memoryBytes -= evicted.ApproxBytes;
                _memory.Remove(last.Value);
            }
        }

        /// <summary>
        /// MemoryPressureManager trim callback - clears the whole memory tier. Aggressive
        /// on purpose: under real pressure (the Xbox background 128MB ceiling), partial
        /// trims aren't worth the bookkeeping, and everything here is one disk read plus
        /// one decode away from being rebuilt.
        /// </summary>
        private void Trim()
        {
            _memory.Clear();
            _lruNodes.Clear();
            _lruOrder.Clear();
            _memoryBytes = 0;
        }

        // --- disk tier (raw bytes, one file per (sourceId, itemId, cap)) ---
        //
        // Filenames are {identityHash}{ext}, where ext is sniffed from the actual image
        // bytes (.jpg/.png/.webp/.gif), not guessed or hardcoded - so a file in ArtCache
        // can be double-clicked and previewed directly instead of sitting behind an opaque
        // extension. The wrinkle: the real extension is only knowable AFTER downloading,
        // but ReadDiskAsync has to find a potential hit BEFORE downloading (that's the
        // whole point of the disk tier). Solved by trying each known extension in turn on
        // read - bounded to a handful of fast local TryGetItemAsync calls, not a directory
        // scan - falling back to the old opaque ".art" for any format that doesn't match a
        // known signature (still cached and still correct, just not previewable).

        private static readonly string[] KnownImageExtensions = { ".jpg", ".png", ".webp", ".gif" };
        private const string UnknownImageExtension = ".art";

        private async Task<byte[]?> ReadDiskAsync(string sourceId, string itemId, int maxDimension)
        {
            try
            {
                var folder = await GetCacheFolderAsync();
                string baseName = DiskFileNameBase(sourceId, itemId, maxDimension);

                StorageFile? file = null;
                foreach (var ext in KnownImageExtensions)
                {
                    if (await folder.TryGetItemAsync(baseName + ext) is StorageFile candidate)
                    {
                        file = candidate;
                        break;
                    }
                }
                file ??= await folder.TryGetItemAsync(baseName + UnknownImageExtension) as StorageFile;
                if (file == null) return null;

                var buffer = await FileIO.ReadBufferAsync(file);
                if (buffer.Length == 0)
                {
                    // A zero-byte file is a torn write, not a real cached image - a process
                    // killed (or crashed, or lost power) between CreateFileAsync's implicit
                    // truncate and WriteBytesAsync actually landing bytes. Without this
                    // check it would count as a permanent cache HIT that decodes to nothing
                    // forever (DecodeCappedAsync's own catch swallows the failure and
                    // returns null, same as "no art"), since ReadDiskAsync never runs again
                    // for an identity once a file exists under its name. Found for real
                    // 2026-08-05 testing against watch.dember.net after several forced-kill
                    // relaunches left hundreds of empty files behind. Delete it so the next
                    // GetAsync call for this identity re-downloads instead of re-reading the
                    // same corpse; best-effort like every other disk op in this class.
                    await TryDeleteAsync(folder, file.Name);
                    if (_diskEntryCount.HasValue) _diskEntryCount--;
                    return null;
                }

                var raw = new byte[buffer.Length];
                using var reader = DataReader.FromBuffer(buffer);
                reader.ReadBytes(raw);
                return raw;
            }
            catch
            {
                return null; // treat any disk read failure as a cache miss, not fatal
            }
        }

        private async Task WriteDiskAsync(string sourceId, string itemId, int maxDimension, byte[] raw)
        {
            try
            {
                var folder = await GetCacheFolderAsync();
                await EnsureDiskEntryCountAsync(folder);

                string baseName = DiskFileNameBase(sourceId, itemId, maxDimension);
                string ext = DetectImageExtension(raw);

                // Clean up any stale file for this identity under a DIFFERENT extension -
                // rare (would need the same item's art to change image format between
                // writes, e.g. a server-side re-encode), but otherwise it'd sit forever as
                // an orphaned duplicate the LRU sweep counts against the cap without ever
                // being the file actually read back (ReadDiskAsync's search order would
                // find the correct fresh extension first). Tracked (not fire-and-forget)
                // so _diskEntryCount stays accurate - see that field's own comment.
                int staleDeleted = 0;
                foreach (var otherExt in KnownImageExtensions)
                {
                    if (otherExt != ext && await TryDeleteAsync(folder, baseName + otherExt)) staleDeleted++;
                }
                if (ext != UnknownImageExtension && await TryDeleteAsync(folder, baseName + UnknownImageExtension)) staleDeleted++;

                // Whether this identity already has a file under the extension we're about
                // to write determines if this call adds a net-new disk entry or just
                // refreshes an existing one - needed to keep _diskEntryCount honest without
                // ever re-listing the folder (see that field's own comment).
                bool alreadyExisted = await folder.TryGetItemAsync(baseName + ext) is StorageFile;

                var file = await folder.CreateFileAsync(baseName + ext, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBytesAsync(file, raw);

                _diskEntryCount = (_diskEntryCount ?? 0) - staleDeleted + (alreadyExisted ? 0 : 1);
                await EvictDiskIfOverCapAsync(folder);
            }
            catch
            {
                // Best-effort: a write failure just means this art re-downloads next time.
            }
        }

        /// <returns>True if a file actually existed and was deleted, so callers can keep _diskEntryCount accurate.</returns>
        private static async Task<bool> TryDeleteAsync(StorageFolder folder, string fileName)
        {
            try
            {
                if (await folder.TryGetItemAsync(fileName) is StorageFile stale)
                {
                    await stale.DeleteAsync();
                    return true;
                }
                return false;
            }
            catch
            {
                // Best-effort cleanup - a leftover stale file just costs a slot in the LRU cap.
                return false;
            }
        }

        /// <summary>
        /// Seeds _diskEntryCount with a single cheap folder listing (Count only, no
        /// per-file property reads) the first time this process touches the disk tier.
        /// Everything after that is incremental (WriteDiskAsync/EvictDiskIfOverCapAsync
        /// adjust the running count directly) - see _diskEntryCount's own comment for why
        /// that matters at scale.
        /// </summary>
        private async Task EnsureDiskEntryCountAsync(StorageFolder folder)
        {
            if (_diskEntryCount.HasValue) return;
            var files = await folder.GetFilesAsync();
            _diskEntryCount = files.Count;
        }

        // Recognizes the image formats music servers actually send (JPEG covers the vast
        // majority in practice; PNG/WebP/GIF cover the rest). Anything else still caches
        // correctly under UnknownImageExtension - this only affects whether the file is
        // directly previewable, never whether caching works.
        private static string DetectImageExtension(byte[] raw)
        {
            if (raw.Length >= 3 && raw[0] == 0xFF && raw[1] == 0xD8 && raw[2] == 0xFF)
                return ".jpg";
            if (raw.Length >= 8 && raw[0] == 0x89 && raw[1] == 0x50 && raw[2] == 0x4E && raw[3] == 0x47
                && raw[4] == 0x0D && raw[5] == 0x0A && raw[6] == 0x1A && raw[7] == 0x0A)
                return ".png";
            if (raw.Length >= 12 && raw[0] == (byte)'R' && raw[1] == (byte)'I' && raw[2] == (byte)'F' && raw[3] == (byte)'F'
                && raw[8] == (byte)'W' && raw[9] == (byte)'E' && raw[10] == (byte)'B' && raw[11] == (byte)'P')
                return ".webp";
            if (raw.Length >= 6 && raw[0] == (byte)'G' && raw[1] == (byte)'I' && raw[2] == (byte)'F' && raw[3] == (byte)'8'
                && (raw[4] == (byte)'7' || raw[4] == (byte)'9') && raw[5] == (byte)'a')
                return ".gif";
            return UnknownImageExtension;
        }

        private static async Task<StorageFolder> GetCacheFolderAsync()
            => await ApplicationData.Current.LocalCacheFolder.CreateFolderAsync("ArtCache", CreationCollisionOption.OpenIfExists);

        // Extension-less base name - the real extension is appended separately by the
        // caller (see the disk-tier header comment above) since it depends on the actual
        // downloaded bytes, not just identity.
        private static string DiskFileNameBase(string sourceId, string itemId, int maxDimension)
        {
            // MD5 purely for a short, filesystem-safe, deterministic filename - not a
            // security use, same non-choice as SubsonicSource's protocol-mandated MD5.
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(BuildIdentityKey(sourceId, itemId, maxDimension)));
            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        /// <summary>
        /// Count-based LRU sweep. Gated on the in-memory _diskEntryCount (no I/O to check
        /// it) rather than re-listing the folder on every write - THIS is the fix for the
        /// bug that used to sit here (2026-08-05): every single cache miss during a large
        /// crawl called GetFilesAsync() + one GetBasicPropertiesAsync() PER FILE, and
        /// because nothing serialized concurrent misses, filling a several-thousand-album
        /// grid could fire dozens of these full sweeps at once - tens of thousands of
        /// queued awaits, all resuming on the UI thread per this class's no-
        /// ConfigureAwait(false) contract (see class header). That's what actually produced
        /// the reported "app looks frozen, then floods with queued input" and the 819MB
        /// working-set spike on a real 4,288-album Emby library, not a genuine deadlock -
        /// see HANDOFF.md's large-library entry for the full trace.
        ///
        /// _evictionInProgress additionally ensures only one sweep actually runs at a time
        /// even once the count IS over cap - a second concurrent write that crosses the
        /// threshold while a sweep is already in flight just lets that sweep handle it
        /// (it's about to bring the count back down anyway) rather than starting a
        /// redundant second full listing.
        /// </summary>
        private async Task EvictDiskIfOverCapAsync(StorageFolder folder)
        {
            if (_diskEntryCount is not { } count || count <= DiskCacheMaxEntries) return;
            if (_evictionInProgress) return;

            _evictionInProgress = true;
            try
            {
                var files = await folder.GetFilesAsync();
                // Trust the live listing's count over the running estimate once we're
                // actually paying for a full enumeration anyway - self-heals any drift.
                _diskEntryCount = files.Count;
                if (files.Count <= DiskCacheMaxEntries) return;

                var withDates = new List<(StorageFile File, DateTimeOffset Modified)>(files.Count);
                foreach (var file in files)
                {
                    try
                    {
                        var props = await file.GetBasicPropertiesAsync();
                        withDates.Add((file, props.DateModified));
                    }
                    catch
                    {
                        // Can't read this file's properties - skip it this sweep rather than
                        // fail the whole eviction pass over one bad entry.
                    }
                }
                withDates.Sort((a, b) => a.Modified.CompareTo(b.Modified));

                int targetCount = (int)(DiskCacheMaxEntries * DiskCacheEvictToFraction);
                int toDelete = withDates.Count - targetCount;
                int deleted = 0;
                for (int i = 0; i < toDelete; i++)
                {
                    try
                    {
                        await withDates[i].File.DeleteAsync();
                        deleted++;
                    }
                    catch
                    {
                        // Best-effort: a stray undeleted file just counts against the cap again next sweep.
                    }
                }
                _diskEntryCount -= deleted;
            }
            finally
            {
                _evictionInProgress = false;
            }
        }

        // --- network + decode ---

        private async Task<byte[]?> DownloadAsync(Uri uri, CancellationToken ct)
        {
            // Wait for a slot before touching the network - see MaxConcurrentDownloads.
            // Waiting here rather than in DecodeRemoteAsync deliberately keeps the disk tier
            // ungated: a cache hit is fast local I/O and should never queue behind six slow
            // network fetches.
            try
            {
                await _downloadGate.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                return null;
            }

            try
            {
                // Re-check after acquiring: with a large backlog a request can sit in the
                // queue long enough for its caller to have gone away, and spending a scarce
                // slot on art nobody will show just delays the ones that are still wanted.
                if (ct.IsCancellationRequested) return null;

                using var resp = await _http.GetAsync(uri, ct);
                if (!resp.IsSuccessStatusCode) return null;
                var bytes = await resp.Content.ReadAsByteArrayAsync();

                // A connection that resets/truncates mid-transfer after a 200 status line
                // doesn't necessarily throw - ReadAsByteArrayAsync can hand back a
                // zero-length (or otherwise short) array as a "successful" result. Found for
                // real 2026-08-05 against a real remote server under load (a burst of
                // concurrent grid-tile art requests overwhelming a modest home connection) -
                // treating this as success wrote a corrupt 0-byte file that ReadDiskAsync
                // would otherwise treat as a permanent cache hit forever (see that method's
                // own comment). Reject it here so the caller's normal "no art this time"
                // path runs instead of a bad write ever reaching disk.
                return bytes.Length > 0 ? bytes : null;
            }
            catch
            {
                return null; // network hiccup - caller just doesn't get art this time
            }
            finally
            {
                _downloadGate.Release();
            }
        }

        private static async Task<BitmapImage?> DecodeCappedAsync(byte[] raw, int maxDimension)
        {
            try
            {
                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(raw);
                    await writer.StoreAsync();
                    writer.DetachStream(); // keep `stream` open past the writer's Dispose
                }
                stream.Seek(0);

                var bitmap = new BitmapImage
                {
                    // Physical, not Logical: Logical scales by the display's DPI factor,
                    // which would let the actual decoded pixel count exceed maxDimension on
                    // a high-DPI screen - defeating the point of a hard memory cap.
                    DecodePixelType = DecodePixelType.Physical,
                    DecodePixelWidth = maxDimension,
                };
                await bitmap.SetSourceAsync(stream);
                return bitmap;
            }
            catch
            {
                return null; // corrupt/unsupported image data - caller just gets no art
            }
        }
    }
}
