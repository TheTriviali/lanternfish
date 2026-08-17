using System;
using System.Collections.Generic;

namespace Lanternfish.Personal
{
    /// <summary>
    /// One row in a Playlist. Candidates is the ranked (most-preferred-first) list of
    /// TrackReferences that could satisfy this entry - Decision 2's "identity and fallback
    /// candidates, never a stream URL." Title/Artist/Album/Duration are a display snapshot
    /// so a playlist still renders sensibly even when every candidate's source is
    /// currently offline (an unavailable entry stays visible, per Decision 2 - it is never
    /// silently dropped by the store or by TrackFailoverResolver, only unresolved).
    /// EntryId (not the candidate identity) is what makes duplicate entries valid: two rows
    /// with identical Candidates/Title but different EntryId are two distinct playlist
    /// entries, not a collision to be deduplicated.
    /// </summary>
    public sealed class PlaylistEntry
    {
        public string EntryId { get; init; } = string.Empty;
        public IReadOnlyList<TrackReference> Candidates { get; init; } = Array.Empty<TrackReference>();
        public string Title { get; init; } = string.Empty;
        public string Artist { get; init; } = string.Empty;
        public string Album { get; init; } = string.Empty;
        public TimeSpan Duration { get; init; }
        public DateTimeOffset AddedAtUtc { get; init; }
    }
}
