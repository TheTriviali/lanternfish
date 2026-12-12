using System;
using System.Collections.Generic;
using Windows.System;

namespace Lanternfish.Playback
{
    /// <summary>
    /// Central place to react to Xbox's background memory ceiling. On Xbox specifically,
    /// AppMemoryLimitChanging fires just before the app's memory budget changes - e.g. when
    /// the app moves to the background and the limit drops from 1024MB to 128MB - and this
    /// is the most important event to handle to avoid the platform suspending or
    /// terminating the app outright.
    ///
    /// Usage: every component that holds a cache it can afford to lose (art bitmaps, full
    /// library index, waveform/analysis buffers - NOT the active playback queue) registers
    /// a trim callback here. When the limit drops, everyone trims immediately rather than
    /// each component independently guessing when to be defensive.
    /// </summary>
    public sealed class MemoryPressureManager : IDisposable
    {
        private readonly List<Action> _trimCallbacks = new();
        private bool _subscribed;

        public void RegisterTrimCallback(Action trim)
        {
            lock (_trimCallbacks) _trimCallbacks.Add(trim);
        }

        public void Start()
        {
            if (_subscribed) return;
            MemoryManager.AppMemoryUsageLimitChanging += OnLimitChanging;
            MemoryManager.AppMemoryUsageIncreased += OnUsageIncreased;
            _subscribed = true;
        }

        private void OnLimitChanging(object? sender, AppMemoryUsageLimitChangingEventArgs e)
        {
            // e.NewLimit is the incoming ceiling in bytes. Don't wait to see if you'll
            // exceed it - on Xbox the drop to 128MB is drastic enough that "wait and see"
            // risks losing the race against the platform's own suspension logic.
            var droppingHard = e.NewLimit < e.OldLimit;
            if (droppingHard)
            {
                TrimAll();
            }
        }

        private void OnUsageIncreased(object? sender, object e)
        {
            // Early warning signal even outside a limit transition (e.g. art cache grew
            // too aggressively while still in the foreground's 1024MB budget). Treat this
            // as "start being conservative," not necessarily "trim everything now."
            if (MemoryManager.AppMemoryUsageLevel == AppMemoryUsageLevel.High ||
                MemoryManager.AppMemoryUsageLevel == AppMemoryUsageLevel.OverLimit)
            {
                TrimAll();
            }
        }

        private void TrimAll()
        {
            Action[] callbacks;
            lock (_trimCallbacks) callbacks = _trimCallbacks.ToArray();
            foreach (var trim in callbacks)
            {
                try { trim(); }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("[MemoryPressure] " + ex.GetType().Name);
                }
            }
        }

        public void Dispose()
        {
            if (!_subscribed) return;
            MemoryManager.AppMemoryUsageLimitChanging -= OnLimitChanging;
            MemoryManager.AppMemoryUsageIncreased -= OnUsageIncreased;
            _subscribed = false;
        }
    }
}
