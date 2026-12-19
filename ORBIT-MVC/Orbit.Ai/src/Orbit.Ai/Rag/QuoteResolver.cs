using System.Text;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// P1: deterministic citation resolution for evidence quotations. The model's passage number is only a hint: ORBIT finds the quotation itself
/// in the authorized passages it retrieved and assigns the canonical passage number.
///
/// Comparison key: <see cref="ArabicText.Normalize"/> (letter variants, diacritics), lower case, Arabic-Indic digits as ASCII, and ONLY letters and
/// digits - spaces, punctuation and quotation marks are dropped, so "تسار ع" (a word split by PDF extraction) matches "تسارع".
/// A quotation matches a passage when its key is found there in order as at most <see cref="MaxPieces"/> contiguous pieces of at least
/// <see cref="MinPieceChars"/> characters each, every skipped stretch of passage at most <see cref="MaxGapChars"/> characters (a left-out
/// parenthetical such as "(2 cm)", or extraction noise such as a neighbouring column's words inside the sentence), and the left-out passage text
/// contains no meaning-changing word (negation, absolute, condition: dropping "ليست" or "without" would reverse the fact). Reworded, shortened
/// inside a phrase, or translated facts do not match.
///
/// Outcomes, never guessed:
///   - Resolved: found in exactly one in-lesson passage, or in the passage the model cited (kept when it is a true source);
///   - Ambiguous: found in several in-lesson passages, none of them the cited one;
///   - OutsideLesson: found only outside the selected lesson's pages;
///   - Unmatched: not found, or shorter than <see cref="MinQuoteChars"/>.
/// A quotation is never proof of anything else: formulas and quantities lose their operators in the key, so the verifier still checks every
/// symbol, wording and conflict against the resolved passage, and every claim of the plan on its own.
/// </summary>
public static class QuoteResolver
{
    public const int MinQuoteChars = 20, MinPieceChars = 8, MaxPieces = 4, MaxGapChars = 30;

    public enum Kind { Resolved, Ambiguous, OutsideLesson, Unmatched, Unreadable }

    /// <summary>P3: a match counts only when at most this share of its characters lies in unreadable extracted text (see TextReadability).</summary>
    public const double MaxUnreadableShare = 0.3;

    public sealed record Resolution(Kind Kind, int Passage);

    // Meaning-changing words (normalized), the same classes the conflict check uses: a left-out gap must not contain any of them.
    private static readonly HashSet<string> MeaningWords = new(
        new[] { "not", "no", "none", "cannot", "never", "always", "only", "without", "except", "unless",
                "لا", "ليس", "ليست", "لن", "لم", "غير", "دايما", "ابدا", "فقط", "دون", "بدون", "الا", "عدا" }
            .Select(w => ArabicText.Normalize(w).ToLowerInvariant()), StringComparer.Ordinal);

    public static Resolution Resolve(string fact, IReadOnlyList<RetrievedChunk> passages, Func<int, bool> inLesson, IReadOnlyCollection<int> cited)
    {
        var (quote, _) = Key(fact);
        if (quote.Length < MinQuoteChars) return new(Kind.Unmatched, 0);
        var matched = Enumerable.Range(1, passages.Count).Select(n => (n, share: MatchedUnreadableShare(quote, passages[n - 1].Chunk.Text))).Where(x => x.share >= 0).ToList();
        if (matched.Count == 0) return new(Kind.Unmatched, 0);
        // P3: a quotation of scrambled table/column text is not evidence, even when the characters match (refused, never resolved).
        var found = matched.Where(x => x.share <= MaxUnreadableShare).Select(x => x.n).ToList();
        if (found.Count == 0) return new(Kind.Unreadable, matched[0].n);
        var lesson = found.Where(n => inLesson(n)).ToList();
        if (lesson.Count == 0) return new(Kind.OutsideLesson, found[0]);
        var citedTrue = lesson.Where(cited.Contains).ToList();
        if (citedTrue.Count > 0) return new(Kind.Resolved, citedTrue[0]);
        return lesson.Count == 1 ? new(Kind.Resolved, lesson[0]) : new(Kind.Ambiguous, 0);
    }

    /// <summary>Whether the quotation key is in the passage as ordered pieces with safe gaps (see the class summary).</summary>
    public static bool Matches(string quote, string passageText) => MatchedUnreadableShare(quote, passageText) >= 0;

