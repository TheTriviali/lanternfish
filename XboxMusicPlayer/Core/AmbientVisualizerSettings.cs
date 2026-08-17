namespace Lanternfish.Core
{
    /// <summary>
    /// Phase 7b (PHILOSOPHY.md §6.2) - the one persisted setting that exists before 7c's real
    /// settings screen does. **Sticky, per Noah's decision (2026-08-05)** - persists across
    /// launches via LocalSettings, not the session-scoped alternative PHILOSOPHY.md originally
    /// floated. A temporary home for it: once 7c builds a real settings model this belongs
    /// there, not as a static LocalSettings wrapper - don't let a second one of these appear
    /// for the next setting 7c needs.
    /// </summary>
    public static class AmbientVisualizerSettings
    {
        private const string Key = "AmbientHighFrameRate";

        /// <summary>False (30fps) is the default per §6.2's own recommendation - a dimmed background layer doesn't need 60fps, and the real cost is fan noise, not power.</summary>
        public static bool HighFrameRate
        {
            get => Windows.Storage.ApplicationData.Current.LocalSettings.Values.TryGetValue(Key, out var v) && v is bool b && b;
            set => Windows.Storage.ApplicationData.Current.LocalSettings.Values[Key] = value;
        }
    }
}
