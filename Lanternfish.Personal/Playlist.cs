using System;
using System.Collections.Generic;

namespace Lanternfish.Personal
{
    /// <summary>
    /// A client-only playlist (Decision 2/Phase D of COMBINED-PLAN.md). Entries is an
    /// ordered List, not a set - duplicate entries are explicitly valid (the same track
    /// can appear twice in one playlist). No server-side sync of any kind; this is a
    /// client-owned collection only, same as LikeEntry.
    /// </summary>
    public sealed class Playlist
    {
        public string PlaylistId { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public DateTimeOffset CreatedAtUtc { get; init; }
        public DateTimeOffset UpdatedAtUtc { get; init; }
        public IReadOnlyList<PlaylistEntry> Entries { get; init; } = Array.Empty<PlaylistEntry>();
    }
}
