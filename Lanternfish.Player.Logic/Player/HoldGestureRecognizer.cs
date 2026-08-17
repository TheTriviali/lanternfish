using System;

namespace Lanternfish.Player.Logic.Player
{
    public interface IMonotonicClock
    {
        TimeSpan GetTimestamp();
    }

    public enum HoldGestureSignal
    {
        None,
        Tap,
        Hold,
    }

    /// <summary>
    /// Platform-independent tap/hold timing core. The UWP input adapter owns the
    /// timer/event plumbing and calls Poll; tests advance an injected clock.
    /// </summary>
    public sealed class HoldGestureRecognizer
    {
        public static readonly TimeSpan DefaultThreshold = TimeSpan.FromMilliseconds(500);

        private readonly IMonotonicClock _clock;
        private readonly TimeSpan _threshold;
        private bool _isPressed;
        private bool _holdFired;
        private TimeSpan _pressedAt;

        public HoldGestureRecognizer(
            IMonotonicClock clock,
            TimeSpan? threshold = null)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _threshold = threshold ?? DefaultThreshold;
            if (_threshold <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(threshold));
            }
        }

        public bool IsPressed => _isPressed;

        public bool HasFiredHold => _holdFired;

        public HoldGestureSignal Press()
        {
            if (_isPressed)
            {
                // Key-repeat/button-repeat never restarts the hold window.
                return HoldGestureSignal.None;
            }

            _isPressed = true;
            _holdFired = false;
            _pressedAt = _clock.GetTimestamp();
            return HoldGestureSignal.None;
        }

        public HoldGestureSignal Poll()
        {
            if (!_isPressed || _holdFired)
            {
                return HoldGestureSignal.None;
            }

            var elapsed = _clock.GetTimestamp() - _pressedAt;
            if (elapsed < TimeSpan.Zero || elapsed < _threshold)
            {
                return HoldGestureSignal.None;
            }

            _holdFired = true;
            return HoldGestureSignal.Hold;
        }

        public HoldGestureSignal Release()
        {
            if (!_isPressed)
            {
                return HoldGestureSignal.None;
            }

            var thresholdSignal = Poll();
            var wasHold = _holdFired;
            _isPressed = false;
            _holdFired = false;
            if (thresholdSignal == HoldGestureSignal.Hold)
            {
                // Handles the boundary race where release and the platform timer
                // callback arrive in the same dispatch turn.
                return HoldGestureSignal.Hold;
            }

            return wasHold ? HoldGestureSignal.None : HoldGestureSignal.Tap;
        }

        public void Cancel()
        {
            _isPressed = false;
            _holdFired = false;
        }
    }
}
