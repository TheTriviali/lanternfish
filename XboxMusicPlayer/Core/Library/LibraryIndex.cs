using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Streams;
using Lanternfish.Core.Models;

namespace Lanternfish.Core.Library
{
    // NOTE: LibrarySnapshot (this class's return type) lives in MusicLibrary.cs, not here.
    // It's part of the ILibrarySnapshotStore contract, and that file is deliberately kept
    // free of Windows.* references so it can be linked into a headless test harness - a type
    // declared in THIS file would drag Windows.Storage along with it. See LibraryHost.cs.

    /// <summary>
    /// Per-source album index snapshot: read/write of the persisted album list for one
    /// IMusicSource, in LocalCacheFolder. Per PHILOSOPHY.md §5.2/§5.3: albums are one to two
    /// orders of magnitude smaller than tracks (~1.5MB vs ~18MB JSON for a 60k-track
    /// library), so albums are the ONLY thing eagerly snapshotted this way - track lists are
    /// cached lazily, one small file per album (TrackListCache, a separate Phase 6.5 item).
    ///
    /// This class only knows how to persist and reload one source's album list. It does NOT
    /// own merge/dedup, refresh state, or the in-memory aggregate across sources - that's
    /// MusicLibrary, built on top of this. Keeping this class dumb is deliberate: it has
    /// exactly one job, and the schema-versioning contract below is easiest to get right in
    /// something this small.
    ///
    /// SERIALIZATION (CLAUDE.md's .NET Native traps - non-negotiable): Utf8JsonWriter for writing, matching
    /// every other JSON-writing spot in this codebase (see MediaBrowserAuth.cs's WriteJson
    /// methods) - never JsonSerializer, whose reflection-based (de)serialization is a
    /// documented .NET Native trap (compiles and runs under the Debug CoreCLR JIT, breaks
    /// under Release's ilc AOT pass). Reading goes through JsonDocument, which is what
    /// MediaBrowserSourceBase.GetJsonAsync already uses for every network response in this
    /// app and is proven correct in Release/AOT on real hardware - JsonDocument parses via
    /// Utf8JsonReader internally and does no reflection, so it satisfies the same
    /// constraint without hand-rolling a forward-only parse loop for an array of objects
    /// (exactly the kind of code that reads as "plausible-looking wrong code if
    /// rushed" - reusing an already-proven reader beats writing a new one).
    ///
    /// SCHEMA VERSIONING: the first field written and the first field checked on read is an
    /// integer schemaVersion. A mismatch - including "the file doesn't parse at all" - is
    /// treated as a cold cache, not a fatal error: return null and let the caller re-crawl,
    /// same as if this source had never been indexed. Bump CurrentSchemaVersion on ANY
    /// change to the fields below (add, remove, rename, or reinterpret one) rather than
    /// writing migration code nobody asked for. Getting this wrong looks like a crash loop
    /// on every launch after an update; getting it right costs one extra background crawl.
    /// </summary>
    public static class LibraryIndex
    {
        // Bump on ANY change to WriteAlbum/ReadAlbum's field set or the envelope fields in
        // SaveAsync/LoadAsync below - see class header.
        private const int CurrentSchemaVersion = 1;

        private const string FolderName = "LibraryIndex";

        /// <summary>
        /// Null means "no usable snapshot" - never indexed, corrupt file, or a schemaVersion
        /// from a different build. All three are the same case to a caller: fall back to a
        /// network crawl. Never throws - every failure path is a cache miss, not an error,
        /// mirroring ArtCache's disk-tier read.
        /// </summary>
        public static async Task<LibrarySnapshot?> LoadAsync(string sourceId, CancellationToken ct = default)
        {
            try
            {
                var folder = await GetFolderAsync();
                var fileName = FileName(sourceId);
                if (!(await folder.TryGetItemAsync(fileName) is StorageFile file)) return null;

                var buffer = await FileIO.ReadBufferAsync(file);
                var raw = new byte[buffer.Length];
                using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(raw);

                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;

                if (!root.TryGetProperty("schemaVersion", out var versionEl) ||
                    versionEl.ValueKind != JsonValueKind.Number ||
                    versionEl.GetInt32() != CurrentSchemaVersion)
                {
                    // Shape changed since this file was written (or it's simply garbage) -
                    // delete it so a file this build can never re-validate doesn't sit
                    // around forever taking up space for no benefit.
                    await TryDeleteAsync(folder, fileName);
                    return null;
                }

                ct.ThrowIfCancellationRequested();

                var generatedAtUtc = root.TryGetProperty("generatedAtUtc", out var genEl) &&
                                      genEl.ValueKind == JsonValueKind.String &&
                                      DateTimeOffset.TryParse(
                                          genEl.GetString(), CultureInfo.InvariantCulture,
                                          DateTimeStyles.RoundtripKind, out var parsed)
                    ? parsed
                    : DateTimeOffset.MinValue;

                var albums = new List<Album>();
                if (root.TryGetProperty("albums", out var albumsEl) && albumsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in albumsEl.EnumerateArray())
                    {
                        var album = ReadAlbum(el);
                        if (album != null) albums.Add(album); // skip just this row - see ReadAlbum
                    }
                }

                return new LibrarySnapshot { Albums = albums, GeneratedAtUtc = generatedAtUtc };
            }
            catch
            {
                return null; // any parse/read failure = treat as never-indexed; the crawl will refill it
            }
        }

