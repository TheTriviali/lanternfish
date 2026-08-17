using System;
using Lanternfish.Player.Logic.Player;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public class FineSeekModelTests
    {
        private static FineSeekModel At(double seconds, double durationSeconds = 200)
            => new FineSeekModel(
                TimeSpan.FromSeconds(seconds),
                TimeSpan.FromSeconds(durationSeconds));

        [Fact]
        public void FineStepMovesHalfASecond()
        {
            var model = At(100);
            Assert.True(model.Nudge(FineSeekModel.FineStep));
            Assert.Equal(TimeSpan.FromSeconds(100.5), model.PreviewPosition);
            Assert.True(model.Nudge(-FineSeekModel.FineStep));
            Assert.Equal(TimeSpan.FromSeconds(100), model.PreviewPosition);
        }

        [Fact]
        public void CoarseStepMovesFiveSeconds()
        {
            var model = At(100);
            model.Nudge(FineSeekModel.CoarseStep);
            Assert.Equal(TimeSpan.FromSeconds(105), model.PreviewPosition);
        }

        [Fact]
        public void NudgesAccumulateWithoutRereadingPosition()
        {
            var model = At(10);
            for (int i = 0; i < 8; i++) model.Nudge(FineSeekModel.FineStep);
            Assert.Equal(TimeSpan.FromSeconds(14), model.PreviewPosition);
        }

        [Fact]
        public void PreviewNeverReachesTheExactEnd()
        {
            var model = At(199, durationSeconds: 200);
            for (int i = 0; i < 20; i++) model.Nudge(FineSeekModel.CoarseStep);

            // The engine's end guard, not the raw duration: seeking to exactly
            // NaturalDuration ends the track and, on the last queue item, the whole list.
            Assert.Equal(TimeSpan.FromSeconds(200) - FineSeekModel.DefaultEndGuard, model.PreviewPosition);
            Assert.True(model.PreviewPosition < TimeSpan.FromSeconds(200));
        }

        [Fact]
        public void PreviewFloorsAtZero()
        {
            var model = At(1);
            for (int i = 0; i < 10; i++) model.Nudge(-FineSeekModel.CoarseStep);
            Assert.Equal(TimeSpan.Zero, model.PreviewPosition);
        }

        [Fact]
        public void ClampedNudgeReportsNoChange()
        {
            var model = At(0);
            Assert.False(model.Nudge(-FineSeekModel.FineStep));
            Assert.False(model.IsDirty);
        }

        [Fact]
        public void UnknownDurationRefusesForwardButAllowsBackward()
        {
            var model = new FineSeekModel(TimeSpan.FromSeconds(30), TimeSpan.Zero);
            Assert.False(model.HasKnownDuration);

            // Fail closed. NaturalDuration reads Zero transiently while seeking or
            // rebuffering, so an unbounded forward seek is exactly what must not happen.
            Assert.False(model.Nudge(FineSeekModel.CoarseStep));
            Assert.Equal(TimeSpan.FromSeconds(30), model.PreviewPosition);

            Assert.True(model.Nudge(-FineSeekModel.CoarseStep));
            Assert.Equal(TimeSpan.FromSeconds(25), model.PreviewPosition);
        }

        [Fact]
        public void TrackShorterThanTheGuardClampsToZeroNotNegative()
        {
            var model = new FineSeekModel(TimeSpan.Zero, TimeSpan.FromMilliseconds(200));
            model.Nudge(FineSeekModel.CoarseStep);
            Assert.Equal(TimeSpan.Zero, model.PreviewPosition);
            Assert.Equal(TimeSpan.Zero, model.Ceiling);
        }

        [Fact]
        public void EntryPositionIsItselfClamped()
        {
            var model = new FineSeekModel(TimeSpan.FromSeconds(500), TimeSpan.FromSeconds(200));
            Assert.Equal(TimeSpan.FromSeconds(200) - FineSeekModel.DefaultEndGuard, model.EntryPosition);
        }

        [Fact]
        public void CommitReturnsThePreviewAndCancelRestoresEntry()
        {
            var model = At(60);
            model.Nudge(FineSeekModel.CoarseStep);
            Assert.True(model.IsDirty);
            Assert.Equal(TimeSpan.FromSeconds(65), model.Commit());

            Assert.Equal(TimeSpan.FromSeconds(60), model.Cancel());
            Assert.Equal(TimeSpan.FromSeconds(60), model.PreviewPosition);
            Assert.False(model.IsDirty);
        }

        [Fact]
        public void ManyPreviewNudgesStillCommitOnce()
        {
            // The spec's coalescing requirement: repeats move the preview only, so a held
            // direction cannot issue a seek per repeat. Commit is the sole seek-bearing call.
            var model = At(50);
            for (int i = 0; i < 40; i++) model.Nudge(FineSeekModel.FineStep);
            Assert.Equal(TimeSpan.FromSeconds(70), model.Commit());
        }
    }
}
