using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// Word-level evidence rules for quiz answer keys (fixes F1-F4 of the 2026-12-21 diagnostic). Deterministic and deliberately conservative:
///   - Spelling variants of the same unit name are unified on BOTH sides (كيلو غرام = كيلوجرام = كيلوغرام), so exact matching neither misses
///     a printed option nor accepts a different word.
///   - Question and framing words from a CLOSED list (ما، أي، مما يلي، يعتبر، تعريف، كم عدد، what, which, how many, definition, states that,
///     used to measure, ...) are not required to appear in the book: they ask, they do not claim.
///   - Words match when their stems are equal; a one-letter difference is tolerated only for stems of five or more letters (short stems such
///     as وحد / وحدو or اول are never stretched to each other).
/// </summary>
internal static partial class QuizKeyRules
{
    // ---- Text preparation (applied to statements AND book text alike) -----------------------------------------------------------------

    private static readonly (Regex Pattern, string Replacement)[] Spellings =
    [
        (new Regex(@"كيلو\s+(?:غرام|جرام)|كيلوجرام"), "كيلوغرام"),
        (new Regex(@"(?<=(?<![\p{L}])(?:و|ف)?(?:ب|ل|ك)?(?:ال)?)جرام"), "غرام"),
        (new Regex(@"\bkilogramme(s?)\b", RegexOptions.IgnoreCase), "kilogram$1"),
        (new Regex(@"\bgramme(s?)\b", RegexOptions.IgnoreCase), "gram$1"),
        (new Regex(@"\bmeter(s?)\b", RegexOptions.IgnoreCase), "metre$1"),
    ];

    // Whole phrases first (normalized Arabic: ة -> ه, ى -> ي, أ/إ/آ -> ا), then single words. Matched as whole words only.
    private static readonly string[] FramingPhrases =
    [
        "ينص علي ان", "تنص علي ان", "وحده قياس", "وحده لقياس", "يستخدم لقياس", "تستخدم لقياس", "يستخدم في قياس", "تستخدم في قياس",
        "مما يلي", "كم عدد", "ما هو", "ما هي", "اي من", "وفقا ل", "وفقا", "وفق", "حسب",
        "what is the definition of", "definition of", "is defined as", "defined as", "is called", "are called", "which of the following",
        "the following", "how many", "states that", "used to measure", "used for measuring", "unit for measuring", "unit of measurement for",
        "unit for", "according to", "there are", "there is"
    ];
    private static readonly HashSet<string> FramingWords = new(StringComparer.Ordinal)
    {
        "يعتبر", "تعتبر", "يعد", "تعد", "تعريف", "يعرف", "تعرف", "يسمي", "تسمي", "التاليه", "التالي", "تالي", "يمكن", "تظل", "يظل", "يبقي", "تبقي",
        "العلاقه", "علاقه", "يصف", "تصف", "يوضح", "توضح", "ماذا", "يحدث", "ينص", "تنص", "علي", "الي", "ان", "اي", "باي", "لاي", "فاي",
        "definition", "defined", "called", "considered", "following", "remains", "remain", "relationship", "describes", "describe", "happens"
    };

    public static string Prepare(string text)
    {
        var t = ArabicText.Normalize(text).ToLowerInvariant();
        foreach (var (pattern, replacement) in Spellings) t = pattern.Replace(t, replacement);
        return t;
    }

    /// <summary>A statement without its question/framing words, for the calibrated support score.</summary>
    public static string WithoutFramingText(string text) => WithoutFraming(Prepare(text));

