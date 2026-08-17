using System;
using Lanternfish.Player.Logic.Lyrics;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class LyricProviderJsonParserTests
    {
        [Fact]
        public void OpenSubsonicEnhancedCuesMapInclusiveUtf8OffsetsToUtf16()
        {
            const string json = "{\"subsonic-response\":{\"lyricsList\":{\"structuredLyrics\":[{" +
                "\"kind\":\"main\",\"lang\":\"ko\",\"synced\":true,\"offset\":-100," +
                "\"line\":[{\"start\":1000,\"value\":\"\uB208\uD83D\uDE42 \uB05D\"}]," +
                "\"cueLine\":[{\"index\":0,\"start\":1000,\"end\":3000,\"value\":\"\uB208\uD83D\uDE42 \uB05D\",\"cue\":[" +
                "{\"start\":1000,\"end\":1500,\"value\":\"\uB208\",\"byteStart\":0,\"byteEnd\":2}," +
                "{\"start\":1500,\"end\":2200,\"value\":\"\uD83D\uDE42\",\"byteStart\":3,\"byteEnd\":6}," +
                "{\"start\":2200,\"end\":3000,\"value\":\"\uB05D\",\"byteStart\":8,\"byteEnd\":10}" +
                "]}] }]}}}";

            var document = OpenSubsonicLyricParser.Parse(json, "track", "2");

            Assert.NotNull(document);
            Assert.Equal(LyricTimingKind.Word, document!.TimingKind);
            Assert.Equal(TimeSpan.FromMilliseconds(-100), document.ProviderOffset);
            Assert.Equal(TimeSpan.FromMilliseconds(900), document.Lines[0].Start);
            Assert.Equal(new[] { 0, 1, 4 }, new[]
            {
                document.Lines[0].Cues[0].CharacterStart!.Value,
                document.Lines[0].Cues[1].CharacterStart!.Value,
                document.Lines[0].Cues[2].CharacterStart!.Value,
            });
            Assert.Equal(2, document.Lines[0].Cues[1].CharacterLength);
        }

        [Fact]
        public void MalformedEnhancedUtf8RangeDegradesToLineTiming()
        {
            const string json = "{\"subsonic-response\":{\"lyricsList\":{\"structuredLyrics\":[{" +
                "\"kind\":\"main\",\"synced\":true," +
                "\"line\":[{\"start\":1000,\"value\":\"\u00E9\"}]," +
                "\"cueLine\":[{\"index\":0,\"start\":1000,\"end\":2000,\"value\":\"\u00E9\",\"cue\":[" +
                "{\"start\":1000,\"end\":2000,\"value\":\"\u00E9\",\"byteStart\":1,\"byteEnd\":1}" +
                "]}] }]}}}";

            var document = OpenSubsonicLyricParser.Parse(json, "track", "2");

            Assert.NotNull(document);
            Assert.Equal(LyricTimingKind.Line, document!.TimingKind);
            Assert.Empty(document.Lines[0].Cues);
        }

        [Fact]
        public void OpenSubsonicPrefersMainEntryOverTranslation()
        {
            const string json = "{\"subsonic-response\":{\"lyricsList\":{\"structuredLyrics\":[" +
                "{\"kind\":\"translation\",\"synced\":false,\"line\":[{\"value\":\"translated\"}]}," +
                "{\"kind\":\"main\",\"synced\":false,\"line\":[{\"value\":\"original\"}]}" +
                "]}}}";

            var document = OpenSubsonicLyricParser.Parse(json, "track", "1");

            Assert.Equal("original", document!.Lines[0].Text);
            Assert.Equal(LyricTimingKind.Unsynced, document.TimingKind);
        }

        [Fact]
        public void JellyfinTicksAndWordCharacterRangesArePreserved()
        {
            const string json = "{\"Metadata\":{\"Artist\":\"Artist\",\"Title\":\"Song\",\"IsSynced\":true}," +
                "\"Lyrics\":[{\"Text\":\"Hello world\",\"Start\":10000000,\"Cues\":[" +
                "{\"Position\":0,\"EndPosition\":5,\"Start\":10000000,\"End\":15000000}," +
                "{\"Position\":6,\"EndPosition\":11,\"Start\":15000000,\"End\":20000000}" +
                "]},{\"Text\":\"Next\",\"Start\":30000000}]}";

            var document = MediaBrowserLyricParser.Parse(json, "track", "jellyfin-native", "2");

            Assert.NotNull(document);
            Assert.Equal(LyricTimingKind.Word, document!.TimingKind);
            Assert.Equal(TimeSpan.FromSeconds(1), document.Lines[0].Start);
            Assert.Equal(TimeSpan.FromSeconds(3), document.Lines[0].End);
            Assert.Equal("world", document.Lines[0].Cues[1].Text);
            Assert.Equal("Artist", document.Metadata["Artist"]);
        }

        [Fact]
        public void MissingProviderPayloadReturnsNoDocument()
        {
            Assert.Null(OpenSubsonicLyricParser.Parse("{}", "track", "1"));
            Assert.Null(MediaBrowserLyricParser.Parse("{}", "track", "jellyfin-native", "1"));
        }
    }
}
