using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// Checks one sentence of generated educational text for two mistakes that the source checks cannot see, because every single word and number
/// may be printed in the book (recorded in the hosted-model evaluation of 2026-12-22):
///   1. a unit given to the wrong quantity: "النيوتن (N) للكتلة", "its speed is 3 m/s²", "mass is measured in newtons";
///   2. letters of a script that ORBIT does not teach in, such as a Chinese word inside an Arabic sentence.
/// It only refuses. It never makes another check easier, and it says nothing about a sentence it cannot read.
/// </summary>
public static partial class EducationalContentCheck
{
    public const string ForeignScript = "text in an unexpected script";

    private enum Dim { Length, Mass, Time, Speed, Acceleration, Force, Weight, Energy, Power, Pressure }

    /// <summary>The problem of one sentence, or null.</summary>
    public static string? Problem(string sentence) => HasForeignScript(sentence) ? ForeignScript : UnitProblem(sentence);

    /// <summary>The first problem in a longer text, or null.</summary>
    public static string? FirstProblem(string text) =>
        HasForeignScript(text) ? ForeignScript : LessonClaimSupport.Sentences(text).Select(UnitProblem).FirstOrDefault(problem => problem is not null);

    // ---- Script -----------------------------------------------------------------------------------------------------------------------

    /// <summary>Whether the text has a letter that is not Arabic, Latin or Greek (Greek letters and mathematical letters are symbols).</summary>
    public static bool HasForeignScript(string text) => text.EnumerateRunes().Any(rune => Rune.IsLetter(rune) && !IsExpected(rune.Value));

    private static bool IsExpected(int code) => code is
        < 0x0400                                                                    // Latin, phonetic, modifier and Greek letters
        or (>= 0x0600 and <= 0x06FF) or (>= 0x0750 and <= 0x077F) or (>= 0x08A0 and <= 0x08FF)   // Arabic
        or (>= 0xFB50 and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFF)                   // Arabic presentation forms
        or (>= 0x1D00 and <= 0x1DBF) or (>= 0x1E00 and <= 0x1FFF)                   // phonetic, Latin and Greek extensions
        or (>= 0x2070 and <= 0x209F) or (>= 0x2100 and <= 0x214F)                   // superscripts, subscripts and letter-like symbols
        or (>= 0xFB00 and <= 0xFB06) or (>= 0x1D400 and <= 0x1D7FF);                // Latin ligatures, mathematical letters

    // ---- English words in Arabic text --------------------------------------------------------------------------------------------------

    public const string EnglishInArabic = "an English word in Arabic text";

    [GeneratedRegex(@"(?<![\p{L}\p{N}_])[A-Za-z][A-Za-z0-9]*")] private static partial Regex LatinWord();
    // Units, functions and short names that are written in Latin letters in Arabic science books too.
    [GeneratedRegex(@"^(?:k?N|[kM]?J|[kMGm]?W|kWh|[kM]?Pa|[kcmn]m|[kmM]?g|m[Ll]|ms|min|mol|cd|[kM]?Hz|[kme]?V|eV|m[AV]|rad|atm|SI|pH|DNA|RNA|LED|AC|DC|GPS|sin|cos|tan|log|ln|ORBIT|[A-Za-z]\d*)$")] private static partial Regex LatinSymbol();
    // Fnet, vavg; chemical formulas such as NaCl or H2O; KE and PE.
    [GeneratedRegex(@"^(?:[A-Za-z](?:net|avg|max|min)|[A-Z]{2}|(?=.*(?:\d|[A-Z].*[A-Z]))(?:[A-Z][a-z]?\d*){2,5})$")] private static partial Regex LatinFormula();
    [GeneratedRegex(@"[=×*/+·]\s*$")] private static partial Regex OperatorBefore();
    [GeneratedRegex(@"^\s*[=×*/+·]")] private static partial Regex OperatorAfter();

