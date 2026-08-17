using System;

namespace Lanternfish.Player.Logic.Player
{
    /// <summary>
    /// Which Expanded Queue row actions are actually possible. The spec (§7.2) requires
    /// disabling impossible actions rather than silently doing nothing, which makes this a
    /// real contract rather than cosmetic greying.
    /// </summary>
    public readonly struct QueueRowActions
    {
        public QueueRowActions(
            bool canPlayNow,
            bool canPlayNext,
            bool canMoveUp,
            bool canMoveDown,
            bool canRemove,
            bool canGoToArtist,
            bool canGoToAlbum,
            bool canAddToPlaylist)
        {
            CanPlayNow = canPlayNow;
            CanPlayNext = canPlayNext;
            CanMoveUp = canMoveUp;
            CanMoveDown = canMoveDown;
            CanRemove = canRemove;
            CanGoToArtist = canGoToArtist;
            CanGoToAlbum = canGoToAlbum;
            CanAddToPlaylist = canAddToPlaylist;
        }

        public bool CanPlayNow { get; }
        public bool CanPlayNext { get; }
        public bool CanMoveUp { get; }
        public bool CanMoveDown { get; }
        public bool CanRemove { get; }
        public bool CanGoToArtist { get; }
        public bool CanGoToAlbum { get; }
        public bool CanAddToPlaylist { get; }
    }

    /// <summary>
    /// Derives row-action availability from queue geometry.
    ///
    /// ⚠ These rules are derived from <c>PlaybackEngine</c>'s ACTUAL behavior, not from the
    /// spec's action list, because two of them are engine invariants the spec does not mention:
    ///
    /// - <c>Move</c> refuses <c>fromIndex == CurrentIndex</c> outright. Reordering the live
    ///   row is deliberately unsupported for v1 (removing the live CurrentItem to reinsert it
    ///   risks an audible glitch or an unwanted auto-advance). So Move up/down and Play next
    ///   are genuinely impossible on the current row and must present as disabled.
    /// - <c>RemoveAt</c> DOES handle the current row — it steps off it first, in whichever
    ///   direction has somewhere to go, and pauses only for a single-item queue. So Remove
    ///   stays enabled on the current row; disabling it would be inventing a restriction.
    /// </summary>
    public static class QueueActionAvailability
    {
        /// <param name="currentIndex">The playing row, or -1 when nothing is current.</param>
        public static QueueRowActions ForRow(
            int index,
            int count,
            int currentIndex,
            bool hasArtist,
            bool hasAlbum)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));

            bool valid = index >= 0 && index < count;
            if (!valid) return default;

            bool isCurrent = index == currentIndex;

            // Play next moves this row to the slot straight after the current one. It is a
            // no-op when the row IS that slot, and impossible when the row is the current one.
            bool alreadyNext = index == currentIndex + 1;
            bool canPlayNext = !isCurrent && !alreadyNext && count > 1;

            return new QueueRowActions(
                canPlayNow: true,
                canPlayNext: canPlayNext,
                canMoveUp: !isCurrent && index > 0,
                canMoveDown: !isCurrent && index < count - 1,
                canRemove: true,
                canGoToArtist: hasArtist,
                canGoToAlbum: hasAlbum,
                canAddToPlaylist: true);
        }

        /// <summary>
        /// The index to hand <c>PlaybackEngine.Move</c> so <paramref name="fromIndex"/> ends up
        /// immediately after the current row.
        ///
        /// ⚠ This is NOT simply <c>currentIndex + 1</c>, and the difference is a real
        /// off-by-one rather than a nicety. Move is remove-then-insert, so when the row being
        /// moved sits BEFORE the current one, removing it shifts the current row down by one
        /// first — inserting at <c>currentIndex + 1</c> then lands the row one slot too late,
        /// after the track that was already next. Worked example: [A,B,C,D,E] with C current,
        /// moving A to 3 gives [B,C,D,A,E], where A follows D rather than C. Target
        /// <c>currentIndex</c> instead and it gives [B,C,A,D,E].
        ///
        /// Returns -1 when there is no meaningful target (no current row, or the row is the
        /// current one); callers should have disabled the action already via
        /// <see cref="ForRow"/>.
        /// </summary>
        public static int PlayNextTargetIndex(int fromIndex, int currentIndex)
        {
            if (currentIndex < 0) return 0;
            if (fromIndex == currentIndex) return -1;
            return fromIndex < currentIndex ? currentIndex : currentIndex + 1;
        }

        /// <summary>
        /// "Clear upcoming" removes every row after the current one, so it needs at least one
        /// row after the current one to remove. With nothing current there is no "upcoming"
        /// boundary to clear from, which is a different case from an empty queue.
        /// </summary>
        public static bool CanClearUpcoming(int count, int currentIndex)
            => currentIndex >= 0 && currentIndex < count - 1;

        public static bool CanSaveQueueAsPlaylist(int count) => count > 0;
    }
}
