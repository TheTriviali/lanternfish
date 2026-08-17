namespace Lanternfish.Core
{
    /// <summary>
    /// Phase G (design/ui-plan-home.html §07) - "Browse remembers its last subcategory,
    /// persisted, so returning from an album lands where you were and a relaunch does too.
    /// First ever entry is Albums."
    ///
    /// LocalSettings-backed static, the same shape AmbientVisualizerSettings and
    /// QualityBadgeSettings already use for a single sticky value - see the former's header. It
    /// deliberately does NOT go in the personal-library document: that file is the user's
    /// listening data (playlists, likes, history, shelf layout) and every write rewrites the
    /// whole thing, so putting a value that changes on every subcategory tap in there would turn
    /// browsing into a stream of full-document saves.
    ///
    /// Stored as the enum's NAME, not its numeric value, for the same reason the persisted JSON
    /// stores kinds as strings: Songs is inserted into the middle of this enum at E2, which would
    /// silently reinterpret every stored ordinal.
    /// </summary>
    public static class BrowseStateSettings
    {
        private const string Key = "BrowseCategory";

        public static ViewModels.BrowseCategory LastCategory
        {
            get
            {
                // try/catch, unlike the two sibling settings classes, because this one is read
                // from a FIELD INITIALIZER on LibraryViewModel - a class whose own header
                // promises it stays constructible in a headless host (that is why its dispatcher
                // and App references are nullable). ApplicationData.Current is not available
                // outside a packaged app, so reading it unguarded here would quietly break that
                // promise from a place with no obvious connection to it.
                string? stored = null;
                try
                {
                    if (Windows.Storage.ApplicationData.Current.LocalSettings.Values.TryGetValue(Key, out var v)) stored = v as string;
                }
                catch
                {
                    // No packaged app data - fall through to the documented default.
                }

                return stored switch
                {
                    "Artists" => ViewModels.BrowseCategory.Artists,
                    // R2 (2026-08-16) - this is the exact scenario this class's own header
                    // predicted ("Songs is inserted into the middle of this enum at E2"). Storing
                    // by name rather than ordinal is what makes that insertion safe; this case is
                    // what actually makes the stored name round-trip once there's something to
                    // round-trip TO. Without it, "Songs" would fall through to the Albums default
                    // below - not a crash, just Browse quietly forgetting the remembered tab.
                    "Songs" => ViewModels.BrowseCategory.Songs,
                    "LikedSongs" => ViewModels.BrowseCategory.LikedSongs,
                    "Playlists" => ViewModels.BrowseCategory.Playlists,
                    // Anything else - never set, or a name written by a build that had a category
                    // this one doesn't - lands on the documented first-entry default rather than
                    // on an unrepresentable state.
                    _ => ViewModels.BrowseCategory.Albums,
                };
            }
            set
            {
                try
                {
                    Windows.Storage.ApplicationData.Current.LocalSettings.Values[Key] = value.ToString();
                }
                catch
                {
                    // Same reasoning as the getter. Losing a remembered subcategory is a
                    // cosmetic regression to the documented first-entry default; throwing out of
                    // a property setter fired by a tab press is not.
                }
            }
        }
    }
}
