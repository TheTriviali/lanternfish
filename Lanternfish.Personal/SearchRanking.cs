using System;
using System.Collections.Generic;

namespace Lanternfish.Personal
{
    /// <summary>
    /// How well one candidate string matched the query. Ordered best-to-worst, and the ordinal
    /// values ARE the comparison - <see cref="SearchRanking"/> takes the numeric minimum.
    /// </summary>
    public enum SearchMatchTier
    {
        Exact = 0,
        Prefix = 1,
        WordPrefix = 2,
        Substring = 3,
        None = 4,
    }

    /// <summary>
    /// The four kinds of thing a search can return. The declaration order is deliberately
    /// Noah's fallback order (2026-08-08): "Songs first, then Artists, then Albums as I feel
    /// those are ordered most to least common." <see cref="SearchRanking.CompareSections"/>
    /// uses it as the final tiebreak, so reordering this enum reorders the UI.
    /// </summary>
    public enum SearchSectionKind
    {
        Songs = 0,
        Artists = 1,
        Albums = 2,
        Playlists = 3,
    }

    /// <summary>
    /// Phase E1 - the pure ranking rules behind the multi-entity search surface
    /// (design/ui-plan-search-e1.md §3).
    ///
    /// Lives in the PORTABLE assembly, not in the UWP project, for the same reason
    /// PersonalLibraryEdits does: the UWP project has no test host, and this is exactly the
    /// kind of logic whose edge cases (an exact match that is also a substring of something
    /// else; two sections tying at the same tier) are worth pinning with tests rather than
    /// eyeballing. No XAML types, no Track/Album types - just strings and tiers.
    ///
    /// ⚠ Ordering is by MATCH QUALITY first and result COUNT only as a tiebreak, and that is
    /// the requirement, not an implementation detail. Noah's case: 40 substring hits on
    /// "Tool" as an artist must not outrank one exact match. Count-first ranking produces
    /// exactly the wrong answer there, and it is the obvious implementation, so this comment
    /// exists to stop it being "simplified" back.
    /// </summary>
    public static class SearchRanking
    {
        /// <summary>
        /// Best tier at which <paramref name="candidate"/> matches <paramref name="query"/>.
        ///
        /// Case-insensitive throughout, and deliberately ORDINAL rather than culture-aware:
        /// this mirrors the collation the album/artist lists already sort by
        /// (OrdinalIgnoreCase - see the jump-bar note in CLAUDE.md), so a result that ranks
        /// as an exact match here cannot disagree with where the same string sorts in a list.
        /// </summary>
        public static SearchMatchTier Match(string? candidate, string query)
        {
            if (candidate is not { Length: > 0 } || query is not { Length: > 0 }) return SearchMatchTier.None;

            if (string.Equals(candidate, query, StringComparison.OrdinalIgnoreCase)) return SearchMatchTier.Exact;
            if (candidate.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return SearchMatchTier.Prefix;

            int at = candidate.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return SearchMatchTier.None;

            // WordPrefix means the match starts a word inside the candidate - "Tool" in
            // "Sharpest Tool". Anything else is a bare Substring ("ool" in "Tool"), which is
            // real but weak. The distinction matters because it is what keeps a mid-word
            // coincidence from outranking a genuine word hit.
            return IsWordBoundary(candidate, at) ? SearchMatchTier.WordPrefix : SearchMatchTier.Substring;
        }

        private static bool IsWordBoundary(string candidate, int index)
        {
            if (index == 0) return true;
            char before = candidate[index - 1];
            // Not char.IsPunctuation alone: "(Remastered)" and "Artist - Title" both need the
            // bracket/dash to count as a boundary, and those are separator/punctuation
            // categories respectively.
            return char.IsWhiteSpace(before) || char.IsPunctuation(before) || char.IsSeparator(before);
        }

        // Album search calls this for every catalog row. Avoid a params array per album.
        public static SearchMatchTier BestMatch(string query, string? first, string? second)
        {
            var best = Match(first, query);
            if (best == SearchMatchTier.Exact) return best;
            var other = Match(second, query);
            return other < best ? other : best;
        }

        /// <summary>
        /// Best (lowest) tier across several candidate strings - a track matches on its title,
        /// artist or album, and the strongest of those is what the row is worth.
        /// </summary>
        public static SearchMatchTier BestMatch(string query, params string?[] candidates)
        {
            var best = SearchMatchTier.None;
            foreach (var c in candidates)
            {
                var tier = Match(c, query);
                if (tier < best) best = tier;
                if (best == SearchMatchTier.Exact) break; // cannot improve
            }
            return best;
        }

        /// <summary>
        /// Section ordering comparer: best tier ascending (Exact first), then result count
        /// DESCENDING, then the fallback order in <see cref="SearchSectionKind"/>.
        ///
        /// Returns &lt;0 when <paramref name="a"/> sorts before <paramref name="b"/>. Total
        /// order in every case - the kind tiebreak is unique per section, so two sections can
        /// never compare equal and the sort cannot be unstable between renders.
        /// </summary>
        public static int CompareSections(
            SearchSectionKind aKind, SearchMatchTier aTier, int aCount,
            SearchSectionKind bKind, SearchMatchTier bTier, int bCount)
        {
            // An empty section always sorts last regardless of tier - a section with no
            // results has no "best match" to rank on, and None/0 would otherwise tie with
            // other empty sections in an order that reads as arbitrary.
            bool aEmpty = aCount == 0, bEmpty = bCount == 0;
            if (aEmpty != bEmpty) return aEmpty ? 1 : -1;

            if (aTier != bTier) return aTier < bTier ? -1 : 1;
            if (aCount != bCount) return aCount > bCount ? -1 : 1;
            return aKind.CompareTo(bKind);
        }

        /// <summary>
        /// Whether a single item earns the hero "top result" slot (§3): the best match must be
        /// <see cref="SearchMatchTier.Exact"/> AND unique - exactly one item at that tier
        /// across every section.
        ///
        /// Deliberately conservative. A hero that is merely the best of a weak field teaches
        /// the user to distrust the top of the page, which costs more than the slot is worth.
        /// </summary>
        public static bool QualifiesAsHero(SearchMatchTier bestTier, int itemsAtBestTier)
            => bestTier == SearchMatchTier.Exact && itemsAtBestTier == 1;

        /// <summary>
        /// Orders the items WITHIN one section: tier first, then a stable alphabetical
        /// tiebreak so two equally-good matches can't swap places between renders.
        /// <paramref name="identity"/> is the final total-order key (an id), mirroring the
        /// tiebreak rule every reconciled collection in the app already follows.
        /// </summary>
        public static int CompareItems(
            SearchMatchTier aTier, string aLabel, string aIdentity,
            SearchMatchTier bTier, string bLabel, string bIdentity)
        {
            if (aTier != bTier) return aTier < bTier ? -1 : 1;
            int byLabel = string.Compare(aLabel, bLabel, StringComparison.OrdinalIgnoreCase);
            if (byLabel != 0) return byLabel;
            return string.Compare(aIdentity, bIdentity, StringComparison.Ordinal);
        }
    }
}
