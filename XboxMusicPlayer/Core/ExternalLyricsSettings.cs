namespace Lanternfish.Core
{
    /// <summary>
    /// R5 (glm-work.md §4) - whether <c>LrcLibLyricsProvider</c> may ever be called at all.
    /// Same LocalSettings-backed static shape as <see cref="QualityBadgeSettings"/> - a single
    /// sticky bool, no new persisted store. Default true per Q-ENRICH answer (a)
    /// (docs/enrichment-and-scrapers.md §6): the feature is opt-out, not opt-in, but it still
    /// only ever fires per-track and only once the lyrics overlay is actually opened - see
    /// LyricsService.NotifyLyricsSurfaceVisible for the rest of the gate. This flag alone does
    /// not make the app "pre-emptive"; it's the user's off switch for a call that already only
    /// happens on demand.
    /// </summary>
    public static class ExternalLyricsSettings
    {
        private const string Key = "ExternalLyricsEnabled";

        public static bool Enabled
        {
            get => !Windows.Storage.ApplicationData.Current.LocalSettings.Values.TryGetValue(Key, out var v) || v is not bool b || b;
            set => Windows.Storage.ApplicationData.Current.LocalSettings.Values[Key] = value;
        }
    }
}
