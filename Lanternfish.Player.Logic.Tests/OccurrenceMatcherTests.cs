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
