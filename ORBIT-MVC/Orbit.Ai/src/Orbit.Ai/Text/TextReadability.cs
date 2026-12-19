using System.Text.RegularExpressions;

namespace Orbit.Ai.Text;

/// <summary>
/// P3: finds the parts of an extracted textbook passage that are not readable text - table cells and neighbouring columns that the PDF
/// extraction cut into word fragments ("البادئات es) على أن تدل إحدى مضا بادئات الوح بين الشمس ولكن باستخ"). Such text can sit next to clean prose
/// in the same passage, so the decision is made span by span, not for the whole passage.
///
/// A token is a FRAGMENT when it is an Arabic piece of one or two letters that is not a function word (في، من، أن، لا، و…), or a short Latin piece
/// with an unpaired bracket ("es)", "er)"), or a cut definite noun ("الع", "المو"). A token is UNREADABLE when at least <see cref="FragmentsInWindow"/> of the
/// <see cref="Window"/> tokens around it are fragments. Calibrated on the Grade 9 Physics textbook (P3 report): table/column chunks score
/// 0.12-0.17 fragments per Arabic token, prose 0.00-0.04. Deterministic; no dictionary or model.
/// </summary>
public static partial class TextReadability
{
    public const int Window = 12, FragmentsInWindow = 3;

    [GeneratedRegex(@"\S+")] private static partial Regex Token();
    [GeneratedRegex(@"^([A-Za-z]{2,3})[)\]][.,،]?$|^[(\[]([A-Za-z]{2,3})[.,،]?$")] private static partial Regex LatinPiece();
    [GeneratedRegex(@"^[\u0600-\u06FF]+[.,،؛:]?$")] private static partial Regex PureArabic();
    private static readonly HashSet<string> Units = new(["kg", "km", "cm", "mm", "ml", "mol", "cd", "pa", "hz", "kj", "kw"], StringComparer.OrdinalIgnoreCase);
    [GeneratedRegex(@"[^\u0621-\u064A]")] private static partial Regex NotArabicLetter();

    private static readonly HashSet<string> FunctionWords = new(
        "في من عن ان إن او لا لم لن ما هو هي كل قد ثم اذ ذا يا و ف ب ل ك به له هم هن اي الى عل كم مع ام".Split(' ')
            .Select(w => ArabicText.Normalize(w)), StringComparer.Ordinal);

    /// <summary>For every character of <paramref name="text"/>: true when it belongs to an unreadable span.</summary>
    public static bool[] UnreadableMask(string text)
    {
        var tokens = Token().Matches(text).ToList();
        var fragment = tokens.Select(t => IsFragment(t.Value)).ToArray();
        var mask = new bool[text.Length];
        for (var i = 0; i < tokens.Count; i++)
        {
            var from = Math.Max(0, i - Window / 2);
            var to = Math.Min(tokens.Count, from + Window);
            from = Math.Max(0, to - Window);
            var count = 0;
            for (var k = from; k < to; k++) if (fragment[k]) count++;
            if (count < FragmentsInWindow) continue;
            for (var c = tokens[i].Index; c < tokens[i].Index + tokens[i].Length; c++) mask[c] = true;
        }
        return mask;
    }

    /// <summary>The share of a passage's letters that are in unreadable spans (for reports).</summary>
    public static double UnreadableShare(string text)
    {
        var mask = UnreadableMask(text);
        int letters = 0, bad = 0;
        for (var i = 0; i < text.Length; i++)
            if (char.IsLetterOrDigit(text[i])) { letters++; if (mask[i]) bad++; }
        return letters == 0 ? 0 : bad / (double)letters;
    }

    /// <summary>
    /// A cut piece of a word: a Latin piece of 2-3 letters with an unpaired bracket that is not a unit ("es)", "(Pre"); or a token of Arabic
    /// letters only (brackets, digits or slashes attached mean a label such as "(أ)", not a fragment) that has one or two letters and is not a
    /// function word, or is a definite article with at most two letters after it ("الع", "المو").
    /// </summary>
    public static bool IsFragment(string token)
    {
        if (LatinPiece().Match(token) is { Success: true } latin)
            return !Units.Contains(latin.Groups[1].Success ? latin.Groups[1].Value : latin.Groups[2].Value);
        if (!PureArabic().IsMatch(token)) return false;
        var arabic = NotArabicLetter().Replace(ArabicText.Normalize(token), "");
        if (arabic.Length == 0) return false;
        if (arabic.Length <= 2) return !FunctionWords.Contains(arabic);
        return arabic.StartsWith("ال", StringComparison.Ordinal) && arabic.Length <= 4;
    }
}
