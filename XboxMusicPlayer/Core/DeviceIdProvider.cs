using System;
using Windows.Storage;

namespace Lanternfish.Core
{
    /// <summary>
    /// A single device identity, stable across app launches. Both Jellyfin and Emby create
    /// a session/device record per DeviceId (see MediaBrowserSourceBase's header) - a fresh
    /// GUID every launch would spam each server's device list, so this must be generated
    /// once and persisted, not regenerated per session.
    /// </summary>
    public static class DeviceIdProvider
    {
        private const string Key = "MediaBrowser.DeviceId";

        public static string GetOrCreate()
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            if (values.TryGetValue(Key, out var existing) && existing is string id && !string.IsNullOrEmpty(id))
            {
                return id;
            }

            var fresh = Guid.NewGuid().ToString("N");
            values[Key] = fresh;
            return fresh;
        }
    }
}
