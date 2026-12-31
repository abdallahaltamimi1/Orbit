using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Orbit.Ai.Text;

/// <summary>Arabic/English normalisation shared by chunking, lexical search and term-coverage checks.</summary>
public static partial class ArabicText
{
    [GeneratedRegex(@"[ً-ٰٟۖ-ۭـ]")] private static partial Regex Marks();
    [GeneratedRegex(@"[\p{L}\p{Nd}]+")] private static partial Regex Words();
    [GeneratedRegex(@"[؀-ۿ]")] private static partial Regex ArabicLetter();

    public static bool ContainsArabic(string s) => ArabicLetter().IsMatch(s);

    /// <summary>Fraction of letters that are Arabic (0..1). Used for language detection.</summary>
    public static double ArabicRatio(string s)
    {
        int ar = 0, letters = 0;
        foreach (var ch in s) { if (!char.IsLetter(ch)) continue; letters++; if (ch is >= '؀' and <= 'ۿ') ar++; }
        return letters == 0 ? 0 : (double)ar / letters;
    }

    /// <summary>Removes diacritics/tatweel, unifies alef/yeh/teh-marbuta forms, maps Arabic-Indic digits, lower-cases Latin.</summary>
    public static string Normalize(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Normalize(NormalizationForm.FormKC); // folds Arabic presentation forms (FB50-FDFF, FE70-FEFF) to base letters
        s = Marks().Replace(s, "");
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            sb.Append(ch switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                'ؤ' => 'و',
                'ئ' => 'ي',
                >= '٠' and <= '٩' => (char)('0' + (ch - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (ch - '۰')),
                _ => char.ToLowerInvariant(ch)
            });
        }
        return sb.ToString();
    }

    private static readonly string[] ArPrefixes = { "وال", "بال", "كال", "فال", "لل", "ال", "و", "ب", "ل" };
    private static readonly string[] ArSuffixes = { "ات", "ون", "ين", "ان", "ها", "هم", "ه", "ي", "ة" };
    private static readonly string[] EnSuffixes = { "ing", "ed", "es", "s" };

    /// <summary>Light, deterministic stemmer. Deliberately conservative: false merges hurt precision more than they help recall.</summary>
    public static string Stem(string normalizedToken)
    {
        var t = normalizedToken;
        if (t.Length == 0) return t;
        if (ArabicLetter().IsMatch(t))
        {
            foreach (var p in ArPrefixes) if (t.Length - p.Length >= (p.Length == 1 ? 4 : 3) && t.StartsWith(p, StringComparison.Ordinal)) { t = t[p.Length..]; break; }
            foreach (var s in ArSuffixes) if (t.Length - s.Length >= 3 && t.EndsWith(s, StringComparison.Ordinal)) { t = t[..^s.Length]; break; }
            return t;
        }
        foreach (var s in EnSuffixes) if (t.Length - s.Length >= 4 && t.EndsWith(s, StringComparison.Ordinal)) return t[..^s.Length];
        return t;
    }

    /// <summary>Normalised, stemmed tokens with stop-words removed.</summary>
    public static List<string> Tokenize(string s, bool dropStopWords = true)
    {
        var list = new List<string>();
        foreach (Match m in Words().Matches(Normalize(s)))
        {
            var w = m.Value;
            if (w.Length < 2 && !char.IsDigit(w[0])) continue;
            if (dropStopWords && StopWords.Contains(w)) continue;
            list.Add(Stem(w));
        }
        return list;
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        // Arabic (already normalised)
        "في","من","على","الى","عن","ان","او","ثم","هذا","هذه","ذلك","تلك","هو","هي","هم","ما","ماذا","كيف","لماذا","متى","اين","هل","كل","بعض","التي","الذي","الذين","كان","كانت","يكون","تكون","قد","لا","لم","لن","مع","بين","عند","اذا","كما","اي","ايه","هنا","به","بها","له","لها","منه","منها","فيه","فيها","عليه","عليها","اشرح","اذكر","وضح","عرف","ما هو","ماهي","ماهو",
        // English
        "the","a","an","of","in","on","to","is","are","was","were","be","and","or","for","with","as","by","at","what","how","why","when","where","which","who","does","do","did","it","its","this","that","these","those","from","explain","define","describe","tell","me","about","give","can","you","please"
    };

    /// <summary>
    /// Converts text extracted in *visual* order (as many Arabic PDFs store it) into logical reading order:
    /// reverse the whole line, then restore left-to-right runs (Latin words, numbers, formulas).
    /// </summary>
    public static string VisualToLogical(string visualLine)
    {
        if (string.IsNullOrEmpty(visualLine)) return "";
        var chars = visualLine.ToCharArray();
        Array.Reverse(chars);
        var sb = new StringBuilder(chars.Length);
        var run = new StringBuilder();
        void Flush()
        {
            if (run.Length == 0) return;
            var value = run.ToString().TrimEnd();
            var trailing = run.Length - value.Length;
            // An equality sign directly after Arabic text belongs before the LTR formula.
            // Reversing it with the formula would put it at the far right.
            if (value.StartsWith('=') && sb.Length > 0 && ArabicRatio(sb.ToString()) > 0)
            {
                sb.Append("= ");
                value = value[1..].TrimStart();
            }
            var r = value.ToCharArray();
            Array.Reverse(r);
            sb.Append(r);
            sb.Append(' ', trailing);
            run.Clear();
        }
        for (var i = 0; i < chars.Length; i++)
        {
            var ch = chars[i];
            // A colon between two digits is part of a time or a ratio (7:30). Splitting there would swap its two sides (30:7).
            var insideTime = ch == ':' && run.Length > 0 && char.IsAsciiDigit(run[^1]) && i + 1 < chars.Length && char.IsAsciiDigit(chars[i + 1]);
            if (IsLtr(ch) || insideTime) { run.Append(ch); continue; }
            if (ch == ' ' && run.Length > 0)
            {
                var j = i + 1; while (j < chars.Length && chars[j] == ' ') j++;
                if (j < chars.Length && IsLtr(chars[j])) { run.Append(ch); continue; }
            }
            Flush(); sb.Append(ch);
        }
        Flush();
        return sb.ToString();
    }

    private static bool IsLtr(char ch) =>
        (ch < 0x80 && (char.IsLetterOrDigit(ch) || ch is '.' or ',' or '%' or '/' or '=' or '+' or '*' or '^' or '-' or '_' or '(' or ')'))
        || CharUnicodeInfo.GetUnicodeCategory(ch) is UnicodeCategory.MathSymbol or UnicodeCategory.OtherNumber
        || ch is '°' or 'Ω' or 'μ' or 'Δ' or 'π' or 'θ' or 'λ' or 'ρ' or 'α' or 'β' or 'Ɵ';

    private static readonly string[] LogicalMarkers = { " في ", " من ", " على ", " إلى ", " التي ", " الذي ", " هذا ", " عن " };
    private static readonly string[] VisualMarkers = { " يف ", " نم ", " ىلع ", " ىلإ ", " يتلا ", " يذلا ", " اذه ", " نع " };

    /// <summary>True when sampled text contains more reversed than logical function words — i.e. it is stored in visual order.</summary>
    public static bool LooksVisualOrdered(string sample)
    {
        var s = " " + Marks().Replace(sample, "") + " ";
        int logical = LogicalMarkers.Sum(m => Count(s, m)), visual = VisualMarkers.Sum(m => Count(s, m));
        return visual > logical;
    }

    private static int Count(string s, string needle) { int n = 0, i = 0; while ((i = s.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length - 1; } return n; }
}
