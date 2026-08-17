using Windows.Storage;

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// The one persisted setting the scene picker owns: which scene id plays on Now Playing.
    /// Deliberately NOT a JSON file through Utf8JsonWriter like every other persisted format in
    /// this app (CLAUDE.md's .NET Native section) - a single string doesn't earn a schema, a
    /// version number, or a Personal-assembly round trip. ApplicationData.LocalSettings is a
    /// flat key/value store the platform already persists and restores for us; reading a key
    /// that was never written just returns null, which IS this class's "no preference yet"
    /// state, so there's no migration story to design either.
    ///
    /// ⚠ Still a persisted format in the sense CLAUDE.md means it: the value written today has to
    /// keep meaning something to a future build. That's why Get() never trusts a stored id blindly
    /// - see its remarks.
    /// </summary>
    internal static class VisualizerPreference
    {
        private const string Key = "VisualizerSceneId";

        /// <summary>
        /// What shipped as the hardcoded spike scene (NowPlayingPage.SpikeSceneId, pre-picker).
        /// Kept as the fallback so an upgrade from that build changes nothing for anyone who
        /// never opens the picker.
        /// </summary>
        public const string DefaultSceneId = "celestial-sound-rings";

        /// <summary>
        /// Returns the saved scene id, or <see cref="DefaultSceneId"/> if none was ever saved.
        /// Deliberately does NOT validate the id against the scenes actually packaged in this
        /// build - that check belongs to the caller (ScenePresenter.LoadSceneAsync already fails
        /// soft and keeps whatever was rendering, see its own catch block), because validating
        /// here would need the same async package-folder read the picker does, and Get() has to
        /// stay synchronous to be callable from a constructor-time default. A scene id saved by a
        /// build that packaged 74 scenes and read back by one that shipped fewer just fails to
        /// load and the previous scene stays up - not a crash, not silently wrong either.
        /// </summary>
        public static string Get()
        {
            if (ApplicationData.Current.LocalSettings.Values[Key] is string value && value.Length > 0) return value;
            return DefaultSceneId;
        }

        public static void Set(string sceneId)
        {
            if (string.IsNullOrEmpty(sceneId)) return;
            ApplicationData.Current.LocalSettings.Values[Key] = sceneId;
        }

        private const string DebugPanelKey = "VisualizerDebugPanel";

        /// <summary>
        /// Whether the Player shows the visualizer debug readout. Persisted rather than
        /// per-session on purpose: tuning a scene means leaving it on across relaunches, and
        /// re-enabling it every time from Settings is exactly the friction that stops a
        /// diagnostic from being used. Off by default; it is a developer instrument, not a
        /// feature, and it is only reachable from Settings → Visualizer.
        /// </summary>
        public static bool DebugPanelEnabled
        {
            get => ApplicationData.Current.LocalSettings.Values[DebugPanelKey] is bool value && value;
            set => ApplicationData.Current.LocalSettings.Values[DebugPanelKey] = value;
        }
    }
}
