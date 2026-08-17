using System;
using System.Globalization;

namespace Lanternfish.Player.Logic.Lyrics
{
    /// <summary>
    /// Canonical, length-prefixed input for the platform cache adapter's SHA-256.
    /// The pure assembly intentionally constructs bytes only; hashing/file I/O stay
    /// in the provider/cache adapter so P0 does not broaden platform ownership.
    /// </summary>
    public static class LyricCacheKeyInput
    {
        public static string Construct(
            string? sourceId,
            string? sourceTrackId,
            LyricTrackMetadata metadata,
            string? providerId,
            string? providerVersion)
        {
            if (metadata == null) throw new ArgumentNullException(nameof(metadata));
            var roundedDuration = metadata.Duration.HasValue
                ? Math.Round(metadata.Duration.Value.TotalSeconds, MidpointRounding.AwayFromZero)
                    .ToString("0", CultureInfo.InvariantCulture)
                : string.Empty;

            return string.Concat(
                Field(sourceId),
                Field(sourceTrackId),
                Field(LyricMetadataNormalizer.Normalize(metadata.Artist, true)),
                Field(LyricMetadataNormalizer.Normalize(metadata.Title)),
                Field(LyricMetadataNormalizer.Normalize(metadata.Album)),
                Field(roundedDuration),
                Field(providerId),
                Field(providerVersion));
        }

        private static string Field(string? value)
        {
            value = value ?? string.Empty;
            return value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value;
        }
    }
}
