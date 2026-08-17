using System.Collections.Generic;
using Lanternfish.Player.Logic.Player;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public class QueueActionAvailabilityTests
    {
        /// <summary>
        /// Mirrors PlaybackEngine.Move exactly: remove, then insert at the target index. The
        /// point of testing through this rather than asserting the returned number is that the
        /// off-by-one it guards against is only visible in the RESULTING order.
        /// </summary>
        private static List<string> ApplyMove(IEnumerable<string> queue, int fromIndex, int toIndex)
        {
            var list = new List<string>(queue);
            var item = list[fromIndex];
            list.RemoveAt(fromIndex);
            list.Insert(toIndex, item);
            return list;
        }

        [Fact]
        public void PlayNextOnARowBeforeTheCurrentOneLandsImmediatelyAfterIt()
        {
            // [A,B,C,D,E] with C current. Naively targeting currentIndex + 1 gives
            // [B,C,D,A,E] — A after D, not after C.
            var queue = new[] { "A", "B", "C", "D", "E" };
            int target = QueueActionAvailability.PlayNextTargetIndex(fromIndex: 0, currentIndex: 2);

            var result = ApplyMove(queue, 0, target);
            Assert.Equal(new[] { "B", "C", "A", "D", "E" }, result);
            Assert.Equal("A", result[result.IndexOf("C") + 1]);
        }

        [Fact]
        public void PlayNextOnARowAfterTheCurrentOneLandsImmediatelyAfterIt()
        {
            var queue = new[] { "A", "B", "C", "D", "E" };
            int target = QueueActionAvailability.PlayNextTargetIndex(fromIndex: 4, currentIndex: 2);

            var result = ApplyMove(queue, 4, target);
            Assert.Equal(new[] { "A", "B", "C", "E", "D" }, result);
            Assert.Equal("E", result[result.IndexOf("C") + 1]);
        }

        [Fact]
        public void PlayNextOnTheImmediateNeighbourIsAnIdentityMove()
        {
            var queue = new[] { "A", "B", "C", "D" };
            int target = QueueActionAvailability.PlayNextTargetIndex(fromIndex: 3, currentIndex: 2);
            Assert.Equal(new[] { "A", "B", "C", "D" }, ApplyMove(queue, 3, target));
        }

        [Fact]
        public void PlayNextHasNoTargetForTheCurrentRow()
        {
            Assert.Equal(-1, QueueActionAvailability.PlayNextTargetIndex(fromIndex: 2, currentIndex: 2));
        }

        [Fact]
        public void PlayNextTargetsTheFrontWhenNothingIsCurrent()
        {
            Assert.Equal(0, QueueActionAvailability.PlayNextTargetIndex(fromIndex: 3, currentIndex: -1));
        }

        private static QueueRowActions Row(int index, int count, int currentIndex)
            => QueueActionAvailability.ForRow(index, count, currentIndex, hasArtist: true, hasAlbum: true);

        [Fact]
        public void CurrentRowCannotBeReordered()
        {
            // PlaybackEngine.Move refuses fromIndex == CurrentIndex outright, so offering
            // Move up/down on the playing row would be an action that silently does nothing.
            var current = Row(index: 2, count: 5, currentIndex: 2);
            Assert.False(current.CanMoveUp);
            Assert.False(current.CanMoveDown);
            Assert.False(current.CanPlayNext);
        }

        [Fact]
        public void CurrentRowCanStillBeRemoved()
        {
            // RemoveAt DOES handle the current row: it steps off it first. Disabling Remove
            // here would invent a restriction the engine does not have.
            Assert.True(Row(index: 2, count: 5, currentIndex: 2).CanRemove);
        }

        [Fact]
        public void FirstRowCannotMoveUpAndLastCannotMoveDown()
        {
            Assert.False(Row(index: 0, count: 5, currentIndex: 3).CanMoveUp);
            Assert.True(Row(index: 0, count: 5, currentIndex: 3).CanMoveDown);

            Assert.True(Row(index: 4, count: 5, currentIndex: 0).CanMoveUp);
            Assert.False(Row(index: 4, count: 5, currentIndex: 0).CanMoveDown);
        }

        [Fact]
        public void PlayNextIsDisabledOnTheRowThatIsAlreadyNext()
        {
            // Moving it would land it exactly where it already is.
            Assert.False(Row(index: 3, count: 6, currentIndex: 2).CanPlayNext);
            Assert.True(Row(index: 4, count: 6, currentIndex: 2).CanPlayNext);
        }

        [Fact]
        public void PlayNextIsDisabledInASingleItemQueue()
        {
            Assert.False(Row(index: 0, count: 1, currentIndex: 0).CanPlayNext);
        }

        [Fact]
        public void NothingCurrentStillAllowsReorderAndPlayNext()
        {
            // CurrentIndex is -1 when the platform has nulled CurrentItem; Move's refusal
            // does not apply to any row, so the actions are genuinely available.
            var row = Row(index: 2, count: 5, currentIndex: -1);
            Assert.True(row.CanMoveUp);
            Assert.True(row.CanMoveDown);
            Assert.True(row.CanPlayNext);
        }

        [Fact]
        public void OutOfRangeRowOffersNothing()
        {
            var missing = Row(index: 7, count: 5, currentIndex: 0);
            Assert.False(missing.CanPlayNow);
            Assert.False(missing.CanRemove);
            Assert.False(missing.CanAddToPlaylist);

            var negative = Row(index: -1, count: 5, currentIndex: 0);
            Assert.False(negative.CanPlayNow);
        }

        [Fact]
        public void GoToArtistAndAlbumFollowResolvability()
        {
            var neither = QueueActionAvailability.ForRow(0, 3, 0, hasArtist: false, hasAlbum: false);
            Assert.False(neither.CanGoToArtist);
            Assert.False(neither.CanGoToAlbum);

            var artistOnly = QueueActionAvailability.ForRow(0, 3, 0, hasArtist: true, hasAlbum: false);
            Assert.True(artistOnly.CanGoToArtist);
            Assert.False(artistOnly.CanGoToAlbum);
        }

        [Fact]
        public void ClearUpcomingNeedsSomethingAfterTheCurrentRow()
        {
            Assert.True(QueueActionAvailability.CanClearUpcoming(count: 5, currentIndex: 2));
            Assert.False(QueueActionAvailability.CanClearUpcoming(count: 5, currentIndex: 4));
            Assert.False(QueueActionAvailability.CanClearUpcoming(count: 0, currentIndex: -1));

            // Nothing current is a different case from an empty queue: there is no
            // "upcoming" boundary to clear from.
            Assert.False(QueueActionAvailability.CanClearUpcoming(count: 5, currentIndex: -1));
        }

        [Fact]
        public void SaveQueueNeedsARow()
        {
            Assert.False(QueueActionAvailability.CanSaveQueueAsPlaylist(0));
            Assert.True(QueueActionAvailability.CanSaveQueueAsPlaylist(1));
        }
    }
}
