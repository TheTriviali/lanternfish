using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Windows.Storage;

namespace Lanternfish.Core
{
    /// <summary>Small, device-local recent-query list for Search's zero-input state.</summary>
    public static class SearchHistorySettings
    {
        private const string Key = "RecentSearchQueries";
        public const int MaxEntries = 8;

        public static IReadOnlyList<string> Load()
        {
            if (ApplicationData.Current.LocalSettings.Values[Key] is not string raw || raw.Length == 0)
                return Array.Empty<string>();

            try
            {
                using var document = JsonDocument.Parse(raw);
                if (document.RootElement.ValueKind != JsonValueKind.Array) return Array.Empty<string>();

                var values = new List<string>();
                foreach (var element in document.RootElement.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.String) continue;
                    var query = (element.GetString() ?? string.Empty).Trim();
                    if (query.Length == 0 || ContainsIgnoreCase(values, query)) continue;
                    values.Add(query);
                    if (values.Count == MaxEntries) break;
                }
                return values;
            }
            catch (JsonException)
            {
                return Array.Empty<string>();
            }
        }

        public static void Save(IReadOnlyList<string> queries)
        {
            try
            {
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartArray();
                    for (int i = 0; i < queries.Count && i < MaxEntries; i++) writer.WriteStringValue(queries[i]);
                    writer.WriteEndArray();
                }
                ApplicationData.Current.LocalSettings.Values[Key] = Encoding.UTF8.GetString(stream.ToArray());
            }
            catch
            {
                // A missed convenience write must not make Search fail.
            }
        }

        private static bool ContainsIgnoreCase(IReadOnlyList<string> values, string candidate)
        {
            foreach (var value in values)
            {
                if (string.Equals(value, candidate, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
