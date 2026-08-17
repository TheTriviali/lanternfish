using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Core.Models;
using Lanternfish.Player.Logic.Lyrics;

namespace Lanternfish.Core.Sources
{
    /// <summary>
    /// A music backend: Subsonic/OpenSubsonic, Jellyfin, Emby, a USB drive, whatever
    /// comes next. The player, the queue, and the UI never talk to a backend directly -
    /// they only ever talk to this interface. This is what keeps "add Plex support" a
    /// one-class change instead of a rewrite.
    /// </summary>
    public interface IMusicSource
    {
        /// <summary>Stable id, e.g. "subsonic:navidrome-home" - used as a prefix in Track.Id.</summary>
        string SourceId { get; }

        /// <summary>Shown in the UI's source picker.</summary>
        string DisplayName { get; }

        Task<bool> ConnectAsync(CancellationToken ct = default);

        Task<IReadOnlyList<Album>> GetAlbumsAsync(int offset, int limit, CancellationToken ct = default);

        Task<IReadOnlyList<Track>> GetAlbumTracksAsync(string albumId, CancellationToken ct = default);

        Task<IReadOnlyList<Album>> SearchAlbumsAsync(string query, CancellationToken ct = default);

        /// <summary>
        /// Find tracks by title (and, where the backend does it for free, by artist/album
        /// text) - Phase E1. Caps its own result count, same as SearchAlbumsAsync: no limit
        /// parameter, ~25 rows, because this feeds a bounded search section and never an
        /// enumeration. E2's All Songs is a DIFFERENT problem and must not be built on this.
        ///
        /// ⚠ This member breaks Phase 6.5 item 13's "IMusicSource is locked unchanged" rule,
        /// deliberately and with Noah's approval (2026-08-08). The alternative considered was
        /// a second optional capability interface alongside IVolumeAwareSource below - rejected
        /// because all three current sources CAN search tracks, so an optional capability that
        /// every implementer implements is ceremony without payoff. IVolumeAwareSource earns
        /// its separateness because only LocalFileSource has any notion of a volume; that
        /// reasoning does not transfer here. CLAUDE.md's locked-decisions table was updated in
        /// the same commit rather than left to contradict the code.
        ///
        /// Note there is deliberately no SearchArtistsAsync/SearchPlaylistsAsync: artists are
        /// derived from the already-crawled local album index (AlbumKey.ForArtist, same as the
        /// Artists grid) and playlists live in the local personal store, so neither needs to
        /// touch the network. Only tracks are not already on the device.
        /// </summary>
        Task<IReadOnlyList<Track>> SearchTracksAsync(string query, CancellationToken ct = default);

        /// <summary>
        /// Resolve (or refresh) the actual playable URI for a track. Called right before
        /// playback, not cached long-term - remote sources may embed short-lived tokens.
        /// </summary>
        Task<System.Uri> ResolveStreamUriAsync(Track track, CancellationToken ct = default);

        /// <summary>
        /// Synchronous prediction of what ResolveStreamUriAsync would actually send right now -
        /// see StreamFormatInfo's own header for why this needs to exist separately from
        /// Track.Format. Added 2026-08-16 (Noah, live against a real Jellyfin Opus track whose
        /// Track Info showed "OPUS" while it was actually streaming transcoded AAC/HLS).
        ///
        /// Every current source can answer this without touching the network - it is always
        /// exactly the same branch ResolveStreamUriAsync itself takes, read instead of acted on -
        /// so per CLAUDE.md's IMusicSource bar this is an interface member, not a capability
        /// interface (same reasoning as SearchTracksAsync's own header).
        /// </summary>
        StreamFormatInfo DescribeStreamFormat(Track track);

        /// <summary>
        /// Art at a bounded pixel dimension. ALWAYS request a capped size - see
        /// MemoryPressureManager for why uncapped art is the actual background-memory risk,
        /// not audio decode.
        /// </summary>
        Task<System.Uri?> ResolveArtUriAsync(Track track, int maxDimension, CancellationToken ct = default);
    }

