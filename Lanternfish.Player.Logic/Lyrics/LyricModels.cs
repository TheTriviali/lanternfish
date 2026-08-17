using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Lanternfish.Player.Logic.Lyrics
{
    public enum LyricTimingKind
    {
        Unsynced,
        Line,
        Word,
    }

    public sealed class LyricCue
    {
        public LyricCue(
            TimeSpan start,
            TimeSpan? end,
            string text,
            int? characterStart = null,
            int? characterLength = null)
        {
            if (start < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(start));
            if (end.HasValue && end.Value < start) throw new ArgumentOutOfRangeException(nameof(end));
            if (characterStart.HasValue != characterLength.HasValue)
            {
                throw new ArgumentException("Character start and length must be supplied together.");
            }

            if (characterStart < 0) throw new ArgumentOutOfRangeException(nameof(characterStart));
            if (characterLength < 0) throw new ArgumentOutOfRangeException(nameof(characterLength));

            Start = start;
            End = end;
            Text = text ?? throw new ArgumentNullException(nameof(text));
            CharacterStart = characterStart;
            CharacterLength = characterLength;
        }

        public TimeSpan Start { get; }
        public TimeSpan? End { get; }
        public string Text { get; }
        public int? CharacterStart { get; }
        public int? CharacterLength { get; }
    }

    public sealed class LyricLine
    {
        public LyricLine(
            TimeSpan? start,
            TimeSpan? end,
            string text,
            IEnumerable<LyricCue>? cues = null)
        {
            if (start.HasValue && start.Value < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(start));
            if (end.HasValue && (!start.HasValue || end.Value < start.Value)) throw new ArgumentOutOfRangeException(nameof(end));

            Start = start;
            End = end;
            Text = text ?? throw new ArgumentNullException(nameof(text));
            Cues = new ReadOnlyCollection<LyricCue>(
                cues == null ? new List<LyricCue>() : new List<LyricCue>(cues));
        }

        public TimeSpan? Start { get; }
        public TimeSpan? End { get; }
        public string Text { get; }
        public IReadOnlyList<LyricCue> Cues { get; }
    }

    public sealed class LyricDocument
    {
        public LyricDocument(
            string trackKey,
            string providerId,
            string providerVersion,
            string? language,
            string? displayTitle,
            LyricTimingKind timingKind,
            IEnumerable<LyricLine> lines,
            IReadOnlyDictionary<string, string>? metadata = null,
            TimeSpan? providerOffset = null)
        {
            TrackKey = trackKey ?? throw new ArgumentNullException(nameof(trackKey));
            ProviderId = providerId ?? throw new ArgumentNullException(nameof(providerId));
            ProviderVersion = providerVersion ?? throw new ArgumentNullException(nameof(providerVersion));
            Language = language;
            DisplayTitle = displayTitle;
            TimingKind = timingKind;
            Lines = new ReadOnlyCollection<LyricLine>(
                lines == null ? throw new ArgumentNullException(nameof(lines)) : new List<LyricLine>(lines));
            var metadataCopy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (metadata != null)
            {
                foreach (var pair in metadata) metadataCopy[pair.Key] = pair.Value;
            }

            Metadata = new ReadOnlyDictionary<string, string>(metadataCopy);
            ProviderOffset = providerOffset;
        }

        public string TrackKey { get; }
        public string ProviderId { get; }
        public string ProviderVersion { get; }
        public string? Language { get; }
        public string? DisplayTitle { get; }
        public LyricTimingKind TimingKind { get; }
        public IReadOnlyList<LyricLine> Lines { get; }
        public IReadOnlyDictionary<string, string> Metadata { get; }
        public TimeSpan? ProviderOffset { get; }
    }
}
