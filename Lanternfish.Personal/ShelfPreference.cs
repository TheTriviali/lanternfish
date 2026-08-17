using System;

namespace Lanternfish.Personal
{
    /// <summary>
    /// Phase G (design/ui-plan-home.html §04) - the six shelf kinds Home can render.
    /// Serialized as a lowercase string, never by ordinal, for the same reason
    /// <see cref="RecentKind"/> is: this list grows (a "Top artists" shelf becomes available
    /// once PlayCount has real data behind it, and E2 may add more), and an ordinal encoding
    /// would silently reinterpret every stored row the first time a case is inserted.
    ///
    /// An unrecognized kind in a saved file is DROPPED on read and then re-appended by
    /// <c>PersonalLibraryEdits.NormalizeShelves</c> if this build still knows it - which is what
    /// makes a file written by a newer build survive a rollback with only that shelf's position
    /// lost, rather than the whole layout being discarded.
    /// </summary>
    public enum ShelfKind
    {
        RecentlyPlayed,
        RecentlyAdded,
        Playlists,
        LikedSongs,
        FromYourLibrary,
        RecentArtists,
    }

    /// <summary>
    /// One entry of the persisted shelf layout: WHICH shelf and whether it is shown. The third
    /// part of the design's <c>{ kind, enabled, order }</c> triple is the list's own index -
    /// storing an explicit order number as well would make two representations of the same
    /// fact, which can then disagree.
    ///
    /// This is the entire "make Home customisable" feature. There is no editor screen: Menu on
    /// any shelf offers Move up / Move down / Hide, plus "Show hidden shelves…" to bring one
    /// back (§04, mockup G-4). Reordering the thing while looking at it beats a Settings page.
    /// </summary>
    public sealed class ShelfPreference
    {
        public ShelfKind Kind { get; init; }

        public bool Enabled { get; init; } = true;
    }
}
