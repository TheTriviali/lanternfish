using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Streams;
using Lanternfish.Player.Logic.Audio;

namespace Lanternfish.Audio
{
    /// <summary>
    /// Local, versioned equalizer configuration. User configuration rather than a cache, so it
    /// lives in LocalFolder. Serialization is handwritten for .NET Native - do NOT replace it with
    /// JsonSerializer (CLAUDE.md's first .NET Native trap).
    ///
    /// Shape cloned deliberately from <see cref="Lanternfish.Visualizer.VisualizerSettingsStore"/>
    /// so there is one persistence idiom in this codebase, not two.
    ///
    /// ⚠ The version check is a RANGE, per CLAUDE.md. An EQ curve is closer to PersonalLibrary than
    /// to a rebuildable cache: a user who has dialled in a custom curve by ear has done real work,
    /// and an exact-match check plus a future version bump would silently flatten it. An ADDITIVE
    /// change raises only <see cref="CurrentSchemaVersion"/>; a breaking one needs a real migration,
    /// not a raised floor.
    /// </summary>
    internal static class EqSettingsStore
    {
        private const int MinimumReadableSchemaVersion = 1;
        private const int CurrentSchemaVersion = 1;
        private const string FileName = "EqSettings.json";

        public static async Task<EqSettings> LoadAsync()
        {
            try
            {
                var folder = ApplicationData.Current.LocalFolder;
                if (!(await folder.TryGetItemAsync(FileName) is StorageFile file))
                    return EqSettings.CreateDefault();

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
                    return EqSettings.CreateDefault();
                }

                return EqSettings.Normalize(new EqSettings(
                    ReadBoolean(root, "enabled", false),
                    ReadString(root, "presetId") ?? EqPresets.FlatId,
                    ReadGains(root, "customGainsDb"),
                    ReadSingle(root, "preampDb", 0f),
                    ReadBoolean(root, "nightMode", false),
                    ReadBoolean(root, "mono", false),
                    ReadSingle(root, "balance", 0f)));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Equalizer settings unavailable: " + ex.Message);
                return EqSettings.CreateDefault();
            }
        }

        public static async Task<bool> SaveAsync(EqSettings settings)
        {
            try
            {
                settings = EqSettings.Normalize(settings);
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("version", CurrentSchemaVersion);
                    writer.WriteBoolean("enabled", settings.Enabled);
                    writer.WriteString("presetId", settings.ActivePresetId);
                    writer.WriteStartArray("customGainsDb");
                    for (int i = 0; i < settings.CustomGainsDb.Count; i++)
                        writer.WriteNumberValue(settings.CustomGainsDb[i]);
                    writer.WriteEndArray();
                    writer.WriteNumber("preampDb", settings.PreampDb);
                    writer.WriteBoolean("nightMode", settings.NightMode);
                    writer.WriteBoolean("mono", settings.Mono);
                    writer.WriteNumber("balance", settings.Balance);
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
                System.Diagnostics.Debug.WriteLine("Equalizer settings save failed: " + ex.Message);
                return false;
            }
        }

        private static string? ReadString(JsonElement root, string name)
            => root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
                ? element.GetString()
                : null;

        private static bool ReadBoolean(JsonElement root, string name, bool fallback)
            => root.TryGetProperty(name, out var element) &&
               (element.ValueKind == JsonValueKind.True || element.ValueKind == JsonValueKind.False)
                ? element.GetBoolean()
                : fallback;

        private static float ReadSingle(JsonElement root, string name, float fallback)
            => root.TryGetProperty(name, out var element) &&
               element.ValueKind == JsonValueKind.Number &&
               element.TryGetSingle(out float value)
                ? value
                : fallback;

        private static IReadOnlyList<float> ReadGains(JsonElement root, string name)
        {
            var result = new List<float>(EqBand.Count);
            if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Array)
                return result;

            foreach (var item in element.EnumerateArray())
            {
                // A malformed entry becomes 0 rather than aborting the whole curve: losing one band
                // of a hand-tuned curve is recoverable, losing all fifteen is the "your file is
                // corrupt" report CLAUDE.md's schema-range rule exists to prevent.
                result.Add(item.ValueKind == JsonValueKind.Number && item.TryGetSingle(out float value) ? value : 0f);
            }

            return result;
        }
    }
}
