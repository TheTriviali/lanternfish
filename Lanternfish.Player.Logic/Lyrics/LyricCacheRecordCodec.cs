using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Lanternfish.Player.Logic.Lyrics
{
    public sealed class LyricCacheRecord
    {
        public LyricCacheRecord(DateTimeOffset createdUtc, DateTimeOffset accessedUtc, bool isNegative, LyricDocument? document)
        {
            if (isNegative == (document != null))
                throw new ArgumentException("A cache record must contain either a negative result or a document.");
            CreatedUtc = createdUtc;
            AccessedUtc = accessedUtc;
            IsNegative = isNegative;
            Document = document;
        }

        public DateTimeOffset CreatedUtc { get; }
        public DateTimeOffset AccessedUtc { get; }
        public bool IsNegative { get; }
        public LyricDocument? Document { get; }
    }

    /// <summary>Reflection-free, versioned JSON codec used by the rebuildable UWP lyric cache.</summary>
    public static class LyricCacheRecordCodec
    {
        private const int SchemaVersion = 1;

        public static byte[] Write(LyricCacheRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("schemaVersion", SchemaVersion);
                writer.WriteString("createdUtc", record.CreatedUtc);
                writer.WriteString("accessedUtc", record.AccessedUtc);
                writer.WriteBoolean("negative", record.IsNegative);
                if (record.Document != null) WriteDocument(writer, record.Document);
                writer.WriteEndObject();
            }
            return stream.ToArray();
        }

        public static bool TryRead(byte[] utf8, out LyricCacheRecord? record)
        {
            record = null;
            if (utf8 == null || utf8.Length == 0) return false;
            try
            {
                using var json = JsonDocument.Parse(utf8);
                var root = json.RootElement;
                if (!root.TryGetProperty("schemaVersion", out var version) || version.GetInt32() != SchemaVersion) return false;
                if (!root.TryGetProperty("createdUtc", out var created) ||
                    !DateTimeOffset.TryParse(created.GetString(), out var createdUtc)) return false;
                if (!root.TryGetProperty("accessedUtc", out var accessed) ||
                    !DateTimeOffset.TryParse(accessed.GetString(), out var accessedUtc)) return false;
                var negative = root.TryGetProperty("negative", out var negativeElement) && negativeElement.GetBoolean();
                LyricDocument? document = null;
                if (!negative)
                {
                    if (!root.TryGetProperty("document", out var documentElement)) return false;
                    document = ReadDocument(documentElement);
                    if (document == null) return false;
                }
                record = new LyricCacheRecord(createdUtc, accessedUtc, negative, document);
                return true;
            }
            catch (JsonException) { return false; }
            catch (FormatException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (ArgumentException) { return false; }
        }

        private static void WriteDocument(Utf8JsonWriter writer, LyricDocument document)
        {
            writer.WritePropertyName("document");
            writer.WriteStartObject();
            writer.WriteString("trackKey", document.TrackKey);
            writer.WriteString("providerId", document.ProviderId);
            writer.WriteString("providerVersion", document.ProviderVersion);
            WriteNullableString(writer, "language", document.Language);
            WriteNullableString(writer, "displayTitle", document.DisplayTitle);
            writer.WriteString("timingKind", document.TimingKind.ToString());
            if (document.ProviderOffset.HasValue) writer.WriteNumber("providerOffsetTicks", document.ProviderOffset.Value.Ticks);

            writer.WritePropertyName("metadata");
            writer.WriteStartObject();
            foreach (var pair in document.Metadata) writer.WriteString(pair.Key, pair.Value);
            writer.WriteEndObject();

            writer.WritePropertyName("lines");
            writer.WriteStartArray();
            foreach (var line in document.Lines)
            {
                writer.WriteStartObject();
                WriteNullableTicks(writer, "startTicks", line.Start);
                WriteNullableTicks(writer, "endTicks", line.End);
                writer.WriteString("text", line.Text);
                writer.WritePropertyName("cues");
                writer.WriteStartArray();
                foreach (var cue in line.Cues)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("startTicks", cue.Start.Ticks);
                    WriteNullableTicks(writer, "endTicks", cue.End);
                    writer.WriteString("text", cue.Text);
                    if (cue.CharacterStart.HasValue)
                    {
                        writer.WriteNumber("characterStart", cue.CharacterStart.Value);
                        writer.WriteNumber("characterLength", cue.CharacterLength!.Value);
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        private static LyricDocument? ReadDocument(JsonElement element)
        {
            var trackKey = RequiredString(element, "trackKey");
            var providerId = RequiredString(element, "providerId");
            var providerVersion = RequiredString(element, "providerVersion");
            if (trackKey == null || providerId == null || providerVersion == null) return null;
            if (!element.TryGetProperty("timingKind", out var timingElement) ||
                !Enum.TryParse(timingElement.GetString(), out LyricTimingKind timingKind)) return null;

            var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (element.TryGetProperty("metadata", out var metadataElement) && metadataElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in metadataElement.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String) metadata[property.Name] = property.Value.GetString() ?? string.Empty;
                }
            }

            if (!element.TryGetProperty("lines", out var linesElement) || linesElement.ValueKind != JsonValueKind.Array) return null;
            var lines = new List<LyricLine>();
            foreach (var lineElement in linesElement.EnumerateArray())
            {
                var text = RequiredString(lineElement, "text");
                if (text == null) return null;
                var cues = new List<LyricCue>();
                if (lineElement.TryGetProperty("cues", out var cuesElement) && cuesElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var cueElement in cuesElement.EnumerateArray())
                    {
                        if (!TryReadTicks(cueElement, "startTicks", out var cueStart) || !cueStart.HasValue) return null;
                        var cueText = RequiredString(cueElement, "text");
                        if (cueText == null) return null;
                        if (!TryReadTicks(cueElement, "endTicks", out var cueEnd)) return null;
                        int? characterStart = null;
                        int? characterLength = null;
                        if (cueElement.TryGetProperty("characterStart", out var startElement))
                        {
                            characterStart = startElement.GetInt32();
                            if (!cueElement.TryGetProperty("characterLength", out var lengthElement)) return null;
                            characterLength = lengthElement.GetInt32();
                        }
                        else if (cueElement.TryGetProperty("characterLength", out _)) return null;
                        cues.Add(new LyricCue(cueStart.Value, cueEnd, cueText, characterStart, characterLength));
                    }
                }
                if (!TryReadTicks(lineElement, "startTicks", out var start) ||
                    !TryReadTicks(lineElement, "endTicks", out var end)) return null;
                lines.Add(new LyricLine(start, end, text, cues));
            }

            TimeSpan? providerOffset = null;
            if (element.TryGetProperty("providerOffsetTicks", out var offsetElement)) providerOffset = TimeSpan.FromTicks(offsetElement.GetInt64());
            return new LyricDocument(
                trackKey,
                providerId,
                providerVersion,
                OptionalString(element, "language"),
                OptionalString(element, "displayTitle"),
                timingKind,
                lines,
                metadata,
                providerOffset);
        }

        private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
        {
            if (value == null) writer.WriteNull(name); else writer.WriteString(name, value);
        }

        private static void WriteNullableTicks(Utf8JsonWriter writer, string name, TimeSpan? value)
        {
            if (value.HasValue) writer.WriteNumber(name, value.Value.Ticks); else writer.WriteNull(name);
        }

        private static string? RequiredString(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static string? OptionalString(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static bool TryReadTicks(JsonElement element, string name, out TimeSpan? value)
        {
            value = null;
            if (!element.TryGetProperty(name, out var ticks) || ticks.ValueKind == JsonValueKind.Null) return true;
            if (ticks.ValueKind != JsonValueKind.Number || !ticks.TryGetInt64(out var raw)) return false;
            value = TimeSpan.FromTicks(raw);
            return true;
        }
    }
}
