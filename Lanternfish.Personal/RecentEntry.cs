using System;

namespace Lanternfish.Personal
{
    /// <summary>
    /// What kind of CONTAINER a <see cref="RecentEntry"/> refers to. Serialized as a lowercase
    /// string, never as its numeric value (see PersonalLibrarySerializer.WriteRecent) - an enum
    /// written by ordinal would silently remap every stored row the first time a case is
    /// inserted anywhere but the end, and this list is expected to grow (Songs lands at E2).
    ///
    /// LikedSongs is its own case rather than a Playlist with a sentinel id. It behaves like a
    /// playlist to the user, but it is not one in the store - <c>PersonalLibraryService.Playlists</c>
    /// would never resolve that sentinel, so a shared case would mean every consumer carrying a
    /// "unless it's the magic id" branch. One more enum case costs less than that.
    /// </summary>
    public enum RecentKind
    {
        Album,
        Artist,
        Playlist,
        LikedSongs,
    }

    /// <summary>
    /// Phase G (design/ui-plan-home.html §05) - one row of the "Recently played" history that
    /// backs Home's first shelf. New in schema v2.
    ///
    /// ⚠ RECORDED PER CONTAINER, NEVER PER TRACK, and that is a persistence constraint rather
    /// than a naming preference: PersonalLibraryStore rewrites the ENTIRE document on every
    /// mutation (see PersonalLibraryService's header), so hanging this off a per-track playback
    /// event would rewrite the whole playlists-and-likes file once per song, forever.
    /// Container-level recording is a handful of writes per listening session.
    ///
    /// IDENTITY PLUS A DISPLAY SNAPSHOT, no resolved URIs and no art reference - the same rule
    /// PlaylistEntry follows (Decision 2), for the same reason: the source may be offline,
    /// disabled, or removed by the time the user comes back. <see cref="ContainerKey"/> is
    /// resolved against the LIVE merged index at render time; a miss renders the existing
    /// monogram fallback dimmed with an "unavailable" badge rather than dropping the row.
    ///
    /// <see cref="PlayCount"/> is incremented and persisted but deliberately NOT surfaced
    /// anywhere in Phase G - §04 of the design gate rules out a "Top artists" shelf until real
    /// counts have accumulated, and shipping the counter now is what makes that shelf possible
    /// later without a schema change.
    /// </summary>
    public sealed class RecentEntry
    {
        /// <summary>Stable row identity, so "Remove from Recently played" can name exactly one row.</summary>
        public string EntryId { get; init; } = string.Empty;

        public RecentKind Kind { get; init; }

        /// <summary>
        /// The merged-album key (AlbumKey.ForAlbum), the normalized artist key
        /// (AlbumKey.ForArtist), or a playlistId - whichever <see cref="Kind"/> implies.
        /// Deliberately NOT an Album.Id: a merged row keeps its winning source's id, which can
        /// change when a source is added, removed, or re-ranked, and a history row must survive
        /// that. For <see cref="RecentKind.LikedSongs"/> this is empty - there is exactly one.
        /// </summary>
        public string ContainerKey { get; init; } = string.Empty;

        /// <summary>Display snapshot - what to show when the container can no longer be resolved.</summary>
        public string Title { get; init; } = string.Empty;

        /// <summary>Display snapshot - the tile's second line (artist, "Artist", "Playlist · N songs").</summary>
        public string Subtitle { get; init; } = string.Empty;

        public DateTimeOffset PlayedAtUtc { get; init; }

        /// <summary>Times this container has been started. See the type header - persisted, not yet surfaced.</summary>
        public int PlayCount { get; init; }
    }
}
