using System;
using System.Linq;
using Lanternfish.Player.Logic.Player;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class OccurrenceMatcherTests
    {
        private sealed class Item
        {
            public override bool Equals(object? obj) => obj is Item;
            public override int GetHashCode() => 0;
        }

        private sealed class Row
        {
            public Row(Item item) { Item = item; }
            public Item Item { get; }
        }

        [Fact]
        public void ReusesDuplicateOccurrencesIndependentlyAndInOrder()
        {
            var a = new Item();
            var b = new Item();
            var first = new Row(a);
            var second = new Row(a);
            var other = new Row(b);
            var result = OccurrenceMatcher.Match(new[] { b, a, a, a },
                new[] { first, second, other }, row => row.Item, item => new Row(item));
            Assert.Same(other, result[0]);
            Assert.Same(first, result[1]);
            Assert.Same(second, result[2]);
            Assert.NotSame(first, result[3]);
            Assert.NotSame(second, result[3]);
            Assert.Same(a, result[3].Item);
        }

        [Fact]
        public void DoesNotReuseRowsForDifferentReferencesWithEqualValues()
        {
            var a = new Item();
            var b = new Item();
            var row = new Row(a);
            var result = OccurrenceMatcher.Match(new[] { b }, new[] { row },
                r => r.Item, item => new Row(item));
            Assert.NotSame(row, Assert.Single(result));
            Assert.Same(b, result[0].Item);
        }

        [Fact]
        public void EmptyTargetDiscardsAllRows()
        {
            Assert.Empty(OccurrenceMatcher.Match(Array.Empty<Item>(),
                new[] { new Row(new Item()) }, r => r.Item, item => new Row(item)));
        }

        [Fact]
        public void InterleavedDuplicatesAndRemovalsPreserveOccurrenceOrder()
        {
            var a = new Item();
            var b = new Item();
            var c = new Item();
            var a1 = new Row(a);
            var a2 = new Row(a);
            var a3 = new Row(a);
            var b1 = new Row(b);
            var b2 = new Row(b);
            var removed = new Row(c);
            var result = OccurrenceMatcher.Match(new[] { a, b, b, a, a, b },
                new[] { a1, removed, b1, a2, b2, a3 }, row => row.Item, item => new Row(item));
            Assert.Same(a1, result[0]);
            Assert.Same(b1, result[1]);
            Assert.Same(b2, result[2]);
            Assert.Same(a2, result[3]);
            Assert.Same(a3, result[4]);
            Assert.NotSame(b1, result[5]);
            Assert.NotSame(b2, result[5]);
            Assert.Same(b, result[5].Item);
            Assert.DoesNotContain(removed, result);
        }

        [Fact]
        public void ReversingLargeQueueReusesEveryRow()
        {
            var items = Enumerable.Range(0, 10000).Select(_ => new Item()).ToArray();
            var rows = items.Select(item => new Row(item)).ToArray();
            var result = OccurrenceMatcher.Match(items.Reverse().ToArray(), rows,
                row => row.Item, _ => throw new InvalidOperationException("Unexpected allocation"));
            for (int i = 0; i < items.Length; i++)
                Assert.Same(rows[items.Length - 1 - i], result[i]);
        }
    }
}
