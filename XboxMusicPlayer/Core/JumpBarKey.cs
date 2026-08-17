using System.Globalization;

namespace Lanternfish.Core
{
    /// <summary>
    /// Phase C (design/ui-plan-artists-songs-jumpbar.html §03) - the jump bar's per-item
    /// bucket key. Noah's explicit ask on the design gate: don't hard-code Latin-script
    /// assumptions. This does the minimum that actually holds for any script rather than
    /// inventing per-script rules: it takes the first TEXT ELEMENT (grapheme cluster, via
    /// StringInfo - a surrogate pair or a base character plus its combining marks counts as
    /// ONE element, not one raw UTF-16 char) and upper-invariants it if it's a single
    /// Latin/Cyrillic/etc. letter. A script with no case distinction (CJK, for example)
    /// passes through unchanged - there's nothing to uppercase.
    ///
    /// Ordinal, not culture-aware (design doc's "Open question - collation": proposes
    /// OrdinalIgnoreCase everywhere the jump bar's ordering has to match the displayed
    /// sort's ordering, since a rail's whole promise is "jump to S lands near S" - a locale
    /// aware sort and an ordinal sort can disagree on where accented letters land, and this
    /// class doesn't get to pick which one the displayed list actually used, so callers must
    /// keep the two in sync themselves).
    /// </summary>
    public static class JumpBarKey
    {
        public const string Overflow = "#";

        public static string FirstLetter(string? value)
        {
            if (string.IsNullOrEmpty(value)) return Overflow;

            var enumerator = StringInfo.GetTextElementEnumerator(value);
            if (!enumerator.MoveNext()) return Overflow;

            string element = (string)enumerator.Current;
            if (element.Length == 0) return Overflow;

            // Single UTF-16 code unit and a letter (covers ASCII + most single-letter
            // scripts including CJK, which has no case) - uppercase it for a stable bucket.
            // Anything else (digits, punctuation, a combining/surrogate cluster this simple
            // check doesn't special-case) buckets to Overflow rather than guessing.
            if (element.Length == 1 && char.IsLetter(element[0]))
            {
                return element.ToUpperInvariant();
            }

            // Multi-code-unit grapheme (surrogate pair, or a base char + combining marks) -
            // still a real single "letter" from the user's perspective. Uppercase the whole
            // cluster; scripts without case pass through unchanged.
            if (CharUnicodeInfo.GetUnicodeCategory(value, enumerator.ElementIndex) is
                UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or
                UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or
                UnicodeCategory.OtherLetter)
            {
                return element.ToUpperInvariant();
            }

            return Overflow;
        }
    }
}
