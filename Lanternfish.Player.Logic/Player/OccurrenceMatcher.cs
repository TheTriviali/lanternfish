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
            var result = new List<TRow>(items.Count);
            if (items.Count == 0) return result;

            // One compact chain per reference identity. Build backwards so
            // matching always consumes the oldest still-available occurrence.
            // This avoids allocating one Queue and backing array per track.
            var occurrences = new List<TRow>(rows);
            var next = new int[occurrences.Count];
            var heads = new Dictionary<TItem, int>(ReferenceComparer<TItem>.Instance);
            for (int i = occurrences.Count - 1; i >= 0; i--)
            {
                var item = identity(occurrences[i]);
                next[i] = heads.TryGetValue(item, out int head) ? head : -1;
                heads[item] = i;
            }

            foreach (var item in items)
            {
                if (!heads.TryGetValue(item, out int head))
                {
                    result.Add(create(item));
                    continue;
                }

                result.Add(occurrences[head]);
                if (next[head] < 0) heads.Remove(item);
                else heads[item] = next[head];
            }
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
