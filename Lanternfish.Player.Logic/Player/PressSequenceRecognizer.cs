using System;
using System.Collections.Generic;

namespace Lanternfish.Player.Logic.Player
{
    /// <summary>
    /// Platform-independent, edge-driven ordered press matcher. The input adapter decides which
    /// physical events are candidates and which ones it consumes; this type only owns ordering,
    /// the bounded time window, and reset semantics so those rules remain testable.
    /// </summary>
    public sealed class PressSequenceRecognizer<T>
    {
        private readonly T[] _sequence;
        private readonly IMonotonicClock _clock;
        private readonly TimeSpan _window;
        private int _step;
        private TimeSpan _startedAt;

        public PressSequenceRecognizer(
            IReadOnlyList<T> sequence,
            IMonotonicClock clock,
            TimeSpan window)
        {
            if (sequence == null) throw new ArgumentNullException(nameof(sequence));
            if (sequence.Count == 0) throw new ArgumentException("A sequence needs at least one press.", nameof(sequence));
            if (clock == null) throw new ArgumentNullException(nameof(clock));
            if (window <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(window));

            _sequence = new T[sequence.Count];
            for (int index = 0; index < sequence.Count; index++)
                _sequence[index] = sequence[index];
            _clock = clock;
            _window = window;
        }

        /// <summary>
        /// Records a fresh candidate press. Returns true only for the completed sequence.
        /// A wrong candidate or an elapsed window resets the sequence rather than treating the
        /// current press as a prefix of a replacement attempt.
        /// </summary>
        public bool Press(T value)
        {
            var now = _clock.GetTimestamp();
            if (_step > 0 && (now - _startedAt < TimeSpan.Zero || now - _startedAt > _window))
                Cancel();

            if (!EqualityComparer<T>.Default.Equals(value, _sequence[_step]))
            {
                Cancel();
                return false;
            }

            if (_step == 0)
                _startedAt = now;

            _step++;
            if (_step < _sequence.Length) return false;

            Cancel();
            return true;
        }

        /// <summary>Resets an incomplete sequence, for competing input or deactivation.</summary>
        public void Cancel()
        {
            _step = 0;
            _startedAt = TimeSpan.Zero;
        }
    }
}
