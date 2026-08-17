using Windows.Storage;

namespace Lanternfish.Core
{
    public enum RemoteStreamMode { Direct, Transcode }
    public enum MergedCopyPreference { PreferLocal, PreferHighestQuality }

    /// <summary>Sticky, non-secret playback choices shared by Settings and source resolution.</summary>
    public static class PlaybackPreferences
    {
        private const string RemoteStreamModeKey = "RemoteStreamMode";
        private const string RemoteBitrateKey = "RemoteTranscodeBitrateKbps";
        private const string CopyPreferenceKey = "MergedCopyPreference";

        public static RemoteStreamMode RemoteStreamMode
        {
            get => ReadEnum(RemoteStreamModeKey, RemoteStreamMode.Direct);
            set => ApplicationData.Current.LocalSettings.Values[RemoteStreamModeKey] = value.ToString();
        }

        public static int RemoteBitrateKbps
        {
            get => ApplicationData.Current.LocalSettings.Values[RemoteBitrateKey] is int value && value is >= 64 and <= 512 ? value : 320;
            set => ApplicationData.Current.LocalSettings.Values[RemoteBitrateKey] = value < 64 ? 64 : value > 512 ? 512 : value;
        }

        public static MergedCopyPreference CopyPreference
        {
            get => ReadEnum(CopyPreferenceKey, MergedCopyPreference.PreferLocal);
            set => ApplicationData.Current.LocalSettings.Values[CopyPreferenceKey] = value.ToString();
        }

        private static T ReadEnum<T>(string key, T fallback) where T : struct
            => ApplicationData.Current.LocalSettings.Values[key] is string raw && System.Enum.TryParse<T>(raw, out var parsed) ? parsed : fallback;
    }
}
