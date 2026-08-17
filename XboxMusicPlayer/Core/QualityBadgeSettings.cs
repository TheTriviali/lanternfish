namespace Lanternfish.Core
{
    /// <summary>
    /// Quality-audit pass (2026-08-05) - whether the grid tile's quality badge (Max/High/
    /// Standard/Low Quality, see Converters/CommonConverters.cs's AlbumDisplay.Quality) shows
    /// at all. Same LocalSettings-backed static shape as AmbientVisualizerSettings - see that
    /// class's own header for why this is a temporary-but-fine home for a single sticky bool.
    /// Default true: the badge is the whole point of the feature, off is the opt-out for
    /// someone who doesn't want their library editorialized.
    /// </summary>
    public static class QualityBadgeSettings
    {
        private const string Key = "ShowQualityBadges";

        public static bool Enabled
        {
            get => !Windows.Storage.ApplicationData.Current.LocalSettings.Values.TryGetValue(Key, out var v) || v is not bool b || b;
            set => Windows.Storage.ApplicationData.Current.LocalSettings.Values[Key] = value;
        }
    }
}
