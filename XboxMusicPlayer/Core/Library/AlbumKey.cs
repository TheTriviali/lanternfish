using System;
using System.Globalization;
using System.Text;

namespace Lanternfish.Core.Library
{
    /// <summary>
    /// PHILOSOPHY.md §4.1-4.2: normalization and key-building so AlbumMerger can recognize
    /// the same real-world album/track across differently-tagged sources - "Beatles" vs
    /// "The Beatles", "Abbey Road (Remastered 2019)" vs "Abbey Road".
    ///
    /// ⚠ ORDER MATTERS in NormalizeCore, and getting it wrong produces results that still
    /// LOOK plausible rather than obviously broken - each step below exists to prevent one
    /// specific, named false-positive or false-negative from PHILOSOPHY.md §4.2. Read that
    /// section before reordering anything here:
    ///   1. Unicode-normalize + strip combining marks (café == cafe)
    ///   2. lowercase
    ///   3. strip a LEADING English article only (the/a/an) - NOT die/les/los, too many real
    ///      band names start with those
    ///   4. strip TRAILING edition noise from a parenthetical, by ALLOWLIST only - blanket-
    ///      stripping would merge "Sailing (Reprise)" into "Sailing" and destroy "Untitled
    ///      (Rise)"
    ///   5. strip featured-artist credits - TRACK TITLES ONLY, and only when the credit is
    ///      INSIDE a paren/bracket (a title that genuinely starts with the word "Featuring"
    ///      must not be touched)
    ///   6. collapse all non-alphanumerics to single spaces, trim
    ///
    /// The '|' separator in the combined keys is deliberate and must never be a space:
    /// normalization collapses everything else to spaces, so a space-joined key would let
    /// content cross field boundaries - artist "the" + album "beatles abbey road" would
    /// collide with artist "the beatles" + album "abbey road". '|' survives only because
    /// it's inserted AFTER normalization, never as part of any source string.
    ///
    /// No System.Text.RegularExpressions - hand-rolled scanning instead. Not because Regex
    /// is known to be unsafe under .NET Native (it isn't on CLAUDE.md's .NET Native traps list), but
    /// because there's no reason for this file to be the first place in this app that finds
    /// out, given how much this specific file is already asked to get right on the first try.
    /// </summary>
    public static class AlbumKey
    {
        private const char Separator = '|';

        private static readonly string[] LeadingArticles = { "the ", "an ", "a " };

        /// <summary>Same pipeline as album/artist text, per §4.1's <c>norm()</c> - used for artist names and album titles alike.</summary>
        public static string NormalizeArtist(string? value) => NormalizeCore(value, isTrackTitle: false);

        /// <summary>See NormalizeArtist - identical pipeline, kept as a separate name for call-site clarity.</summary>
        public static string NormalizeAlbumTitle(string? value) => NormalizeCore(value, isTrackTitle: false);

        /// <summary>Same pipeline PLUS step 5 (featured-artist stripping), which applies to track titles only.</summary>
        public static string NormalizeTrackTitle(string? value) => NormalizeCore(value, isTrackTitle: true);

        /// <summary>§4.1's <c>albumKey</c>: the grouping key AlbumMerger matches candidates on.</summary>
        public static string ForAlbum(string? artist, string? albumTitle)
            => NormalizeArtist(artist) + Separator + NormalizeAlbumTitle(albumTitle);

        /// <summary>§4.1's <c>artistKey</c> alone, exposed for callers that only need artist-level grouping.</summary>
        public static string ForArtist(string? artist) => NormalizeArtist(artist);

        private static string NormalizeCore(string? value, bool isTrackTitle)
        {
            // `is null or { Length: 0 }` rather than string.IsNullOrEmpty: the UWP BCL's
            // IsNullOrEmpty lacks [NotNullWhen(false)], so flow analysis wouldn't narrow
            // `value` to non-null below (same fix as SubsonicSource.BuildCoverArtUri).
            if (value is null or { Length: 0 }) return string.Empty;

            string s = StripDiacritics(value).ToLowerInvariant();  // steps 1-2
            s = StripLeadingArticle(s);                             // step 3
            s = StripTrailingEditionNoise(s);                       // step 4
            if (isTrackTitle) s = StripFeaturedCredit(s);           // step 5 - track titles only
            return CollapseAndTrim(s);                              // step 6
        }

        // --- step 1: Unicode FormKD normalize, strip combining marks ---

