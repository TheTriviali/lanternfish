using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Lanternfish.Personal
{
    /// <summary>
    /// Result of decoding a saved file. Distinguishes "never saved" (Warning == null,
    /// Document == PersonalLibraryDocument.Empty, this is just first launch) from "saved
    /// but unreadable" (Warning != null - corrupt bytes or a schemaVersion this build
    /// doesn't recognize). SourceRegistry.LoadAsync collapses both cases to a bare null;
    /// this store keeps them distinct on purpose (see PersonalLibraryStore's header) so a
    /// caller CAN warn the user about the second case instead of silently starting their
    /// playlists over - Phase B's actual requirement, not just a style choice.
    /// </summary>
    public sealed class PersonalLibraryDecodeResult
    {
        public PersonalLibraryDocument Document { get; init; } = PersonalLibraryDocument.Empty;
        public string? Warning { get; init; }

        /// <summary>
        /// Phase G (§06) - WHY the load produced a warning, as typed information rather than as
        /// something a caller has to infer from the message text. Exists so the UWP layer can
        /// attach the right error code (XMP-PER01 vs XMP-PER02) without string-sniffing a
        /// human-readable sentence, which would silently stop working the first time that
        /// sentence is reworded.
        /// </summary>
        public PersonalLoadFailure Failure { get; init; } = PersonalLoadFailure.None;

        public static readonly PersonalLibraryDecodeResult NeverSaved =
            new PersonalLibraryDecodeResult { Document = PersonalLibraryDocument.Empty, Warning = null };
    }

    /// <summary>Why a personal-library load could not produce the saved document. <see cref="None"/> covers both success and a first launch with nothing saved.</summary>
    public enum PersonalLoadFailure
    {
        None,

        /// <summary>The backend could not hand over the bytes at all - an I/O error, not "no file".</summary>
        ReadFailed,

        /// <summary>Bytes were read but could not be decoded - corrupt content, or a schemaVersion outside this build's readable range.</summary>
        Undecodable,
    }

    /// <summary>
    /// Hand-written Utf8JsonWriter/JsonDocument encode+decode for the personal-library
    /// file, deliberately pure (byte[] in, byte[]/PersonalLibraryDecodeResult out - no I/O,
    /// no Windows.Storage) so it's testable from Lanternfish.Personal.Tests without a
    /// packaged app host. Same discipline as SourceRegistry.cs/LibraryIndex.cs in the UWP
    /// project: never System.Text.Json.JsonSerializer (CLAUDE.md's first-listed .NET Native
    /// trap - reflection-based serialization dies under the ilc AOT pass in Release even
    /// though it compiles fine on CoreCLR).
    ///
    /// ONE JSON FILE for both playlists and likes, not two - same reasoning SourceRegistry
    /// gives for using one file for the whole source list: there's one personal library per
    /// app, not one per playlist, and a single envelope means one atomic save instead of
    /// two writes that could disagree with each other after a crash between them.
    ///
    /// A bad ROW (missing entryId/candidates, an empty candidate list) is dropped from its
    /// own list, not the whole document - same "skip just this row" policy
    /// SourceRegistry.ReadConfig/LibraryIndex.ReadAlbum already use. A bad DOCUMENT
    /// (garbage bytes, wrong schemaVersion) is reported via PersonalLibraryDecodeResult.Warning
    /// rather than silently discarded - see that type's header for why this differs from
    /// SourceRegistry's plain-null collapse.
    /// </summary>
    public static class PersonalLibrarySerializer
    {
        // Bump on any change to the envelope or the per-model Write/Read field sets, same
        // self-invalidating contract every other persisted format in this app uses.
        //
        // v1 -> v2 (Phase G): added "recents" and "shelves".
        public const int CurrentSchemaVersion = 2;

        /// <summary>
        /// The oldest schema this build can still read. ⚠ THIS IS NOT DECORATION - it is the
        /// difference between an upgrade and data loss.
        ///
        /// Decode originally required <c>schemaVersion == CurrentSchemaVersion</c> exactly and
        /// returned an empty document plus a "could not be read" warning otherwise. Bumping the
        /// constant to 2 under that rule would have told every existing user their personal
        /// library was corrupt and started their playlists and likes over from nothing, on the
        /// first launch after the update - a silent, unrecoverable wipe of exactly the data
        /// this store exists to protect. v1 and v2 differ only by two ADDED arrays, so a v1 file
        /// decodes as a perfectly valid v2 document with those two empty; the next save rewrites
        /// it as v2.
        ///
        /// Keep this at the oldest version whose fields are still a strict subset of the
        /// current one. A future BREAKING change (a field whose meaning changes, not one that is
        /// merely added) is what should raise it - and that change needs a real migration here,
        /// not a bumped floor.
        /// </summary>
        public const int MinimumReadableSchemaVersion = 1;

        // Serialized enum names. Written as strings rather than ordinals so inserting a case
        // anywhere but the end can't silently reinterpret stored rows - see RecentKind's and
        // ShelfKind's own headers. Parsing is by explicit switch rather than Enum.Parse:
        // reflection-based parsing is the same .NET Native trap as JsonSerializer, and an
        // explicit switch also gives "unknown value" a defined behaviour (drop the row) instead
        // of an exception.
        private const string KindAlbum = "album";
        private const string KindArtist = "artist";
        private const string KindPlaylist = "playlist";
        private const string KindLikedSongs = "likedSongs";

        public static byte[] Encode(PersonalLibraryDocument document)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteNumber("schemaVersion", CurrentSchemaVersion);
                writer.WriteString("savedAtUtc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));

                writer.WriteStartArray("playlists");
                foreach (var playlist in document.Playlists) WritePlaylist(writer, playlist);
                writer.WriteEndArray();

                writer.WriteStartArray("likes");
                foreach (var like in document.Likes) WriteLike(writer, like);
                writer.WriteEndArray();

                // v2 (Phase G). Written unconditionally, even when empty - an absent array and
                // an empty one already mean the same thing on read, and always emitting both
                // keeps a hand-inspected file honest about what this build understands.
                writer.WriteStartArray("recents");
                foreach (var recent in document.Recents) WriteRecent(writer, recent);
                writer.WriteEndArray();

                writer.WriteStartArray("shelves");
                foreach (var shelf in document.Shelves) WriteShelf(writer, shelf);
                writer.WriteEndArray();

                writer.WriteEndObject();
            }
            return ms.ToArray();
        }

        public static PersonalLibraryDecodeResult Decode(byte[]? raw)
        {
            if (raw == null || raw.Length == 0) return PersonalLibraryDecodeResult.NeverSaved;

            try
            {
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;

                // Accepts a RANGE, not one exact value - see MinimumReadableSchemaVersion for
                // why an exact match would have wiped every existing user's playlists on the
                // Phase G update. A version NEWER than this build's is still rejected: those
                // fields have meanings this code doesn't know, and re-saving would silently
                // truncate them.
                if (!root.TryGetProperty("schemaVersion", out var versionEl) ||
                    versionEl.ValueKind != JsonValueKind.Number ||
                    versionEl.GetInt32() < MinimumReadableSchemaVersion ||
                    versionEl.GetInt32() > CurrentSchemaVersion)
                {
                    return new PersonalLibraryDecodeResult
                    {
                        Document = PersonalLibraryDocument.Empty,
                        Warning = "Personal library file has an unrecognized schema version and could not be read.",
                        Failure = PersonalLoadFailure.Undecodable,
                    };
                }

                var playlists = new List<Playlist>();
                if (root.TryGetProperty("playlists", out var playlistsEl) && playlistsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in playlistsEl.EnumerateArray())
                    {
                        var playlist = ReadPlaylist(el);
                        if (playlist != null) playlists.Add(playlist);
                    }
                }

                var likes = new List<LikeEntry>();
                if (root.TryGetProperty("likes", out var likesEl) && likesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in likesEl.EnumerateArray())
                    {
                        var like = ReadLike(el);
                        if (like != null) likes.Add(like);
                    }
                }

                // v2 arrays. Absent in a v1 file, which is not an error - see
                // MinimumReadableSchemaVersion.
                var recents = new List<RecentEntry>();
                if (root.TryGetProperty("recents", out var recentsEl) && recentsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in recentsEl.EnumerateArray())
                    {
                        var recent = ReadRecent(el);
                        if (recent != null) recents.Add(recent);
                    }
                }

                var shelves = new List<ShelfPreference>();
                if (root.TryGetProperty("shelves", out var shelvesEl) && shelvesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in shelvesEl.EnumerateArray())
                    {
                        var shelf = ReadShelf(el);
                        if (shelf != null) shelves.Add(shelf);
                    }
                }

                return new PersonalLibraryDecodeResult
                {
                    Document = new PersonalLibraryDocument
                    {
                        Playlists = playlists,
                        Likes = likes,
                        Recents = recents,
                        Shelves = shelves,
                    },
                    Warning = null,
                };
            }
            catch (JsonException ex)
            {
                return new PersonalLibraryDecodeResult
                {
                    Document = PersonalLibraryDocument.Empty,
                    Warning = $"Personal library file is corrupt and could not be read: {ex.Message}",
                    Failure = PersonalLoadFailure.Undecodable,
                };
            }
        }

        // --- TrackReference ---

        private static void WriteReference(Utf8JsonWriter writer, TrackReference reference)
        {
            writer.WriteStartObject();
            writer.WriteString("sourceId", reference.SourceId);
            writer.WriteString("trackId", reference.TrackId);
            writer.WriteEndObject();
        }

        private static TrackReference? ReadReference(JsonElement el)
        {
            if (!el.TryGetProperty("sourceId", out var sourceIdEl) || sourceIdEl.ValueKind != JsonValueKind.String) return null;
            if (!el.TryGetProperty("trackId", out var trackIdEl) || trackIdEl.ValueKind != JsonValueKind.String) return null;
            return new TrackReference { SourceId = sourceIdEl.GetString()!, TrackId = trackIdEl.GetString()! };
        }

        private static List<TrackReference> ReadCandidates(JsonElement parent)
        {
            var candidates = new List<TrackReference>();
            if (parent.TryGetProperty("candidates", out var candidatesEl) && candidatesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in candidatesEl.EnumerateArray())
                {
                    var reference = ReadReference(el);
                    if (reference != null) candidates.Add(reference);
                }
            }
            return candidates;
        }

        // --- PlaylistEntry / Playlist ---

        private static void WriteEntry(Utf8JsonWriter writer, PlaylistEntry entry)
        {
            writer.WriteStartObject();
            writer.WriteString("entryId", entry.EntryId);
            writer.WriteStartArray("candidates");
            foreach (var candidate in entry.Candidates) WriteReference(writer, candidate);
            writer.WriteEndArray();
            writer.WriteString("title", entry.Title);
            writer.WriteString("artist", entry.Artist);
            writer.WriteString("album", entry.Album);
            writer.WriteNumber("durationSeconds", entry.Duration.TotalSeconds);
            writer.WriteString("addedAtUtc", entry.AddedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteEndObject();
        }

        // EntryId and at least one candidate are load-bearing - an entry with neither can't
        // be identified or ever resolved, so (like SourceRegistry.ReadConfig) it's dropped
        // rather than kept as a permanently-broken row. This is NOT the "unavailable
        // entry" case (Decision 2) - an entry with candidates whose sourceIds simply aren't
        // registered right now still round-trips fine; it's this parse-time check alone
        // that draws the line.
        private static PlaylistEntry? ReadEntry(JsonElement el)
        {
            if (!el.TryGetProperty("entryId", out var idEl) || idEl.ValueKind != JsonValueKind.String) return null;
            var candidates = ReadCandidates(el);
            if (candidates.Count == 0) return null;

            double durationSeconds = el.TryGetProperty("durationSeconds", out var durEl) && durEl.ValueKind == JsonValueKind.Number
                ? durEl.GetDouble()
                : 0;
            DateTimeOffset addedAtUtc = el.TryGetProperty("addedAtUtc", out var addedEl) && addedEl.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(addedEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed
                : default;

            return new PlaylistEntry
            {
                EntryId = idEl.GetString()!,
                Candidates = candidates,
                Title = el.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String ? titleEl.GetString()! : string.Empty,
                Artist = el.TryGetProperty("artist", out var artistEl) && artistEl.ValueKind == JsonValueKind.String ? artistEl.GetString()! : string.Empty,
                Album = el.TryGetProperty("album", out var albumEl) && albumEl.ValueKind == JsonValueKind.String ? albumEl.GetString()! : string.Empty,
                Duration = TimeSpan.FromSeconds(durationSeconds),
                AddedAtUtc = addedAtUtc,
            };
        }

        private static void WritePlaylist(Utf8JsonWriter writer, Playlist playlist)
        {
            writer.WriteStartObject();
            writer.WriteString("playlistId", playlist.PlaylistId);
            writer.WriteString("name", playlist.Name);
            writer.WriteString("createdAtUtc", playlist.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteString("updatedAtUtc", playlist.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteStartArray("entries");
            foreach (var entry in playlist.Entries) WriteEntry(writer, entry);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        private static Playlist? ReadPlaylist(JsonElement el)
        {
            if (!el.TryGetProperty("playlistId", out var idEl) || idEl.ValueKind != JsonValueKind.String) return null;
            if (!el.TryGetProperty("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String) return null;

            var entries = new List<PlaylistEntry>();
            if (el.TryGetProperty("entries", out var entriesEl) && entriesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var entryEl in entriesEl.EnumerateArray())
                {
                    // Duplicate entries (same candidates/title, different entryId) both
                    // survive here unmodified - nothing about this loop deduplicates.
                    var entry = ReadEntry(entryEl);
                    if (entry != null) entries.Add(entry);
                }
            }

            DateTimeOffset ReadTimestamp(string prop) =>
                el.TryGetProperty(prop, out var tsEl) && tsEl.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(tsEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                    ? parsed
                    : default;

            return new Playlist
            {
                PlaylistId = idEl.GetString()!,
                Name = nameEl.GetString()!,
                CreatedAtUtc = ReadTimestamp("createdAtUtc"),
                UpdatedAtUtc = ReadTimestamp("updatedAtUtc"),
                Entries = entries,
            };
        }

        // --- RecentEntry (v2) ---

        private static void WriteRecent(Utf8JsonWriter writer, RecentEntry recent)
        {
            writer.WriteStartObject();
            writer.WriteString("entryId", recent.EntryId);
            writer.WriteString("kind", KindToString(recent.Kind));
            writer.WriteString("containerKey", recent.ContainerKey);
            writer.WriteString("title", recent.Title);
            writer.WriteString("subtitle", recent.Subtitle);
            writer.WriteString("playedAtUtc", recent.PlayedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteNumber("playCount", recent.PlayCount);
            writer.WriteEndObject();
        }

        // entryId and a recognized kind are load-bearing - same "drop just this row" policy
        // ReadEntry/ReadLike use. containerKey is deliberately NOT required: LikedSongs has no
        // key (there is exactly one of it), so requiring a non-empty one would silently drop
        // that row every time.
        private static RecentEntry? ReadRecent(JsonElement el)
        {
            if (!el.TryGetProperty("entryId", out var idEl) || idEl.ValueKind != JsonValueKind.String) return null;
            if (!el.TryGetProperty("kind", out var kindEl) || kindEl.ValueKind != JsonValueKind.String) return null;
            if (!TryParseKind(kindEl.GetString(), out var kind)) return null; // written by a newer build - unusable here

            DateTimeOffset playedAtUtc = el.TryGetProperty("playedAtUtc", out var playedEl) && playedEl.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(playedEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed
                : default;

            // Clamped at >= 1 rather than taken raw: this row EXISTS, which means the container
            // was played at least once, so a missing or nonsensical count is better answered
            // with the weakest true statement than with a zero that would misreport a future
            // "Top" shelf. Same spirit as ReadEntry defaulting a missing duration to zero -
            // fill in the honest value, don't drop the row.
            int playCount = el.TryGetProperty("playCount", out var countEl) && countEl.ValueKind == JsonValueKind.Number
                ? countEl.GetInt32()
                : 1;
            if (playCount < 1) playCount = 1;

            return new RecentEntry
            {
                EntryId = idEl.GetString()!,
                Kind = kind,
                ContainerKey = el.TryGetProperty("containerKey", out var keyEl) && keyEl.ValueKind == JsonValueKind.String ? keyEl.GetString()! : string.Empty,
                Title = el.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String ? titleEl.GetString()! : string.Empty,
                Subtitle = el.TryGetProperty("subtitle", out var subEl) && subEl.ValueKind == JsonValueKind.String ? subEl.GetString()! : string.Empty,
                PlayedAtUtc = playedAtUtc,
                PlayCount = playCount,
            };
        }

        private static string KindToString(RecentKind kind) => kind switch
        {
            RecentKind.Artist => KindArtist,
            RecentKind.Playlist => KindPlaylist,
            RecentKind.LikedSongs => KindLikedSongs,
            _ => KindAlbum,
        };

        private static bool TryParseKind(string? value, out RecentKind kind)
        {
            switch (value)
            {
                case KindAlbum: kind = RecentKind.Album; return true;
                case KindArtist: kind = RecentKind.Artist; return true;
                case KindPlaylist: kind = RecentKind.Playlist; return true;
                case KindLikedSongs: kind = RecentKind.LikedSongs; return true;
                default: kind = RecentKind.Album; return false;
            }
        }

        // --- ShelfPreference (v2) ---

        private static void WriteShelf(Utf8JsonWriter writer, ShelfPreference shelf)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", ShelfKindToString(shelf.Kind));
            writer.WriteBoolean("enabled", shelf.Enabled);
            writer.WriteEndObject();
        }

        // An unrecognized kind is dropped here and then re-appended by
        // PersonalLibraryEdits.NormalizeShelves if this build knows it - see ShelfKind's header
        // for why that combination is what makes a downgrade lose only a position.
        private static ShelfPreference? ReadShelf(JsonElement el)
        {
            if (!el.TryGetProperty("kind", out var kindEl) || kindEl.ValueKind != JsonValueKind.String) return null;
            if (!TryParseShelfKind(kindEl.GetString(), out var kind)) return null;

            return new ShelfPreference
            {
                Kind = kind,
                // Absent means shown. A layout row that exists at all was written by this app,
                // and the interesting thing it records is usually the ORDER; defaulting a
                // missing flag to hidden would make a truncated write silently blank Home.
                Enabled = !el.TryGetProperty("enabled", out var enabledEl) || enabledEl.ValueKind != JsonValueKind.False,
            };
        }

        private static string ShelfKindToString(ShelfKind kind) => kind switch
        {
            ShelfKind.RecentlyAdded => "recentlyAdded",
            ShelfKind.Playlists => "playlists",
            ShelfKind.LikedSongs => "likedSongs",
            ShelfKind.FromYourLibrary => "fromYourLibrary",
            ShelfKind.RecentArtists => "recentArtists",
            _ => "recentlyPlayed",
        };

        private static bool TryParseShelfKind(string? value, out ShelfKind kind)
        {
            switch (value)
            {
                case "recentlyPlayed": kind = ShelfKind.RecentlyPlayed; return true;
                case "recentlyAdded": kind = ShelfKind.RecentlyAdded; return true;
                case "playlists": kind = ShelfKind.Playlists; return true;
                case "likedSongs": kind = ShelfKind.LikedSongs; return true;
                case "fromYourLibrary": kind = ShelfKind.FromYourLibrary; return true;
                case "recentArtists": kind = ShelfKind.RecentArtists; return true;
                default: kind = ShelfKind.RecentlyPlayed; return false;
            }
        }

        // --- LikeEntry ---

        private static void WriteLike(Utf8JsonWriter writer, LikeEntry like)
        {
            writer.WriteStartObject();
            writer.WriteStartArray("candidates");
            foreach (var candidate in like.Candidates) WriteReference(writer, candidate);
            writer.WriteEndArray();
            writer.WriteString("title", like.Title);
            writer.WriteString("artist", like.Artist);
            writer.WriteString("album", like.Album);
            writer.WriteString("addedAtUtc", like.AddedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteEndObject();
        }

        private static LikeEntry? ReadLike(JsonElement el)
        {
            var candidates = ReadCandidates(el);
            if (candidates.Count == 0) return null; // no identity to unlike/resolve by - unusable row, dropped

            DateTimeOffset addedAtUtc = el.TryGetProperty("addedAtUtc", out var addedEl) && addedEl.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(addedEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed
                : default;

            return new LikeEntry
            {
                Candidates = candidates,
                Title = el.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String ? titleEl.GetString()! : string.Empty,
                Artist = el.TryGetProperty("artist", out var artistEl) && artistEl.ValueKind == JsonValueKind.String ? artistEl.GetString()! : string.Empty,
                Album = el.TryGetProperty("album", out var albumEl) && albumEl.ValueKind == JsonValueKind.String ? albumEl.GetString()! : string.Empty,
                AddedAtUtc = addedAtUtc,
            };
        }
    }
}