    private static string WithoutFraming(string prepared)
    {
        var t = " " + Regex.Replace(prepared, @"[^\p{L}\p{N}]+", " ") + " ";
        foreach (var phrase in FramingPhrases) t = t.Replace(" " + phrase + " ", " ");
        return string.Join(' ', t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !FramingWords.Contains(w)));
    }

    /// <summary>The words a statement must be supported on: content words, without the closed list of question/framing words, in order.</summary>
    public static List<string> KeyTerms(string text) =>
        ArabicText.Tokenize(WithoutFraming(Prepare(text))).Where(t => t.Length >= 3 || char.IsDigit(t[0])).Where(t => !LessonClaimSupport.IsFramingTerm(t)).ToList();

    /// <summary>
    /// The book's words as stems, with the alternative stem of words that begin with «و» or «ال»: the shared light stemmer strips a leading
    /// «و» as if it were "and", so «وحدات» becomes «حد» while «الوحدات» becomes «وحد». Both stems are offered, so the same word always
    /// matches itself (the statement side is stemmed once, by the shared stemmer).
    /// </summary>
    private static List<string> TextTerms(string text)
    {
        var result = new List<string>();
        foreach (Match m in Regex.Matches(Prepare(text), @"[\p{L}\p{N}]+"))
        {
            var w = m.Value;
            if (w.Length < 2 && !char.IsDigit(w[0])) continue;
            result.Add(ArabicText.Stem(w));
            if (w.StartsWith("ال", StringComparison.Ordinal) && w.Length > 4) result.Add(ArabicText.Stem(w[2..]));
            if (w.StartsWith('و') && w.Length > 3) result.Add(ArabicText.Stem("ال" + w));
            // Several attached prefixes at once («وبالجرام» = و + ب + ال + جرام): the remainder after all of them.
            if (CliticPrefix().Match(w) is { Success: true, Length: > 0 } p && w.Length - p.Length >= 3) result.Add(ArabicText.Stem(w[p.Length..]));
            // Two word forms the shared stemmer keeps apart: the verb prefix «ي» («يتناسب» / «تناسب») and the adverbial «ا» («طرديا» / «طردي»).
            if (w.Length >= 5 && w[0] == 'ي' && ArabicText.ArabicRatio(w) > 0) result.Add(ArabicText.Stem(w[1..]));
            if (w.Length >= 5 && w[^1] == 'ا' && ArabicText.ArabicRatio(w) > 0) result.Add(ArabicText.Stem(w[..^1]));
        }
        return result;
    }

    [GeneratedRegex(@"^(?:و|ف)?(?:ب|ل|ك)?(?:ال)?")] private static partial Regex CliticPrefix();
    [GeneratedRegex(@"\(\s*[A-Za-z][A-Za-z0-9\s'’.\-]*\)\s*:?")] private static partial Regex LatinGloss();

    /// <summary>The text without bracketed Latin glosses and symbols such as «(Basic Units):» or «(kg)».</summary>
    public static string WithoutLatinGlosses(string text) => LatinGloss().Replace(text, " ");

    public static bool Match(string a, string b) =>
        a == b || (Math.Min(a.Length, b.Length) >= 5 && Math.Abs(a.Length - b.Length) <= 1 &&
                   (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)));

    public static bool Covered(string term, string text) => TextTerms(text).Any(t => Match(term, t));

    public static HashSet<string> Numbers(string text) =>
        NumberRx().Matches(ArabicText.Normalize(text)).Select(m => m.Value.Replace(',', '.').Replace('٫', '.')).ToHashSet();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])\d+(?:[.,٫]\d+)?")] private static partial Regex NumberRx();

    // ---- Sentences, window and clauses -----------------------------------------------------------------------------------------

    [GeneratedRegex(@"(?<=[.!?؟؛])\s+|\n+")] private static partial Regex SentenceBreak();
    [GeneratedRegex(@"[،,;؛]")] private static partial Regex ClauseBreak();

    public static List<string> Sentences(string text) =>
        SentenceBreak().Split(text).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    public static IEnumerable<string> Clauses(string sentence) => ClauseBreak().Split(sentence).Select(c => c.Trim()).Where(c => c.Length > 0);

    private static string Compact(string t) => new(ArabicText.Normalize(t).Where(char.IsLetterOrDigit).ToArray());

    /// <summary>The quote's own sentence(s) in the passage plus one sentence before and one after: where a question's context may stand.</summary>
    public static string Window(string passage, string quote)
    {
        var sentences = Sentences(passage);
        var needle = Compact(quote);
        var compact = sentences.Select(Compact).ToList();
        for (var first = 0; first < sentences.Count; first++)
            for (var last = first; last < sentences.Count && last - first < 6; last++)
                if (string.Concat(compact.Skip(first).Take(last - first + 1)).Contains(needle, StringComparison.Ordinal))
                    return string.Join(" ", sentences.Skip(Math.Max(0, first - 1)).Take(last - first + 1 + (first > 0 ? 1 : 0) + (last + 1 < sentences.Count ? 1 : 0)));
        return quote;
    }

    // ---- F1: key statements ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The correct option itself must be printed in the quote: every one of its content words (framing removed) and every number.
    /// </summary>
    public static bool AnswerInQuote(string answer, string quote) => Printed(answer, [], quote);

    /// <summary>
    /// The option's words and numbers are all in <paramref name="text"/>, with <paramref name="alsoTerms"/>. A number written as a word
    /// («سبعة», "seven", «التاسع عشر») is compared by VALUE with the digits and number words of the text, never by spelling, so «عشرة» (10)
    /// is not found in «التاسع عشر» (19).
    /// </summary>
    private static bool Printed(string option, IReadOnlyList<string> alsoTerms, string text)
    {
        var values = NumberWords(option);
        var terms = KeyTerms(option).Where(t => NumberWords(t).Count == 0 && !t.All(char.IsDigit)).ToList();
        var numbers = Numbers(option);
        if (terms.Count == 0 && numbers.Count == 0 && values.Count == 0) return false;
        var textValues = NumberWords(text);
        foreach (var n in Numbers(text)) if (int.TryParse(n, out var v)) textValues.Add(v);
        var textNumbers = Numbers(text);
        // A digit is found as the same digits, or (small whole numbers) as the same value written in words («7» = «سبع»).
        bool NumberFound(string n) => textNumbers.Contains(n) || (int.TryParse(n, out var v) && v <= 20 && textValues.Contains(v));
        return terms.All(t => Covered(t, text)) && numbers.All(NumberFound) && values.IsSubsetOf(textValues) &&
               alsoTerms.All(t => Covered(t, text));
    }

    /// <summary>
    /// A statement (true statement, or the corrected version of a false one) must be restated by the quote:
    ///   - every content word is in the quote, except up to four LEADING context words ("قانون نيوتن الثاني" before "التسارع يتناسب ...")
    ///     that the quote's neighbouring sentences print; nothing may be added after the first supported word (an added or swapped detail);
    ///   - the words found in the quote all stand in ONE clause of it (a list "الكيلوغرام للكتلة، والثانية للزمن" cannot pair kg with time);
    ///   - at least two of its words are in the quote.
    /// The caller also requires the calibrated support rule and the conflict checks (negation, absolute words, dropped conditions).
    /// </summary>
    public static string? StatementProblem(string statement, string quote, string window)
    {
        var terms = KeyTerms(statement);
        var inQuote = terms.Select(t => Covered(t, quote)).ToList();
        var first = inQuote.IndexOf(true);
        if (first < 0 || inQuote.Count(x => x) < 2) return "statement not restated by the quote";
        if (inQuote.Skip(first).Any(x => !x)) return "statement adds or changes a detail the quote does not state";
        if (first > 4 || terms.Take(first).Any(t => !Covered(t, window))) return "statement context not in the quote's neighbouring sentences";
        var quoted = terms.Where((_, i) => inQuote[i]).ToList();
        if (!ClauseBreak().Split(quote).Any(clause => quoted.All(t => Covered(t, clause)))) return "statement joins words from different clauses of the quote";
        return null;
    }

    /// <summary>Both words stand in one clause of the quote that has at most four content words (a tight pairing such as «الكيلو غرام للكتلة»).</summary>
    public static bool TightClause(IReadOnlyList<string> terms, string quote) =>
        Clauses(quote).Any(clause => terms.All(t => Covered(t, clause)) && ArabicText.Tokenize(Prepare(clause)).Count(w => w.Length >= 3) <= 4);

    // ---- F2: is another option (or a false statement) stated by the book? ---------------------------------------------------------------

    /// <summary>
    /// A sentence states "stem + option" when the option's own words and numbers are all in it (exact, after spelling unification) and so are
    /// the stem's words that the book prints (<paramref name="stemTerms"/>: the stem words the quote covers).
    /// </summary>
    public static bool Restates(string option, IReadOnlyList<string> stemTerms, string sentence) => Printed(option, stemTerms, sentence);

    // ---- F3: numerical questions -----------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, Regex[]> Relations = new()
    {
        // Matched against ArabicText.Normalize(passage), which is lower-case: every pattern ignores case.
        ["F = m a"] =
        [
            new(@"(?:∑\s*)?\bf\s*=\s*m\s*[×x·*]?\s*a\b", RegexOptions.IgnoreCase),
            new(@"القوه\s+(?:المحصله\s+)?(?:=|تساوي|يساوي)\s+(?:حاصل\s+ضرب\s+)?الكتله\s*(?:[×x·*]|في|و)\s*التسارع", RegexOptions.IgnoreCase),
            new(@"\bnet force\s+(?:=|equals|is equal to)\s+mass\s+(?:times|×|multiplied by)\s+acceleration", RegexOptions.IgnoreCase),
            new(@"\bforce\s+(?:=|equals|is equal to)\s+mass\s+(?:times|×|multiplied by)\s+acceleration", RegexOptions.IgnoreCase),
        ],
        ["W = F d"] =
        [
            new(@"\bw\s*=\s*f\s*[×x·*]?\s*(?:d|Δ\s*x|s)\b", RegexOptions.IgnoreCase),
            new(@"الشغل\s+(?:=|يساوي)\s+(?:حاصل\s+ضرب\s+)?القوه\s*(?:[×x·*]|في)\s*(?:الازاحه|المسافه)", RegexOptions.IgnoreCase),
            new(@"\bwork\s+(?:=|equals)\s+force\s+(?:times|×)\s+(?:distance|displacement)", RegexOptions.IgnoreCase),
        ],
        ["v = d / t"] =
        [
            new(@"\bv\s*=\s*(?:d|Δ\s*x|s)\s*/\s*(?:t|Δ\s*t)\b", RegexOptions.IgnoreCase),
            new(@"السرعه\s+(?:المتوسطه\s+)?(?:=|تساوي)\s+المسافه\s*(?:/|÷|مقسومه\s+علي)\s*الزمن", RegexOptions.IgnoreCase),
            new(@"\b(?:average\s+)?speed\s+(?:=|equals)\s+distance\s+(?:/|÷|divided by)\s+time", RegexOptions.IgnoreCase),
        ],
        ["P = W / t"] =
        [
            new(@"\bp\s*=\s*w\s*/\s*(?:t|Δ\s*t)\b", RegexOptions.IgnoreCase),
            new(@"القدره\s+(?:=|تساوي)\s+الشغل\s*(?:/|÷|مقسوما?\s+علي)\s*الزمن", RegexOptions.IgnoreCase),
            new(@"\bpower\s+(?:=|equals)\s+work\s+(?:/|÷|divided by)\s+time", RegexOptions.IgnoreCase),
        ],
    };

    /// <summary>Where the book prints the relation (formula or words): the printed text, or null.</summary>
    public static string? RelationPrinted(string relation, string passage)
    {
        if (!Relations.TryGetValue(relation, out var patterns)) return null;
        // The book's own sentence is returned (shown to the student as evidence), not the normalised text the pattern was matched on.
        foreach (var sentence in Sentences(passage))
        {
            var text = ArabicText.Normalize(sentence);
            if (patterns.Any(p => p.IsMatch(text))) return sentence.Length <= 300 ? sentence : sentence[..300].TrimEnd() + "…";
        }
        return null;
    }

    /// <summary>
    /// The condition under which the book's relation applies must be stated in the question: F = m a uses the NET force (القوة المحصلة);
    /// v = d / t is an AVERAGE (or constant) speed. W = F d and P = W / t are used as the book states them.
    /// </summary>
    public static string? MissingCondition(string relation, string prompt)
    {
        var t = ArabicText.Normalize(prompt).ToLowerInvariant();
        return relation switch
        {
            "F = m a" when !Regex.IsMatch(t, @"محصل|\bnet\b|\bresultant\b") => "the question does not say the force is the net force",
            "v = d / t" when !Regex.IsMatch(t, @"متوسط|ثابت|منتظم|\baverage\b|\bconstant\b|\buniform\b") => "the question does not say the speed is average or constant",
            _ => null
        };
    }

    // ---- F4: numbers written as words -------------------------------------------------------------------------------------------------

    private static readonly (string Word, int Value)[] ArabicUnits =
    [
        ("واحد", 1), ("اول", 1), ("اثنان", 2), ("اثنين", 2), ("ثاني", 2), ("ثلاث", 3), ("ثالث", 3), ("اربع", 4), ("رابع", 4), ("خمس", 5), ("خامس", 5),
        ("ست", 6), ("سادس", 6), ("سبع", 7), ("سابع", 7), ("ثماني", 8), ("ثامن", 8), ("تسع", 9), ("تاسع", 9), ("عشر", 10), ("عاشر", 10)
    ];
    private static readonly string[] EnglishUnits = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty"];
    private static readonly string[] EnglishOrdinals = ["zeroth", "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth",
        "eleventh", "twelfth", "thirteenth", "fourteenth", "fifteenth", "sixteenth", "seventeenth", "eighteenth", "nineteenth", "twentieth"];

    /// <summary>Numbers 1-20 written as Arabic or English words (cardinal or ordinal; "التاسع عشر" = 19, "nineteenth" = 19).</summary>
    public static HashSet<int> NumberWords(string text)
    {
        var result = new HashSet<int>();
        var words = Regex.Matches(ArabicText.Normalize(text).ToLowerInvariant(), @"[\p{L}]+").Select(m => m.Value).ToList();
        int? Unit(string w)
        {
            var bare = w.StartsWith("ال") && w.Length > 4 ? w[2..] : w;
            if (bare.EndsWith('ه') && bare.Length > 3) bare = bare[..^1];
            foreach (var (word, value) in ArabicUnits) if (bare == word) return value;
            return null;
        }
        for (var i = 0; i < words.Count; i++)
        {
            var w = words[i];
            var english = Array.IndexOf(EnglishUnits, w);
            if (english < 0) english = Array.IndexOf(EnglishOrdinals, w);
            if (english >= 0) { result.Add(english); continue; }
            if (w is "عشرون" or "عشرين" or "العشرون" or "العشرين") { result.Add(20); continue; }
            if (Unit(w) is { } u)
            {
                // "التاسع عشر" / "تسعة عشر": a unit followed by عشر is a teen.
                if (u < 10 && i + 1 < words.Count && Unit(words[i + 1]) == 10) { result.Add(10 + u); i++; }
                else result.Add(u);
            }
        }
        return result;
    }
}
