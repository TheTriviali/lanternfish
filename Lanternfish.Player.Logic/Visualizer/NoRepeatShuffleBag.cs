using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Lanternfish.Player.Logic.Visualizer
{
    public interface IRandomSource
    {
        int Next(int maxExclusive);
    }

    public sealed class SeededRandomSource : IRandomSource
    {
        private readonly Random _random;

        public SeededRandomSource(int seed)
        {
            _random = new Random(seed);
        }

        public int Next(int maxExclusive)
        {
            if (maxExclusive <= 0) throw new ArgumentOutOfRangeException(nameof(maxExclusive));
            return _random.Next(maxExclusive);
        }
    }

    /// <summary>
    /// Seedable no-repeat selector. Eligibility updates retain the seen set and
    /// remove invalid remaining entries; newly eligible ids join the current bag.
    /// </summary>
    public sealed class NoRepeatShuffleBag
    {
        private readonly IRandomSource _random;
        private readonly List<string> _eligible = new List<string>();
        private readonly List<string> _remaining = new List<string>();
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);

        public NoRepeatShuffleBag(IEnumerable<string> eligibleSceneIds, IRandomSource random)
        {
            _random = random ?? throw new ArgumentNullException(nameof(random));
            SetEligible(eligibleSceneIds);
        }

        public IReadOnlyList<string> EligibleSceneIds =>
            new ReadOnlyCollection<string>(new List<string>(_eligible));

        public void SetEligible(IEnumerable<string> eligibleSceneIds)
        {
            if (eligibleSceneIds == null) throw new ArgumentNullException(nameof(eligibleSceneIds));
            var next = new List<string>();
            var nextSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in eligibleSceneIds)
            {
                var sceneId = raw?.Trim();
                if (!string.IsNullOrEmpty(sceneId) && nextSet.Add(sceneId!)) next.Add(sceneId!);
            }

            _eligible.Clear();
            _eligible.AddRange(next);
            _seen.RemoveWhere(id => !nextSet.Contains(id));
            _remaining.RemoveAll(id => !nextSet.Contains(id));

            var remainingSet = new HashSet<string>(_remaining, StringComparer.Ordinal);
            var added = false;
            for (var i = 0; i < next.Count; i++)
            {
                if (!_seen.Contains(next[i]) && remainingSet.Add(next[i]))
                {
                    _remaining.Add(next[i]);
                    added = true;
                }
            }

            // Do not pre-fill the initial bag in catalogue order.
            if (_seen.Count == 0 && _remaining.Count == _eligible.Count)
            {
                Shuffle(_remaining);
            }
            else if (added)
            {
                Shuffle(_remaining);
            }
        }

        public string? Next(string? currentSceneId)
        {
            if (_eligible.Count == 0) return null;
            var startedNewCycle = _seen.Count == 0 && _remaining.Count == _eligible.Count;
            if (_remaining.Count == 0)
            {
                Refill();
                startedNewCycle = true;
            }

            if (startedNewCycle && _remaining.Count > 1 &&
                string.Equals(_remaining[0], currentSceneId, StringComparison.Ordinal))
            {
                var replacement = -1;
                for (var i = 1; i < _remaining.Count; i++)
                {
                    if (!string.Equals(_remaining[i], currentSceneId, StringComparison.Ordinal))
                    {
                        replacement = i;
                        break;
                    }
                }

                if (replacement >= 0)
                {
                    var temporary = _remaining[0];
                    _remaining[0] = _remaining[replacement];
                    _remaining[replacement] = temporary;
                }
            }

            var selected = _remaining[0];
            _remaining.RemoveAt(0);
            _seen.Add(selected);
            return selected;
        }

        private void Refill()
        {
            var unseen = new List<string>();
            for (var i = 0; i < _eligible.Count; i++)
            {
                if (!_seen.Contains(_eligible[i])) unseen.Add(_eligible[i]);
            }

            if (unseen.Count == 0)
            {
                _seen.Clear();
                unseen.AddRange(_eligible);
            }

            Shuffle(unseen);
            _remaining.AddRange(unseen);
        }

        private void Shuffle(List<string> values)
        {
            for (var i = values.Count - 1; i > 0; i--)
            {
                var swapIndex = _random.Next(i + 1);
                var temporary = values[i];
                values[i] = values[swapIndex];
                values[swapIndex] = temporary;
            }
        }
    }
}
