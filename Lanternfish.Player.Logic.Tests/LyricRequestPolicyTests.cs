using Lanternfish.Player.Logic.Lyrics;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class LyricRequestPolicyTests
    {
        [Fact]
        public void ResourceConservativePlanContainsCurrentTrackOnly()
        {
            var plan = LyricRequestPolicy.BuildPrefetchPlan(new[] { "a", "b", "c", "d" }, 1, allowNextTracks: false);
            Assert.Equal(new[] { "b" }, plan);
        }

        [Fact]
        public void MeasuredLookaheadPlanIsBoundedToCurrentPlusTwo()
        {
            var plan = LyricRequestPolicy.BuildPrefetchPlan(new[] { "a", "b", "c", "d" }, 1, allowNextTracks: true);
            Assert.Equal(new[] { "b", "c", "d" }, plan);
        }

        [Fact]
        public void RequestGateRejectsStaleGeneration()
        {
            var gate = new LatestLyricRequestGate();
            var first = gate.Begin();
            var second = gate.Begin();
            Assert.False(gate.IsCurrent(first));
            Assert.True(gate.IsCurrent(second));
            gate.Invalidate();
            Assert.False(gate.IsCurrent(second));
        }
    }
}
