using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Lanternfish.Player.Logic.Lyrics
{
    public sealed class LyricTrackMetadata
    {
        public LyricTrackMetadata(
            string? title,
            string? artist,
            string? album,
            TimeSpan? duration)
        {
            Title = title;
            Artist = artist;
            Album = album;
            Duration = duration;
        }

        public string? Title { get; }
        public string? Artist { get; }
        public string? Album { get; }
        public TimeSpan? Duration { get; }
    }

    public enum LyricMatchQuality
    {
        Rejected,
        TitleArtist,
        AlbumAgreement,
        AlbumAndDurationAgreement,
    }

    public sealed class LyricMatchResult
    {
        internal LyricMatchResult(
            bool isMatch,
            LyricMatchQuality quality,
            int score,
            bool titleMatches,
            bool artistMatches,
            bool albumMatches,
            bool durationMatches)
        {
            IsMatch = isMatch;
            Quality = quality;
            Score = score;
            TitleMatches = titleMatches;
            ArtistMatches = artistMatches;
            AlbumMatches = albumMatches;
            DurationMatches = durationMatches;
        }

        public bool IsMatch { get; }
        public LyricMatchQuality Quality { get; }
        public int Score { get; }
        public bool TitleMatches { get; }
        public bool ArtistMatches { get; }
        public bool AlbumMatches { get; }
        public bool DurationMatches { get; }
    }

    public sealed class LyricMatchSelection
    {
        internal LyricMatchSelection(int? bestIndex, bool isAmbiguous, LyricMatchResult? match)
        {
            BestIndex = bestIndex;
            IsAmbiguous = isAmbiguous;
            Match = match;
        }

        /// <summary>Unique best candidate index, or null when absent/ambiguous.</summary>
        public int? BestIndex { get; }
        public bool IsAmbiguous { get; }
        public LyricMatchResult? Match { get; }
    }

    public static class LyricMetadataNormalizer
    {
        private static readonly string[] FeaturedMarkers =
        {
            " featuring ", " feat ", " feat. ", " ft ", " ft. ", " with ",
        };

        public static string Normalize(string? value, bool stripFeaturedArtist = false)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var normalized = value!.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
            if (stripFeaturedArtist) normalized = StripFeatured(normalized);

            var builder = new StringBuilder(normalized.Length);
            var lastWasSpace = true;
            for (var i = 0; i < normalized.Length; i++)
            {
                var category = CharUnicodeInfo.GetUnicodeCategory(normalized, i);
                var isWord = char.IsLetterOrDigit(normalized, i) ||
                             category == UnicodeCategory.NonSpacingMark ||
                             category == UnicodeCategory.SpacingCombiningMark;
                if (isWord)
                {
                    builder.Append(normalized[i]);
                    lastWasSpace = false;
                    if (char.IsSurrogatePair(normalized, i))
                    {
                        i++;
                        builder.Append(normalized[i]);
                    }
                }
                else if (!lastWasSpace && builder.Length > 0)
                {
                    builder.Append(' ');
                    lastWasSpace = true;
                }
            }

            return builder.ToString().Trim();
        }

        public static LyricMatchResult Match(
            LyricTrackMetadata requested,
            LyricTrackMetadata candidate,
            TimeSpan? durationTolerance = null)
        {
            if (requested == null) throw new ArgumentNullException(nameof(requested));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            var tolerance = durationTolerance ?? TimeSpan.FromSeconds(3);
            if (tolerance < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(durationTolerance));

            var titleMatches = EqualsNormalized(requested.Title, candidate.Title, false);
            var artistMatches = EqualsNormalized(requested.Artist, candidate.Artist, true);
            if (!titleMatches || !artistMatches)
            {
                return new LyricMatchResult(
                    false,
                    LyricMatchQuality.Rejected,
                    0,
                    titleMatches,
                    artistMatches,
                    false,
                    false);
            }

            var requestAlbum = Normalize(requested.Album);
            var candidateAlbum = Normalize(candidate.Album);
            var albumMatches = requestAlbum.Length > 0 &&
                               candidateAlbum.Length > 0 &&
                               string.Equals(requestAlbum, candidateAlbum, StringComparison.Ordinal);
            var durationMatches = requested.Duration.HasValue && candidate.Duration.HasValue &&
                                  Abs(requested.Duration.Value - candidate.Duration.Value) <= tolerance;

            var quality = albumMatches && durationMatches
                ? LyricMatchQuality.AlbumAndDurationAgreement
                : albumMatches
                    ? LyricMatchQuality.AlbumAgreement
                    : LyricMatchQuality.TitleArtist;
            var score = 100 + (albumMatches ? 20 : 0) + (durationMatches ? 10 : 0);
            return new LyricMatchResult(
                true,
                quality,
                score,
                true,
                true,
                albumMatches,
                durationMatches);
        }

        public static LyricMatchSelection SelectBestMatch(
            LyricTrackMetadata requested,
            IReadOnlyList<LyricTrackMetadata> candidates,
            TimeSpan? durationTolerance = null)
        {
            if (requested == null) throw new ArgumentNullException(nameof(requested));
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));

            int? bestIndex = null;
            LyricMatchResult? best = null;
            var isAmbiguous = false;
            for (var i = 0; i < candidates.Count; i++)
            {
                var match = Match(requested, candidates[i], durationTolerance);
                if (!match.IsMatch) continue;
                if (best == null || match.Score > best.Score)
                {
                    best = match;
                    bestIndex = i;
                    isAmbiguous = false;
                }
                else if (match.Score == best.Score)
                {
                    isAmbiguous = true;
                }
            }

            return isAmbiguous
                ? new LyricMatchSelection(null, true, best)
                : new LyricMatchSelection(bestIndex, false, best);
        }

        private static bool EqualsNormalized(string? left, string? right, bool stripFeaturedArtist)
        {
            var normalizedLeft = Normalize(left, stripFeaturedArtist);
            var normalizedRight = Normalize(right, stripFeaturedArtist);
            return normalizedLeft.Length > 0 &&
                   string.Equals(normalizedLeft, normalizedRight, StringComparison.Ordinal);
        }

        private static string StripFeatured(string value)
        {
            var cut = value.Length;
            for (var i = 0; i < FeaturedMarkers.Length; i++)
            {
                var index = value.IndexOf(FeaturedMarkers[i], StringComparison.Ordinal);
                if (index >= 0 && index < cut) cut = index;
            }

            var parenthetical = value.IndexOf("(feat", StringComparison.Ordinal);
            if (parenthetical >= 0 && parenthetical < cut) cut = parenthetical;
            var bracketed = value.IndexOf("[feat", StringComparison.Ordinal);
            if (bracketed >= 0 && bracketed < cut) cut = bracketed;
            return value.Substring(0, cut);
        }

        private static TimeSpan Abs(TimeSpan value)
        {
            return value < TimeSpan.Zero ? value.Negate() : value;
        }
    }
}
