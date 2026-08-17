using System;
using Lanternfish.Player.Logic.Lyrics;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class LyricMetadataTests
    {
        [Theory]
        [InlineData("  Héllo—World!  ", "héllo world")]
        [InlineData("ＡＢＣ / １２３", "abc 123")]
        [InlineData("Rock & Roll", "rock roll")]
        public void NormalizationFoldsCompatibilityPunctuationWhitespaceAndCase(string input, string expected)
        {
            Assert.Equal(expected, LyricMetadataNormalizer.Normalize(input));
        }

        [Theory]
        [InlineData("Artist feat. Guest")]
        [InlineData("Artist ft Guest")]
        [InlineData("Artist (feat. Guest)")]
        [InlineData("Artist [feat Guest]")]
        public void ArtistNormalizationStripsFeaturedSyntax(string artist)
        {
            Assert.Equal("artist", LyricMetadataNormalizer.Normalize(artist, stripFeaturedArtist: true));
        }

        [Fact]
        public void MatchRequiresTitleAndArtistAgreement()
        {
            var requested = Metadata("Song", "Artist", "Album", 180);

            Assert.False(LyricMetadataNormalizer.Match(requested, Metadata("Other", "Artist", "Album", 180)).IsMatch);
            Assert.False(LyricMetadataNormalizer.Match(requested, Metadata("Song", "Other", "Album", 180)).IsMatch);
        }

        [Fact]
        public void MatchPrefersAlbumThenDurationWithinTolerance()
        {
            var requested = Metadata("Song!", "Artist feat. Guest", "The Album", 180);
            var candidate = Metadata("song", "Artist", "the-album", 182.9);

            var result = LyricMetadataNormalizer.Match(requested, candidate);

            Assert.True(result.IsMatch);
            Assert.True(result.AlbumMatches);
            Assert.True(result.DurationMatches);
            Assert.Equal(LyricMatchQuality.AlbumAndDurationAgreement, result.Quality);
        }

        [Fact]
        public void DurationOutsideToleranceDoesNotRejectStrongMetadataMatch()
        {
            var result = LyricMetadataNormalizer.Match(
                Metadata("Song", "Artist", "Album", 180),
                Metadata("Song", "Artist", "Album", 184));

            Assert.True(result.IsMatch);
            Assert.True(result.AlbumMatches);
            Assert.False(result.DurationMatches);
            Assert.Equal(LyricMatchQuality.AlbumAgreement, result.Quality);
        }

        [Fact]
        public void BestMatchUsesAlbumAndDurationAsTieBreakers()
        {
            var requested = Metadata("Song", "Artist", "Album", 180);
            var selection = LyricMetadataNormalizer.SelectBestMatch(
                requested,
                new[]
                {
                    Metadata("Song", "Artist", "Other", 180),
                    Metadata("Song", "Artist", "Album", 181),
                });

            Assert.Equal(1, selection.BestIndex);
            Assert.False(selection.IsAmbiguous);
            Assert.Equal(LyricMatchQuality.AlbumAndDurationAgreement, selection.Match!.Quality);
        }

        [Fact]
        public void TiedBestMatchIsAmbiguousAndNotAutoSelected()
        {
            var requested = Metadata("Song", "Artist", "Album", 180);
            var selection = LyricMetadataNormalizer.SelectBestMatch(
                requested,
                new[]
                {
                    Metadata("Song", "Artist", "Album", 179),
                    Metadata("Song", "Artist", "Album", 181),
                });

            Assert.Null(selection.BestIndex);
            Assert.True(selection.IsAmbiguous);
        }

        [Fact]
        public void NoMatchingCandidateProducesNoSelection()
        {
            var selection = LyricMetadataNormalizer.SelectBestMatch(
                Metadata("Song", "Artist", "Album", 180),
                new[] { Metadata("Other", "Artist", "Album", 180) });

            Assert.Null(selection.BestIndex);
            Assert.False(selection.IsAmbiguous);
            Assert.Null(selection.Match);
        }

        [Fact]
        public void CacheKeyInputIsDeterministicNormalizedAndLengthDelimited()
        {
            var first = LyricCacheKeyInput.Construct(
                "source",
                "track",
                Metadata("Song!", "Artist feat. Guest", "The Album", 180.49),
                "provider",
                "v1");
            var equivalent = LyricCacheKeyInput.Construct(
                "source",
                "track",
                Metadata(" song ", "artist", "the-album", 180.4),
                "provider",
                "v1");

            Assert.Equal(first, equivalent);
            Assert.StartsWith("6:source5:track", first);
        }

        [Fact]
        public void CacheKeyInputChangesForEveryIdentityField()
        {
            var metadata = Metadata("Song", "Artist", "Album", 180);
            var baseline = LyricCacheKeyInput.Construct("source", "track", metadata, "provider", "v1");

            Assert.NotEqual(baseline, LyricCacheKeyInput.Construct("other", "track", metadata, "provider", "v1"));
            Assert.NotEqual(baseline, LyricCacheKeyInput.Construct("source", "other", metadata, "provider", "v1"));
            Assert.NotEqual(baseline, LyricCacheKeyInput.Construct("source", "track", Metadata("Other", "Artist", "Album", 180), "provider", "v1"));
            Assert.NotEqual(baseline, LyricCacheKeyInput.Construct("source", "track", metadata, "other", "v1"));
            Assert.NotEqual(baseline, LyricCacheKeyInput.Construct("source", "track", metadata, "provider", "v2"));
        }

        [Fact]
        public void CacheKeyLengthPrefixesPreventConcatenationCollision()
        {
            var metadata = Metadata("Song", "Artist", "Album", 180);

            var first = LyricCacheKeyInput.Construct("ab", "c", metadata, "provider", "v1");
            var second = LyricCacheKeyInput.Construct("a", "bc", metadata, "provider", "v1");

            Assert.NotEqual(first, second);
        }

        private static LyricTrackMetadata Metadata(
            string title,
            string artist,
            string album,
            double seconds)
        {
            return new LyricTrackMetadata(title, artist, album, TimeSpan.FromSeconds(seconds));
        }
    }
}
