using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using Orbit.Ai.Validation;

namespace Orbit.Ai.Rag;

/// <summary>
/// Extra checks for teacher lessons only (Create format): English words in an Arabic lesson, and two scientific statements that reuse the
/// source's own words but are wrong (recorded in docs/AI-SCIENTIFIC-CONTENT-LIMITATIONS.md). They only add refusals; no other check is changed.
/// </summary>
public static partial class LessonContentCheck
{
    public const string WorkIsForce = "work defined as a force";
    public const string MassWithoutCondition = "mass and force stated without the condition";
    public const string SubjectChanged = "the source says this about something else";
    public const string MeaningChanged = "the review found a changed meaning or a broken sentence";
    public const string InventedResult = "a result nobody measured";

    /// <summary>The line labels a lesson request asks for in English ("TeacherA:"). ORBIT reads them and never shows them.</summary>
    [GeneratedRegex(@"(?im)^[ \t>*#_\-•]*(?:(?:Teacher|Students)[ \t]?[A-J]|Resources|Support|Extension|Check|Illustrations|Homework|" +
        @"(?:Idea|Term|Law|Formula|Symbols|Mistake|Correction|Given|Find|Step|Answer|Life|Question|Prediction|Materials|Independent|Dependent|Controlled|Table|Analysis|Conclusion|Outcome)[ \t]?\d{0,2})\**[ \t]*[:：][ \t]*\**[ \t]*")]
    internal static partial Regex Label();

    // Matched against ArabicText.Normalize(text): hamza and teh marbuta unified, Latin lower-case.
    // "Work is the force times the distance" is right, so a product after the word force is not refused.
    [GeneratedRegex(@"(?<!\p{L})(?:ال)?شغل\s+(?:هو|عباره\s+عن)\s+(?:ال)?قوه(?!\p{L})(?!\s*(?:×|\*|·|(?:ال)?مضروب|في\s+(?:ال)?(?:مساف|ازاح)|ضرب))" +
        @"|\bwork\s+is\s+(?:defined\s+as\s+)?(?:a|the)\s+force\b(?!\s*(?:×|\*|·|times|multipl))")]
    private static partial Regex WorkAsForce();
    [GeneratedRegex(@"(?<!\p{L})لا\s+(?:تحدد|توثر|تغير)\s+(?:ال)?كتله\s+(?:(?:في|علي)\s+)?(?:مقدار\s+)?(?:ال)?قوه(?!\p{L})" +
        @"|(?<!\p{L})(?:ال)?كتله\s+لا\s+(?:تحدد|توثر|تغير)\s+(?:(?:في|علي)\s+)?(?:مقدار\s+)?(?:ال)?قوه(?!\p{L})" +
        @"|(?<!\p{L})(?:ال)?قوه\s+لا\s+تعتمد\s+علي\s+(?:ال)?كتله" +
        @"|\bmass\s+does\s+not\s+(?:determine|affect|change)\s+(?:the\s+)?(?:(?:size|amount|magnitude|strength)\s+of\s+)?(?:the\s+)?force\b" +
        @"|\bforce\s+does\s+not\s+depend\s+on\s+(?:the\s+)?mass\b")]
    private static partial Regex MassNotForce();
    // The rule is true for the two forces of one action and reaction pair.
    [GeneratedRegex(@"فعل|زوج|القوتين|القوتان|action|reaction|\bpair")] private static partial Regex PairCondition();
    // A common mistake, a question or a true/false item may state the wrong sentence on purpose.
    [GeneratedRegex(@"[?؟]|خطا|خاطي|الظن|يظن|يعتقد|صواب|(?<!\p{L})صح(?!\p{L})|mistake|misconception|incorrect|wrong|believ|\btrue\b|\bfalse\b")] private static partial Regex OnPurpose();

    // «القوة المحتلة» ("the occupying force") for «القوة المحصلة» ("the net force"): one wrong letter that a model writes.
    [GeneratedRegex(@"(?<=(?<!\p{L})(?:و|ف)?(?:ال|بال|كال|لل|ب|ل|ك)?قو(?:ة|ى)\s+(?:ال)?)محتلة(?!\p{L})")] private static partial Regex OccupyingForce();
    [GeneratedRegex(@"محصل|تسارع|نيوتن|فيزياء")] private static partial Regex Mechanics();