    /// <summary>-1 when the quotation does not match; otherwise the share of the matched passage characters that are in unreadable spans.</summary>
    public static double MatchedUnreadableShare(string quote, string passageText)
    {
        var (key, origin) = Key(passageText);
        var pieces = Pieces(quote, key, origin, passageText);
        if (pieces is null) return -1;
        var mask = Orbit.Ai.Text.TextReadability.UnreadableMask(passageText);
        var total = pieces.Sum(p => p.Length);
        var bad = pieces.Sum(p => Enumerable.Range(p.Start, p.Length).Count(k => mask[origin[k]]));
        return total == 0 ? 0 : bad / (double)total;
    }

    /// <summary>The matched key ranges, or null when the quotation does not match (rules in the class summary).</summary>
    private static List<(int Start, int Length)>? Pieces(string quote, string key, int[] origin, string passageText)
    {
        var exact = key.IndexOf(quote, StringComparison.Ordinal);
        if (exact >= 0) return [(exact, quote.Length)];
        var pieces = new List<(int Start, int Length)>();
        // Greedy: the longest piece at each step, searched after the previous piece; every gap is checked in the original text.
        var position = 0;
        var cursor = 0;
        for (var piece = 0; piece < MaxPieces && position < quote.Length; piece++)
        {
            var bestLength = 0;
            var bestAt = -1;
            for (var length = quote.Length - position; length >= MinPieceChars; length--)
            {
                var at = key.IndexOf(quote.Substring(position, length), cursor, StringComparison.Ordinal);
                // After the first piece, the next one must follow closely: a skipped stretch longer than MaxGapChars would stitch distant text.
                if (piece > 0 && at - cursor > MaxGapChars) at = -1;
                if (at >= 0) { bestLength = length; bestAt = at; break; }
            }
            if (bestAt < 0) return null;
            if (piece > 0 && !SafeGap(passageText, origin[cursor - 1] + 1, origin[bestAt])) return null;
            pieces.Add((bestAt, bestLength));
            position += bestLength;
            cursor = bestAt + bestLength;
        }
        return position == quote.Length ? pieces : null;
    }

    private static bool SafeGap(string text, int from, int to) =>
        to <= from || !System.Text.RegularExpressions.Regex.Matches(ArabicText.Normalize(text[from..to]).ToLowerInvariant(), @"[\p{L}\p{N}]+")
            .Any(word => MeaningWords.Contains(word.Value) || (word.Value.StartsWith('و') && MeaningWords.Contains(word.Value[1..])));

    /// <summary>
    /// The source sentence that contains a CONTIGUOUS, unique, exact quotation (same letters and digits, punctuation and spacing aside),
    /// with the sentence text before and after the quotation. Null when the quotation is shorter than <see cref="MinQuoteChars"/>, is not
    /// in the passage as one stretch (an elided quotation keeps the sliding-window comparison), or occurs more than once.
    /// Sentences end at . ! ? ؟ followed by a space or the end, and at line breaks (so a decimal "2.5" never ends one).
    /// </summary>
    public static (string Sentence, string Before, string After)? QuotedSentence(string quote, string passageText)
    {
        var q = Key(quote).Key;
        if (q.Length < MinQuoteChars) return null;
        var (key, origin) = Key(passageText);
        var at = key.IndexOf(q, StringComparison.Ordinal);
        if (at < 0 || key.IndexOf(q, at + 1, StringComparison.Ordinal) >= 0) return null;
        var start = origin[at];
        var end = origin[at + q.Length - 1] + 1;
        var from = start;
        while (from > 0 && !SentenceEnd(passageText, from - 1)) from--;
        var to = end;
        while (to < passageText.Length && !SentenceEnd(passageText, to)) to++;
        return (passageText[from..to], passageText[from..start], passageText[end..to]);
    }

    private static bool SentenceEnd(string text, int i) =>
        text[i] == '\n' || (text[i] is '.' or '!' or '?' or '؟' && (i + 1 >= text.Length || char.IsWhiteSpace(text[i + 1])));

    /// <summary>The comparison key (normalized letters and digits only) and, for each key character, its index in the original text.</summary>
    public static (string Key, int[] Origin) Key(string text)
    {
        var sb = new StringBuilder(text.Length);
        var origin = new List<int>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            // Normalize one character at a time so every key character points back to the original text.
            var normalized = ArabicText.Normalize(text[i].ToString());
            foreach (var ch in normalized)
            {
                if (char.IsDigit(ch)) { sb.Append((char)('0' + (int)char.GetNumericValue(ch))); origin.Add(i); }
                else if (char.IsLetter(ch)) { sb.Append(char.ToLowerInvariant(ch)); origin.Add(i); }
            }
        }
        return (sb.ToString(), origin.ToArray());
    }
}
