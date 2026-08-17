using System;
using System.Collections.Generic;

namespace Lanternfish.Core.Models
{
    /// <summary>
    /// What a backend can tell us about an artist beyond the name we already derived by
    /// grouping albums (R3, 2026-08-16). Deliberately the INTERSECTION of what the three
    /// server families actually return, not a superset of everything any one of them has -
    /// a field only one source can fill is a field the UI has to hide most of the time.
    ///
    /// ⚠ This is NOT a persisted type and must not become one without a schema decision.
    /// It is fetched per visit and lives only as long as the page that asked for it. The
    /// app's artist identity remains <see cref="Lanternfish.ViewModels.ArtistSummary"/>'s
    /// name-derived key; nothing here is written into LibraryIndex, so no crawl, no cache
    /// file, and no merge rule changes shape because this exists.
    ///
    /// Where each field comes from:
    ///   Jellyfin/Emby - a real MusicArtist item: Overview, Genres, Primary image tag.
    ///   Subsonic      - getArtistInfo2: biography, largeImageUrl, similarArtist,
    ///                   musicBrainzId. (No genres on an artist; the list stays empty.)
    ///   Local/USB     - nothing. LocalFileSource does not implement IArtistInfoSource at
    ///                   all, which is the whole reason that is a capability interface.
    /// </summary>
    public sealed class ArtistInfo
    {
        public ArtistInfo(
            string name,
            string? biography = null,
            Uri? imageUri = null,
            IReadOnlyList<string>? genres = null,
            IReadOnlyList<string>? similarArtistNames = null,
            string? musicBrainzId = null)
        {
            Name = name ?? string.Empty;
            Biography = biography;
            ImageUri = imageUri;
            Genres = genres ?? Array.Empty<string>();
            SimilarArtistNames = similarArtistNames ?? Array.Empty<string>();
            MusicBrainzId = musicBrainzId;
        }

        /// <summary>The backend's own display spelling, which may differ from ours - see the remark on HasAnything.</summary>
        public string Name { get; }

        /// <summary>Free text, often long and often containing newlines. May be null; never assume a length.</summary>
        public string? Biography { get; }

        /// <summary>Already resolved at the cap the caller asked for. Null when the server has no artist image.</summary>
        public Uri? ImageUri { get; }

        public IReadOnlyList<string> Genres { get; }

        /// <summary>
        /// Names only, deliberately - not ids and not Albums. The app can already turn a name
        /// into a browsable artist via AlbumKey.ForArtist, and an id from a backend we may not
        /// even have enabled would be a dead link.
        /// </summary>
        public IReadOnlyList<string> SimilarArtistNames { get; }

        /// <summary>
        /// Present only where a backend volunteers it. Carried because R5's enrichment work is
        /// MusicBrainz-keyed and a server that already knows the MBID saves a lookup and, more
        /// importantly, a MATCH - the step most likely to be wrong. Unused until then.
        /// </summary>
        public string? MusicBrainzId { get; }

        /// <summary>
        /// Whether this is worth showing at all. A source can legitimately answer "yes I know
        /// this artist" while having nothing but the name we already had, and painting an empty
        /// panel is worse than painting none - so the caller gates on this rather than on null.
        /// </summary>
        public bool HasAnything =>
            !string.IsNullOrWhiteSpace(Biography) ||
            ImageUri != null ||
            Genres.Count > 0 ||
            SimilarArtistNames.Count > 0;
    }
}
