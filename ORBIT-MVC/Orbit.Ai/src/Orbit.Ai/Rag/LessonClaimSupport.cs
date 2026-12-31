using System.Text.RegularExpressions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// The strict, language-independent part of checking a teacher document, plus the small text helpers the verifier needs.
/// Numbers, units and formulas are never judged by word similarity: they must be found in the sources (or be verified arithmetic),
/// using <see cref="ClaimSupport"/> - the same checker student answers use. The wording of statements is judged separately by
/// <see cref="SourceSupport"/> and the decision is made by <see cref="LessonVerifier"/>.
/// </summary>
public static partial class LessonClaimSupport
{
    [GeneratedRegex(@"\[S(\d+)\]")] private static partial Regex Marker();
    // A sentence ends at . ! ? ؟ followed by space (not inside 3.5), or at a line break.
    [GeneratedRegex(@"(?<=[.!?؟])\s+|\r?\n+")] private static partial Regex SentenceBreak();
    // A field label written by the model at the start of a line ("Outcomes:", "**ExplanationTeacher:**", "Support:"): structure, not content.
    // Step 4: the Arabic labels the preparation contract itself asks for («دعم:» support step, «توسع:»/«إثراء:» extension step) are structure
    // too. Before, only the Latin "Support:" was removed, so an Arabic support sentence was judged with the extra word «دعم» that no passage
    // contains (an Arabic-only penalty found by replaying the Step 3 real answers).
    [GeneratedRegex(@"^[\s\-*•]*\**(?:[A-Za-z]{3,30}|دعم|توسع|إثراء|اثراء)\**\s*:\s*\**\s*")] private static partial Regex FieldLabel();
    // A number followed by a physical unit. Lesson timings (minutes, دقائق) are deliberately NOT units here: they are teaching logistics.
    [GeneratedRegex(@"(?<![\p{L}\p{N}])\d+(?:[.,٫]\d+)?(?:\s*[×x]\s*10\^?[-−⁻]?\d+)?\s*(?:m/s²|m/s2|m/s\^2|m/s|km/h|kg|g|N|J|kJ|W|kW|Pa|cm|mm|km|m|s|h|°C|K|A|V|Ω|Hz|mL|L|نيوتن|كغ|كيلوغرام|غرام|جرام|م/ث²|م/ث|متر|سم|مم|كم|مل|ثانية|ثوان|ساعة|جول|واط|باسكال|كلفن|أمبير|فولت|هيرتز)(?![\p{L}])")]
    private static partial Regex Quantity();
    // A formula: a short symbolic left side, "=", and a short symbolic right side ("F = m a", "v = d / t", "P = W / Δt", "WF = F d").
    // A right-side symbol is one letter ("m"), Δ with a letter ("Δt"), a letter with a digit ("v0"), or two capitals ("WF"); two small
    // letters ("on", "is") are ordinary words and end the formula.
    [GeneratedRegex(@"(?<![\p{L}\p{N}])[\p{L}Δ][\p{L}\p{N}Δ_]{0,3}\s*=\s*(?:(?:Δ\p{L}|\p{L}\p{N}|\p{Lu}\p{Lu}|\p{L}(?![\p{L}\p{N}])|\d+(?:[.,]\d+)?|[()/×·*^²³⁻+\-−])\s*)+")]
    private static partial Regex Formula();
    // Fail-closed fallback for an "=" the formula pattern could not read ("F = ma shows ..."): the symbol, "=" and the next word.
    // Quotation marks and brackets are not part of a formula (a model quotes "F = ma" with typographic quotes).
    [GeneratedRegex(@"[\p{L}Δ][\p{L}\p{N}Δ_]{0,3}\s*=\s*[^\s.,;:!?؟""“”«»‘’'()\[\]]+")]
    private static partial Regex AnyEquation();
    // A number written with a decimal part, or of two or more digits (after Arabic-Indic digits were converted).
    [GeneratedRegex(@"(?<![\p{L}\p{N}.,])\d+[.,٫]\d+|(?<![\p{L}\p{N}.,])\d{2,}(?![.,٫]?\d)")] private static partial Regex SignificantNumber();
    // A lesson timing right after a number ("5 minutes", "20 دقيقة"): logistics, not a curriculum number.
    // A section ordinal: 1-12 (ASCII or Arabic-Indic) at the very start of the sentence, then ")", "." or ":", a space and a WORD. Not followed
    // by a unit symbol ("10) kg") or another number, so a quantity written after a list number is still a quantity.
    [GeneratedRegex(@"^\s*(?:1[0-2]|[1-9]|١[٠-٢]|[١-٩])\s*[).:]\s+(?=[\p{L}*])(?![A-Za-z]{1,3}(?![A-Za-z]))")] private static partial Regex SectionOrdinal();
    // Applied to ArabicText.Normalize(text) (ة -> ه, ئ -> ي, Arabic-Indic digits -> ASCII, Latin lower-cased, NFKC folds no-break spaces):
    // the minute words are therefore written in their NORMALIZED form. An optional range ("10-15 دقيقة") may stand between number and word.
    [GeneratedRegex(@"^\s*(?:[-–—~]\s*\d{1,3}\s*)?(?:minutes?\b|mins?\b|دقيقه|دقايق|دقيقتان|دقيقتين|د(?!\p{L}))")] private static partial Regex TimingAfter();
    // A clause about motion, rates or measured physical quantities (normalized text, optional و/ب/ال prefixes): a duration there is a
    // scientific value ("travels 900 m in 15 minutes", «يقطع مسافة خلال 15 دقيقة»), never a lesson timing, and must be printed in the sources.
    [GeneratedRegex(@"\b(?:speed|velocity|travel\w*|mov(?:e|es|ed|ing)|covers?|covered|distance|rate|per|accelerat\w*|falls?|fell)\b|(?:^|\s)(?:و|ب|ف|ال|بال|وال|فال)?(?:سرعه|مسافه|يقطع|تقطع|قطع|يتحرك|تتحرك|تحرك|يسقط|تسقط|معدل|لكل|تسارع)(?:\s|$)")]
    private static partial Regex PhysicalContext();
    // Clause boundaries for the timing decision: Arabic and Latin punctuation, brackets, a colon, a line break; a period or comma only when
    // a space or the end follows (so "2.5" and "2,5" stay whole).
    [GeneratedRegex(@"[،؛;:()\[\]\n•]|[.!?؟](?=\s|$)|,(?=\s)")] private static partial Regex ClauseBreak();

