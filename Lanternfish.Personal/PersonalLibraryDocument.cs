using System;
using System.Collections.Generic;

namespace Lanternfish.Personal
{
    /// <summary>
    /// The whole personal-library file's contents: playlists + likes in one envelope (see
    /// PersonalLibrarySerializer's header for why one file rather than two). Immutable
    /// snapshot, same shape family as SourceRegistrySnapshot/LibrarySnapshot elsewhere in
    /// the app - callers build a new one and call PersonalLibraryStore.SaveAsync to persist
    /// a change, rather than mutating one in place.
    /// </summary>
    public sealed class PersonalLibraryDocument
    {
        public IReadOnlyList<Playlist> Playlists { get; init; } = Array.Empty<Playlist>();
        public IReadOnlyList<LikeEntry> Likes { get; init; } = Array.Empty<LikeEntry>();

        /// <summary>
        /// Phase G (schema v2) - "Recently played", most-recent-first, capped at
        /// <see cref="PersonalLibraryEdits.RecentCap"/>. Empty for a v1 file, which is a
        /// legitimate state and not a decode failure - see PersonalLibrarySerializer.Decode.
        /// </summary>
        public IReadOnlyList<RecentEntry> Recents { get; init; } = Array.Empty<RecentEntry>();

        /// <summary>
        /// Phase G (schema v2) - Home's shelf layout, in display order. Empty means "never
        /// customised"; every consumer runs this through
        /// <see cref="PersonalLibraryEdits.NormalizeShelves"/>, which turns empty into the
        /// default order and back-fills any kind the stored list is missing.
        /// </summary>
        public IReadOnlyList<ShelfPreference> Shelves { get; init; } = Array.Empty<ShelfPreference>();

        /// <summary>A never-saved-yet document - first launch, same meaning as SourceRegistry.LoadAsync returning null, just represented as a value instead of null so callers don't need a separate null-check path.</summary>
        public static readonly PersonalLibraryDocument Empty = new PersonalLibraryDocument();
    }
}
