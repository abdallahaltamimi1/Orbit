using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Ai.Lessons;

/// <summary>
/// What a student has to do, after Bloom's taxonomy, from the simplest to the most demanding. Calculate is the part of Apply that has a number as its
/// result, because a question about a relation is not yet a calculation with it. Create and Perform (measure, draw, carry out) need work that a
/// question with a fixed answer cannot show.
/// </summary>
public enum LearningSkill { Unknown, Remember, Understand, Apply, Calculate, Analyze, Evaluate, Perform, Create }

/// <summary>The skill an objective asks for, read from its own verb. Unknown when it has none that is listed here; then any question about it counts, as before.</summary>
public sealed record SkillRequirement(LearningSkill Skill)
{
    /// <summary>Whether a question with a fixed answer can show this skill at all.</summary>
    public bool Assessable => Skill is not (LearningSkill.Perform or LearningSkill.Create);

    /// <summary>Whether a question that makes the student do <paramref name="shown"/> measures the objective.</summary>
    public bool MetBy(LearningSkill shown) => Skill switch
    {
        LearningSkill.Unknown or LearningSkill.Remember => true,
        LearningSkill.Understand => shown >= LearningSkill.Understand,
        LearningSkill.Apply => shown is LearningSkill.Apply or LearningSkill.Calculate or LearningSkill.Analyze or LearningSkill.Evaluate,
        LearningSkill.Calculate => shown == LearningSkill.Calculate,
        LearningSkill.Analyze => shown is LearningSkill.Analyze or LearningSkill.Evaluate,
        LearningSkill.Evaluate => shown == LearningSkill.Evaluate,
        _ => false
    };

    /// <summary>
    /// The first verb says the skill; a further one counts when it is joined («ويحسب», "and calculate") or is the purpose or the way («لحساب», "by comparing").
    /// The most demanding one that a question can show decides. "Explain what is meant by X" asks for a definition, so it is a recall objective, and so is "explain that ...", which already says the fact.
    /// </summary>
    public static SkillRequirement Of(string objective)
    {
        var words = Word.Matches(ArabicText.Normalize(objective)).Select(x => x.Value).ToList();
        var found = new List<LearningSkill>();
        for (var i = 0; i < words.Count; i++)
        {
            var joined = i > 0 && words[i - 1] is "and" or "then" or "to" or "by" or "و" or "ثم";
            var skill = Read(words[i], joined && i > 0 || found.Count == 0);
            if (skill == LearningSkill.Unknown || found.Count == 0 && i > 7) continue;
            found.Add(skill);
        }
        if (found.Contains(LearningSkill.Understand) && Meaning.IsMatch(string.Join(' ', words))) found = found.Select(x => x == LearningSkill.Understand ? LearningSkill.Remember : x).ToList();
        // "Solve" and "convert" are calculations only when they are about numbers.
        if (found.Contains(LearningSkill.Apply) && Solves.IsMatch(string.Join(' ', words)) && (objective.Contains('=') || Numeric.IsMatch(string.Join(' ', words)))) found.Add(LearningSkill.Calculate);
        var shown = found.Where(x => new SkillRequirement(x).Assessable).ToList();
        return new(shown.Count > 0 ? shown.Max() : found.FirstOrDefault());
    }

    /// <summary>The skill of one word. <paramref name="verb"/>: a plain verb may stand here. A purpose or a way («لحساب», «بمقارنه») and a joined verb always count.</summary>
    private static LearningSkill Read(string word, bool verb)
    {
        if (ArabicText.ContainsArabic(word))
        {
            var rest = word;
            if (word.Length > 4 && word[0] is 'و' or 'ف' && word.Length > 4 && word[1] is 'ي' or 'ت') (rest, verb) = (word[1..], true);
            foreach (var (skill, stems, nouns) in Arabic)
            {
                if (verb && rest.Length > 2 && rest[0] is 'ي' or 'ت' or 'ا' or 'ن' && stems.Contains(rest[1..])) return skill;
                if (nouns.Contains(word) && verb || word.Length > 3 && word[0] is 'ل' or 'ب' && nouns.Contains(word[1..])) return skill;
            }
            return LearningSkill.Unknown;
        }
        if (!verb) return LearningSkill.Unknown;
        foreach (var (skill, stems) in English)
            if (stems.Contains(word) || word.EndsWith("ing", StringComparison.Ordinal) && (stems.Contains(word[..^3]) || stems.Contains(word[..^3] + "e"))) return skill;
        return LearningSkill.Unknown;
    }