        private static string StripDiacritics(string value)
        {
            var decomposed = value.Normalize(NormalizationForm.FormKD);
            var sb = new StringBuilder(decomposed.Length);
            foreach (char c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        // --- step 3: leading article ---

        private static string StripLeadingArticle(string s)
        {
            foreach (var article in LeadingArticles)
            {
                if (s.StartsWith(article, StringComparison.Ordinal)) return s.Substring(article.Length);
            }
            return s;
        }

        // --- step 4: trailing edition noise, allowlist only ---

        private static string StripTrailingEditionNoise(string s)
        {
            // Loops so "Album (Deluxe) (Explicit)" loses both groups, not just the last one.
            // Each iteration re-checks the (new) trailing group under the SAME allowlist, so
            // this can never run away and strip content the allowlist doesn't cover.
            while (TryExtractTrailingGroup(s, out var prefix, out var inner) && MatchesEditionNoise(inner))
            {
                s = prefix;
            }
            return s;
        }

        /// <summary>
        /// Finds a trailing "(...)" or "[...]" group - the LAST non-whitespace content in
        /// the string must be its closing bracket. Scans backward for the matching opener,
        /// tracking depth so a group containing the OTHER bracket type nested inside (e.g.
        /// "(Live [Take 2])") still resolves correctly, since only the outer bracket's own
        /// character pair affects depth. An unbalanced string (no matching opener) leaves
        /// the input untouched rather than guessing.
        /// </summary>
        private static bool TryExtractTrailingGroup(string s, out string prefix, out string inner)
        {
            prefix = s;
            inner = string.Empty;

            int end = s.Length - 1;
            while (end >= 0 && char.IsWhiteSpace(s[end])) end--;
            if (end < 0) return false;

            char close = s[end];
            char open = close switch { ')' => '(', ']' => '[', _ => '\0' };
            if (open == '\0') return false;

            int depth = 1;
            int start = end - 1;
            while (start >= 0 && depth > 0)
            {
                if (s[start] == close) depth++;
                else if (s[start] == open) depth--;
                if (depth == 0) break;
                start--;
            }
            if (start < 0 || depth != 0) return false; // unbalanced - leave it alone

            inner = s.Substring(start + 1, end - start - 1).Trim();
            prefix = s.Substring(0, start).TrimEnd();
            return true;
        }

        // Allowlist per PHILOSOPHY.md §4.2 step 4, verbatim: remaster*, * remaster*, deluxe*,
        // expanded*, *anniversary*, bonus track*, * edition, explicit, clean, mono, stereo.
        // Kept as one small method, deliberately NOT data-driven from a config file - this
        // is exactly the list that's supposed to be edited by hand when a new edition-tag
        // convention shows up, and a single method is the easiest place to find and change it.
        private static bool MatchesEditionNoise(string inner)
        {
            if (inner.Length == 0) return false;
            if (inner.StartsWith("remaster", StringComparison.Ordinal)) return true;
            if (inner.Contains(" remaster")) return true;
            if (inner.StartsWith("deluxe", StringComparison.Ordinal)) return true;
            if (inner.StartsWith("expanded", StringComparison.Ordinal)) return true;
            if (inner.Contains("anniversary")) return true;
            if (inner.StartsWith("bonus track", StringComparison.Ordinal)) return true;
            // "* edition" requires a non-empty qualifier before it ("deluxe edition"), not a
            // bare "(edition)" - the leading "*" in the spec is not optional.
            if (inner.EndsWith(" edition", StringComparison.Ordinal) && inner.Length > " edition".Length) return true;
            if (inner == "explicit" || inner == "clean" || inner == "mono" || inner == "stereo") return true;
            return false;
        }

        // --- step 5: featured-artist credits, track titles only, only inside brackets ---

        private static string StripFeaturedCredit(string s)
        {
            var result = new StringBuilder(s.Length);
            int i = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '(' || c == '[')
                {
                    char close = c == '(' ? ')' : ']';
                    int j = s.IndexOf(close, i + 1);
                    if (j > i)
                    {
                        string inner = s.Substring(i + 1, j - i - 1).Trim();
                        if (IsFeaturedCredit(inner))
                        {
                            i = j + 1; // drop the whole group; any resulting double space is cleaned up by step 6
                            continue;
                        }
                    }
                }
                result.Append(c);
                i++;
            }
            return result.ToString();
        }

        // Deliberately NOT bare-word ("featuring" alone would wrongly match a title that
        // starts with that word) - only content that OPENS with one of these inside a
        // bracket counts, per §4.2 step 5.
        private static bool IsFeaturedCredit(string inner)
            => inner.StartsWith("feat.", StringComparison.Ordinal)
            || inner.StartsWith("feat ", StringComparison.Ordinal)
            || inner.StartsWith("ft.", StringComparison.Ordinal)
            || inner.StartsWith("ft ", StringComparison.Ordinal)
            || inner.StartsWith("featuring", StringComparison.Ordinal);

        // --- step 6: collapse non-alphanumerics, trim ---

        private static string CollapseAndTrim(string s)
        {
            var sb = new StringBuilder(s.Length);
            bool lastWasSpace = false;
            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(c);
                    lastWasSpace = false;
                }
                else if (!lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
            }
            return sb.ToString().Trim();
        }
    }
}