    /// <summary>
    /// The first English word inside an Arabic text («متساويتان regardless of الكتلة»), or null. Symbols, formulas, units, source markers and the
    /// tutor's own line labels are not words. Text that is not Arabic is left alone.
    /// </summary>
    public static string? EnglishWord(string text)
    {
        var plain = TutorLabel().Replace(LessonClaimSupport.WithoutMarkers(text), "");
        if (!ArabicText.ContainsArabic(plain)) return null;
        foreach (Match word in LatinWord().Matches(plain))
        {
            if (LatinSymbol().IsMatch(word.Value) || LatinFormula().IsMatch(word.Value)) continue;
            // "ma" in "F = ma" and "mgh" in "E = mgh" are products of symbols.
            if (word.Length <= 3 && (OperatorBefore().IsMatch(plain[..word.Index]) || OperatorAfter().IsMatch(plain[(word.Index + word.Length)..]))) continue;
            return word.Value;
        }
        return null;
    }

    [GeneratedRegex(@"\b[A-Za-z]?[a-z]{2,}\b")] private static partial Regex LatinPlain();
    [GeneratedRegex(@"[\p{IsArabic}]{3,}")] private static partial Regex ArabicPlain();

    /// <summary>A whole line in the other language: at least three of its words and none of the lesson's own.</summary>
    public static bool OtherLanguage(string text, bool arabic)
    {
        var (latin, own) = (LatinPlain().Count(text), ArabicPlain().Count(text));
        return arabic ? own == 0 && latin >= 3 : latin == 0 && own >= 3;
    }

    /// <summary>The English label at the start of a tutor line ("EXAMPLE:"). It is never shown.</summary>
    [GeneratedRegex(@"(?m)^[ \t*]*(?:EXPLANATION|EXAMPLE|QUESTION|ANSWER|HINT)[ \t*]*[:：][ \t*]*")] internal static partial Regex TutorLabel();
    [GeneratedRegex(@"(?im)^[ \t*#\-]*PLAN[ \t*]*[:：][^\r\n]*")] internal static partial Regex TutorPlan();

    // ---- Units ------------------------------------------------------------------------------------------------------------------------
    // Everything below is matched against ArabicText.Normalize(text): hamza and teh marbuta unified, digits ASCII, Latin lower-case, ² -> 2.

    private const string Start = @"(?<![\p{L}\p{N}])", End = @"(?![\p{L}\p{N}])";
    // و / ف, then ب / ل / ك, then the article ("وبالكتلة", "للكتلة").
    private const string Prefix = @"(?:و|ف)?(?:لل|ل|ب|ك)?(?:ال)?";

    // The quantity words. "قدره" without an article is left out: normalized, «قدرة» (power) and «قدره» ("of the amount") look the same.
    private const string QuantityWord =
        @"(?:(?<qMass>كتل(?:ه|ته|تها|تهم|تهما)|mass(?:es)?)" +
        @"|(?<qSpeed>سرع(?:ه|ته|تها|تهم|تهما)|speeds?|velocit(?:y|ies))" +
        @"|(?<qAcceleration>تسارع(?:ه|ها|هما|ا)?|accelerations?)" +
        @"|(?<qForce>قو(?:ه|ته|تها|تهما)|forces?)" +
        @"|(?<qWeight>وزن(?:ه|ها|ا)?|weights?)" +
        @"|(?<qLength>مساف(?:ه|ته|تها)|ازاح(?:ه|ته|تها)|طول(?:ه|ها)?|ارتفاع(?:ه|ها)?|distances?|displacements?|lengths?|heights?)" +
        @"|(?<qTime>زمن(?:ه|ها|ا)?|time|duration)" +
        @"|(?<qEnergy>شغل(?:ه|ها|ا)?|طاق(?:ه|ته|تها)|energy|(?<=the\s)work)" +
        @"|(?<qPower>(?<=ال|لل)قدره|قدرته|قدرتها|power)" +
        @"|(?<qPressure>ضغط(?:ه|ها|ا)?|pressure))" + End;

    // A unit that is only a part of a longer unit ("newton" in "newton metre", "متر" in "متر لكل ثانية") is not read on its own.
    private const string WholeUnit = End +
        @"(?!\s*(?:/|لكل|في\s+(?:ال)?ثاني|علي\s+(?:ال)?ثاني|per\s|·|×|\*|\^|مربع|مكعب|المربع|المكعب|-?\s*(?:met(?:er|re)s?|(?:ال)?متر|(?:ال)?ثانيه|(?:ال)?ساعه|seconds?|hours?)" + End + "))";
    // «قانون نيوتن», "Newton's law": the scientist, not the unit.
    private const string NotAName = @"(?<!(?:قانون|قانوني|قوانين|مبدا|law|principle)\s)";

