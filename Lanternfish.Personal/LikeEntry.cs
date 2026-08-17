using System;
using System.Collections.Generic;

namespace Lanternfish.Personal
{
    /// <summary>
    /// One Liked track (Decision 3 of COMBINED-PLAN.md: "a first-class client collection,
    /// not five-star ratings"). Same stable track-reference model as PlaylistEntry -
    /// Liked Songs is an automatic, shuffleable collection built by resolving every
    /// LikeEntry's Candidates the same way a playlist entry resolves. No dedicated
    /// EntryId: a like is either present or not for a given track identity, so
    /// (Candidates[0].SourceId, Candidates[0].TrackId) - i.e. the primary candidate - is
    /// the natural unlike key, unlike playlist entries which deliberately allow repeats.
    /// </summary>
    public sealed class LikeEntry
    {
        public IReadOnlyList<TrackReference> Candidates { get; init; } = Array.Empty<TrackReference>();
        public string Title { get; init; } = string.Empty;
        public string Artist { get; init; } = string.Empty;
        public string Album { get; init; } = string.Empty;
        public DateTimeOffset AddedAtUtc { get; init; }
    }
}
