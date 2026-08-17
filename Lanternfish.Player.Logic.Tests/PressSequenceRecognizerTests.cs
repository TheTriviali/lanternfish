using System;
using Lanternfish.Player.Logic.Player;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class PressSequenceRecognizerTests
    {
        [Fact]
        public void OrderedFreshPressesCompleteWithinTheWindow()
        {
            var clock = new FakeClock();
            var recognizer = Create(clock);

            Assert.False(recognizer.Press("LS"));
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.False(recognizer.Press("RS"));
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.False(recognizer.Press("LS"));
            Assert.True(recognizer.Press("RS"));
        }

        [Fact]
        public void WrongPressResetsInsteadOfStartingOverFromTheSamePress()
        {
            var clock = new FakeClock();
            var recognizer = Create(clock);

            recognizer.Press("LS");
            Assert.False(recognizer.Press("LS"));
            Assert.False(recognizer.Press("LS"));
            Assert.False(recognizer.Press("RS"));
            Assert.False(recognizer.Press("LS"));
            Assert.True(recognizer.Press("RS"));
        }

        [Fact]
        public void TimedOutPartialSequenceCannotComplete()
        {
            var clock = new FakeClock();
            var recognizer = Create(clock);

            recognizer.Press("LS");
            clock.Advance(TimeSpan.FromSeconds(3) + TimeSpan.FromTicks(1));
            Assert.False(recognizer.Press("RS"));
            Assert.False(recognizer.Press("LS"));
            Assert.False(recognizer.Press("RS"));
        }

        [Fact]
        public void CancelPreventsAPartialSequenceSurvivingDeactivation()
        {
            var clock = new FakeClock();
            var recognizer = Create(clock);

            recognizer.Press("LS");
            recognizer.Cancel();

            Assert.False(recognizer.Press("RS"));
            Assert.False(recognizer.Press("LS"));
            Assert.False(recognizer.Press("RS"));
            Assert.False(recognizer.Press("LS"));
            Assert.True(recognizer.Press("RS"));
        }

        private static PressSequenceRecognizer<string> Create(FakeClock clock)
            => new(new[] { "LS", "RS", "LS", "RS" }, clock, TimeSpan.FromSeconds(3));

        private sealed class FakeClock : IMonotonicClock
        {
            private TimeSpan _timestamp;

            public TimeSpan GetTimestamp() => _timestamp;

            public void Advance(TimeSpan amount) => _timestamp += amount;
        }
    }
}
