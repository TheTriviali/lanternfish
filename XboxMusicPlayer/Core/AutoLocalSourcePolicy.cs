using Windows.Storage;

namespace Lanternfish.Core
{
    /// <summary>
    /// One bit: "has the player ever deliberately removed the local source?"
    ///
    /// Auto-registering a local source when a USB drive is plugged in (2026-08-08) is the right
    /// default and is most of the friction Noah asked to remove. But without this bit it has an
    /// obnoxious failure mode: removing "Local files" in Settings with the drive still plugged in
    /// would silently re-add it on the next launch, which reads as the app ignoring you. So a
    /// removal is remembered, and auto-registration stands down permanently afterwards. Adding a
    /// local source by hand clears it again - that's an unambiguous "yes, I do want this."
    ///
    /// LocalSettings rather than SourceRegistry deliberately: this is a preference ABOUT source
    /// configuration, not part of it, and folding it into the registry's hand-written JSON would
    /// mean a schema bump on a file whose whole self-invalidation story (CLAUDE.md's persisted-
    /// schema-version rule) is about content that can be rebuilt. This bit cannot be rebuilt -
    /// it only exists in the user's head.
    /// </summary>
    public static class AutoLocalSourcePolicy
    {
        private const string Key = "autoLocalSourceDeclined";

        public static bool IsSuppressed
            => ApplicationData.Current.LocalSettings.Values[Key] is bool declined && declined;

        public static void Suppress() => ApplicationData.Current.LocalSettings.Values[Key] = true;

        public static void Allow() => ApplicationData.Current.LocalSettings.Values.Remove(Key);
    }
}
