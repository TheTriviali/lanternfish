using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace Lanternfish.Player.Logic.Lyrics
{
    public sealed class LrcParseOptions
    {
        public LrcParseOptions(
            string trackKey,
            string providerId = "lrc",
            string providerVersion = "1",
            string? language = null,
            string? displayTitle = null)
        {
            TrackKey = trackKey ?? throw new ArgumentNullException(nameof(trackKey));
            ProviderId = providerId ?? throw new ArgumentNullException(nameof(providerId));
            ProviderVersion = providerVersion ?? throw new ArgumentNullException(nameof(providerVersion));
            Language = language;
            DisplayTitle = displayTitle;
        }

        public string TrackKey { get; }
        public string ProviderId { get; }
        public string ProviderVersion { get; }
        public string? Language { get; }
        public string? DisplayTitle { get; }
    }

    public static class LrcParser
    {
        private static readonly HashSet<string> KnownMetadataTags = new HashSet<string>(
            new[] { "ar", "al", "ti", "au", "by", "re", "ve", "length", "la", "lang" },
            StringComparer.OrdinalIgnoreCase);

        public static LyricDocument Parse(string text, LrcParseOptions options)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            if (options == null) throw new ArgumentNullException(nameof(options));

            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);

            var parsed = new List<ParsedLine>();
            var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var offsetMilliseconds = 0;
            var sourceOrder = 0;
            foreach (var rawLine in SplitLines(text))
            {
                var line = rawLine;
                if (line.Length > 0 && line[0] == '\uFEFF') line = line.Substring(1);

                if (TryParseMetadataOnly(line, metadata, ref offsetMilliseconds))
                {
                    sourceOrder++;
                    continue;
                }

                var timestamps = new List<TimeSpan>();
                var cursor = 0;
                while (TryReadBracketedTimestamp(line, cursor, out var timestamp, out var nextCursor))
                {
                    timestamps.Add(timestamp);
                    cursor = nextCursor;
                }

                if (timestamps.Count > 0)
                {
                    var content = line.Substring(cursor);
                    var cues = ParseEnhancedCues(content, out var plainText);
                    for (var i = 0; i < timestamps.Count; i++)
                    {
                        parsed.Add(new ParsedLine(
                            timestamps[i],
                            plainText,
                            cues,
                            sourceOrder,
                            i));
                    }
                }
                else if (line.Length > 0 && !LooksLikeMalformedTag(line))
                {
                    // Mixed timing stays mixed. Untimed content is never assigned a
                    // timestamp merely because other lines have one.
                    parsed.Add(new ParsedLine(
                        null,
                        line,
                        Array.Empty<RelativeCue>(),
                        sourceOrder,
                        0));
                }

                sourceOrder++;
            }

            var offset = TimeSpan.FromMilliseconds(offsetMilliseconds);
            parsed.Sort(CompareParsedLines);
            var lines = new List<LyricLine>(parsed.Count);
            var hasTimed = false;
            var hasWordCues = false;
            for (var i = 0; i < parsed.Count; i++)
            {
                var entry = parsed[i];
                TimeSpan? start = null;
                if (entry.Start.HasValue)
                {
                    hasTimed = true;
                    start = ClampNonNegative(entry.Start.Value + offset);
                }

                var cues = new List<LyricCue>();
                if (start.HasValue && entry.Cues.Count > 0)
                {
                    for (var cueIndex = 0; cueIndex < entry.Cues.Count; cueIndex++)
                    {
                        var cue = entry.Cues[cueIndex];
                        // Enhanced LRC timestamps are absolute track timestamps,
                        // not offsets from the surrounding line timestamp.
                        var cueStart = ClampNonNegative(cue.Start + offset);
                        TimeSpan? cueEnd = null;
                        if (cueIndex + 1 < entry.Cues.Count)
                        {
                            cueEnd = ClampNonNegative(entry.Cues[cueIndex + 1].Start + offset);
                            if (cueEnd < cueStart) cueEnd = cueStart;
                        }

                        cues.Add(new LyricCue(
                            cueStart,
                            cueEnd,
                            cue.Text,
                            cue.CharacterStart,
                            cue.CharacterLength));
                    }

                    hasWordCues = true;
                }

                lines.Add(new LyricLine(start, null, entry.Text, cues));
            }

            // Derive ends only from the next strictly later timed line. Duplicate
            // timestamps remain duplicates and do not get zero-length invented ends.
            for (var i = 0; i < lines.Count; i++)
            {
                if (!lines[i].Start.HasValue) continue;
                TimeSpan? end = null;
                for (var next = i + 1; next < lines.Count; next++)
                {
                    if (lines[next].Start > lines[i].Start)
                    {
                        end = lines[next].Start;
                        break;
                    }
                }

                if (end.HasValue)
                {
                    lines[i] = new LyricLine(lines[i].Start, end, lines[i].Text, lines[i].Cues);
                }
            }

            var timing = hasWordCues
                ? LyricTimingKind.Word
                : hasTimed ? LyricTimingKind.Line : LyricTimingKind.Unsynced;

            metadata.TryGetValue("la", out var metadataLanguage);
            if (string.IsNullOrWhiteSpace(metadataLanguage)) metadata.TryGetValue("lang", out metadataLanguage);
            metadata.TryGetValue("ti", out var metadataTitle);

            return new LyricDocument(
                options.TrackKey,
                options.ProviderId,
                options.ProviderVersion,
                options.Language ?? metadataLanguage,
                options.DisplayTitle ?? metadataTitle,
                timing,
                lines,
                new ReadOnlyDictionary<string, string>(metadata),
                offset);
        }

        public static LyricDocument ParseUtf8(byte[] bytes, LrcParseOptions options)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            return Parse(new UTF8Encoding(false, true).GetString(bytes), options);
        }

        private static bool TryParseMetadataOnly(
            string line,
            IDictionary<string, string> metadata,
            ref int offsetMilliseconds)
        {
            if (line.Length < 4 || line[0] != '[' || line[line.Length - 1] != ']') return false;
            var content = line.Substring(1, line.Length - 2);
            var colon = content.IndexOf(':');
            if (colon <= 0) return false;
            var key = content.Substring(0, colon).Trim();
            var value = content.Substring(colon + 1).Trim();
            if (string.Equals(key, "offset", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedOffset))
                {
                    offsetMilliseconds = parsedOffset;
                }

                return true;
            }

            if (KnownMetadataTags.Contains(key) || IsMetadataExtension(key))
            {
                metadata[key] = value;
                return true;
            }

            return false;
        }

        private static bool IsMetadataExtension(string key)
        {
            if (key.Length < 2 || key.Length > 16) return false;
            for (var i = 0; i < key.Length; i++)
            {
                if (!char.IsLetter(key[i]) && key[i] != '-' && key[i] != '_') return false;
            }

            return true;
        }

        private static bool TryReadBracketedTimestamp(
            string line,
            int cursor,
            out TimeSpan timestamp,
            out int nextCursor)
        {
            timestamp = default;
            nextCursor = cursor;
            if (cursor >= line.Length || line[cursor] != '[') return false;
            var close = line.IndexOf(']', cursor + 1);
            if (close < 0) return false;
            if (!TryParseTimestamp(line.Substring(cursor + 1, close - cursor - 1), out timestamp)) return false;
            nextCursor = close + 1;
            return true;
        }

        private static bool TryParseTimestamp(string value, out TimeSpan timestamp)
        {
            timestamp = default;
            var colon = value.IndexOf(':');
            if (colon <= 0 || colon == value.Length - 1) return false;
            if (!int.TryParse(value.Substring(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)) return false;
            if (minutes < 0) return false;

            var secondsText = value.Substring(colon + 1);
            if (!decimal.TryParse(secondsText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)) return false;
            if (seconds < 0m || seconds >= 60m) return false;

            var ticks = ((decimal)minutes * 60m + seconds) * TimeSpan.TicksPerSecond;
            timestamp = TimeSpan.FromTicks(decimal.ToInt64(decimal.Round(ticks, 0, MidpointRounding.AwayFromZero)));
            return true;
        }

        private static IReadOnlyList<RelativeCue> ParseEnhancedCues(
            string content,
            out string plainText)
        {
            var cues = new List<RelativeCue>();
            var builder = new StringBuilder(content.Length);
            var cursor = 0;
            TimeSpan? pendingStart = null;
            var pendingCharacterStart = 0;

            while (cursor < content.Length)
            {
                if (content[cursor] == '<')
                {
                    var close = content.IndexOf('>', cursor + 1);
                    if (close > cursor && TryParseTimestamp(content.Substring(cursor + 1, close - cursor - 1), out var cueTime))
                    {
                        if (pendingStart.HasValue && builder.Length > pendingCharacterStart)
                        {
                            AddRelativeCue(cues, pendingStart.Value, builder, pendingCharacterStart);
                        }

                        pendingStart = cueTime;
                        pendingCharacterStart = builder.Length;
                        cursor = close + 1;
                        continue;
                    }
                }

                builder.Append(content[cursor]);
                cursor++;
            }

            if (pendingStart.HasValue && builder.Length > pendingCharacterStart)
            {
                AddRelativeCue(cues, pendingStart.Value, builder, pendingCharacterStart);
            }

            plainText = builder.ToString();
            return new ReadOnlyCollection<RelativeCue>(cues);
        }

        private static void AddRelativeCue(
            ICollection<RelativeCue> cues,
            TimeSpan start,
            StringBuilder builder,
            int characterStart)
        {
            var length = builder.Length - characterStart;
            cues.Add(new RelativeCue(
                start,
                builder.ToString(characterStart, length),
                characterStart,
                length));
        }

        private static bool LooksLikeMalformedTag(string line)
        {
            return line.Length > 0 && line[0] == '[';
        }

        private static IEnumerable<string> SplitLines(string text)
        {
            var start = 0;
            for (var i = 0; i <= text.Length; i++)
            {
                if (i < text.Length && text[i] != '\r' && text[i] != '\n') continue;
                yield return text.Substring(start, i - start);
                if (i < text.Length && text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                start = i + 1;
            }
        }

        private static int CompareParsedLines(ParsedLine left, ParsedLine right)
        {
            if (left.Start.HasValue && right.Start.HasValue)
            {
                var time = left.Start.Value.CompareTo(right.Start.Value);
                if (time != 0) return time;
            }
            else if (left.Start.HasValue)
            {
                return -1;
            }
            else if (right.Start.HasValue)
            {
                return 1;
            }

            var source = left.SourceOrder.CompareTo(right.SourceOrder);
            return source != 0 ? source : left.TimestampOrder.CompareTo(right.TimestampOrder);
        }

        private static TimeSpan ClampNonNegative(TimeSpan value)
        {
            return value < TimeSpan.Zero ? TimeSpan.Zero : value;
        }

        private sealed class ParsedLine
        {
            public ParsedLine(
                TimeSpan? start,
                string text,
                IReadOnlyList<RelativeCue> cues,
                int sourceOrder,
                int timestampOrder)
            {
                Start = start;
                Text = text;
                Cues = cues;
                SourceOrder = sourceOrder;
                TimestampOrder = timestampOrder;
            }

            public TimeSpan? Start { get; }
            public string Text { get; }
            public IReadOnlyList<RelativeCue> Cues { get; }
            public int SourceOrder { get; }
            public int TimestampOrder { get; }
        }

        private sealed class RelativeCue
        {
            public RelativeCue(
                TimeSpan start,
                string text,
                int characterStart,
                int characterLength)
            {
                Start = start;
                Text = text;
                CharacterStart = characterStart;
                CharacterLength = characterLength;
            }

            public TimeSpan Start { get; }
            public string Text { get; }
            public int CharacterStart { get; }
            public int CharacterLength { get; }
        }
    }
}
