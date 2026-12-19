using Orbit.Ai.Text;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// P4: word-family matching for the educational rule "a learner action responds to its teacher action" (PreparationQuality only; the
/// grounding checks keep the engine's stricter stemmer). The engine's light stemmer removes inflection only, so "converting" and "conversion",
/// or «يحوّل» and «تحويل», were different words and a responsive learner action was refused (recorded Groq answers).
///
/// Deliberately narrow, no keyword lists of "allowed" actions and no similarity fallback:
///   - English: one derivational suffix is removed (-ation, -ition, -sion, -tion, -ment, -ness, -ity, -ance, -ence, -al, -er, -or, -ive) when at
///     least 5 letters remain; two words match when one's root begins the other with at most 3 letters left ("convert" / "conver|sion",
///     "calculate" / "calcul|ation", "measure" / "measure|ment"). "conversion" and "conversation" do not match (two derived forms need identical roots).
///   - Arabic: imperfect-verb prefixes (ي ت ن أ) and the common patterns تفعيل، فعال، فعيل، فاعل، مفاعلة، مفعول are reduced to a THREE-letter root,
///     and only identical three-letter roots match («يحول» / «تحويل», «يناقش» / «مناقشة», «يقيس» / «قياس»). Anything that does not reduce to exactly
///     three letters only matches itself.
/// </summary>
public static class ActionTermMatching
{
    private static readonly string[] EnglishDerivational = ["ation", "ition", "sion", "tion", "ment", "ness", "ity", "ance", "ence", "al", "er", "or", "ive"];

    /// <summary>Whether two content terms (already normalized and stemmed by the engine) are forms of the same word.</summary>
    public static bool SameWord(string a, string b)
    {
        if (a == b) return true;
        if (IsArabic(a) && IsArabic(b))
            return ArabicRoot(a) is { Length: 3 } root && root == ArabicRoot(b);
        if (IsArabic(a) || IsArabic(b)) return false;
        var (ra, rb) = (EnglishRoot(a), EnglishRoot(b));
        if (ra != a && rb != b) return ra == rb && ra.Length >= 5;   // two derived forms: identical roots only (conversion / conversation differ)
        return (rb != b && Begins(rb, a)) || (ra != a && Begins(ra, b));   // a derived form against its base word
    }

    private static bool Begins(string root, string word) =>
        root.Length >= 5 && word.StartsWith(root, StringComparison.Ordinal) && word.Length - root.Length <= 3;

    private static string EnglishRoot(string stem)
    {
        foreach (var suffix in EnglishDerivational)
            if (stem.EndsWith(suffix, StringComparison.Ordinal) && stem.Length - suffix.Length >= 5) return stem[..^suffix.Length];
        return stem;
    }

    private static bool IsArabic(string s) => s.Length > 0 && s.All(ch => ch is >= '\u0600' and <= '\u06FF');

    /// <summary>A three-letter root for common verb / verbal-noun patterns, or the word unchanged when no pattern applies.</summary>
    public static string ArabicRoot(string stem)
    {
        var t = ArabicText.Normalize(stem);
        if (t.Length == 3) return t;
        // Imperfect verb prefix (يحول، تقيس، نناقش، اقيس) - only when a root of at least 3 letters remains.
        if (t.Length >= 4 && t[0] is 'ي' or 'ت' or 'ن' or 'ا') t = t[1..];
        // تفعيل (تحويل) after the ت was removed above: فعيل -> فعل
        if (t.Length == 4 && t[2] == 'ي') return $"{t[0]}{t[1]}{t[3]}";
        // مفاعلة / مفاعل (مناقشة -> مناقش): drop the م, then فاعل
        if (t.Length == 5 && t[0] == 'م' && t[2] == 'ا') return $"{t[1]}{t[3]}{t[4]}";
        // مفعول (مقياس is not this pattern; محسوب -> حسب)
        if (t.Length == 5 && t[0] == 'م' && t[3] == 'و') return $"{t[1]}{t[2]}{t[4]}";
        // فاعل (ناقش، حاسب) and فعال (قياس، حساب)
        if (t.Length == 4 && t[1] == 'ا') return $"{t[0]}{t[2]}{t[3]}";
        if (t.Length == 4 && t[2] == 'ا') return $"{t[0]}{t[1]}{t[3]}";
        return t;
    }
}
