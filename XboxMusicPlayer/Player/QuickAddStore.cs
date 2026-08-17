using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Lanternfish.Player
{
    /// <summary>
    /// The remembered quick-add playlist identity (Player vNext spec §5.4, §11.3 — local app
    /// data, hand-written JSON, never <c>JsonSerializer</c>).
    ///
    /// Only the playlist ID is persisted. The display name is deliberately NOT stored: it is
    /// re-read from the live playlist on every resolve, so a rename shows through instead of
    /// the menu offering a name that no longer exists.
    ///
    /// ⚠ The version check is a RANGE, not an exact match. This file is small and rebuildable,
    /// so an exact check would merely lose a preference rather than user data — but the
    /// range is what this repo standardised on after an exact check plus a version bump would
    /// have wiped every user's playlists, and following it here keeps the rule from looking
    /// optional. An additive change raises only the ceiling; a breaking one needs a real
    /// migration rather than a raised floor.
    /// </summary>
    internal static class QuickAddStore
    {
        private const int MinimumReadableSchemaVersion = 1;
        private const int CurrentSchemaVersion = 1;
        private const string FileName = "QuickAdd.json";

        public static async Task<string?> LoadPlaylistIdAsync()
        {
            try
            {
                var folder = ApplicationData.Current.LocalFolder;
                if (!(await folder.TryGetItemAsync(FileName) is StorageFile file)) return null;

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
                    return null;
                }

                if (root.TryGetProperty("playlistId", out var idElement) &&
                    idElement.ValueKind == JsonValueKind.String)
                {
                    string? id = idElement.GetString();
                    return string.IsNullOrEmpty(id) ? null : id;
                }

                return null;
            }
            catch (Exception ex)
            {
                // A missing or unreadable preference is not a user-facing failure; the caller
                // simply presents the no-target menu.
                System.Diagnostics.Debug.WriteLine("Quick-add target unavailable: " + ex.Message);
                return null;
            }
        }

        /// <summary>Passing null clears the remembered target.</summary>
        public static async Task<bool> SavePlaylistIdAsync(string? playlistId)
        {
            try
            {
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("version", CurrentSchemaVersion);
                    if (string.IsNullOrEmpty(playlistId)) writer.WriteNull("playlistId");
                    else writer.WriteString("playlistId", playlistId);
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
                System.Diagnostics.Debug.WriteLine("Quick-add target save failed: " + ex.Message);
                return false;
            }
        }
    }
}