    private const string UnitName =
        @"(?:(?<uAcceleration>(?:met(?:er|re)s?\s*(?:per|/)\s*seconds?\s*(?:squared|per\s+second|\^?2)|(?:متر|م)\s*(?:/|لكل|في|علي)\s*(?:ال)?(?:ثانيه|ث)\s*(?:\^?2|(?:ال)?تربيع(?:يه)?|(?:ال)?مربعه?|لكل\s+ثانيه)|متر\s+لكل\s+مربع\s+(?:ال)?ثانيه|m\s*/\s*s\s*\^?2)" + End + ")" +
        @"|(?<uSpeed>(?:(?:kilo)?met(?:er|re)s?\s*(?:per|/)\s*(?:second|hour)|(?:كيلو)?متر\s*(?:/|لكل|في)\s*(?:ال)?(?:ثانيه|ساعه)|م\s*/\s*ث|كم\s*/\s*س|m\s*/\s*s|km\s*/\s*h)" + End + @"(?!\s*(?:\^?2|(?:ال)?تربيع|(?:ال)?مربع|squared|per\s+second|لكل\s+ثانيه)))" +
        "|" + NotAName + @"(?<uForce>(?:نيوتن|newtons?)" + WholeUnit + ")" +
        @"|(?<uMass>(?:(?:كيلو\s?)?(?:غرام|جرام)(?:ات)?|كغم?|كجم|(?:kilo)?gram(?:me)?s?|kg)" + WholeUnit + ")" +
        @"|(?<uLength>(?:(?:كيلو|سنتي|ملي)?متر(?:ات)?|(?:kilo|centi|milli)?met(?:re|er)s|km|cm|mm)" + WholeUnit + ")" +
        "|" + NotAName + @"(?<uEnergy>(?:(?:كيلو\s?)?جول|(?:kilo)?joules?)" + WholeUnit + ")" +
        @"|(?<uPower>(?:(?:كيلو\s?)?واط|(?:kilo)?watts?)" + WholeUnit + ")" +
        "|" + NotAName + @"(?<uPressure>(?:باسكال|pascals?)" + WholeUnit + "))";

    // One-letter unit symbols are read only after a number or after "measured in": elsewhere "m" may be the symbol of mass.
    private const string UnitSymbol =
        @"(?:(?<uAcceleration>m\s*/\s*s\s*\^?2|م\s*/\s*ث\s*\^?2)|(?<uSpeed>m\s*/\s*s|km\s*/\s*h|م\s*/\s*ث)|(?<uMass>kg|كغ|كيلوغرام|غرام)|(?<uForce>k?n|نيوتن)" +
        @"|(?<uEnergy>k?j|جول)|(?<uPower>k?w|واط)|(?<uPressure>pa|باسكال)|(?<uLength>km|cm|mm|m|كم|سم|مم|متر)|(?<uTime>s|h|min|ثانيه|ساعه))" + End;

    // "kg" at the start of "kg·m/s²" is not the whole unit: the newton written in base units is a right unit of force.
    private const string NotCombined = @"(?!\s*[·⋅×*/^])";

    private const string UnitWord = @"(?:the\s+)?(?:si\s+)?(?:unit|(?:ال)?وحده(?:\s+الدوليه)?)";

    /// <summary>"the newton is the unit of mass", "newtons for mass", «النيوتن (N) للكتلة», «النيوتن وحدة قياس الكتلة».</summary>
    [GeneratedRegex(Start + @"(?<!(?:per|لكل|square|cubic)\s)" + Prefix + UnitName + @"\s*(?:\(\s*[^()]{1,14}\s*\)\s*)?" +
        @"(?:(?:(?:is|are|هو|هي)\s+)?(?:a\s+|an\s+)?" + UnitWord + @"\s+(?:(?:of|for|قياس)\s+)?(?:the\s+)?|for\s+(?:measuring\s+)?(?:the\s+)?|لقياس\s+|(?=ل))" + Prefix + QuantityWord)]
    private static partial Regex UnitForQuantity();

