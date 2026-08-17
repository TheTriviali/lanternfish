using System;
using Lanternfish.Player.Logic.Player;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class HoldGestureRecognizerTests
    {
        [Fact]
        public void ReleaseBeforeThresholdProducesTap()
        {
            var clock = new FakeClock();
            var recognizer = new HoldGestureRecognizer(clock);

            recognizer.Press();
            clock.Advance(TimeSpan.FromMilliseconds(499));

            Assert.Equal(HoldGestureSignal.None, recognizer.Poll());
            Assert.Equal(HoldGestureSignal.Tap, recognizer.Release());
        }

        [Fact]
        public void ExactThresholdFiresHoldOnceAndSuppressesRelease()
        {
            var clock = new FakeClock();
            var recognizer = new HoldGestureRecognizer(clock);

            recognizer.Press();
            clock.Advance(TimeSpan.FromMilliseconds(500));

            Assert.Equal(HoldGestureSignal.Hold, recognizer.Poll());
            Assert.Equal(HoldGestureSignal.None, recognizer.Poll());
            Assert.Equal(HoldGestureSignal.None, recognizer.Release());
        }

        [Fact]
        public void ReleaseAtThresholdWinsTimerRaceAsHold()
        {
            var clock = new FakeClock();
            var recognizer = new HoldGestureRecognizer(clock);

            recognizer.Press();
            clock.Advance(TimeSpan.FromMilliseconds(500));

            Assert.Equal(HoldGestureSignal.Hold, recognizer.Release());
            Assert.Equal(HoldGestureSignal.None, recognizer.Release());
        }

        [Fact]
        public void RepeatedPressDoesNotRestartTimer()
        {
            var clock = new FakeClock();
            var recognizer = new HoldGestureRecognizer(clock);

            recognizer.Press();
            clock.Advance(TimeSpan.FromMilliseconds(400));
            recognizer.Press();
            clock.Advance(TimeSpan.FromMilliseconds(100));

            Assert.Equal(HoldGestureSignal.Hold, recognizer.Poll());
        }

        [Fact]
        public void CancelSuppressesHoldAndRelease()
        {
            var clock = new FakeClock();
            var recognizer = new HoldGestureRecognizer(clock);

            recognizer.Press();
            clock.Advance(TimeSpan.FromSeconds(1));
            recognizer.Cancel();

            Assert.Equal(HoldGestureSignal.None, recognizer.Poll());
            Assert.Equal(HoldGestureSignal.None, recognizer.Release());
        }

        private sealed class FakeClock : IMonotonicClock
        {
            private TimeSpan _timestamp;

            public TimeSpan GetTimestamp() => _timestamp;

            public void Advance(TimeSpan amount) => _timestamp += amount;
        }
    }
}
