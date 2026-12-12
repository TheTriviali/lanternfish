using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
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
        private readonly object _memoryLock = new();
        private long _generation;
        private CancellationTokenSource _residencyCancellation = new();

        // Bound the complete load (including disk hits and decode), not just HTTP.
        // A per-identity slot lets concurrent callers reuse the first successful
        // decode while preserving each caller's own cancellation.
        private const int MaxConcurrentLoads = 3;
        private const int MaxEncodedBytes = 8 * 1024 * 1024;
        private readonly SemaphoreSlim _loadGate = new(MaxConcurrentLoads, MaxConcurrentLoads);
        private readonly SemaphoreSlim _diskWriteGate = new(1, 1);
        private sealed class LoadSlot
        {
            public readonly SemaphoreSlim Gate = new(1, 1);
            public int Users;
        }
        private readonly Dictionary<string, LoadSlot> _loadSlots = new();

        // Disk-tier entry count, tracked in memory instead of re-listing the folder on
        // every write (see EvictDiskIfOverCapAsync's own header for why that used to be
        // catastrophic at scale). Null until the first disk write of this process's
        // lifetime, which seeds it with ONE cheap GetFilesAsync().Count (no per-file
        // property reads - see EnsureDiskEntryCountAsync). Every UI-thread-affine method in
        // this class already assumes single-threaded reentrancy (see _memory/_lruOrder
        // above), so a plain nullable long and bool are fine here too - no lock needed.
        private long? _diskEntryCount;
        private bool _evictionInProgress;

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
        public Task<BitmapImage?> GetAsync(Uri? artUri, int maxDimension, string sourceId, string itemId, CancellationToken ct = default)
            => artUri == null
                ? Task.FromResult<BitmapImage?>(null)
                : GetCoreAsync(artUri, maxDimension, sourceId, itemId, false, ct);

        private async Task<BitmapImage?> GetCoreAsync(Uri? artUri, int maxDimension, string sourceId,
            string itemId, bool cacheOnly, CancellationToken ct)
        {
            if (!AppForegroundState.IsForeground || ct.IsCancellationRequested || maxDimension <= 0) return null;

            string key = BuildIdentityKey(sourceId, itemId, maxDimension);
            // Cache-only callers must not wait for a slow remote request.
            string slotKey = cacheOnly ? "cached/" + key : "load/" + key;
            LoadSlot slot;
            long generation;
            CancellationTokenSource linked;
            lock (_memoryLock)
            {
                if (!AppForegroundState.IsForeground || ct.IsCancellationRequested) return null;
                if (_memory.TryGetValue(key, out var hit))
                {
                    Touch(key);
                    return hit.Bitmap;
                }
                generation = _generation;
                linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _residencyCancellation.Token);
                if (!_loadSlots.TryGetValue(slotKey, out var existing))
                {
                    existing = new LoadSlot();
                    _loadSlots.Add(slotKey, existing);
                }
                slot = existing;
                slot.Users++;
            }

            var token = linked.Token;
            bool slotHeld = false, loadHeld = false;
            try
            {
                await slot.Gate.WaitAsync(token);
                slotHeld = true;
                if (!IsEligible(generation, token)) return null;
                lock (_memoryLock)
                {
                    if (_memory.TryGetValue(key, out var hit))
                    {
                        Touch(key);
                        return hit.Bitmap;
                    }
                }

                await _loadGate.WaitAsync(token);
                loadHeld = true;
                if (!IsEligible(generation, token)) return null;
                BitmapImage? bitmap;
                if (cacheOnly)
                {
                    var raw = await ReadDiskAsync(sourceId, itemId, maxDimension, token);
                    bitmap = raw == null || !IsEligible(generation, token)
                        ? null : await DecodeCappedAsync(raw, maxDimension, token);
                }
                else if (IsLocalThumbnailUri(artUri!))
                    bitmap = await DecodeLocalThumbnailAsync(artUri!, maxDimension, token);
                else
                    bitmap = await DecodeRemoteAsync(artUri!, maxDimension, sourceId, itemId, token);

                if (bitmap == null || !IsEligible(generation, token)) return null;
                StoreInMemory(key, bitmap, maxDimension, generation, token);
                return IsEligible(generation, token) ? bitmap : null;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            finally
            {
                if (loadHeld) _loadGate.Release();
                if (slotHeld) slot.Gate.Release();
                linked.Dispose();
                lock (_memoryLock)
                {
                    if (--slot.Users == 0)
                    {
                        _loadSlots.Remove(slotKey);
                        slot.Gate.Dispose();
                    }
                }
            }
        }

        private bool IsEligible(long generation, CancellationToken ct)
            => !ct.IsCancellationRequested && AppForegroundState.IsForeground &&
                generation == Interlocked.Read(ref _generation);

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
        public Task<BitmapImage?> TryGetCachedAsync(int maxDimension, string sourceId, string itemId)
            => GetCoreAsync(null, maxDimension, sourceId, itemId, true, CancellationToken.None);

        private async Task<BitmapImage?> DecodeRemoteAsync(Uri artUri, int maxDimension, string sourceId, string itemId, CancellationToken ct)
        {
            byte[]? raw = await ReadDiskAsync(sourceId, itemId, maxDimension, ct);
            ct.ThrowIfCancellationRequested();
            if (raw != null)
            {
                var cached = await DecodeCappedAsync(raw, maxDimension, ct);
                if (cached != null) return cached;
            }

            // A nonempty but corrupt file is not a permanent hit. Download once,
            // and only replace the disposable cache after a successful decode.
            ct.ThrowIfCancellationRequested();
            raw = await DownloadAsync(artUri, ct);
            if (raw == null) return null;
            var bitmap = await DecodeCappedAsync(raw, maxDimension, ct);
            if (bitmap == null) return null;
            await WriteDiskAsync(sourceId, itemId, maxDimension, raw, ct);
            return bitmap;
        }

        // GetThumbnailAsync(ThumbnailMode.MusicView, ...) taps the same Windows shell
        // property/thumbnail providers LocalFileSource's MusicProperties reading already
        // relies on (see that class's header) - works for embedded FLAC/ID3 pictures.
        // Absent embedded art, Windows can hand back a generic placeholder glyph instead of
        // failing outright, so Type/Size are checked explicitly rather than treating "got a
        // thumbnail object back" as "found real art."
        private static async Task<BitmapImage?> DecodeLocalThumbnailAsync(Uri artUri, int maxDimension, CancellationToken ct)
        {
            try
            {
                var fileRef = LocalFileRef.Decode(Uri.UnescapeDataString(artUri.AbsolutePath.TrimStart('/')));
                ct.ThrowIfCancellationRequested();
                var file = await fileRef.ResolveAsync();
                ct.ThrowIfCancellationRequested();
                using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.MusicView, (uint)maxDimension);
                if (thumbnail == null || thumbnail.Type != ThumbnailType.Image || thumbnail.Size == 0)
                {
                    return null; // no embedded art - not an error, just nothing to show
                }

                ct.ThrowIfCancellationRequested();
                return await DecodeStreamAsync(thumbnail, maxDimension, ct);
            }
            catch
            {
                return null; // stale token / vanished path (drive unplugged) or unreadable file - just no art
            }
        }

        // --- memory tier (LRU by approximate decoded byte size) ---

        private void StoreInMemory(string key, BitmapImage bitmap, int maxDimension, long generation, CancellationToken ct)
        {
            // Estimate decoded RGBA payload, not native decoder or GPU overhead.
            long approxBytes = bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0
                ? (long)bitmap.PixelWidth * bitmap.PixelHeight * 4
                : (long)maxDimension * maxDimension * 4;
            lock (_memoryLock)
            {
                if (!IsEligible(generation, ct)) return;
                if (_memory.TryGetValue(key, out var previous))
                    _memoryBytes -= previous.ApproxBytes;
                _memory[key] = (bitmap, approxBytes);
                _memoryBytes += approxBytes;
                Touch(key);
                while (_memoryBytes > MemoryBudgetBytes && _lruOrder.Last != null)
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
        internal void Trim()
        {
            CancellationTokenSource? retired = null;
            lock (_memoryLock)
            {
                _memory.Clear();
                _lruNodes.Clear();
                _lruOrder.Clear();
                _memoryBytes = 0;
                if (!AppForegroundState.IsForeground)
                {
                    Interlocked.Increment(ref _generation);
                    retired = _residencyCancellation;
                    _residencyCancellation = new CancellationTokenSource();
                }
            }

            // MemoryManager may call this from another thread. No XAML mutations
            // are performed here, and cancellation never runs under the cache lock.
            if (retired != null)
            {
                try { retired.Cancel(); }
                finally { retired.Dispose(); }
            }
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

        private async Task<byte[]?> ReadDiskAsync(string sourceId, string itemId, int maxDimension, CancellationToken ct)
        {
            try
            {
                var folder = await GetCacheFolderAsync();
                string baseName = DiskFileNameBase(sourceId, itemId, maxDimension);

                StorageFile? file = null;
                foreach (var ext in KnownImageExtensions)
                {
                    ct.ThrowIfCancellationRequested();
                    if (await folder.TryGetItemAsync(baseName + ext) is StorageFile candidate)
                    {
                        file = candidate;
                        break;
                    }
                }
                file ??= await folder.TryGetItemAsync(baseName + UnknownImageExtension) as StorageFile;
                if (file == null) return null;

                ct.ThrowIfCancellationRequested();
                var properties = await file.GetBasicPropertiesAsync();
                if (properties.Size > MaxEncodedBytes) return null;
                ct.ThrowIfCancellationRequested();
                var buffer = await FileIO.ReadBufferAsync(file);
                ct.ThrowIfCancellationRequested();
                if (buffer.Length > MaxEncodedBytes) return null;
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

        private async Task WriteDiskAsync(string sourceId, string itemId, int maxDimension, byte[] raw, CancellationToken ct)
        {
            await _diskWriteGate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                var folder = await GetCacheFolderAsync();
                await EnsureDiskEntryCountAsync(folder);
                ct.ThrowIfCancellationRequested();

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

                ct.ThrowIfCancellationRequested();
                var file = await folder.CreateFileAsync(baseName + ext, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBytesAsync(file, raw);

                _diskEntryCount = (_diskEntryCount ?? 0) - staleDeleted + (alreadyExisted ? 0 : 1);
                if (!ct.IsCancellationRequested) await EvictDiskIfOverCapAsync(folder, ct);
            }
            catch
            {
                // A partial write or interrupted sweep may have changed file count.
                // Recount before the next write rather than retaining a stale estimate.
                _diskEntryCount = null;
            }
            finally
            {
                _diskWriteGate.Release();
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
        private async Task EvictDiskIfOverCapAsync(StorageFolder folder, CancellationToken ct)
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
                    ct.ThrowIfCancellationRequested();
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
                    ct.ThrowIfCancellationRequested();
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
            try
            {
                // ResponseHeadersRead prevents HttpClient from buffering an
                // arbitrarily large response before we can enforce our byte limit.
                // HttpClient.Timeout covers only the headers in this mode. Keep
                // the same finite deadline across the streamed body as well.
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (_http.Timeout != Timeout.InfiniteTimeSpan) deadline.CancelAfter(_http.Timeout);
                var downloadToken = deadline.Token;
                using var resp = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, downloadToken);
                if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength > MaxEncodedBytes) return null;
                using var input = await resp.Content.ReadAsStreamAsync();
                using var output = new MemoryStream();
                var chunk = new byte[32 * 1024];
                while (true)
                {
                    int count = await input.ReadAsync(chunk, 0, chunk.Length, downloadToken);
                    if (count == 0) break;
                    if (output.Length + count > MaxEncodedBytes) return null;
                    output.Write(chunk, 0, count);
                }
                downloadToken.ThrowIfCancellationRequested();
                return output.Length == 0 ? null : output.ToArray();
            }
            catch
            {
                return null;
            }
        }

        private static async Task<BitmapImage?> DecodeCappedAsync(byte[] raw, int maxDimension, CancellationToken ct)
        {
            try
            {
                if (raw.Length > MaxEncodedBytes) return null;
                ct.ThrowIfCancellationRequested();
                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(raw);
                    await writer.StoreAsync();
                    writer.DetachStream(); // keep `stream` open past the writer's Dispose
                }
                ct.ThrowIfCancellationRequested();
                return await DecodeStreamAsync(stream, maxDimension, ct);
            }
            catch
            {
                return null; // corrupt/unsupported image data - caller just gets no art
            }
        }

        private static async Task<BitmapImage?> DecodeStreamAsync(IRandomAccessStream stream, int maxDimension, CancellationToken ct)
        {
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            ct.ThrowIfCancellationRequested();
            uint width = decoder.OrientedPixelWidth, height = decoder.OrientedPixelHeight;
            if (width == 0 || height == 0) return null;

            // Set only the longer axis to retain aspect ratio. A width-only cap
            // could otherwise admit very tall artwork at many times the budget.
            var bitmap = new BitmapImage { DecodePixelType = DecodePixelType.Physical };
            if (width >= height) bitmap.DecodePixelWidth = (int)Math.Min(width, (uint)maxDimension);
            else bitmap.DecodePixelHeight = (int)Math.Min(height, (uint)maxDimension);
            stream.Seek(0);
            await bitmap.SetSourceAsync(stream);
            return ct.IsCancellationRequested ? null : bitmap;
        }
    }
}
