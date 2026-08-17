using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Storage;
using Windows.Storage.Streams;
using Lanternfish.Player.Logic.Visualizer;

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// Discovers the packaged CSOs that can actually run, then overlays optional metadata.
    /// The files remain authoritative: metadata can name or rank a scene, but it cannot make
    /// a missing shader eligible and a missing metadata row falls back mechanically.
    /// </summary>
    internal static class VisualizerSceneCatalog
    {
        public static async Task<IReadOnlyList<VisualizerScene>> LoadAsync()
        {
            var folder = await Package.Current.InstalledLocation.GetFolderAsync("Scenes");
            var files = await folder.GetFilesAsync();
            var metadata = await LoadMetadataAsync(folder);
            var result = new List<VisualizerScene>();

            foreach (var file in files
                .Where(candidate => string.Equals(candidate.FileType, ".cso", StringComparison.OrdinalIgnoreCase))
                .OrderBy(candidate => candidate.Name, StringComparer.Ordinal))
            {
                string sceneId = file.Name.Substring(0, file.Name.Length - file.FileType.Length);
                metadata.TryGetValue(sceneId, out var entry);
                bool releaseEligible = !sceneId.StartsWith("debug-", StringComparison.OrdinalIgnoreCase) &&
                    (entry == null || entry.ReleaseEligible);
                result.Add(new VisualizerScene(
                    sceneId,
                    entry?.DisplayName,
                    releaseEligible,
                    entry?.CuratedFallbackRank));
            }

            return result;
        }

        private static async Task<Dictionary<string, MetadataEntry>> LoadMetadataAsync(StorageFolder folder)
        {
            var result = new Dictionary<string, MetadataEntry>(StringComparer.Ordinal);
            try
            {
                if (!(await folder.TryGetItemAsync("scenes.json") is StorageFile file)) return result;
                var buffer = await FileIO.ReadBufferAsync(file);
                var raw = new byte[buffer.Length];
                using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(raw);
                using var document = JsonDocument.Parse(raw);
                if (!document.RootElement.TryGetProperty("scenes", out var scenes) ||
                    scenes.ValueKind != JsonValueKind.Array)
                {
                    return result;
                }

                foreach (var element in scenes.EnumerateArray())
                {
                    if (!element.TryGetProperty("id", out var idElement) ||
                        idElement.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    string? id = idElement.GetString();
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    string? displayName = null;
                    if (element.TryGetProperty("displayName", out var displayElement) &&
                        displayElement.ValueKind == JsonValueKind.String)
                    {
                        displayName = displayElement.GetString();
                    }

                    int? fallbackRank = null;
                    if (element.TryGetProperty("curatedFallbackRank", out var rankElement) &&
                        rankElement.ValueKind == JsonValueKind.Number && rankElement.TryGetInt32(out int rank))
                    {
                        fallbackRank = rank;
                    }

                    bool releaseEligible = !(
                        element.TryGetProperty("releaseEligible", out var releaseElement) &&
                        releaseElement.ValueKind == JsonValueKind.False);
                    result[id!] = new MetadataEntry(displayName, releaseEligible, fallbackRank);
                }
            }
            catch (Exception ex)
            {
                // Metadata is optional. Packaged CSOs still produce a complete mechanical
                // catalogue, and the modal surfaces the curated-fallback warning if needed.
                System.Diagnostics.Debug.WriteLine("Visualizer scene metadata unavailable: " + ex.Message);
            }

            return result;
        }

        private sealed class MetadataEntry
        {
            public MetadataEntry(string? displayName, bool releaseEligible, int? curatedFallbackRank)
            {
                DisplayName = displayName;
                ReleaseEligible = releaseEligible;
                CuratedFallbackRank = curatedFallbackRank;
            }

            public string? DisplayName { get; }
            public bool ReleaseEligible { get; }
            public int? CuratedFallbackRank { get; }
        }
    }
}