    /// <summary>"mass is measured in newtons", «الكتلة بوحدة النيوتن», «القوة بالكيلوغرام», «الكتلة وحدتها النيوتن».</summary>
    [GeneratedRegex(Start + Prefix + QuantityWord + @"(?:\s+(?:المحصله|net))?\s+(?:" +
        @"(?:(?:is|are)\s+)?(?:measured|expressed)\s+in\s+(?:units?\s+of\s+)?(?:the\s+)?(?:" + UnitName + "|" + UnitSymbol + ")" + NotCombined +
        @"|in\s+(?:units?\s+of\s+)?" + UnitName +
        @"|(?:تقاس\s+|يقاس\s+)?بوحده\s+(?:ال)?(?:" + UnitName + "|" + UnitSymbol + ")" + NotCombined +
        @"|(?:تقاس\s+|يقاس\s+)?بال" + UnitName +
        @"|(?:و)?وحد(?:تها|ته|ه\s+قياسها|ه\s+قياسه)\s+(?:(?:هي|هو)\s+)?(?:ال)?(?:" + UnitName + "|" + UnitSymbol + ")" + NotCombined + ")")]
    private static partial Regex QuantityInUnit();

    /// <summary>"the unit of mass is the newton", «وحدة قياس الكتلة هي النيوتن».</summary>
    [GeneratedRegex(Start + UnitWord + @"\s+(?:(?:of|for|قياس)\s+)?(?:the\s+)?" + Prefix + QuantityWord + @"(?:\s+(?:in|في)(?:\s+\p{L}+){1,4}?)?\s+(?:is|هي|هو)\s+(?:the\s+)?(?:ال)?(?:" + UnitName + "|" + UnitSymbol + ")" + NotCombined)]
    private static partial Regex UnitOfQuantity();

    /// <summary>A value right after its quantity: "its speed is 3 m/s²", «تسارعها 3 m/s», «سرعته بمقدار 2 m/s²».</summary>
    [GeneratedRegex(Start + Prefix + QuantityWord + @"(?:\s*(?:المحصله|محصله|ثابته|ثابتا|ثابت|متوسطه|المتوسطه|الجسم|العربه|السياره|مقدارها|ومقدارها|مقداره|ومقداره|بمقدار|قدرها|وقدرها|قدره|تساوي|يساوي|هي|هو|اصبحت|اصبح|تصبح|يصبح|حوالي|نحو|تقريبا|الي|" +
        @"is|are|was|becomes?|of|equals|equal|to|by|then|about|approximately|only|=|:|\p{L}\s*=)(?=[\s\d=:]))*\s*(?<value>\d+(?:[.,]\d+)?(?:\s*[x×]\s*10\s*\^?-?\d+)?)\s*" + UnitSymbol +
        @"(?!\s*[/·×*÷+^])(?!\s*(?:n|m|kg|s)" + End + ")")]
    private static partial Regex QuantityValue();

    // "3 m/s every second" is an acceleration and "5 m each second" a speed.
    [GeneratedRegex(@"^\s*(?:كل|لكل|في|per|each|every)\s+(?:ال)?(?:ثانيه|second)")] private static partial Regex EachSecond();
    [GeneratedRegex(@"^\s*(?:لكل|per)\s")] private static partial Regex PerSomething();
    // A clause that corrects a mistake may name the wrong pair ("the newton is not a unit of mass").
    [GeneratedRegex(@"(?<!\p{L})(?:not|never|mistakes?|mistaken\w*|incorrect\w*|wrong\w*|misconceptions?|confus\w*|instead|rather|و?لا|و?ليس|و?ليست|خطا|الخطا|خاطي|خاطيه|يخلط|يخلطون|بدلا)(?!\p{L})")] private static partial Regex Corrects();
    [GeneratedRegex(@"[،؛;:\n]|[.,!](?=\s|$)")] private static partial Regex ClauseBreak();
    // "mass times acceleration in newtons", "the rate of change of speed is 3 m/s²": the unit belongs to the product or the rate.
    [GeneratedRegex(@"(?:times|product|multipl\w*|\brate\b|\bchange\b|ضرب|تغير|معدل|×|\*)[^،؛;]{0,20}$")] private static partial Regex CombinedBefore();

