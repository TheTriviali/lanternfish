using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Streams;
using Lanternfish.Core.Models;
using Lanternfish.Player.Logic.Lyrics;

namespace Lanternfish.Lyrics
{
    internal sealed class LyricCacheLookup
    {
        private LyricCacheLookup(bool isHit, bool isNegative, LyricDocument? document)
        {
            IsHit = isHit;
            IsNegative = isNegative;
            Document = document;
        }

        public bool IsHit { get; }
        public bool IsNegative { get; }
        public LyricDocument? Document { get; }

        public static LyricCacheLookup Miss { get; } = new(false, false, null);
        public static LyricCacheLookup Positive(LyricDocument document) => new(true, false, document);
        public static LyricCacheLookup Negative() => new(true, true, null);
    }

    /// <summary>
    /// Rebuildable two-tier lyric cache. Files are reflection-free versioned JSON, written
    /// temp-then-replace, and bounded to 20 MB by last access. Negative entries expire after
    /// 24 hours so a server-side lyric added later is eventually discovered.
    /// </summary>
    internal sealed class LyricsCache
    {
        private const long DiskLimitBytes = 20L * 1024L * 1024L;
        private const int MemoryRecordLimit = 32;
        private static readonly TimeSpan NegativeTtl = TimeSpan.FromHours(24);

        private readonly SemaphoreSlim _ioGate = new(1, 1);
        private readonly object _memoryLock = new();
        private readonly Dictionary<string, LyricCacheRecord> _memory = new(StringComparer.Ordinal);

        public async Task<LyricCacheLookup> TryGetAsync(
            Track track,
            string providerId,
            string providerVersion,
            CancellationToken ct)
        {
            var key = BuildKey(track, providerId, providerVersion);
            LyricCacheRecord? memoryRecord;
            lock (_memoryLock) _memory.TryGetValue(key, out memoryRecord);
            if (memoryRecord != null)
            {
                if (memoryRecord.IsNegative && IsNegativeExpired(memoryRecord))
                {
                    lock (_memoryLock) _memory.Remove(key);
                }
                else
                {
                    var touchedMemory = new LyricCacheRecord(
                        memoryRecord.CreatedUtc,
                        DateTimeOffset.UtcNow,
                        memoryRecord.IsNegative,
                        memoryRecord.Document);
                    Remember(key, touchedMemory);
                    return touchedMemory.IsNegative
                        ? LyricCacheLookup.Negative()
                        : LyricCacheLookup.Positive(touchedMemory.Document!);
                }
            }

            await _ioGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var folder = await GetFolderAsync(ct).ConfigureAwait(false);
                var file = await TryGetFileAsync(folder, key + ".json", ct).ConfigureAwait(false);
                if (file == null) return LyricCacheLookup.Miss;

                var bytes = await ReadBytesAsync(file, ct).ConfigureAwait(false);
                if (!LyricCacheRecordCodec.TryRead(bytes, out var record) || record == null)
                {
                    await DeleteQuietlyAsync(file).ConfigureAwait(false);
                    return LyricCacheLookup.Miss;
                }

                if (record.IsNegative && IsNegativeExpired(record))
                {
                    await DeleteQuietlyAsync(file).ConfigureAwait(false);
                    return LyricCacheLookup.Miss;
                }

                var touched = new LyricCacheRecord(
                    record.CreatedUtc,
                    DateTimeOffset.UtcNow,
                    record.IsNegative,
                    record.Document);
                await WriteAtomicLockedAsync(folder, key, touched, ct).ConfigureAwait(false);
                Remember(key, touched);
                return touched.IsNegative
                    ? LyricCacheLookup.Negative()
                    : LyricCacheLookup.Positive(touched.Document!);
            }
            finally
            {
                _ioGate.Release();
            }
        }

        public Task PutPositiveAsync(
            Track track,
            string providerId,
            string providerVersion,
            LyricDocument document,
            CancellationToken ct)
            => PutAsync(track, providerId, providerVersion, false, document, ct);

        public Task PutNegativeAsync(
            Track track,
            string providerId,
            string providerVersion,
            CancellationToken ct)
            => PutAsync(track, providerId, providerVersion, true, null, ct);

        public void TrimMemory()
        {
            lock (_memoryLock) _memory.Clear();
        }