    /// <summary>
    /// Optional capability for a source backed by removable/local storage, letting it
    /// participate in AlbumMerger's rule-0 reachability gate (PHILOSOPHY.md §4.4: "a copy on
    /// an unplugged volume ... is excluded from ranking entirely, not ranked-lower" / §4.6's
    /// mechanism for answering that cheaply). Deliberately a SEPARATE interface from
    /// IMusicSource rather than new members on it - only LocalFileSource implements this
    /// today, and §2/item 13 lock IMusicSource itself as unchanged so Phases 1-6 stay proven.
    /// MusicLibrary discovers this via a plain `is` check on the concrete instance handed to
    /// AddSourceAsync, so a source that has no notion of "volume" (every remote backend)
    /// doesn't have to implement two no-op methods it doesn't need.
    /// </summary>
    public interface IVolumeAwareSource
    {
        /// <summary>
        /// Re-checks whether each currently-known volume is still reachable, WITHOUT
        /// rebuilding this source's full metadata index - §4.6's "one probe per volume, not
        /// per track": at most a handful of awaits total, not one per file. A no-op if this
        /// source's index hasn't been built at all yet this session (nothing to group by
        /// volume) - IsReachable stays optimistic until there's something to probe.
        /// </summary>
        Task ProbeVolumesAsync(CancellationToken ct = default);

        /// <summary>
        /// Zero-I/O reachability check for one Album already known to belong to this source
        /// (callers are expected to only ask a source about its own SourceId's albums).
        /// Defaults to true (reachable) whenever reachability can't be determined - no path
        /// recorded, or volumes never probed this session - because an unknown must SKIP the
        /// gate, not fail it: §4.6 makes playback failover the real safety net for a stale
        /// probe, so an over-eager exclusion here is strictly worse than a stale inclusion.
        /// </summary>
        bool IsReachable(Album album);
    }

    /// <summary>
    /// Optional artist-detail capability - R3, decided 2026-08-16. A source that has a real
    /// artist ENTITY can answer this; a source that only has artist *strings* cannot.
    ///
    /// ================= why this is a capability, and R2's is too, for a DIFFERENT reason ==========
    /// CLAUDE.md's bar: add to IMusicSource when every source can honour it, use a capability
    /// interface when they genuinely can't. R2 (All Songs) and R3 (this) were deliberately
    /// decided together because they look like one question, and they are not:
    ///
    ///   R3 is a genuine ABSENCE. Jellyfin/Emby have MusicArtist items; Subsonic has
    ///   getArtistInfo2. LocalFileSource has neither and never will - a folder of MP3s carries
    ///   artist NAMES in tags, with no portrait, no biography, and no artist object to hang
    ///   them on. That is exactly IVolumeAwareSource's shape ("only some sources have the
    ///   concept"), so it gets the same treatment, and the Artist page keeps today's monogram
    ///   + first-album-cover fallback when nobody answers. Nothing regresses for USB users;
    ///   they simply keep what they have until R5's enrichment can supply it from outside.
    ///
    ///   R2 is a genuine PERFORMANCE difference, not an absence - see ISongEnumerationSource.
    ///
    /// ⚠ Keyed on the artist's NAME, not an id, and that is not laziness. This app has no
    /// artist id anywhere: ArtistSummary derives artists by grouping the album index on
    /// Album.Artist (AlbumKey.ForArtist). Taking an id here would force artist ids into the
    /// persisted LibraryIndex - a schema change, a crawl change, and a merge-rule change - to
    /// serve a decorative panel. Each source resolves the name to its own identity internally
    /// (Subsonic needs a getArtists lookup first; the MediaBrowser family can query by name
    /// directly), which keeps that cost where the knowledge is.
    ///
    /// Contract: never throws for "not found" - an unknown artist is a null return, same as
    /// ILyricsSource's clean miss. Must never become a prerequisite for browsing or playback.
    /// </summary>
    public interface IArtistInfoSource
    {
        /// <param name="artistName">Display name as the app derived it from album grouping.</param>
        /// <param name="maxImageDimension">Cap for <see cref="ArtistInfo.ImageUri"/> - ALWAYS bounded, same reason ResolveArtUriAsync is.</param>
        Task<ArtistInfo?> GetArtistInfoAsync(string artistName, int maxImageDimension, CancellationToken ct = default);
    }