    /// <summary>
    /// Corrects the recorded wrong term. The words also have a real meaning in a history lesson, so they are only changed when the text or its
    /// <paramref name="context"/> (the topic or the source) is about mechanics.
    /// </summary>
    public static string CorrectTerms(string text, string context) =>
        OccupyingForce().IsMatch(text) && (Mechanics().IsMatch(text) || Mechanics().IsMatch(context)) ? OccupyingForce().Replace(text, "محصلة") : text;

    // "We found that ..." in a lesson that was not taught yet: nobody measured anything.
    [GeneratedRegex(@"(?<!\p{L})(?:و)?(?:وجدنا|لاحظنا|سجلنا|قسنا|حصلنا)(?!\p{L})|\bwe\s+(?:found|observed|measured|recorded|obtained)\b")] private static partial Regex ReportedResult();

    /// <summary>A mistake that is named as one, a question or a true/false item: its wording may be wrong on purpose.</summary>
    internal static bool IsOnPurpose(string sentence) => OnPurpose().IsMatch(ArabicText.Normalize(sentence));

    /// <summary>The problem of one sentence compared with its sources, or null.</summary>
    public static string? Problem(string sentence, IReadOnlyList<string> sources)
    {
        if (Problem(sentence) is { } problem) return problem;
        if (IsOnPurpose(sentence)) return null;
        var plain = LessonClaimSupport.StripLabel(Label().Replace(LessonClaimSupport.WithoutMarkers(sentence), ""));
        if (StatementValidators.Problem(plain, sources) is { } wrong) return wrong;
        if (ReportedResult().IsMatch(ArabicText.Normalize(plain)) && !sources.Any(x => QuoteResolver.QuotedSentence(plain, x) is not null)) return InventedResult;
        return StatementSubject.Changed(plain, sources) ? SubjectChanged : null;
    }

    /// <summary>The problem of one sentence, or null.</summary>
    public static string? Problem(string sentence)
    {
        var text = ArabicText.Normalize(LessonClaimSupport.WithoutMarkers(sentence));
        if (OnPurpose().IsMatch(text)) return null;
        if (WorkAsForce().IsMatch(text)) return WorkIsForce;
        return MassNotForce().IsMatch(text) && !PairCondition().IsMatch(text) ? MassWithoutCondition : null;
    }

    /// <summary>The first English word of an Arabic lesson sentence, or null. The requested line labels do not count.</summary>
    public static string? EnglishWord(string sentence) => EducationalContentCheck.EnglishWord(Label().Replace(sentence, ""));

    /// <summary>What the model is told when it rewrites a sentence with one of these problems.</summary>
    public static string Advice(IEnumerable<string> reasons, bool arabic)
    {
        var advice = "";
        if (reasons.Contains(WorkIsForce))
            advice += arabic ? " الشغل ليس قوة: صفه بأنه ناتج ضرب القوة في المسافة في اتجاهها كما في المصدر."
                : " Work is not a force: describe it as force times distance in the direction of the force, as the source does.";
        if (reasons.Contains(MassWithoutCondition))
            advice += arabic ? " اذكر الشرط: تتساوى القوتان مهما اختلفت الكتلتان في زوج الفعل ورد الفعل فقط."
                : " State the condition: the forces are equal whatever the masses only for an action and reaction pair.";
        if (reasons.Any(x => x is SubjectChanged or MeaningChanged))
            advice += arabic ? " في بعض الأسطر نُسب حكم المصدر إلى شيء آخر أو تغير معناه: انسب كل حكم إلى الشيء نفسه الذي يذكره المصدر وبشرطه، واكتب جملة عربية كاملة وسليمة."
                : " Some lines give the source's statement to another thing or change its meaning: say it about the same thing as the source, with its condition, in one complete correct sentence.";
        if (reasons.Contains(InventedResult))
            advice += arabic ? " لا تكتب نتيجة تجربة لم تُنفذ: اذكر القاعدة كما في المصدر." : " Do not report the result of an experiment nobody did: state the rule as the source does.";
        return advice;
    }
}
