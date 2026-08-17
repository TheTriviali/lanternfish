using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace Lanternfish.Player.Logic.Lyrics
{
    /// <summary>Pure OpenSubsonic structured-lyrics parser, including inclusive UTF-8 cue offsets.</summary>
    public static class OpenSubsonicLyricParser
    {
        public static LyricDocument? Parse(string json, string trackKey, string providerVersion)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("subsonic-response", out var response) ||
                !response.TryGetProperty("lyricsList", out var list) ||
                !list.TryGetProperty("structuredLyrics", out var entries) ||
                entries.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            JsonElement? selected = null;
            var selectedScore = -1;
            foreach (var entry in entries.EnumerateArray())
            {
                var kind = StringOrNull(entry, "kind");
                if (kind != null && !string.Equals(kind, "main", StringComparison.OrdinalIgnoreCase)) continue;
                var score = entry.TryGetProperty("cueLine", out var cueLines) && cueLines.ValueKind == JsonValueKind.Array && cueLines.GetArrayLength() > 0 ? 4 : 0;
                if (entry.TryGetProperty("synced", out var synced) && synced.ValueKind == JsonValueKind.True) score += 2;
                if (entry.TryGetProperty("line", out var basicLines) && basicLines.ValueKind == JsonValueKind.Array && basicLines.GetArrayLength() > 0) score++;
                if (score <= selectedScore) continue;
                selected = entry;
                selectedScore = score;
            }

            if (!selected.HasValue) return null;
            var source = selected.Value;
            var offset = source.TryGetProperty("offset", out var offsetElement) && offsetElement.TryGetInt64(out var offsetMilliseconds)
                ? TimeSpan.FromMilliseconds(offsetMilliseconds)
                : TimeSpan.Zero;

            var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            AddMetadata(source, metadata, "displayArtist");
            AddMetadata(source, metadata, "displayTitle");
            AddMetadata(source, metadata, "kind");

            if (TryReadEnhancedLines(source, offset, out var enhancedLines))
            {
                return new LyricDocument(
                    trackKey,
                    "opensubsonic-native",
                    providerVersion,
                    NormalizeLanguage(StringOrNull(source, "lang")),
                    StringOrNull(source, "displayTitle"),
                    LyricTimingKind.Word,
                    enhancedLines,
                    metadata,
                    offset);
            }

            var lines = ReadBasicLines(source, offset);
            if (lines.Count == 0) return null;
            var timingKind = HasTimedLine(lines) ? LyricTimingKind.Line : LyricTimingKind.Unsynced;
            return new LyricDocument(
                trackKey,
                "opensubsonic-native",
                providerVersion,
                NormalizeLanguage(StringOrNull(source, "lang")),
                StringOrNull(source, "displayTitle"),
                timingKind,
                lines,
                metadata,
                offset);
        }

        private static bool TryReadEnhancedLines(JsonElement source, TimeSpan offset, out List<LyricLine> lines)
        {
            lines = new List<LyricLine>();
            if (!source.TryGetProperty("cueLine", out var cueLines) || cueLines.ValueKind != JsonValueKind.Array) return false;
            var seenIndexes = new HashSet<int>();
            foreach (var lineElement in cueLines.EnumerateArray())
            {
                if (!lineElement.TryGetProperty("index", out var indexElement) || !indexElement.TryGetInt32(out var index)) return false;
                // Multiple agents may share an index. The contract puts the main agent first;
                // the current model has one line layer, so retain that first renderable layer.
                if (!seenIndexes.Add(index)) continue;
                var text = StringOrNull(lineElement, "value");
                if (text == null || !TryMilliseconds(lineElement, "start", offset, out var start) || !start.HasValue) return false;
                if (!TryMilliseconds(lineElement, "end", offset, out var end)) return false;
                if (!lineElement.TryGetProperty("cue", out var cueElements) || cueElements.ValueKind != JsonValueKind.Array || cueElements.GetArrayLength() == 0) return false;

                var cues = new List<LyricCue>();
                foreach (var cueElement in cueElements.EnumerateArray())
                {
                    if (!TryMilliseconds(cueElement, "start", offset, out var cueStart) || !cueStart.HasValue ||
                        !TryMilliseconds(cueElement, "end", offset, out var cueEnd) ||
                        !cueElement.TryGetProperty("byteStart", out var byteStartElement) || !byteStartElement.TryGetInt32(out var byteStart) ||
                        !cueElement.TryGetProperty("byteEnd", out var byteEndElement) || !byteEndElement.TryGetInt32(out var byteEnd) ||
                        !Utf8InclusiveRange.TryMap(text, byteStart, byteEnd, out var characterStart, out var characterLength))
                    {
                        lines.Clear();
                        return false;
                    }

                    var cueText = text.Substring(characterStart, characterLength);
                    var suppliedText = StringOrNull(cueElement, "value");
                    if (suppliedText != null && !string.Equals(suppliedText, cueText, StringComparison.Ordinal))
                    {
                        lines.Clear();
                        return false;
                    }
                    cues.Add(new LyricCue(cueStart.Value, cueEnd, cueText, characterStart, characterLength));
                }
                lines.Add(new LyricLine(start, end, text, cues));
            }

            return lines.Count > 0;
        }

        private static List<LyricLine> ReadBasicLines(JsonElement source, TimeSpan offset)
        {
            var lines = new List<LyricLine>();
            if (!source.TryGetProperty("line", out var lineElements) || lineElements.ValueKind != JsonValueKind.Array) return lines;
            foreach (var lineElement in lineElements.EnumerateArray())
            {
                var text = StringOrNull(lineElement, "value") ?? string.Empty;
                TryMilliseconds(lineElement, "start", offset, out var start);
                lines.Add(new LyricLine(start, null, text));
            }
            return AddDerivedEnds(lines);
        }

        private static List<LyricLine> AddDerivedEnds(List<LyricLine> source)
        {
            var result = new List<LyricLine>(source.Count);
            for (var i = 0; i < source.Count; i++)
            {
                TimeSpan? end = null;
                if (source[i].Start.HasValue)
                {
                    for (var next = i + 1; next < source.Count; next++)
                    {
                        if (source[next].Start > source[i].Start) { end = source[next].Start; break; }
                    }
                }
                result.Add(new LyricLine(source[i].Start, end, source[i].Text, source[i].Cues));
            }
            return result;
        }

        private static bool TryMilliseconds(JsonElement element, string name, TimeSpan offset, out TimeSpan? value)
        {
            value = null;
            if (!element.TryGetProperty(name, out var property)) return true;
            if (!property.TryGetInt64(out var milliseconds) || milliseconds < 0) return false;
            var adjusted = TimeSpan.FromMilliseconds(milliseconds) + offset;
            value = adjusted < TimeSpan.Zero ? TimeSpan.Zero : adjusted;
            return true;
        }

        private static bool HasTimedLine(IReadOnlyList<LyricLine> lines)
        {
            foreach (var line in lines) if (line.Start.HasValue) return true;
            return false;
        }

        private static string? NormalizeLanguage(string? value)
            => string.Equals(value, "xxx", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "und", StringComparison.OrdinalIgnoreCase) ? null : value;

        private static void AddMetadata(JsonElement element, IDictionary<string, string> metadata, string name)
        {
            var value = StringOrNull(element, name);
            if (value != null) metadata[name] = value;
        }

        private static string? StringOrNull(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>Pure parser for Jellyfin 10.9+ LyricDto and its additive 10.11 word cues.</summary>
    public static class MediaBrowserLyricParser
    {
        public static LyricDocument? Parse(string json, string trackKey, string providerId, string providerVersion)
        {
            using var document = JsonDocument.Parse(json ?? throw new ArgumentNullException(nameof(json)));
            var root = document.RootElement;
            if (!root.TryGetProperty("Lyrics", out var lineElements) || lineElements.ValueKind != JsonValueKind.Array) return null;
            root.TryGetProperty("Metadata", out var metadataElement);

            var lines = new List<LyricLine>();
            var hasTiming = false;
            var hasCues = false;
            foreach (var lineElement in lineElements.EnumerateArray())
            {
                var text = GetString(lineElement, "Text") ?? string.Empty;
                TimeSpan? start = null;
                if (TryTicks(lineElement, "Start", out var startTicks)) { start = TimeSpan.FromTicks(startTicks); hasTiming = true; }
                var cues = new List<LyricCue>();
                if (lineElement.TryGetProperty("Cues", out var cueElements) && cueElements.ValueKind == JsonValueKind.Array)
                {
                    foreach (var cueElement in cueElements.EnumerateArray())
                    {
                        if (!cueElement.TryGetProperty("Position", out var positionElement) || !positionElement.TryGetInt32(out var position) ||
                            !cueElement.TryGetProperty("EndPosition", out var endPositionElement) || !endPositionElement.TryGetInt32(out var endPosition) ||
                            position < 0 || endPosition <= position || endPosition > text.Length ||
                            !TryTicks(cueElement, "Start", out var cueStartTicks))
                        {
                            cues.Clear();
                            break;
                        }
                        TimeSpan? cueEnd = TryTicks(cueElement, "End", out var cueEndTicks) ? TimeSpan.FromTicks(cueEndTicks) : (TimeSpan?)null;
                        cues.Add(new LyricCue(
                            TimeSpan.FromTicks(cueStartTicks),
                            cueEnd,
                            text.Substring(position, endPosition - position),
                            position,
                            endPosition - position));
                    }
                    if (cues.Count > 0) hasCues = true;
                }
                lines.Add(new LyricLine(start, null, text, cues));
            }
            if (lines.Count == 0) return null;

            var completed = new List<LyricLine>(lines.Count);
            for (var i = 0; i < lines.Count; i++)
            {
                TimeSpan? end = null;
                if (lines[i].Start.HasValue)
                {
                    for (var next = i + 1; next < lines.Count; next++)
                    {
                        if (lines[next].Start > lines[i].Start) { end = lines[next].Start; break; }
                    }
                }
                completed.Add(new LyricLine(lines[i].Start, end, lines[i].Text, lines[i].Cues));
            }

            var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (metadataElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in metadataElement.EnumerateObject())
                    if (property.Value.ValueKind == JsonValueKind.String) metadata[property.Name] = property.Value.GetString() ?? string.Empty;
            }
            TimeSpan? providerOffset = metadataElement.ValueKind == JsonValueKind.Object && TryTicks(metadataElement, "Offset", out var offsetTicks)
                ? TimeSpan.FromTicks(offsetTicks)
                : (TimeSpan?)null;
            return new LyricDocument(
                trackKey,
                providerId,
                providerVersion,
                null,
                metadataElement.ValueKind == JsonValueKind.Object ? GetString(metadataElement, "Title") : null,
                hasCues ? LyricTimingKind.Word : hasTiming ? LyricTimingKind.Line : LyricTimingKind.Unsynced,
                completed,
                metadata,
                providerOffset);
        }

        private static bool TryTicks(JsonElement element, string name, out long value)
        {
            value = 0;
            return element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out value) && value >= 0;
        }

        private static string? GetString(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    internal static class Utf8InclusiveRange
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static bool TryMap(string text, int byteStart, int byteEnd, out int characterStart, out int characterLength)
        {
            characterStart = 0;
            characterLength = 0;
            var bytes = StrictUtf8.GetBytes(text);
            if (byteStart < 0 || byteEnd < byteStart || byteEnd >= bytes.Length) return false;
            try
            {
                characterStart = StrictUtf8.GetCharCount(bytes, 0, byteStart);
                var characterEnd = StrictUtf8.GetCharCount(bytes, 0, byteEnd + 1);
                characterLength = characterEnd - characterStart;
                return characterLength > 0;
            }
            catch (DecoderFallbackException)
            {
                characterStart = 0;
                characterLength = 0;
                return false;
            }
        }
    }
}