    /// <summary>
    /// A lesson timing: a whole number of minutes from 1 to 180, followed by a minute word, in a clause (of normalized text) that states no
    /// measured quantity and no motion or rate. Anything else is a value and must be printed in the sources.
    /// </summary>
    internal static bool IsLessonTiming(string normalizedClause, Match number, bool clauseHasQuantity) =>
        !clauseHasQuantity && !PhysicalContext().IsMatch(" " + normalizedClause + " ") &&
        int.TryParse(number.Value, out var minutes) && minutes is >= 1 and <= 180 &&
        TimingAfter().IsMatch(normalizedClause[(number.Index + number.Length)..]);

    // Definitions, rules and relationships - the statements that need a source even without a marker. Deliberately NARROW: ordinary
    // classroom instructions ("استخدم الوحدات المناسبة", "ما هي أهمية ...؟", "students apply the rules") are not matched.
    // Step 2 (2026-12-19): a sentence is a claim because of WHAT it asserts, never because it names a law or a concept. Naming a law
    // ("explain each law", «يربط الطالب بين قانون نيوتن الثاني وتطبيقه») is a teaching action; stating its content ("the law states that",
    // «ينص القانون على أن»), or reporting an assertion inside an instruction ("students explain that ...", «يوضح المعلم أن ...»), is a claim
    // and is verified. The same rule in both languages.
    [GeneratedRegex(@"\b(?:is|are)\s+(?:defined|called|measured|equal|proportional|the\s+(?:unit|number|ratio|product|sum|rate))\b|\bdefined\s+as\b|\bequals?\b|\bmeans\b|\bproportional\b|\bmeasured\s+in\b|\bunit\s+of\b|\b(?:is|are)\s+(?:always|never)\b" +
        @"|\bstat(?:e|es|ed|ing)\s+that\b|\b(?:explain|show|note|recall|conclude|demonstrate|emphasi[sz]e|highlight|remind|reali[sz]e|learn|understand|observe|discover|prove)(?:s|es|d|ed|ing)?\s+(?:\w+\s+){0,3}?that\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex EnglishScience();
    // Applied to ArabicText.Normalize(text): hamza and teh-marbuta are already unified (بأنه -> بانه, وحدة -> وحده).
    [GeneratedRegex(@"(?:^|\s)(?:يعرف|تعرف|تعريف)\s+ب|(?:^|\s)(?:بانه|بانها)(?:\s|$)|(?:^|\s)(?:يساوي|تساوي|يسمي|تسمي|يتناسب|تتناسب|دايما|ابدا)(?:\s|$)|(?:يقاس|تقاس)(?:\s+\S+){0,2}?\s+ب|وحده\s+قياس|\S\s+(?:هو|هي)\s+\S" +
        @"|(?:^|\s)(?:ي|ت)?نص(?:\s+\S+){0,3}?\s+علي(?:\s|$)" +
        @"|(?:^|\s)(?:يوضح|توضح|يبين|تبين|يستنتج|تستنتج|يذكر|تذكر|يوكد|توكد|يثبت|تثبت|يلاحظ|تلاحظ|نلاحظ|يشرح|تشرح|يدرك|تدرك|يكتشف|تكتشف)(?:\s+\S+){0,3}?\s+(?:ان|بان)(?:\s|$)")]
    private static partial Regex ArabicScience();

    // Words that frame a teaching sentence but carry no curriculum fact ("students will be able to define", "يتوقع من الطالب أن يوضح").
    private static readonly HashSet<string> FramingWords = new(new[]
    {
        "student", "students", "learner", "learners", "teacher", "teachers", "will", "able", "should", "must", "define", "explain", "identify",
        "describe", "understand", "recognize", "recognise", "recall", "state", "apply", "use", "using", "calculate", "compare", "distinguish",
        "discuss", "list", "know", "learn", "concept", "concepts", "idea", "ideas", "basic", "relationship", "relation", "between", "meaning",
        "lesson", "class", "simple", "key", "main", "new", "importance", "important",
        "الطالب", "الطلاب", "الطلبة", "المتعلم", "المتعلمين", "المعلم", "المعلمة", "يكون", "قادرا", "قادر", "يتوقع", "يوضح", "يعرف", "يتعرف",
        "يحدد", "يفسر", "يشرح", "يستنتج", "يقارن", "يطبق", "يحسب", "يميز", "يستخدم", "يذكر", "يصف", "مفهوم", "المفاهيم", "العلاقة", "الدرس",
        "فكرة", "الأساسية", "أهمية"
    }.SelectMany(word => ArabicText.Tokenize(word, dropStopWords: false)), StringComparer.Ordinal);

    /// <summary>A stem that only frames a teaching sentence ("students", "يوضح") and says nothing about the curriculum.</summary>
    public static bool IsFramingTerm(string stem) => FramingWords.Contains(stem);

    /// <summary>
    /// A definition, rule or relationship ("X is defined as ...", "X يساوي Y", "القياس هو عملية ...") - as opposed to a classroom
    /// instruction or a question. Questions ("ما هي أهمية ...؟") are never statements.
    /// </summary>
    public static bool IsScientificStatement(string sentence)
    {
        var plain = StripLabel(Marker().Replace(sentence, " ")).Trim();
        if (plain.Length == 0 || plain.Contains('?') || plain.Contains('؟')) return false;
        // Formulas are verified symbol by symbol (CheckSymbols); what remains around them is judged like any other sentence.
        var words = AnyEquation().Replace(Formula().Replace(plain, " "), " ");
        return EnglishScience().IsMatch(words) || ArabicScience().IsMatch(" " + ArabicText.Normalize(words) + " ");
    }

    [GeneratedRegex(@"^\W*(?:name|state|identify|recall|list|give|write|define)\s+(?:the|a|an)\s+[\p{L}\s'’-]+[.\s]*$", RegexOptions.IgnoreCase)] private static partial Regex NamingAim();
    [GeneratedRegex(@"\b(?:is|are|was|were|equals?|means?|that|as|called)\b", RegexOptions.IgnoreCase)] private static partial Regex Asserts();

    /// <summary>
    /// An aim that names what students should know and says nothing about it: "Name the unit of force." There is nothing to look up in a source, while
    /// "Explain that density is measured in newtons." states something and is checked.
    /// </summary>
    public static bool OnlyNamesAnAim(string objective) => NamingAim().IsMatch(objective) && !Asserts().IsMatch(objective);

    /// <summary>The sentence without a leading field label ("Outcomes:").</summary>
    public static string StripLabel(string sentence) => FieldLabel().Replace(sentence.Trim(), "");

    /// <summary>The citation markers of a text that point at a retrieved source ([S1] = sources[0]).</summary>
    public static List<int> Markers(string text, int sourceCount) =>
        Marker().Matches(text).Select(m => int.Parse(m.Groups[1].Value)).Where(n => n >= 1 && n <= sourceCount).Distinct().ToList();

    /// <summary>The text without citation markers.</summary>
    public static string WithoutMarkers(string text) => Regex.Replace(Marker().Replace(text, ""), @"[ \t]+([.,;:!?،؛؟)])", "$1");

    /// <summary>
    /// The strict checks for one sentence: every FORMULA and every MEASURED QUANTITY (a number with a unit) must be supported by the
    /// passages it cites, or by any retrieved passage when it cites none; and every other SIGNIFICANT NUMBER (a decimal, or two or more
    /// digits that is not a lesson timing) must appear in those passages. Returns a refusal reason, or null.
    /// <paramref name="extraEvidence"/> (verified evidence facts) may also contain the number.
    /// Example: "a 2 kg trolley pulled with 6 N" passes only if a passage has 2 kg and 6 N; "record 12.3456 g" fails unless it is printed.
    /// </summary>
    public static string? CheckSymbols(string sentence, string topic, IReadOnlyList<RetrievedChunk> sources, IReadOnlyList<string>? extraEvidence = null)
    {
        var markers = Markers(sentence, sources.Count);
        var plain = StripLabel(Marker().Replace(sentence, " ").Trim());
        if (plain.Length == 0) return null;
        var evidence = markers.Count > 0 ? markers : Enumerable.Range(1, sources.Count).ToList();
        var cite = string.Concat(evidence.Select(n => $"[S{n}]"));
        // Text extraction can lose an exponent ("V = πr²h" became "V = πrh"), so a wrong formula may be printed in the stored passage.
        if (ImpossibleGeometry(plain)) return "incorrect formula";
        var rest = plain;
        // Arithmetic between quantities ("6 N ÷ 2 kg = 3 m/s²", "72 km/h = 20 m/s") is not a symbolic formula: it is evaluated (P5) and must be
        // right; its "=" and operators are then removed so the formula check does not read "kg = 3" as a formula. Its quantities stay and
        // are still checked below: each must be printed in the sources.
        foreach (var equality in CalculationCheck.NumericEqualities(rest).Reverse())
        {
            if (equality.Problem is { } calculation) return calculation;
            rest = rest[..equality.Index] + " " + string.Join(" ; ", equality.Quantities) + " " + rest[(equality.Index + equality.Length)..];
        }
        foreach (var pattern in new[] { Formula(), AnyEquation() })
            foreach (Match formula in pattern.Matches(rest))
            {
                if (!formula.Value.Any(char.IsLetter)) continue;
                // A formula written in brackets ("related (F = m a).") is read without the bracket that closes the sentence's own parenthesis.
                if (!ClaimSupport.HasSupportedClaims(OneLine(BalancedFormula(formula.Value)) + " " + cite, topic, sources)) return "unsupported formula";
                rest = rest.Replace(formula.Value, " ");
            }
        foreach (Match quantity in Quantity().Matches(rest))
            if (!ClaimSupport.HasSupportedClaims(OneLine(quantity.Value) + " " + cite, topic, sources)) return "unsupported quantity";

        // The ordinal that numbers a section heading ("10) ExplanationLearner") is layout, not a claim; every other number is still checked.
        var body = SectionOrdinal().Replace(rest, "");
        // Allowed: numbers printed in the passages, in the lesson title, in verified evidence, and the passages' own page numbers.
        var pages = evidence.SelectMany(n => Enumerable.Range(sources[n - 1].Chunk.PageStart,
            Math.Max(1, sources[n - 1].Chunk.PageEnd - sources[n - 1].Chunk.PageStart + 1)).Select(p => p.ToString()));
        var allowed = NumbersIn(topic).Concat(evidence.SelectMany(n => NumbersIn(sources[n - 1].Chunk.Text)))
            .Concat((extraEvidence ?? []).SelectMany(NumbersIn)).Concat(pages).ToHashSet();
        // Judged clause by clause: a lesson timing ("15 دقيقة تنفيذ التجربة") is logistics; the same number in a clause about a measured
        // quantity or a motion is a value.
        foreach (var clause in ClauseBreak().Split(body))
        {
            var normalized = ArabicText.Normalize(clause);
            var hasQuantity = Quantity().IsMatch(clause);
            foreach (Match number in SignificantNumber().Matches(normalized))
            {
                if (IsLessonTiming(normalized, number, hasQuantity)) continue;
                if (!allowed.Contains(Canonical(number.Value))) return "invented number";
            }
        }
        return null;
    }

    // V (volume) or A (area) as an optional number, π and a product of lengths: "V = πr²h", "A = 2πrh", "V = 4/3 πr³".
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?<of>[VA])\s*=\s*(?:\d+(?:[./]\d+)?\s*[×·*]?\s*)?π(?:\s*[×·*]?\s*(?<len>[rRhHlLwd])(?<pow>²|³|\^?[23])?)+(?![\p{L}\p{N}²³^/])")]
    private static partial Regex CircleGeometry();

    /// <summary>A volume must multiply three lengths and an area two; anything else is wrong whatever the source text shows.</summary>
    private static bool ImpossibleGeometry(string text) => CircleGeometry().Matches(text).Any(m =>
        m.Groups["len"].Captures.Count + m.Groups["pow"].Captures.Sum(p => p.Value is "²" or "2" or "^2" ? 1 : 2)
            != (m.Groups["of"].Value == "V" ? 3 : 2));

    private static IEnumerable<string> NumbersIn(string text) =>
        Regex.Matches(ArabicText.Normalize(text), @"\d+(?:[.,٫]\d+)?").Select(m => Canonical(m.Value));

    private static string Canonical(string number) => number.Replace('٫', '.').Replace(',', '.');

    /// <summary>
    /// The sentences of a document as (start, length) in the original text. A line that is only markers ("[S1]") or that starts with
    /// markers belongs to the sentence before it, because a model often writes "... acceleration.\n[S1]" or "... acceleration. [S1]".
    /// </summary>
    public static List<(int Start, int Length)> SentenceSpans(string text)
    {
        var spans = new List<(int Start, int Length)>();
        var position = 0;
        foreach (Match separator in SentenceBreak().Matches(text))
        {
            AddPart(spans, text, position, separator.Index);
            position = separator.Index + separator.Length;
        }
        AddPart(spans, text, position, text.Length);
        return spans;
    }

    private static void AddPart(List<(int Start, int Length)> spans, string text, int from, int to)
    {
        while (from < to && char.IsWhiteSpace(text[from])) from++;
        while (to > from && char.IsWhiteSpace(text[to - 1])) to--;
        if (to <= from) return;
        var leading = Regex.Match(text[from..to], @"^(?:\[S\d+\]\s*)+");
        if (leading.Success && spans.Count > 0)
        {
            var previousStart = spans[^1].Start;
            spans[^1] = (previousStart, from + leading.Value.TrimEnd().Length - previousStart);
            from += leading.Length;
            if (from >= to) return;
        }
        spans.Add((from, to - from));
    }

    /// <summary>The sentences as text.</summary>
    public static List<string> Sentences(string text) => SentenceSpans(text).Select(s => text.Substring(s.Start, s.Length)).ToList();

    /// <summary>One line, without the sentence punctuation that <see cref="ClaimSupport"/> would split on, and without list marks.</summary>
    /// <summary>
    /// A formula match without trailing brackets that do not belong to it: an unmatched ")" (the formula was written inside parentheses,
    /// "(F = m a)") or a "(" that opens the next words. Brackets the formula itself opens and closes ("P = W / (t)") are kept.
    /// </summary>
    public static string BalancedFormula(string formula)
    {
        var value = formula.TrimEnd();
        while (value.Length > 0)
        {
            var last = value[^1];
            if (last == '(' || (last == ')' && value.Count(c => c == ')') > value.Count(c => c == '('))) value = value[..^1].TrimEnd();
            else break;
        }
        return value;
    }

    private static string OneLine(string text) =>
        Regex.Replace(Regex.Replace(text, @"^[\s\-*•–]+", ""), @"[.!?؟:;؛]+(?=\s|$)|\s+", " ").Trim();
}