    /// <summary>A unit given to a quantity it cannot measure, as "wrong unit (mass: newton)", or null.</summary>
    public static string? UnitProblem(string sentence)
    {
        var text = Regex.Replace(ArabicText.Normalize(LessonClaimSupport.WithoutMarkers(sentence)), @"[ \t\u00A0\u202F]+", " ").Replace('٫', '.');

        foreach (Match match in QuantityValue().Matches(text))
        {
            var quantity = DimensionOf(match, 'q');
            var unit = DimensionOf(match, 'u');
            var after = text[(match.Index + match.Length)..];
            if (EachSecond().IsMatch(after))
            {
                // "speed rises 3 m/s every second" and "acceleration: 3 m/s every second" are both right.
                if (quantity == unit) continue;
                unit = unit switch { Dim.Length => Dim.Speed, Dim.Speed => Dim.Acceleration, Dim.Energy => Dim.Power, _ => null };
            }
            else if (PerSomething().IsMatch(after)) continue;
            // Everyday "a weight of 5 kg" and "a length of 45 minutes" are left to the other checks.
            if (quantity == Dim.Weight || (quantity, unit) is (Dim.Length, Dim.Time) || CombinedBefore().IsMatch(text[..match.Index])) continue;
            if (Differ(quantity, unit)) return Describe(quantity, unit);
        }

        // A question may offer a wrong pair on purpose.
        if (text.Contains('?') || text.Contains('؟')) return null;
        foreach (var clause in ClauseBreak().Split(text))
        {
            if (Corrects().IsMatch(clause)) continue;
            foreach (var pattern in new[] { UnitForQuantity(), QuantityInUnit(), UnitOfQuantity() })
                foreach (Match match in pattern.Matches(clause))
                {
                    if (CombinedBefore().IsMatch(clause[..match.Index])) continue;
                    var (quantity, unit) = (DimensionOf(match, 'q'), DimensionOf(match, 'u'));
                    if (Differ(quantity, unit)) return Describe(quantity, unit);
                }
        }
        return null;
    }

    private static readonly Dim[] AllDimensions = Enum.GetValues<Dim>();

    private static Dim? DimensionOf(Match match, char kind)
    {
        foreach (var dim in AllDimensions) if (match.Groups[kind + dim.ToString()].Success) return dim;
        return null;
    }

    private static bool Differ(Dim? quantity, Dim? unit) =>
        quantity is { } q && unit is { } u && (q == Dim.Weight ? Dim.Force : q) != u;

    private static string Describe(Dim? quantity, Dim? unit) => $"wrong unit ({quantity} given a unit of {unit})";

    // ---- Arabic headings --------------------------------------------------------------------------------------------------------------

    [GeneratedRegex(@"(?im)^(?<number>[ \t]*(?:[#*_]+[ \t]*)?[0-9٠-٩]{1,2}[ \t]*[.):\-–][ \t]*[*_]*[ \t]*)(?<name>(?:learning[ \t]+)?objectives|introduction(?:[ \t]+(?:and|&)[ \t]+prior[ \t]+(?:knowledge|learning))?|(?:key[ \t]+)?concepts|(?:worked[ \t]+)?examples|activities|(?:formative[ \t]+)?assessment|summary)(?=[ \t]*[*_]*[ \t]*(?:[:：]|\r?$))")]
    private static partial Regex EnglishLessonHeading();

    /// <summary>
    /// An Arabic lesson whose numbered headings the model wrote in English ("1. Objectives:") gets the Arabic names of the same sections.
    /// Only these known headings at the start of a numbered line change; the lesson text itself never does.
    /// </summary>
    public static string WithArabicHeadings(string text) => EnglishLessonHeading().Replace(text, match =>
    {
        var name = match.Groups["name"].Value.ToLowerInvariant();
        return match.Groups["number"].Value + (
            name.EndsWith("objectives") ? "الأهداف" : name.StartsWith("introduction") ? "التمهيد والتعلم القبلي" : name.EndsWith("concepts") ? "المفاهيم"
            : name.EndsWith("examples") ? "الأمثلة" : name == "activities" ? "الأنشطة" : name.EndsWith("assessment") ? "التقويم" : "الخلاصة");
    });
}