    private static readonly Regex Word = new(@"[\p{L}\p{Nd}]+", RegexOptions.Compiled);
    private static readonly Regex Meaning = new(@"(?:المقصود|معني|تعريف|مفهوم|المراد)\s?|(?<!\p{L})(?:يوضح|توضح|يبين|تبين|يشرح|تشرح)\s+(?:الطالب\p{L}*\s+)?ان(?!\p{L})|\b(?:meant by|meaning of|definition of|what \w+ (?:is|are|means)|(?:explain|describe) that)\b", RegexOptions.Compiled);
    private static readonly Regex Solves = new(@"(?<!\p{L})(?:يحل|تحل|حل|يحول|تحول|تحويل)(?!\p{L})|\b(?:solv|convert)", RegexOptions.Compiled);
    private static readonly Regex Numeric = new(@"(?<!\p{L})(?:ال)?(?:مسايل|مساله|معادل\p{L}*|وحد\p{L}*|كسور|نسب\p{L}*)|\b(?:equation|problem|unit|fraction|percent)", RegexOptions.Compiled);

    // Arabic: the verb without its first letter («يحسب» -> «حسب»), and the noun that names the action («حساب»).
    private static readonly (LearningSkill Skill, string[] Stems, string[] Nouns)[] Arabic =
    [
        (LearningSkill.Calculate, ["حسب"], ["حساب", "احتساب"]),
        (LearningSkill.Analyze, ["قارن", "حلل", "ميز", "فرق", "ربط", "ستقصي"], ["مقارنه", "تحليل", "التمييز", "التفريق", "الربط", "المقارنه"]),
        (LearningSkill.Evaluate, ["قيم", "برر", "نقد", "حكم"], ["تقييم", "تبرير", "نقد"]),
        (LearningSkill.Apply, ["طبق", "ستخدم", "ستعمل", "وظف", "عرب", "حل", "حول", "وازن"], ["تطبيق", "استخدام", "توظيف", "حل", "تحويل", "موازنه"]),
        (LearningSkill.Understand, ["وضح", "شرح", "فسر", "صف", "لخص", "بين", "ناقش", "ستنتج", "تنبا", "علل", "صنف"], ["توضيح", "شرح", "تفسير", "وصف", "تلخيص", "استنتاج", "تصنيف"]),
        (LearningSkill.Remember, ["ذكر", "عدد", "سمي", "سرد", "عرف", "حدد", "تذكر", "تعرف", "ستذكر"], ["ذكر", "تعريف", "تسميه", "تعداد", "تحديد"]),
        (LearningSkill.Perform, ["قيس", "رسم", "جري", "نفذ", "ركب", "لاحظ"], ["قياس", "رسم", "اجراء", "تنفيذ"]),
        (LearningSkill.Create, ["صمم", "ولف", "نشي", "قترح", "بتكر", "خطط"], ["تصميم", "تاليف", "انشاء", "اقتراح"])
    ];
    private static readonly (LearningSkill Skill, string[] Stems)[] English =
    [
        (LearningSkill.Calculate, ["calculate", "compute"]),
        (LearningSkill.Analyze, ["compare", "contrast", "analyze", "analyse", "distinguish", "differentiate", "examine", "relate", "investigate"]),
        (LearningSkill.Evaluate, ["evaluate", "judge", "justify", "critique", "assess", "defend"]),
        (LearningSkill.Apply, ["apply", "use", "us", "solve", "convert", "employ", "balance", "balanc"]),
        (LearningSkill.Understand, ["explain", "describe", "summarize", "summarise", "interpret", "discuss", "infer", "predict", "classify", "illustrate"]),
        (LearningSkill.Remember, ["define", "name", "state", "list", "recall", "identify", "recognize", "recognise", "label", "defin"]),
        (LearningSkill.Perform, ["measure", "draw", "conduct", "perform", "observe", "construct", "build"]),
        (LearningSkill.Create, ["design", "create", "compose", "propose", "develop", "plan"])
    ];
}

