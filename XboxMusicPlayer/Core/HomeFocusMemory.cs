using Lanternfish.Personal;

namespace Lanternfish.Core
{
    /// <summary>
    /// Phase G (design/ui-plan-home.html §09) - where Home's focus was when the player left it,
    /// so returning lands them back on the same tile.
    ///
    /// App-lifetime static state, not a field on the page, because HomePage is rebuilt on every
    /// return: <c>NavigationCacheMode</c> stays the default Disabled here deliberately. Enabling
    /// it for Home would reopen the leak class CLAUDE.md documents - a cached page never fires
    /// Unloaded and so never disposes its view-model, and HomeViewModel subscribes to two
    /// app-lifetime singletons. Home is the hub, so that page would be re-entered constantly.
    ///
    /// ⚠ RESTORE BY IDENTITY, NOT BY INDEX - the trap §09 calls out, and it fires in the single
    /// most common case there is. You play an album, come back, and that album is now FIRST on
    /// the Recently played shelf: a remembered (shelfIndex, itemIndex) points at whatever got
    /// pushed down, and if nothing had ever been played the shelf did not exist at all before,
    /// so every index below it has shifted too. Hence a (ShelfKind, tile key) pair.
    ///
    /// The index is kept only as the SECOND fallback, for the case where the remembered tile is
    /// genuinely gone (a playlist deleted, a source disabled) - landing at roughly the same spot
    /// in the same shelf beats jumping to the top of the page.
    /// </summary>
    public static class HomeFocusMemory
    {
        public static bool HasValue { get; private set; }

        public static ShelfKind Shelf { get; private set; }

        /// <summary>The remembered tile's <c>ShelfTileViewModel.Key</c>.</summary>
        public static string TileKey { get; private set; } = string.Empty;

        /// <summary>Position within that shelf when it was remembered. Fallback only - see the type header.</summary>
        public static int TileIndex { get; private set; }

        public static void Remember(ShelfKind shelf, string tileKey, int tileIndex)
        {
            HasValue = true;
            Shelf = shelf;
            TileKey = tileKey;
            TileIndex = tileIndex;
        }

        /// <summary>
        /// Forgets the remembered position. Called when the shelf layout itself is edited: after
        /// a move or a hide the page re-focuses explicitly on the shelf that was acted upon, and
        /// a stale memory pointing somewhere else would fight that.
        /// </summary>
        public static void Clear()
        {
            HasValue = false;
            TileKey = string.Empty;
            TileIndex = 0;
        }
    }
}
