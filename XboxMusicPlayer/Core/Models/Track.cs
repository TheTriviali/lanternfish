using System;
using System.Collections.Generic;

namespace Lanternfish.Core.Models
{
    public enum AudioFormat
    {
        Unknown,
        Flac,
        Alac,
        Mp3,
        Aac,
        Ogg,
        Wav,
        // Appended, rather than inserted, so any out-of-process consumer that happened to
        // persist the enum numerically is not reinterpreted. TrackListCache itself stores its
        // name and therefore reads this additive value without a schema change.
        Opus
    }

    /// <summary>
    /// A single playable track. Deliberately source-agnostic: a Track from Subsonic,
    /// Jellyfin, or a USB drive all look the same to the playback engine. Only the
    /// IMusicSource that produced it knows how to resolve StreamUri lazily.
    /// </summary>
    public sealed class Track
    {
        // Composite key so IDs never collide across backends, e.g. "subsonic:home-nas:3841"
        public string Id { get; init; } = string.Empty;
        public string SourceId { get; init; } = string.Empty;

        public string Title { get; init; } = string.Empty;
        public string Artist { get; init; } = string.Empty;
        public string Album { get; init; } = string.Empty;
        public int? DiscNumber { get; init; }
        public int? TrackNumber { get; init; }
        public TimeSpan Duration { get; init; }

        public AudioFormat Format { get; init; } = AudioFormat.Unknown;
        public int? BitDepth { get; init; }
        public int? SampleRate { get; init; }
        public int? Bitrate { get; init; }
        public long? SizeBytes { get; init; }

        // Local files: file:// StorageFile path. Remote: resolved lazily by the owning
        // IMusicSource (may embed auth tokens / transcode params) - don't cache these
        // long-term, re-resolve per playback session.
        public Uri? StreamUri { get; set; }
        public Uri? ArtUri { get; set; }

        /// <summary>
        /// The backend's OWN id for the item whose artwork represents this track - which is
        /// often not the track. On Jellyfin/Emby an audio item usually carries no Primary
        /// image of its own (the image belongs to the album), and /Items/{songId}/Images/Primary
        /// answers 404 rather than falling back to the parent - which is exactly why album art
        /// appeared in the library grid (built from album ids) and not on Now Playing (built
        /// from track ids). Added 2026-08-15.
        ///
        /// <para>
        /// Deliberately an ID and not a URI, which is what lets it be PERSISTED where ArtUri
        /// cannot be: it carries no session token and does not expire, so TrackListCache
        /// round-trips it and a cache-hit Track can still resolve fresh art. Null means "use
        /// this track's own id", so every source that never sets it keeps today's behaviour.
        /// </para>
        /// </summary>
        public string? ArtItemId { get; init; }

        // Local files only: the real on-disk path (StorageFile.Path), pulled forward from
        // item 13's planned "Track gains Path" model change because item 7's volume-
        // availability probe (PHILOSOPHY.md §4.6) needs it now - same precedent as item 6
        // pulling Bitrate forward for AlbumMerger's rule 3. NOT used for playback resolution
        // (that goes through the FutureAccessList token already embedded in Id/StreamUri -
        // raw path access outside the sandbox would need broadFileSystemAccess, which §2
        // deliberately avoids). Null for every remote source.
        public string? Path { get; init; }

        // Rough signal for whether this track is safe to play "raw" (no transcode) given
        // background memory constraints. Set by the source based on format + bitrate.
        public bool PreferDirectStream { get; init; } = true;
    }

    public sealed class Album
    {
        public string Id { get; init; } = string.Empty;
        public string SourceId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Artist { get; init; } = string.Empty;
        public int? Year { get; init; }
        public Uri? ArtUri { get; init; }
        public int TrackCount { get; init; }

        // Phase 7a (see CHANGELOG.md) - backs the "Recently Added" sort mode. PHILOSOPHY.md §9.6
        // originally assumed this was already populated by the incremental-refresh work
        // (§5.5) - it wasn't; §5.5 is still deferred (see MusicLibrary.cs's own header) and
        // is a DIFFERENT feature anyway (a server-side sort/stop-early optimization for
        // crawling, which does need an IMusicSource signature change). This field needs none
        // of that: it's a plain additive Album field, same shape as the Format/BitDepth/etc.
        // quality hints, populated straight from data each source's existing album-list call
        // already fetches (or one field added to an existing Fields= request) - no crawl
        // behaviour changes, no IMusicSource change. Null where a source can't report it.
        public DateTimeOffset? DateCreated { get; init; }

        // --- quality hints, added for AlbumMerger (PHILOSOPHY.md §4.4) ---
        //
        // All five additive and all five OPTIONAL - AlbumMerger's ranking is written to
        // skip a rule rather than treat a null as "loses" (§4.4/§4.5), specifically because
        // these are cheap-or-nothing today, not "always populated": LocalFileSource (item 6)
        // populates every field here from its first track's already-fetched properties -
        // Format for free (the extension was always known), the other four via the one
        // extra RetrievePropertiesAsync call BuildIndexAsync now makes. Subsonic/Jellyfin/
        // Emby leave all five null indefinitely: none of their album-LIST endpoints carry
        // per-track format/bitrate (only their per-track endpoints do, via
        // GetAlbumTracksAsync, which isn't called for every album in a large library - that
        // would defeat §5.2's whole album-index-is-cheap argument). A null here isn't a bug
        // to fix, it's "this source can't know this without a network call the browse layer
        // isn't willing to make for every tile."
        public AudioFormat? Format { get; init; }
        public int? BitDepth { get; init; }
        public int? SampleRate { get; init; }
        public int? Bitrate { get; init; }
        public long? SizeBytes { get; init; }

        // Local files only, same first-track-onto-Album pattern as the quality hints above -
        // one representative track's Path, used ONLY by LocalFileSource.IsReachable to group
        // this album by volume for AlbumMerger's rule-0 reachability gate (PHILOSOPHY.md §4.6).
        // Not shown in the UI, not part of merge/sort identity. Null for every remote source -
        // servers don't have a "volume" concept; a down server is a source-level Offline flag
        // instead (SourceStatus.State), not a per-album exclusion.
        public string? Path { get; init; }

        // Item 13 (see CHANGELOG.md's Phase 6.5 entry; PHILOSOPHY.md §4.7's "merged entities keep their provenance" -
        // the LAST Phase 6.5 item). Every distinct SourceId that contributed a candidate to
        // this displayed row, always at least one entry (an album unique to one source, or the
        // whole merge-off view, still populates its own SourceId here - a caller checks
        // Sources.Count > 1 for "show the affordance," not Sources being null/empty vs not).
        // Populated fresh by MusicLibrary.BuildMerged on every merge, NOT by any IMusicSource
        // and NOT persisted to LibraryIndex.json (same "merge-time-only, not a raw per-source
        // fact" treatment items 5-7 already gave the quality hints and Path above) - a
        // per-source Album fetched straight from IMusicSource.GetAlbumsAsync has this at its
        // default (empty) until MusicLibrary's merge pass runs.
        public IReadOnlyList<string> Sources { get; init; } = Array.Empty<string>();
    }
}
