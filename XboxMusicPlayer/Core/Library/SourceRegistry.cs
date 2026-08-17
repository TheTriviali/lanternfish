using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Lanternfish.Core.Library
{
    /// <summary>Which backend a configured source talks to. Local carries no URL/auth at all.</summary>
    public enum SourceKind
    {
        Local,
        Subsonic,
        Jellyfin,
        Emby,
    }

    /// <summary>
    /// Only meaningful for Jellyfin/Emby (SourceKind.Jellyfin/Emby) - Subsonic always uses its
    /// own salted-token username+password scheme (SubsonicSource has no
    /// IMediaBrowserAuthStrategy notion at all) and Local has no auth. Names match
    /// MediaBrowserAuth.cs's three IMediaBrowserAuthStrategy implementations 1:1
    /// (PasswordAuthStrategy/QuickConnectAuthStrategy/ApiKeyAuthStrategy) so reconstructing a
    /// strategy from a saved SourceConfig - item 11's job, not this one's - is a direct switch,
    /// not a translation.
    /// </summary>
    public enum MediaBrowserAuthMethod
    {
        Password,
        QuickConnect,
        ApiKey,
    }

    /// <summary>
    /// One configured server (or the local source), as persisted config rather than a live
    /// IMusicSource instance. Deliberately carries NO secrets - per CLAUDE.md's locked-decisions table/PHILOSOPHY.md
    /// §5.3, passwords/tokens/API keys live only in PasswordVault (CredentialVault.cs), keyed
    /// by SourceId, never in LocalSettings/LocalFolder/LocalCacheFolder. What's here is exactly
    /// the non-secret shape needed to rebuild the right IMusicSource + IMediaBrowserAuthStrategy
    /// pair later (item 11's "wire CredentialVault into the connect flows") without re-asking
    /// the user for a URL or a username they already typed once.
    /// </summary>
    public sealed class SourceConfig
    {
        public string SourceId { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public SourceKind Kind { get; init; }

        /// <summary>Null for Local. The server's base URL for Subsonic/Jellyfin/Emby.</summary>
        public string? BaseUrl { get; init; }

        /// <summary>
        /// Emby only (EmbySource.cs's own header: "worth exposing as a per-server setting...
        /// since it depends on the user's deployment, not on Emby itself"). Null/empty for
        /// every other Kind.
        /// </summary>
        public string? PathPrefix { get; init; }

        /// <summary>Jellyfin/Emby only - which strategy to reconstruct at connect time. Null for Subsonic (always username+password) and Local (no auth).</summary>
        public MediaBrowserAuthMethod? AuthMethod { get; init; }

        /// <summary>
        /// Non-secret. For Subsonic or MediaBrowserAuthMethod.Password, this is the username.
        /// For MediaBrowserAuthMethod.ApiKey, this is the paired userId - the same repurposing
        /// CredentialVault.SaveApiKey/TryGetApiKey already does with PasswordCredential's
        /// UserName slot (an API key alone isn't usable without it; see that class's header),
        /// carried through here for the same reason rather than inventing a second field for
        /// what's really the same "non-secret identity half of this credential" concept.
        /// Null for Local, and for QuickConnect (which needs no username at all).
        /// </summary>
        public string? Username { get; init; }

        /// <summary>
        /// Settings-side per-source enable/disable (2026-08-08). Defaults true so a registry
        /// file written before this field existed loads every source enabled, unchanged from
        /// today's behaviour - same "missing means true" convention SourceRegistrySnapshot.
        /// MergeDuplicates already uses at the envelope level, no schema version bump needed.
        /// MusicLibrary.SetSourceEnabledAsync is the live counterpart; this is only what gets
        /// persisted/reloaded.
        /// </summary>
        public bool Enabled { get; init; } = true;

        public bool IsLocal => Kind == SourceKind.Local;
    }

    /// <summary>Result of a successful registry load - distinct from "never configured" (LoadAsync returns null for that), same LibrarySnapshot-style contract.</summary>
    public sealed class SourceRegistrySnapshot
    {
        public IReadOnlyList<SourceConfig> Sources { get; init; } = Array.Empty<SourceConfig>();

        /// <summary>Rule 4's total order (PHILOSOPHY.md §4.4) - most-preferred SourceId first. Empty means "no explicit order saved yet" - see ComputeDefaultPriorityOrder.</summary>
        public IReadOnlyList<string> PriorityOrder { get; init; } = Array.Empty<string>();

        /// <summary>PHILOSOPHY.md §3 - defaults true, matches MusicLibrary.MergeDuplicates' own default so a fresh install and a freshly-loaded config agree.</summary>
        public bool MergeDuplicates { get; init; } = true;
    }

    /// <summary>
    /// Phase 6.5 item 9 (see CHANGELOG.md's Phase 6.5 entry). Persists WHICH servers are configured, their
    /// connection shape, the source priority order, and the merge toggle - "source
    /// configuration," not "cache," per PHILOSOPHY.md §5.3's own distinction: losing this means
    /// the user re-adds every server by hand, which is exactly the failure mode
    /// `LocalCacheFolder` (OS-reclaimable by design, correct for everything above it) would
    /// invite here. That's why this class is the one persistence primitive in `Core/Library`
    /// that reads/writes `ApplicationData.Current.LocalFolder`, not `LocalCacheFolder` -
    /// `LibraryIndex`/`TrackListCache`/`ArtCache` all deliberately use the cache folder instead,
    /// and mixing the two up here would be the one-line mistake this class exists to avoid.
    ///
    /// Same "dumb persistence, no orchestration" scope `LibraryIndex.cs` already established:
    /// this does NOT instantiate IMusicSource/IMediaBrowserAuthStrategy objects, connect to
    /// anything, or touch MusicLibrary/PlaybackEngine. Turning a loaded SourceConfig back into
    /// a live, connected IMusicSource - looking up its secret in CredentialVault, picking the
    /// concrete SubsonicSource/JellyfinSource/EmbySource/LocalFileSource type, registering it
    /// with MusicLibrary - is item 11's "wire CredentialVault into the connect flows" (a hard
    /// prerequisite for "launch -> browsing," §8) or Phase 7c's settings UI, not this one.
    ///
    /// SERIALIZATION (CLAUDE.md's .NET Native traps): Utf8JsonWriter/JsonDocument, schemaVersion-gated,
    /// identical contract to LibraryIndex/TrackListCache - see either for the reasoning, not
    /// repeated here.
    ///
    /// ONE JSON FILE for the whole registry (unlike LibraryIndex's one-per-source or
    /// TrackListCache's one-per-album) - there's exactly one list of configured sources for the
    /// whole app, not one per anything, so one file is the natural shape and there's no LRU/
    /// eviction concern the way there is for the two per-item caches.
    /// </summary>
    public static class SourceRegistry
    {
        // Bump on ANY change to WriteConfig/ReadConfig's field set or the envelope fields below -
        // same self-invalidating contract as LibraryIndex.CurrentSchemaVersion.
        private const int CurrentSchemaVersion = 1;

        private const string FileName = "SourceRegistry.json";

        /// <summary>
        /// Null means "never configured" (first launch - Phase 7 renders an add-a-server
        /// prompt, same as MusicLibrary's Empty state) OR "corrupt/schemaVersion mismatch" -
        /// both are a cold config to the caller, never an error, same collapsing LibraryIndex
        /// already does for its own two "nothing usable" cases.
        /// </summary>
        public static async Task<SourceRegistrySnapshot?> LoadAsync(CancellationToken ct = default)
        {
            try
            {
                var folder = ApplicationData.Current.LocalFolder; // config, NOT LocalCacheFolder - see class header
                if (!(await folder.TryGetItemAsync(FileName) is StorageFile file)) return null;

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
                    // delete it, same reasoning as LibraryIndex/TrackListCache: a file this
                    // build can never re-validate shouldn't sit around forever.
                    await TryDeleteAsync(folder);
                    return null;
                }

                ct.ThrowIfCancellationRequested();

                bool mergeDuplicates = !(root.TryGetProperty("mergeDuplicates", out var mdEl) && mdEl.ValueKind == JsonValueKind.False);

                var priorityOrder = new List<string>();
                if (root.TryGetProperty("priorityOrder", out var poEl) && poEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in poEl.EnumerateArray())
                    {
                        if (el.ValueKind == JsonValueKind.String) priorityOrder.Add(el.GetString()!);
                    }
                }

                var sources = new List<SourceConfig>();
                if (root.TryGetProperty("sources", out var sourcesEl) && sourcesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in sourcesEl.EnumerateArray())
                    {
                        var config = ReadConfig(el);
                        if (config != null) sources.Add(config); // skip just this row, not the whole registry - see ReadConfig
                    }
                }

                return new SourceRegistrySnapshot { Sources = sources, PriorityOrder = priorityOrder, MergeDuplicates = mergeDuplicates };
            }
            catch
            {
                return null; // any parse/read failure = treat as never-configured; the caller falls back to onboarding
            }
        }

        /// <summary>
        /// Overwrites the whole registry. Best-effort: a failed write just means the next
        /// launch falls back to "never configured" and the user re-adds servers, same tradeoff
        /// every other Save in this codebase makes.
        /// </summary>
        public static async Task SaveAsync(
            IReadOnlyList<SourceConfig> sources,
            IReadOnlyList<string> priorityOrder,
            bool mergeDuplicates,
            CancellationToken ct = default)
        {
            try
            {
                ct.ThrowIfCancellationRequested();

                var folder = ApplicationData.Current.LocalFolder; // config, NOT LocalCacheFolder - see class header
                var file = await folder.CreateFileAsync(FileName, CreationCollisionOption.ReplaceExisting);

                using var ms = new MemoryStream();
                using (var writer = new Utf8JsonWriter(ms))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("schemaVersion", CurrentSchemaVersion);
                    writer.WriteString("savedAtUtc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    writer.WriteBoolean("mergeDuplicates", mergeDuplicates);
                    writer.WriteStartArray("priorityOrder");
                    foreach (var sourceId in priorityOrder) writer.WriteStringValue(sourceId);
                    writer.WriteEndArray();
                    writer.WriteStartArray("sources");
                    foreach (var config in sources) WriteConfig(writer, config);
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

        /// <summary>Deletes the whole registry file. Mainly for tests (see the in-app spike button) - a real "reset configuration" feature would call this too.</summary>
        public static async Task DeleteAsync()
        {
            try
            {
                await TryDeleteAsync(ApplicationData.Current.LocalFolder);
            }
            catch
            {
                // Best-effort - an orphaned file just sits unread until the next SaveAsync replaces it.
            }
        }

        private static async Task TryDeleteAsync(StorageFolder folder)
        {
            if (await folder.TryGetItemAsync(FileName) is StorageFile file) await file.DeleteAsync();
        }

        // --- the "local-first" default (item 5's forward note) ---

        /// <summary>
        /// PHILOSOPHY.md §2's locked "source priority defaults local-first" - the smarter
        /// default AlbumMerger.cs's own header comment and MusicLibrary.SourcePriorityOrder's
        /// doc comment both flagged as "belongs to item 9, once sources carry an actual notion
        /// of 'this one is local'" (SourceConfig.IsLocal, above). Local sources sort first (in
        /// their given relative order), then every remote source (likewise in its given
        /// relative order) - a stable partition, not a full reorder, so two local sources or
        /// two remote sources never swap relative to each other for no reason.
        ///
        /// Pure function, no I/O - a caller (item 11/12's wiring, or Phase 7c's settings UI)
        /// calls this to seed MusicLibrary.SourcePriorityOrder whenever no explicit
        /// PriorityOrder has been saved yet (SourceRegistrySnapshot.PriorityOrder.Count == 0).
        /// NOT called by anything yet - see this file's own "what this class does not do."
        /// </summary>
        public static IReadOnlyList<string> ComputeDefaultPriorityOrder(IReadOnlyList<SourceConfig> sources)
        {
            var local = new List<string>();
            var remote = new List<string>();
            foreach (var config in sources)
            {
                (config.IsLocal ? local : remote).Add(config.SourceId);
            }
            local.AddRange(remote);
            return local;
        }

        // --- per-source (de)serialization ---

        private static void WriteConfig(Utf8JsonWriter writer, SourceConfig config)
        {
            writer.WriteStartObject();
            writer.WriteString("sourceId", config.SourceId);
            writer.WriteString("displayName", config.DisplayName);
            writer.WriteString("kind", config.Kind.ToString());
            if (config.BaseUrl != null) writer.WriteString("baseUrl", config.BaseUrl);
            if (!string.IsNullOrEmpty(config.PathPrefix)) writer.WriteString("pathPrefix", config.PathPrefix);
            if (config.AuthMethod.HasValue) writer.WriteString("authMethod", config.AuthMethod.Value.ToString());
            if (config.Username != null) writer.WriteString("username", config.Username);
            writer.WriteBoolean("enabled", config.Enabled);
            writer.WriteEndObject();
        }

        // SourceId/DisplayName/Kind are the load-bearing identity fields - a row missing any of
        // them, or with a Kind this build doesn't recognize, is unusable and dropped rather than
        // defaulted, same "skip just this row" policy LibraryIndex.ReadAlbum/TrackListCache.
        // ReadTrack already use.
        private static SourceConfig? ReadConfig(JsonElement el)
        {
            if (!el.TryGetProperty("sourceId", out var idEl) || idEl.ValueKind != JsonValueKind.String) return null;
            if (!el.TryGetProperty("displayName", out var nameEl) || nameEl.ValueKind != JsonValueKind.String) return null;
            if (!el.TryGetProperty("kind", out var kindEl) || kindEl.ValueKind != JsonValueKind.String) return null;
            if (!Enum.TryParse<SourceKind>(kindEl.GetString() ?? string.Empty, out var kind)) return null;

            MediaBrowserAuthMethod? authMethod = null;
            if (el.TryGetProperty("authMethod", out var authEl) && authEl.ValueKind == JsonValueKind.String &&
                Enum.TryParse<MediaBrowserAuthMethod>(authEl.GetString() ?? string.Empty, out var parsedAuth))
            {
                authMethod = parsedAuth;
            }

            // Missing means true (field didn't exist before 2026-08-08 - see Enabled's own
            // doc comment), same convention as the envelope-level mergeDuplicates above.
            bool enabled = !(el.TryGetProperty("enabled", out var enEl) && enEl.ValueKind == JsonValueKind.False);

            return new SourceConfig
            {
                SourceId = idEl.GetString()!,
                DisplayName = nameEl.GetString()!,
                Kind = kind,
                BaseUrl = el.TryGetProperty("baseUrl", out var urlEl) && urlEl.ValueKind == JsonValueKind.String ? urlEl.GetString() : null,
                PathPrefix = el.TryGetProperty("pathPrefix", out var ppEl) && ppEl.ValueKind == JsonValueKind.String ? ppEl.GetString() : null,
                AuthMethod = authMethod,
                Username = el.TryGetProperty("username", out var userEl) && userEl.ValueKind == JsonValueKind.String ? userEl.GetString() : null,
                Enabled = enabled,
            };
        }
    }
}
