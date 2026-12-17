using Lanternfish.Personal;
using Xunit;

namespace Lanternfish.Personal.Tests
{
    /// <summary>
    /// Phase E1 - the ranking rules behind the multi-entity search surface
    /// (design/ui-plan-search-e1.md §3).
    ///
    /// The cases that matter here are Noah's own worked example ("Tool") and the two rules
    /// that are easy to implement backwards: quality beating count, and a mid-word coincidence
    /// not beating a real word hit.
    /// </summary>
    public class SearchRankingTests
    {
        [Fact]
        public void Match_TiersInOrder()
        {
            Assert.Equal(SearchMatchTier.Exact, SearchRanking.Match("Tool", "tool"));
            Assert.Equal(SearchMatchTier.Prefix, SearchRanking.Match("Tool Muziq", "tool"));
            Assert.Equal(SearchMatchTier.WordPrefix, SearchRanking.Match("Sharpest Tool", "tool"));
            Assert.Equal(SearchMatchTier.Substring, SearchRanking.Match("Retooled", "tool"));
            Assert.Equal(SearchMatchTier.None, SearchRanking.Match("Nirvana", "tool"));
        }

        [Fact]
        public void Match_IsCaseInsensitive()
        {
            Assert.Equal(SearchMatchTier.Exact, SearchRanking.Match("TOOL", "tool"));
            Assert.Equal(SearchMatchTier.Exact, SearchRanking.Match("tool", "TOOL"));
        }

        [Fact]
        public void Match_EmptyAndNullNeverMatch()
        {
            Assert.Equal(SearchMatchTier.None, SearchRanking.Match(null, "tool"));
            Assert.Equal(SearchMatchTier.None, SearchRanking.Match("", "tool"));
            Assert.Equal(SearchMatchTier.None, SearchRanking.Match("Tool", ""));
        }

        /// <summary>
        /// Punctuation counts as a word boundary - "(Remastered)" and "Artist - Title" are both
        /// shapes real metadata takes, and treating '(' as mid-word would demote a genuine hit.
        /// </summary>
        [Fact]
        public void Match_PunctuationStartsAWord()
        {
            Assert.Equal(SearchMatchTier.WordPrefix, SearchRanking.Match("Undertow (Tool)", "tool"));
            Assert.Equal(SearchMatchTier.WordPrefix, SearchRanking.Match("Live - Tool", "tool"));
        }

        [Fact]
        public void TwoFieldAlbumMatch_AgreesWithGeneralRankingForEveryTierPair()
        {
            string?[] candidates = { null, "", "Tool", "Toolbox", "Sharpest Tool", "Retooled", "Unrelated" };
            foreach (var first in candidates)
            foreach (var second in candidates)
            {
                var expected = SearchRanking.BestMatch("tool", new[] { first, second });
                Assert.Equal(expected, SearchRanking.BestMatch("tool", first, second));
            }
        }

        [Fact]
        public void BestMatch_TakesStrongestAcrossCandidates()
        {
            // Title is only a substring, but the artist is exact - the row is worth Exact.
            var tier = SearchRanking.BestMatch("tool", "Retooled", "Tool", "Lateralus");
            Assert.Equal(SearchMatchTier.Exact, tier);
        }

        /// <summary>
        /// Noah's case, and the whole reason ordering is quality-first: 40 weak artist hits must
        /// not outrank a single exact one.
        /// </summary>
        [Fact]
        public void CompareSections_QualityBeatsCount()
        {
            int cmp = SearchRanking.CompareSections(
                SearchSectionKind.Songs, SearchMatchTier.Exact, 1,
                SearchSectionKind.Artists, SearchMatchTier.Substring, 40);
            Assert.True(cmp < 0, "one exact match should outrank forty substring matches");
        }

        [Fact]
        public void CompareSections_CountBreaksATierTie()
        {
            int cmp = SearchRanking.CompareSections(
                SearchSectionKind.Albums, SearchMatchTier.Prefix, 9,
                SearchSectionKind.Songs, SearchMatchTier.Prefix, 2);
            Assert.True(cmp < 0, "same tier, more results should sort first");
        }

        /// <summary>Equal tier AND equal count falls back to Noah's stated order: Songs, Artists, Albums, Playlists.</summary>
        [Fact]
        public void CompareSections_FallsBackToDeclaredOrder()
        {
            Assert.True(SearchRanking.CompareSections(
                SearchSectionKind.Songs, SearchMatchTier.Prefix, 3,
                SearchSectionKind.Artists, SearchMatchTier.Prefix, 3) < 0);

            Assert.True(SearchRanking.CompareSections(
                SearchSectionKind.Artists, SearchMatchTier.Prefix, 3,
                SearchSectionKind.Albums, SearchMatchTier.Prefix, 3) < 0);

            Assert.True(SearchRanking.CompareSections(
                SearchSectionKind.Albums, SearchMatchTier.Prefix, 3,
                SearchSectionKind.Playlists, SearchMatchTier.Prefix, 3) < 0);
        }

        [Fact]
        public void CompareSections_EmptySectionAlwaysSortsLast()
        {
            // Even against a much weaker non-empty section.
            int cmp = SearchRanking.CompareSections(
                SearchSectionKind.Songs, SearchMatchTier.Exact, 0,
                SearchSectionKind.Playlists, SearchMatchTier.Substring, 1);
            Assert.True(cmp > 0, "an empty section has no best match to rank on and must sort last");
        }

        [Fact]
        public void CompareSections_IsATotalOrder()
        {
            // No two distinct sections may ever compare equal, or the rendered order can differ
            // between two renders of identical data.
            var kinds = new[]
            {
                SearchSectionKind.Songs, SearchSectionKind.Artists,
                SearchSectionKind.Albums, SearchSectionKind.Playlists,
            };

            foreach (var a in kinds)
            {
                foreach (var b in kinds)
                {
                    if (a == b) continue;
                    int cmp = SearchRanking.CompareSections(a, SearchMatchTier.Prefix, 5, b, SearchMatchTier.Prefix, 5);
                    Assert.NotEqual(0, cmp);
                }
            }
        }

        [Fact]
        public void Hero_RequiresExactAndUnique()
        {
            Assert.True(SearchRanking.QualifiesAsHero(SearchMatchTier.Exact, 1));
            Assert.False(SearchRanking.QualifiesAsHero(SearchMatchTier.Exact, 2));   // ambiguous
            Assert.False(SearchRanking.QualifiesAsHero(SearchMatchTier.Prefix, 1));  // not confident enough
        }

        [Fact]
        public void CompareItems_TierThenLabelThenIdentity()
        {
            Assert.True(SearchRanking.CompareItems(
                SearchMatchTier.Exact, "Zebra", "z", SearchMatchTier.Prefix, "Apple", "a") < 0);

            Assert.True(SearchRanking.CompareItems(
                SearchMatchTier.Prefix, "Apple", "z", SearchMatchTier.Prefix, "Zebra", "a") < 0);

            // Identical tier and label - identity is the total-order backstop so equal-comparing
            // rows can't swap between rebuilds (the reconcile rule in CLAUDE.md).
            Assert.True(SearchRanking.CompareItems(
                SearchMatchTier.Prefix, "Same", "a", SearchMatchTier.Prefix, "Same", "b") < 0);
        }
    }
}
