using System;
using System.Text.Json;

namespace Lanternfish.Player.Logic.Lyrics
{
    /// <summary>A single accepted LRCLIB candidate - already confidence-checked, not raw JSON.</summary>
    public sealed class LrcLibCandidate
    {
        public LrcLibCandidate(string lyricsText, bool isSynced)
        {
            LyricsText = lyricsText ?? throw new ArgumentNullException(nameof(lyricsText));
            IsSynced = isSynced;
        }

        /// <summary>Raw LRC text (synced) or plain text (unsynced) - feed straight to <see cref="LrcParser"/>.</summary>
        public string LyricsText { get; }
        public bool IsSynced { get; }
    }

    /// <summary>
    /// Pure parser for LRCLIB's (https://lrclib.net) <c>/api/get</c> and <c>/api/search</c> JSON
    /// shapes - a single object for <c>/api/get</c>, an array of the same object shape for
    /// <c>/api/search</c>. No network, no UWP, hand-written with <see cref="JsonDocument"/> per
    /// this repo's .NET Native rule (never <c>JsonSerializer</c>).
    ///
    /// Owns the one correctness signal available without a manual picker (R5 v1 has none, by
    /// design - see glm-work.md §4.4): a candidate whose reported <c>duration</c> differs from
    /// the track's own duration by more than <see cref="DurationToleranceSeconds"/> is rejected
    /// outright, even if the title/artist text looked like a match. A track with unknown local
    /// duration (<see cref="TimeSpan.Zero"/>) skips the check rather than rejecting everything -
    /// there's nothing to compare against.
    /// </summary>
    public static class LrcLibResponseParser
    {
        public const double DurationToleranceSeconds = 2.0;

        /// <summary>
        /// Parses a single-object (<c>/api/get</c>) or array (<c>/api/search</c>) response and
        /// returns the best confidence-checked candidate, or null on a clean miss - no results,
        /// every candidate instrumental, every candidate outside the duration tolerance, or no
        /// candidate carrying any lyric text at all. Malformed JSON throws <see cref="JsonException"/>
        /// (same convention as <see cref="OpenSubsonicLyricParser"/>/<see cref="MediaBrowserLyricParser"/>
        /// - the caller already has a broad catch around every provider call).
        /// </summary>
        public static LrcLibCandidate? ParseBestCandidate(string json, TimeSpan expectedDuration)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Array)
            {
                LrcLibCandidate? best = null;
                var bestDelta = double.MaxValue;
                foreach (var element in root.EnumerateArray())
                {
                    var candidate = TryParseElement(element, expectedDuration, out var delta);
                    if (candidate == null) continue;
                    if (delta >= bestDelta) continue;
                    best = candidate;
                    bestDelta = delta;
                }

                return best;
            }

            if (root.ValueKind == JsonValueKind.Object)
            {
                return TryParseElement(root, expectedDuration, out _);
            }

            return null;
        }

        private static LrcLibCandidate? TryParseElement(
            JsonElement element,
            TimeSpan expectedDuration,
            out double durationDeltaSeconds)
        {
            durationDeltaSeconds = double.MaxValue;
            if (element.ValueKind != JsonValueKind.Object) return null;

            // An instrumental track legitimately has no lyrics. That's a clean miss, not an
            // error - and not a candidate, regardless of whatever text fields are also present.
            if (element.TryGetProperty("instrumental", out var instrumentalElement) &&
                instrumentalElement.ValueKind == JsonValueKind.True)
            {
                return null;
            }

            var synced = GetString(element, "syncedLyrics");
            var plain = GetString(element, "plainLyrics");
            if (string.IsNullOrEmpty(synced) && string.IsNullOrEmpty(plain)) return null;

            if (expectedDuration > TimeSpan.Zero &&
                element.TryGetProperty("duration", out var durationElement) &&
                durationElement.ValueKind == JsonValueKind.Number &&
                durationElement.TryGetDouble(out var candidateDuration))
            {
                durationDeltaSeconds = Math.Abs(candidateDuration - expectedDuration.TotalSeconds);
                if (durationDeltaSeconds > DurationToleranceSeconds) return null;
            }
            else
            {
                // No usable duration on either side to compare - can't reject on this signal,
                // so don't; but also don't let it look like the strongest possible match when
                // ranking a /api/search array.
                durationDeltaSeconds = DurationToleranceSeconds;
            }

            var isSynced = !string.IsNullOrEmpty(synced);
            return new LrcLibCandidate(isSynced ? synced! : plain!, isSynced);
        }

        private static string? GetString(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }
}
