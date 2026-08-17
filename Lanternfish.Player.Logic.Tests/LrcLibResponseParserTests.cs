using System;
using System.Text.Json;
using Lanternfish.Player.Logic.Lyrics;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class LrcLibResponseParserTests
    {
        [Fact]
        public void ObjectResponseWithSyncedLyricsIsAcceptedAsSynced()
        {
            const string json = "{\"duration\":200,\"instrumental\":false," +
                "\"syncedLyrics\":\"[00:01.00]hello\",\"plainLyrics\":\"hello\"}";

            var candidate = LrcLibResponseParser.ParseBestCandidate(json, TimeSpan.FromSeconds(200));

            Assert.NotNull(candidate);
            Assert.True(candidate!.IsSynced);
            Assert.Equal("[00:01.00]hello", candidate.LyricsText);
        }

        [Fact]
        public void ObjectResponseWithOnlyPlainLyricsIsAcceptedAsUnsynced()
        {
            const string json = "{\"duration\":200,\"instrumental\":false,\"plainLyrics\":\"hello\"}";

            var candidate = LrcLibResponseParser.ParseBestCandidate(json, TimeSpan.FromSeconds(200));

            Assert.NotNull(candidate);
            Assert.False(candidate!.IsSynced);
            Assert.Equal("hello", candidate.LyricsText);
        }

        [Fact]
        public void EmptySearchArrayIsACleanMiss()
        {
            var candidate = LrcLibResponseParser.ParseBestCandidate("[]", TimeSpan.FromSeconds(200));

            Assert.Null(candidate);
        }

        [Fact]
        public void InstrumentalCandidateIsACleanMissEvenWithLyricText()
        {
            const string json = "{\"duration\":200,\"instrumental\":true,\"plainLyrics\":\"stray text\"}";

            var candidate = LrcLibResponseParser.ParseBestCandidate(json, TimeSpan.FromSeconds(200));

            Assert.Null(candidate);
        }

        [Fact]
        public void CandidateOutsideDurationToleranceIsRejected()
        {
            const string json = "{\"duration\":150,\"instrumental\":false,\"plainLyrics\":\"wrong song\"}";

            var candidate = LrcLibResponseParser.ParseBestCandidate(json, TimeSpan.FromSeconds(200));

            Assert.Null(candidate);
        }

        [Fact]
        public void CandidateWithinDurationToleranceIsAccepted()
        {
            const string json = "{\"duration\":201.4,\"instrumental\":false,\"plainLyrics\":\"close enough\"}";

            var candidate = LrcLibResponseParser.ParseBestCandidate(json, TimeSpan.FromSeconds(200));

            Assert.NotNull(candidate);
            Assert.Equal("close enough", candidate!.LyricsText);
        }

        [Fact]
        public void SearchArrayPicksTheClosestDurationMatch()
        {
            const string json = "[" +
                "{\"duration\":190,\"instrumental\":false,\"plainLyrics\":\"far\"}," +
                "{\"duration\":200,\"instrumental\":false,\"plainLyrics\":\"exact\"}," +
                "{\"duration\":300,\"instrumental\":false,\"plainLyrics\":\"unrelated\"}" +
                "]";

            var candidate = LrcLibResponseParser.ParseBestCandidate(json, TimeSpan.FromSeconds(200));

            Assert.NotNull(candidate);
            Assert.Equal("exact", candidate!.LyricsText);
        }

        [Fact]
        public void UnknownLocalDurationSkipsTheToleranceCheck()
        {
            const string json = "{\"duration\":9999,\"instrumental\":false,\"plainLyrics\":\"anything\"}";

            var candidate = LrcLibResponseParser.ParseBestCandidate(json, TimeSpan.Zero);

            Assert.NotNull(candidate);
        }

        [Fact]
        public void MalformedJsonThrowsRatherThanReturningACandidate()
        {
            // System.Text.Json throws the more specific JsonReaderException here, which derives
            // from JsonException - ThrowsAny asserts the base type so this doesn't overfit to
            // one malformed shape's exact exception class.
            Assert.ThrowsAny<JsonException>(
                () => LrcLibResponseParser.ParseBestCandidate("{not json", TimeSpan.FromSeconds(200)));
        }

        [Fact]
        public void PartialJsonAlsoThrowsJsonException()
        {
            Assert.ThrowsAny<JsonException>(
                () => LrcLibResponseParser.ParseBestCandidate("{\"duration\":", TimeSpan.FromSeconds(200)));
        }

        [Fact]
        public void CandidateWithNeitherLyricFieldIsACleanMiss()
        {
            const string json = "{\"duration\":200,\"instrumental\":false}";

            var candidate = LrcLibResponseParser.ParseBestCandidate(json, TimeSpan.FromSeconds(200));

            Assert.Null(candidate);
        }
    }
}
