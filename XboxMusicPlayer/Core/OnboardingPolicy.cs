using Windows.Storage;

namespace Lanternfish.Core
{
    /// <summary>
    /// One bit: "has a first launch ever completed?" Phase H
    /// (design/ui-plan-onboarding-h.md §3) - same LocalSettings-backed static shape as
    /// AutoLocalSourcePolicy/QualityBadgeSettings/AmbientVisualizerSettings. Not a JSON store,
    /// so CLAUDE.md's persisted-schema-version-range rule does not apply to one bool.
    ///
    /// <c>HasRun</c> means "first run has happened," NOT "the user completed the welcome
    /// flow" - deliberately, per Noah's 2026-08-09 call. It is set unconditionally at the end
    /// of the first completed launch (App.OnSourcesRestoredForOnboarding), whether onboarding
    /// was shown, skipped, or never triggered at all because a USB drive was auto-detected and
    /// the source count was already nonzero. Setting it only on a completed flow would mean a
    /// user who onboarded via auto-detected USB, then pulled the stick, gets Welcome again on
    /// their SECOND launch - not a first run by any honest reading.
    ///
    /// A later "zero sources" state (the user removes their only source, or pulls the only USB
    /// drive) is deliberately NOT this class's problem - see the design doc §3's two reasons.
    /// It is handled by Home's empty-state Add Source button instead, which after Phase H is
    /// the button's only surviving location.
    /// </summary>
    public static class OnboardingPolicy
    {
        private const string Key = "onboardingHasRun";

        public static bool HasRun
            => ApplicationData.Current.LocalSettings.Values[Key] is bool hasRun && hasRun;

        /// <summary>
        /// Idempotent, and guarded rather than an unconditional write: the caller runs this on
        /// EVERY launch (App.OnSourcesRestoredForOnboarding sets it whether or not onboarding
        /// triggered), so without the guard this would re-persist the same bool to
        /// LocalSettings once per launch forever.
        /// </summary>
        public static void MarkRun()
        {
            if (HasRun) return;
            ApplicationData.Current.LocalSettings.Values[Key] = true;
        }
    }
}