    /// <summary>
    /// Optional fast path for E2/All Songs - R2, decided 2026-08-16. A source that can page
    /// through its own songs in a stable sorted order implements this; one that can't simply
    /// doesn't, and MusicLibrary walks the album index instead.
    ///
    /// ================= why All Songs is NOT a new IMusicSource member =================
    /// The obvious reading - "Subsonic can't enumerate songs, so this is a capability
    /// interface" - gives the WRONG product behavior, and that is the trap this header exists
    /// to stop a future session walking into. Every source HAS songs. Subsonic simply has no
    /// server-side sorted all-songs endpoint (getRandomSongs is random and capped, search3 is
    /// a search). If All Songs were capability-gated, a Subsonic user would open the tab and
    /// find it EMPTY - a headline browse feature silently absent because of a detail of their
    /// server's API. That is not an honest degradation the way a missing artist photo is.
    ///
    /// So All Songs is a BROWSE-LAYER projection, owned by MusicLibrary, exactly as
    /// CLAUDE.md's "Browse layer" locked decision already says: MusicLibrary sits above
    /// IMusicSource and owns the index/merge/refresh state machine. It can build the list for
    /// ANY source from the album index it already holds, resolving track lists through the
    /// TrackListCache + ResolveTracksAsync path that already exists (and that ArtistPage's
    /// Tracks tab already uses for exactly this shape of aggregation). Uniform behavior
    /// everywhere; only latency differs.
    ///
    /// This interface is then purely an optimisation: where a backend CAN do it in one sorted
    /// paged query (MediaBrowser's Items?IncludeItemTypes=Audio&amp;SortBy=SortName, and
    /// LocalFileSource's in-memory index), take that instead of N album fetches.
    ///
    /// ⚠ Consequences a future implementer must not "simplify" away:
    ///  - The fallback is the CORRECTNESS path and the fast path is the optimisation, not the
    ///    other way round. If this interface is ever the only implementation, the feature is
    ///    broken for Subsonic and nobody will notice on a dev box with a Jellyfin server.
    ///  - Ordering must agree between the two paths, or a source's rows land in a different
    ///    place depending on which path served them. SortName on the server is NOT identical
    ///    to OrdinalIgnoreCase locally - reconcile deliberately, and see CLAUDE.md's jump-bar
    ///    collation bug for what happens when a displayed order and a real order disagree.
    ///  - Total ordering needs a tiebreak (Id), same discipline as every other sort here.
    /// </summary>
    public interface ISongEnumerationSource
    {
        /// <summary>
        /// One page of this source's songs in a stable order. Offset/limit mirror
        /// GetAlbumsAsync's paging so the crawl machinery around it doesn't need a second shape.
        /// </summary>
        Task<IReadOnlyList<Track>> GetSongsAsync(int offset, int limit, CancellationToken ct = default);
    }

    /// <summary>
    /// Optional source-owned lyrics capability. Keeping this separate from IMusicSource is
    /// intentional: lyrics are additive, are not exposed by every server, and must never
    /// become a prerequisite for playback. LyricsService discovers it with an <c>is</c>
    /// check and treats a null document as a clean provider fall-through.
    /// </summary>
    public interface ILyricsSource
    {
        string LyricsProviderId { get; }
        string LyricsProviderVersion { get; }
        Task<LyricDocument?> GetLyricsAsync(Track track, CancellationToken ct = default);
    }
}
