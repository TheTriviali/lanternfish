using System;
using System.Collections.Generic;
using Windows.System;

namespace Lanternfish.Playback
{
    /// <summary>
    /// Trim expendable caches when the platform lowers the app's memory budget
    /// or reports pressure. The incoming limit can vary by device and app state.
    /// The active playback queue is never a trim target.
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

        // Event-driven developer diagnostics only. Sampling must never prevent
        // trimming, and no media details or identifiers belong in these records.
        [System.Diagnostics.Conditional("DEBUG")]
        internal static void TraceUsage(string stage)
        {
            try
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[BackgroundMemory] utc={DateTimeOffset.UtcNow:O} {stage} " +
                    $"used={MemoryManager.AppMemoryUsage} limit={MemoryManager.AppMemoryUsageLimit} " +
                    $"level={MemoryManager.AppMemoryUsageLevel}");
            }
            catch (Exception) { } // Memory reporting is optional during teardown.
        }

        private void OnLimitChanging(object? sender, AppMemoryUsageLimitChangingEventArgs e)
        {
            TraceUsage($"limit-changing old={e.OldLimit} incoming={e.NewLimit}");
            if (e.NewLimit < e.OldLimit) TrimAll();
        }

        private void OnUsageIncreased(object? sender, object e)
        {
            var level = MemoryManager.AppMemoryUsageLevel;
            if (level == AppMemoryUsageLevel.High || level == AppMemoryUsageLevel.OverLimit)
            {
                TraceUsage("pressure");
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
