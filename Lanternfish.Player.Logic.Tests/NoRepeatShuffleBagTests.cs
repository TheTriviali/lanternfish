using System;
using System.Collections.Generic;
using Lanternfish.Player.Logic.Visualizer;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class NoRepeatShuffleBagTests
    {
        [Fact]
        public void SeedProducesDeterministicSequence()
        {
            var first = Draw(new NoRepeatShuffleBag(new[] { "a", "b", "c" }, new SeededRandomSource(42)), 9);
            var second = Draw(new NoRepeatShuffleBag(new[] { "a", "b", "c" }, new SeededRandomSource(42)), 9);

            Assert.Equal(first, second);
        }

        [Fact]
        public void EveryEligibleSceneAppearsBeforeRefill()
        {
            var bag = new NoRepeatShuffleBag(new[] { "a", "b", "c", "d" }, new SeededRandomSource(3));

            var cycle = Draw(bag, 4);

            Assert.Equal(4, new HashSet<string>(cycle, StringComparer.Ordinal).Count);
        }

        [Fact]
        public void NewBagAvoidsCurrentSceneFirstWhenAlternativesExist()
        {
            var bag = new NoRepeatShuffleBag(new[] { "a", "b", "c" }, new ZeroRandom());
            var firstCycle = Draw(bag, 3);
            var current = firstCycle[2];

            var next = bag.Next(current);

            Assert.NotEqual(current, next);
        }

        [Fact]
        public void InitialBagAlsoAvoidsCurrentSceneFirst()
        {
            var bag = new NoRepeatShuffleBag(new[] { "a", "b", "c" }, new ZeroRandom());

            Assert.NotEqual("c", bag.Next("c"));
        }

        [Fact]
        public void EligibilityChangeRemovesInvalidEntriesAndPreservesSeenProgress()
        {
            var bag = new NoRepeatShuffleBag(new[] { "a", "b", "c" }, new SeededRandomSource(9));
            var seen = bag.Next(null)!;
            bag.SetEligible(new[] { seen, "c", "d" });

            var untilRefill = new[] { bag.Next(seen), bag.Next(seen) };

            Assert.DoesNotContain("b", untilRefill);
            Assert.Contains("d", untilRefill);
            Assert.DoesNotContain(seen, untilRefill);
        }

        [Fact]
        public void EmptyEligibilityReturnsNull()
        {
            var bag = new NoRepeatShuffleBag(Array.Empty<string>(), new SeededRandomSource(1));

            Assert.Null(bag.Next("anything"));
        }

        private static string[] Draw(NoRepeatShuffleBag bag, int count)
        {
            var result = new string[count];
            string? current = null;
            for (var i = 0; i < count; i++)
            {
                current = bag.Next(current);
                result[i] = current!;
            }

            return result;
        }

        private sealed class ZeroRandom : IRandomSource
        {
            public int Next(int maxExclusive) => 0;
        }
    }
}