        /// <summary>
        /// Overwrites this source's snapshot wholesale - there's no incremental/merge write,
        /// callers hand over the complete current album list every time. Best-effort: a
        /// failed write (disk full, permissions) just means this source re-crawls from the
        /// network on the next launch instead of loading instantly, same tradeoff as
        /// ArtCache.WriteDiskAsync.
        /// </summary>
        public static async Task SaveAsync(string sourceId, IReadOnlyList<Album> albums, CancellationToken ct = default)
        {
            try
            {
                ct.ThrowIfCancellationRequested();

                var folder = await GetFolderAsync();
                var file = await folder.CreateFileAsync(FileName(sourceId), CreationCollisionOption.ReplaceExisting);

                using var ms = new MemoryStream();
                using (var writer = new Utf8JsonWriter(ms))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("schemaVersion", CurrentSchemaVersion);
                    writer.WriteString("sourceId", sourceId);
                    writer.WriteString("generatedAtUtc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    writer.WriteStartArray("albums");
                    foreach (var album in albums) WriteAlbum(writer, album);
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                await FileIO.WriteBytesAsync(file, ms.ToArray());
            }
            catch
            {
                // Best-effort - see summary above.
            }
        }

        /// <summary>Explicit invalidation for when a source is removed in Settings (SourceRegistry, a later item) - not called by anything yet.</summary>
        public static async Task DeleteAsync(string sourceId)
        {
            try
            {
                var folder = await GetFolderAsync();
                await TryDeleteAsync(folder, FileName(sourceId));
            }
            catch
            {
                // Best-effort - an orphaned snapshot file just sits unread until a source with this id exists again.
            }
        }

        // --- envelope helpers ---

        private static async Task<StorageFolder> GetFolderAsync()
            => await ApplicationData.Current.LocalCacheFolder.CreateFolderAsync(FolderName, CreationCollisionOption.OpenIfExists);

        // EscapeDataString handles the ':' every SourceId in this app contains (e.g.
        // "subsonic:home-nas") plus anything else filesystem-unsafe, the same tool
        // LocalFileSource already uses to embed arbitrary strings in an id-shaped value.
        private static string FileName(string sourceId) => Uri.EscapeDataString(sourceId) + ".json";

        private static async Task TryDeleteAsync(StorageFolder folder, string fileName)
        {
            if (await folder.TryGetItemAsync(fileName) is StorageFile file) await file.DeleteAsync();
        }

        // --- per-album (de)serialization ---

        private static void WriteAlbum(Utf8JsonWriter writer, Album album)
        {
            writer.WriteStartObject();
            writer.WriteString("id", album.Id);
            writer.WriteString("sourceId", album.SourceId);
            writer.WriteString("title", album.Title);
            writer.WriteString("artist", album.Artist);
            if (album.Year.HasValue) writer.WriteNumber("year", album.Year.Value);
            if (album.ArtUri != null) writer.WriteString("artUri", album.ArtUri.ToString());
            writer.WriteNumber("trackCount", album.TrackCount);
            writer.WriteEndObject();
        }

        // Id/SourceId are the load-bearing identity fields - Track.Id composition and every
        // downstream lookup assumes they're present and well-formed, so a row missing either
        // is unusable rather than merely incomplete. Returns null to skip just that one row
        // (LoadAsync drops it) rather than failing the whole snapshot over one bad entry -
        // same "skip rather than take down the whole index" philosophy as
        // LocalFileSource.BuildIndexAsync's per-file try/catch.
        private static Album? ReadAlbum(JsonElement el)
        {
            if (!el.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) return null;
            if (!el.TryGetProperty("sourceId", out var sourceIdEl) || sourceIdEl.ValueKind != JsonValueKind.String) return null;

            Uri? artUri = null;
            if (el.TryGetProperty("artUri", out var artUriEl) && artUriEl.ValueKind == JsonValueKind.String)
            {
                Uri.TryCreate(artUriEl.GetString(), UriKind.Absolute, out artUri);
            }

            return new Album
            {
                Id = idEl.GetString()!,
                SourceId = sourceIdEl.GetString()!,
                Title = el.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String
                    ? t.GetString()! : "(unknown album)",
                Artist = el.TryGetProperty("artist", out var a) && a.ValueKind == JsonValueKind.String
                    ? a.GetString()! : "(unknown artist)",
                Year = el.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number
                    ? y.GetInt32() : (int?)null,
                ArtUri = artUri,
                TrackCount = el.TryGetProperty("trackCount", out var tc) && tc.ValueKind == JsonValueKind.Number
                    ? tc.GetInt32() : 0,
            };
        }
    }
}