/// <summary>
/// What a question makes the student do, read from the question itself: its values, what it asks for, its answer and the source. Nothing a model says
/// about its own question is used. When it is unclear the simpler skill is taken, so a question never counts for more than it shows.
/// </summary>
public static partial class QuestionSkill
{
    // A name, a unit, a symbol, a formula, a person, a place, a date: something to know by heart, also when a story stands around it.
    [GeneratedRegex(@"(?<!\p{L})(?:ما|ماذا|اي|اذكر|اكتب|سم|حدد)\s+(?:(?:هو|هي|من)\s+)?(?:ال)?(?:وحده|رمز|اسم|تعريف|صيغه|علاقه(?!\s+(?:ال\p{L}+\s+)?بين)|قانون|معادله|اداه|جهاز|عام|سنه|عاصمه|مصطلح)(?!\p{L})" +
        @"|(?<!\p{L})(?:ما\s+المقصود|ماذا\s+(?:يسمي|تسمي|نسمي)|من\s+(?:هو|هي|الذي)|اين\s|في\s+اي\s+(?:عام|سنه))" +
        @"|\b(?:what|which|name|state|give|write)\s+(?:is\s+|are\s+)?(?:the\s+|a\s+)?(?:\w+\s+)?(?:unit|symbol|name|definition|formula|relation|law|equation|instrument|year|capital|term)\b|\b(?:who|where)\s+(?:is|are|was|were|did)\b|\bin\s+(?:which|what)\s+year\b|\bis\s+called\b|\bmeant\s+by\b", RegexOptions.IgnoreCase)]
    private static partial Regex AsksName();
    // The whole question is "What is X?" or "X is:".
    [GeneratedRegex(@"^\W*(?:ما|ماذا)\s+(?:(?:هو|هي)\s+)?(?:\p{L}+\s*){1,4}\W*$|^\W*(?:\p{L}+\s+){1,4}(?:هو|هي)\s*:?\W*$|^\W*what\s+(?:is|are)\s+(?:the\s+|an?\s+)?(?:\p{L}+\s*){1,3}\W*$|^\W*(?:\p{L}+\s+){1,4}(?:is|are)\s*:?\W*$", RegexOptions.IgnoreCase)]
    private static partial Regex AsksMeaning();
    [GeneratedRegex(@"(?<!\p{L})(?:برر|قيم|احكم|هل\s+توافق|هل\s+تويد|ما\s+رايك|اقوي\s+دليل|افضل\s+دليل)(?!\p{L})|\b(?:justify|evaluate|judge|do\s+you\s+agree|(?:best|strongest)\s+(?:evidence|reason|argument))\b", RegexOptions.IgnoreCase)]
    private static partial Regex AsksJudgement();
    [GeneratedRegex(@"(?<!\p{L})(?:قارن|(?:ما|اذكر)\s+(?:اوجه\s+)?(?:ال)?(?:فرق|اختلاف|شبه|تشابه)|بم\s+(?:يختلف|تختلف)|يختلف|تختلف|(?:ال)?علاقه\s+(?:ال\p{L}+\s+)?بين|حلل|ايهما|ايهم)(?!\p{L})" +
        @"|\b(?:compare|contrast|difference\s+between|differ|differs|relationship\s+between|similar(?:ity|ities)|in\s+common|analy[sz]e|which\s+of\s+the\s+two)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AsksRelation();
    [GeneratedRegex(@"(?<!\p{L})(?:لماذا|كيف|علل|فسر|اشرح|وضح|متي|ما\s+(?:سبب|نتيجه|اثر|تاثير|وظيفه|دور|اهميه|فايده)|ماذا\s+يحدث|ما\s+الذي\s+يحدث|اذا|عندما|صف|لخص|استنتج)(?!\p{L})" +
        @"|\b(?:why|how|explain|describe|summari[sz]e|what\s+(?:happens|causes)|what\s+(?:does|do)\s[^?]*\bdo\b|when|if|purpose|role|function|effect|reason)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AsksReason();
    [GeneratedRegex(@"\bhow\s+(?:many|much|often|old|long|far)\b|\bwhen\s+(?:did|was|were)\b", RegexOptions.IgnoreCase)] private static partial Regex AsksAmount();
    [GeneratedRegex(@"[«""“](?<text>[^»""”]{6,})[»""”]")] private static partial Regex Quoted();
    [GeneratedRegex(@"\p{L}{3,}")] private static partial Regex LongWord();
    [GeneratedRegex(@"(?<=[.!?؟])\s+|\r?\n+")] private static partial Regex SentenceEnd();
    // Words of any question, which say nothing about a new case.
    private static readonly HashSet<string> Asking = ArabicText.Tokenize("أي التالية الآتية الآتي التالي الصحيح الصحيحة العبارة عبارة جملة إجابة سؤال مثال يمكن يحدث تعبر يعبر يصف تصف " +
        "following correct statement sentence answer question example best describes describe expresses expressed happen happens called true according", dropStopWords: false).ToHashSet(StringComparer.Ordinal);

    /// <param name="answer">The answer in words: for a choice, the text of the right option.</param>
    /// <param name="passages">What the question was written from. Empty when it is not known.</param>
    public static LearningSkill Of(string prompt, string answer, IReadOnlyList<string> passages)
    {
        var plain = ArabicText.Normalize(prompt);
        var given = SchoolQuantities.Read(prompt).Where(x => !IsLabel(prompt, x)).ToList();
        var sentences = passages.SelectMany(x => SentenceEnd().Split(x)).ToList();
        // Solving an equation, or putting a value into it to check a solution, is a calculation, unless the source already prints this equation. Naming one of its parts is not.
        static string Bare(string text) => string.Concat(SchoolQuantities.AsciiDigits(text).Where(x => !char.IsWhiteSpace(x)));
        var equations = AlgebraicEquation.Find(prompt);
        if (equations.FirstOrDefault(x => x.Unknown is not null && x.Solved is null) is { } open && open.Solutions() is { Count: > 0 } solutions)
        {
            if (AsksPart().IsMatch(plain)) return LearningSkill.Remember;
            var solves = AlgebraicEquation.Value(answer) is { } value && solutions.Contains(value.Value);
            if (solves || equations.Any(x => x.Solved is not null)) return passages.Any(x => Bare(x).Contains(Bare(open.Text), StringComparison.Ordinal)) ? LearningSkill.Remember : LearningSkill.Calculate;
        }
        if (given.Count > 0 && IsNumber(answer) is { } result && !given.Any(x => SchoolQuantities.Same(x, result)))
        {
            // The source already prints this result for these values: the student only has to find it.
            var printed = sentences.Select((_, i) => string.Join(' ', sentences.Skip(Math.Max(0, i - 3)).Take(4))).Any(near => Holds(near, result) && given.All(x => Holds(near, x)));
            if (printed) return LearningSkill.Remember;
            return given.Count >= 2 || given[0].Unit.Length > 0 || given[0].Number.Contains('.') ? LearningSkill.Calculate : LearningSkill.Apply;
        }
        // An equation that is not balanced yet, and an answer that is: the student has to balance it.
        if (ChemicalEquation.Find(prompt).Any(x => !x.IsBalanced) && ChemicalEquation.Find(answer).Any(x => x.IsBalanced)) return LearningSkill.Apply;
        if (AsksName().IsMatch(plain)) return LearningSkill.Remember;
        if (AsksJudgement().IsMatch(plain)) return LearningSkill.Evaluate;
        if (AsksRelation().IsMatch(plain)) return LearningSkill.Analyze;
        if (AsksMeaning().IsMatch(plain)) return LearningSkill.Remember;
        if (IsNewCase(prompt, given, passages)) return LearningSkill.Apply;
        // "How many", "when did": a number or a date to know, not a reason.
        return AsksReason().IsMatch(plain) && !AsksAmount().IsMatch(plain) && IsNumber(answer) is null ? LearningSkill.Understand : LearningSkill.Remember;
    }

    // "What is the coefficient in 4x = 4?": its number may be the solution by chance.
    [GeneratedRegex(@"(?<!\p{L})(?:ال)?(?:معامل|حد|ثابت|طرف)(?!\p{L})|\b(?:coefficient|constant|term|side)s?\b", RegexOptions.IgnoreCase)] private static partial Regex AsksPart();

    /// <summary>A situation, a value or a quoted example that the source does not have, so the student must use the idea and cannot repeat it.</summary>
    private static bool IsNewCase(string prompt, IReadOnlyList<SchoolQuantity> given, IReadOnlyList<string> passages)
    {
        if (passages.Count == 0) return given.Count > 0 || Quoted().IsMatch(prompt);
        var source = string.Join('\n', passages);
        bool New(string word) => SourceSupport.LexicalCoverage([word], source) == 0;
        if (given.Any(x => !Holds(source, x))) return true;
        if (Quoted().Match(prompt) is { Success: true } quote && SourceSupport.ContentTerms(quote.Groups["text"].Value).Count(New) >= 2) return true;
        var terms = SourceSupport.ContentTerms(prompt).Where(x => !char.IsDigit(x[0]) && !Asking.Contains(x)).ToList();
        var added = terms.Count(New);
        return added >= 3 && added * 3 >= terms.Count;
    }

    private static bool Holds(string text, SchoolQuantity quantity) => SchoolQuantities.Read(text).Any(x => SchoolQuantities.Same(x, quantity));

    /// <summary>A number that names something ("carbon-12", "in 1969", "Figure 3") and is not a value to work with.</summary>
    private static bool IsLabel(string prompt, SchoolQuantity x) =>
        x.Unit.Length == 0 && (x.Index > 1 && prompt[x.Index - 1] is '-' or '(' && (prompt[x.Index - 1] == '(' || char.IsLetter(prompt[x.Index - 2])) || x.Number.Length == 4 && x.Value is >= 1000 and <= 2100 && !x.Number.Contains('.')
            && LabelBefore().IsMatch(ArabicText.Normalize(prompt[..x.Index])) || LabelBefore().IsMatch(ArabicText.Normalize(prompt[..x.Index])));
    [GeneratedRegex(@"(?:(?<!\p{L})(?:عام|سنه|الشكل|شكل|الجدول|جدول|الدرس|الوحده|الصف|رقم|القانون)|\b(?:in|year|figure|table|lesson|unit|grade|number|step|law|chapter))\s*$", RegexOptions.IgnoreCase)] private static partial Regex LabelBefore();

    /// <summary>The quantity of an answer that is a number, with or without its unit or symbol ("16 g", "x = 5").</summary>
    private static SchoolQuantity? IsNumber(string answer) =>
        SchoolQuantities.Read(answer) is { Count: > 0 } all && !LongWord().IsMatch(all.OrderByDescending(x => x.Index).Aggregate(SchoolQuantities.AsciiDigits(answer), (text, x) => text.Remove(x.Index, x.Length))) ? all[^1] : null;
}
