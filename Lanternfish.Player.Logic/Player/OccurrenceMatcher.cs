using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lanternfish.Player.Logic.Player
{
    /// <summary>Reuse existing rows once per occurrence, not once per track identity.</summary>
    public static class OccurrenceMatcher
    {
        public static IReadOnlyList<TRow> Match<TItem, TRow>(
            IReadOnlyList<TItem> items, IEnumerable<TRow> rows,
            Func<TRow, TItem> identity, Func<TItem, TRow> create)
            where TItem : class where TRow : class
        {
            var available = new Dictionary<TItem, Queue<TRow>>(ReferenceComparer<TItem>.Instance);
            foreach (var row in rows)
            {
                var item = identity(row);
                if (!available.TryGetValue(item, out var occurrences))
                    available[item] = occurrences = new Queue<TRow>();
                occurrences.Enqueue(row);
            }

            var result = new List<TRow>(items.Count);
            foreach (var item in items)
                result.Add(available.TryGetValue(item, out var occurrences) && occurrences.Count > 0
                    ? occurrences.Dequeue() : create(item));
            return result;
        }

        private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
        {
            public static readonly ReferenceComparer<T> Instance = new ReferenceComparer<T>();
            public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
            public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
