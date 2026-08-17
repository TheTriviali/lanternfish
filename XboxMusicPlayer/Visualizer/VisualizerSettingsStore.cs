using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Streams;
using Lanternfish.Player.Logic.Visualizer;

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// Local, versioned visualizer configuration. This is user configuration rather than a
    /// cache, so it lives in LocalFolder. Serialization is handwritten for .NET Native; do
    /// not replace it with JsonSerializer.
    /// </summary>
    internal static class VisualizerSettingsStore
    {
        private const int MinimumReadableSchemaVersion = 1;
        private const int CurrentSchemaVersion = 1;
        private const string FileName = "VisualizerSettings.json";

        public static async Task<VisualizerSettings> LoadAsync()
        {
            try
            {
                var folder = ApplicationData.Current.LocalFolder;
                if (!(await folder.TryGetItemAsync(FileName) is StorageFile file))
                    return VisualizerSettings.CreateDefault();

                var buffer = await FileIO.ReadBufferAsync(file);
                var raw = new byte[buffer.Length];
                using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(raw);
                using var document = JsonDocument.Parse(raw);
                var root = document.RootElement;
                if (!root.TryGetProperty("version", out var versionElement) ||
                    versionElement.ValueKind != JsonValueKind.Number ||
                    !versionElement.TryGetInt32(out int version) ||
                    version < MinimumReadableSchemaVersion ||
                    version > CurrentSchemaVersion)
                {
                    return VisualizerSettings.CreateDefault();
                }

                return VisualizerSettings.Normalize(new VisualizerSettings(
                    ParseMode(root),
                    ReadInt(root, "timedSeconds", VisualizerSettings.DefaultTimedSeconds),
                    ReadInt(root, "minimumDwellSeconds", VisualizerSettings.DefaultMinimumDwellSeconds),
                    ParseSensitivity(root),
                    ReadBoolean(root, "favoritesOnly", false),
                    ReadIds(root, "favoriteSceneIds"),
                    ReadIds(root, "disabledSceneIds")));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Visualizer settings unavailable: " + ex.Message);
                return VisualizerSettings.CreateDefault();
            }
        }

        public static async Task<bool> SaveAsync(VisualizerSettings settings)
        {
            try
            {
                settings = VisualizerSettings.Normalize(settings);
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("version", CurrentSchemaVersion);
                    writer.WriteString("mode", ToJson(settings.Mode));
                    writer.WriteNumber("timedSeconds", settings.TimedSeconds);
                    writer.WriteNumber("minimumDwellSeconds", settings.MinimumDwellSeconds);
                    writer.WriteString("sensitivity", ToJson(settings.Sensitivity));
                    writer.WriteBoolean("favoritesOnly", settings.FavoritesOnly);
                    WriteIds(writer, "favoriteSceneIds", settings.FavoriteSceneIds);
                    WriteIds(writer, "disabledSceneIds", settings.DisabledSceneIds);
                    writer.WriteEndObject();
                }

                var file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                    FileName,
                    CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBytesAsync(file, stream.ToArray());
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Visualizer settings save failed: " + ex.Message);
                return false;
            }
        }

        private static VisualizerChangeMode ParseMode(JsonElement root)
        {
            string? value = ReadString(root, "mode");
            if (string.Equals(value, "timed", StringComparison.OrdinalIgnoreCase))
                return VisualizerChangeMode.Timed;
            if (string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
                return VisualizerChangeMode.Off;
            return VisualizerChangeMode.Dynamic;
        }

        private static VisualizerSensitivity ParseSensitivity(JsonElement root)
        {
            string? value = ReadString(root, "sensitivity");
            if (string.Equals(value, "conservative", StringComparison.OrdinalIgnoreCase))
                return VisualizerSensitivity.Conservative;
            if (string.Equals(value, "eager", StringComparison.OrdinalIgnoreCase))
                return VisualizerSensitivity.Eager;
            return VisualizerSensitivity.Normal;
        }

        private static string ToJson(VisualizerChangeMode mode)
            => mode == VisualizerChangeMode.Timed ? "timed" :
               mode == VisualizerChangeMode.Off ? "off" : "dynamic";

        private static string ToJson(VisualizerSensitivity sensitivity)
            => sensitivity == VisualizerSensitivity.Conservative ? "conservative" :
               sensitivity == VisualizerSensitivity.Eager ? "eager" : "normal";

        private static string? ReadString(JsonElement root, string name)
            => root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
                ? element.GetString()
                : null;

        private static int ReadInt(JsonElement root, string name, int fallback)
            => root.TryGetProperty(name, out var element) &&
               element.ValueKind == JsonValueKind.Number &&
               element.TryGetInt32(out int value)
                ? value
                : fallback;

        private static bool ReadBoolean(JsonElement root, string name, bool fallback)
            => root.TryGetProperty(name, out var element) &&
               (element.ValueKind == JsonValueKind.True || element.ValueKind == JsonValueKind.False)
                ? element.GetBoolean()
                : fallback;

        private static IReadOnlyList<string> ReadIds(JsonElement root, string name)
        {
            var result = new List<string>();
            if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Array)
                return result;
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is string value)
                    result.Add(value);
            }
            return result;
        }

        private static void WriteIds(Utf8JsonWriter writer, string name, IReadOnlyList<string> values)
        {
            writer.WriteStartArray(name);
            for (var i = 0; i < values.Count; i++) writer.WriteStringValue(values[i]);
            writer.WriteEndArray();
        }
    }
}
