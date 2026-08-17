using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Lanternfish.Player.Logic.Lyrics;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class LrcParserTests
    {
        [Fact]
        public void ParsesUtf8BomMetadataLanguageAndTitle()
        {
            var bytes = new UTF8Encoding(true).GetPreamble()
                .Concat(Encoding.UTF8.GetBytes("[ar:Artist]\r\n[al:Album]\r\n[ti:Café]\r\n[la:fr]\r\nPlain"))
                .ToArray();

            var document = LrcParser.ParseUtf8(bytes, Options());

            Assert.Equal("Café", document.DisplayTitle);
            Assert.Equal("fr", document.Language);
            Assert.Equal("Artist", document.Metadata["ar"]);
            Assert.Single(document.Lines);
            Assert.Equal("Plain", document.Lines[0].Text);
            Assert.Equal(LyricTimingKind.Unsynced, document.TimingKind);
        }

        [Fact]
        public void ParsesCentisecondMillisecondAndMultipleTimestamps()
        {
            var document = Parse("[00:01.25][00:02.345]Echo");

            Assert.Equal(2, document.Lines.Count);
            Assert.Equal(TimeSpan.FromMilliseconds(1250), document.Lines[0].Start);
            Assert.Equal(TimeSpan.FromMilliseconds(2345), document.Lines[1].Start);
            Assert.All(document.Lines, line => Assert.Equal("Echo", line.Text));
        }

        [Fact]
        public void AppliesPositiveAndNegativeGlobalOffsetsAndClampsAtZero()
        {
            var positive = Parse("[offset:+250]\n[00:01.000]One");
            var negative = Parse("[offset:-500]\n[00:00.200]Start");

            Assert.Equal(TimeSpan.FromMilliseconds(1250), positive.Lines[0].Start);
            Assert.Equal(TimeSpan.Zero, negative.Lines[0].Start);
            Assert.Equal(TimeSpan.FromMilliseconds(-500), negative.ProviderOffset);
        }

        [Fact]
        public void SortsOutOfOrderRowsAndPreservesDuplicateSourceOrder()
        {
            var document = Parse(
                "[00:10.00]Ten\n" +
                "[00:05.00]First five\n" +
                "[00:05.00]Second five");

            Assert.Equal(new[] { "First five", "Second five", "Ten" }, document.Lines.Select(line => line.Text));
            Assert.Equal(TimeSpan.FromSeconds(10), document.Lines[0].End);
            Assert.Equal(TimeSpan.FromSeconds(10), document.Lines[1].End);
        }

        [Fact]
        public void MalformedTaggedRowsAreIgnoredWithoutThrowing()
        {
            var document = Parse(
                "[not a timestamp]bad\n" +
                "[00:99.00]also bad\n" +
                "[00:01.00]good\n" +
                "ordinary text");

            Assert.Equal(2, document.Lines.Count);
            Assert.Equal("good", document.Lines[0].Text);
            Assert.Equal("ordinary text", document.Lines[1].Text);
        }

        [Fact]
        public void MixedTimingKeepsUntimedLinesUntimedWithoutInventedAlignment()
        {
            var document = Parse("Intro\n[00:05.00]Timed\nOutro");

            Assert.Equal(LyricTimingKind.Line, document.TimingKind);
            Assert.Equal("Timed", document.Lines[0].Text);
            Assert.NotNull(document.Lines[0].Start);
            Assert.Equal("Intro", document.Lines[1].Text);
            Assert.Null(document.Lines[1].Start);
            Assert.Equal("Outro", document.Lines[2].Text);
            Assert.Null(document.Lines[2].Start);
        }

        [Fact]
        public void EnhancedCuesPreserveSuppliedTimingAndCharacterRanges()
        {
            var document = Parse("[00:10.000]<00:10.000>Hello <00:10.500>world");
            var line = Assert.Single(document.Lines);

            Assert.Equal(LyricTimingKind.Word, document.TimingKind);
            Assert.Equal("Hello world", line.Text);
            Assert.Equal(2, line.Cues.Count);
            Assert.Equal(TimeSpan.FromSeconds(10), line.Cues[0].Start);
            Assert.Equal(TimeSpan.FromMilliseconds(10500), line.Cues[0].End);
            Assert.Equal("Hello ", line.Cues[0].Text);
            Assert.Equal(0, line.Cues[0].CharacterStart);
            Assert.Equal(6, line.Cues[0].CharacterLength);
            Assert.Equal("world", line.Cues[1].Text);
            Assert.Equal(6, line.Cues[1].CharacterStart);
            Assert.Equal(5, line.Cues[1].CharacterLength);
            Assert.Null(line.Cues[1].End);
        }

        [Fact]
        public void MalformedEnhancedTagRemainsLiteralInsteadOfInventingCue()
        {
            var document = Parse("[00:01.00]Hello <bad>world");
            var line = Assert.Single(document.Lines);

            Assert.Equal(LyricTimingKind.Line, document.TimingKind);
            Assert.Empty(line.Cues);
            Assert.Equal("Hello <bad>world", line.Text);
        }

        [Fact]
        public void EmptyInputProducesEmptyUnsyncedDocument()
        {
            var document = Parse(string.Empty);

            Assert.Empty(document.Lines);
            Assert.Equal(LyricTimingKind.Unsynced, document.TimingKind);
        }

        [Fact]
        public void DocumentCopiesInputCollectionsAndExposesReadOnlyViews()
        {
            var sourceLines = new List<LyricLine> { new LyricLine(null, null, "one") };
            var document = new LyricDocument(
                "track",
                "provider",
                "1",
                null,
                null,
                LyricTimingKind.Unsynced,
                sourceLines);

            sourceLines.Add(new LyricLine(null, null, "two"));

            Assert.Single(document.Lines);
            Assert.Throws<NotSupportedException>(() => ((ICollection<LyricLine>)document.Lines).Add(
                new LyricLine(null, null, "three")));
        }

        private static LyricDocument Parse(string value) => LrcParser.Parse(value, Options());

        private static LrcParseOptions Options() => new LrcParseOptions("track-key", "sidecar", "1");
    }
}
