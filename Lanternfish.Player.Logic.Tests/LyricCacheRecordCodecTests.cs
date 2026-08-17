using System;
using System.Collections.Generic;
using Lanternfish.Player.Logic.Lyrics;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class LyricCacheRecordCodecTests
    {
        [Fact]
        public void PositiveRecordRoundTripsEveryTimingShape()
        {
            var now = DateTimeOffset.Parse("2026-08-14T12:00:00Z");
            var document = new LyricDocument(
                "source:track",
                "provider",
                "2",
                "ko",
                "Title",
                LyricTimingKind.Word,
                new[]
                {
                    new LyricLine(
                        TimeSpan.FromSeconds(1),
                        TimeSpan.FromSeconds(2),
                        "\uB208\uD83D\uDE42",
                        new[] { new LyricCue(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.5), "\uB208", 0, 1) }),
                },
                new Dictionary<string, string> { ["artist"] = "Artist" },
                TimeSpan.FromMilliseconds(-100));

            Assert.True(LyricCacheRecordCodec.TryRead(
                LyricCacheRecordCodec.Write(new LyricCacheRecord(now, now.AddMinutes(1), false, document)),
                out var restored));

            Assert.NotNull(restored);
            Assert.False(restored!.IsNegative);
            Assert.Equal(document.TrackKey, restored.Document!.TrackKey);
            Assert.Equal(document.ProviderOffset, restored.Document.ProviderOffset);
            Assert.Equal("\uB208", restored.Document.Lines[0].Cues[0].Text);
            Assert.Equal(0, restored.Document.Lines[0].Cues[0].CharacterStart);
            Assert.Equal("Artist", restored.Document.Metadata["artist"]);
        }

        [Fact]
        public void NegativeRecordRoundTripsWithoutDocument()
        {
            var now = DateTimeOffset.UtcNow;
            Assert.True(LyricCacheRecordCodec.TryRead(
                LyricCacheRecordCodec.Write(new LyricCacheRecord(now, now, true, null)),
                out var restored));
            Assert.True(restored!.IsNegative);
            Assert.Null(restored.Document);
        }

        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("{\"schemaVersion\":99}")]
        [InlineData("{\"schemaVersion\":1,\"createdUtc\":\"bad\"}")]
        public void CorruptOrUnknownRecordsFailIndividually(string value)
        {
            Assert.False(LyricCacheRecordCodec.TryRead(System.Text.Encoding.UTF8.GetBytes(value), out _));
        }

        [Fact]
        public void InvalidPersistedTimingDoesNotSilentlyDegrade()
        {
            const string json = "{\"schemaVersion\":1," +
                "\"createdUtc\":\"2026-08-14T12:00:00Z\"," +
                "\"accessedUtc\":\"2026-08-14T12:00:00Z\"," +
                "\"negative\":false,\"document\":{" +
                "\"trackKey\":\"track\",\"providerId\":\"provider\",\"providerVersion\":\"1\"," +
                "\"timingKind\":\"Line\",\"lines\":[{\"startTicks\":\"bad\",\"text\":\"line\",\"cues\":[]}]}}";

            Assert.False(LyricCacheRecordCodec.TryRead(System.Text.Encoding.UTF8.GetBytes(json), out _));
        }
    }
}