        public async Task ClearAsync(CancellationToken ct = default)
        {
            TrimMemory();
            await _ioGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var folder = await GetFolderAsync(ct).ConfigureAwait(false);
                var files = await folder.GetFilesAsync().AsTask(ct).ConfigureAwait(false);
                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    await file.DeleteAsync(StorageDeleteOption.PermanentDelete).AsTask(ct).ConfigureAwait(false);
                }
            }
            finally
            {
                _ioGate.Release();
            }
        }

        private async Task PutAsync(
            Track track,
            string providerId,
            string providerVersion,
            bool isNegative,
            LyricDocument? document,
            CancellationToken ct)
        {
            var key = BuildKey(track, providerId, providerVersion);
            var now = DateTimeOffset.UtcNow;
            var record = new LyricCacheRecord(now, now, isNegative, document);
            await _ioGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var folder = await GetFolderAsync(ct).ConfigureAwait(false);
                await WriteAtomicLockedAsync(folder, key, record, ct).ConfigureAwait(false);
                Remember(key, record);
                await EnforceDiskLimitLockedAsync(folder, ct).ConfigureAwait(false);
            }
            finally
            {
                _ioGate.Release();
            }
        }

        private static string BuildKey(Track track, string providerId, string providerVersion)
        {
            var input = LyricCacheKeyInput.Construct(
                track.SourceId,
                track.Id,
                new LyricTrackMetadata(
                    track.Title,
                    track.Artist,
                    track.Album,
                    track.Duration > TimeSpan.Zero ? track.Duration : (TimeSpan?)null),
                providerId,
                providerVersion);
            using var sha = SHA256.Create();
            var digest = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
            var builder = new StringBuilder(digest.Length * 2);
            foreach (var value in digest) builder.Append(value.ToString("x2"));
            return builder.ToString();
        }

        private static bool IsNegativeExpired(LyricCacheRecord record)
            => DateTimeOffset.UtcNow - record.CreatedUtc >= NegativeTtl;

        private static async Task<StorageFolder> GetFolderAsync(CancellationToken ct)
        {
            return await ApplicationData.Current.LocalCacheFolder.CreateFolderAsync(
                "Lyrics",
                CreationCollisionOption.OpenIfExists).AsTask(ct).ConfigureAwait(false);
        }

        private static async Task<byte[]> ReadBytesAsync(StorageFile file, CancellationToken ct)
        {
            var buffer = await FileIO.ReadBufferAsync(file).AsTask(ct).ConfigureAwait(false);
            var bytes = new byte[checked((int)buffer.Length)];
            using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(bytes);
            return bytes;
        }

        private static async Task<StorageFile?> TryGetFileAsync(
            StorageFolder folder,
            string name,
            CancellationToken ct)
        {
            try
            {
                return await folder.GetFileAsync(name).AsTask(ct).ConfigureAwait(false);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
        }

        private static async Task WriteAtomicLockedAsync(
            StorageFolder folder,
            string key,
            LyricCacheRecord record,
            CancellationToken ct)
        {
            var finalName = key + ".json";
            var temporaryName = key + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var temporary = await folder.CreateFileAsync(
                temporaryName,
                CreationCollisionOption.FailIfExists).AsTask(ct).ConfigureAwait(false);
            try
            {
                await FileIO.WriteBytesAsync(temporary, LyricCacheRecordCodec.Write(record)).AsTask(ct).ConfigureAwait(false);
                var existing = await TryGetFileAsync(folder, finalName, ct).ConfigureAwait(false);
                if (existing != null)
                    await temporary.MoveAndReplaceAsync(existing).AsTask(ct).ConfigureAwait(false);
                else
                    await temporary.RenameAsync(finalName, NameCollisionOption.FailIfExists).AsTask(ct).ConfigureAwait(false);
            }
            catch
            {
                await DeleteQuietlyAsync(temporary).ConfigureAwait(false);
                throw;
            }
        }

        private async Task EnforceDiskLimitLockedAsync(StorageFolder folder, CancellationToken ct)
        {
            var files = await folder.GetFilesAsync().AsTask(ct).ConfigureAwait(false);
            var entries = new List<DiskEntry>();
            long total = 0;
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                if (!file.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    await DeleteQuietlyAsync(file).ConfigureAwait(false);
                    continue;
                }

                var properties = await file.GetBasicPropertiesAsync().AsTask(ct).ConfigureAwait(false);
                var size = checked((long)properties.Size);
                total += size;
                var lastAccess = properties.DateModified;
                var memoryKey = Path.GetFileNameWithoutExtension(file.Name);
                lock (_memoryLock)
                {
                    if (_memory.TryGetValue(memoryKey, out var memoryRecord) &&
                        memoryRecord.AccessedUtc > lastAccess)
                    {
                        lastAccess = memoryRecord.AccessedUtc;
                    }
                }
                entries.Add(new DiskEntry(file, size, lastAccess));
            }

            if (total <= DiskLimitBytes) return;
            entries.Sort((left, right) => left.LastModified.CompareTo(right.LastModified));
            foreach (var entry in entries)
            {
                await DeleteQuietlyAsync(entry.File).ConfigureAwait(false);
                total -= entry.Size;
                lock (_memoryLock) _memory.Remove(Path.GetFileNameWithoutExtension(entry.File.Name));
                if (total <= DiskLimitBytes) break;
            }
        }

        private void Remember(string key, LyricCacheRecord record)
        {
            lock (_memoryLock)
            {
                if (_memory.Count >= MemoryRecordLimit && !_memory.ContainsKey(key))
                {
                    string? oldestKey = null;
                    DateTimeOffset oldest = DateTimeOffset.MaxValue;
                    foreach (var pair in _memory)
                    {
                        if (pair.Value.AccessedUtc >= oldest) continue;
                        oldest = pair.Value.AccessedUtc;
                        oldestKey = pair.Key;
                    }
                    if (oldestKey != null) _memory.Remove(oldestKey);
                }
                _memory[key] = record;
            }
        }

        private static async Task DeleteQuietlyAsync(IStorageItem item)
        {
            try
            {
                await item.DeleteAsync(StorageDeleteOption.PermanentDelete).AsTask().ConfigureAwait(false);
            }
            catch
            {
                // Rebuildable cache cleanup is best-effort.
            }
        }

        private sealed class DiskEntry
        {
            public DiskEntry(StorageFile file, long size, DateTimeOffset lastModified)
            {
                File = file;
                Size = size;
                LastModified = lastModified;
            }

            public StorageFile File { get; }
            public long Size { get; }
            public DateTimeOffset LastModified { get; }
        }
    }
}
