using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// The lines of a Create lesson that say what people do, ask or learn: objectives, roles, questions and the steps of the practical activity.
/// No source describes this class, so an action is not compared with one. A scientific statement INSIDE such a line is
/// ("Review with the students that measurement is ..."): it is checked alone, and only it is rewritten, so the action always stays.
/// </summary>
public static partial class ClassroomLine
{
    [GeneratedRegex(@"^[\s>*#_\-•]*(?:(?:Teacher|Students)[ \t]?[A-J]|Question|Prediction|Materials|Independent|Dependent|Controlled|Table|Analysis|Outcome|Resources|Check|Support|Extension|Homework)" +
        @"[ \t]?\d{0,2}\**[ \t]*[:：]", RegexOptions.IgnoreCase)] private static partial Regex Label();
    // Questions, names and instructions: they state something only when they read like a definition or a rule.
    [GeneratedRegex(@"^[\s>*#_\-•]*(?:Question|Prediction|Materials|Independent|Dependent|Controlled|Table|Analysis|Resources|Step)[ \t]?\d{0,2}\**[ \t]*[:：]", RegexOptions.IgnoreCase)]
    private static partial Regex StatesNothing();
    [GeneratedRegex(@"^[\s>*#_\-•]*(?<name>Given|Find|Step|Answer)[ \t]?\d{0,2}\**[ \t]*[:：]", RegexOptions.IgnoreCase)] private static partial Regex ExampleLabel();
    [GeneratedRegex(@"^[ \t#*]*1[.)][ \t*]*(?:(?:learning[ \t]+)?objectives|الأهداف)[ \t:*]*\r?$", RegexOptions.IgnoreCase | RegexOptions.Multiline)] private static partial Regex ObjectivesHeading();
    [GeneratedRegex(@"^[ \t#*]*2[.)]", RegexOptions.Multiline)] private static partial Regex SecondHeading();

    // What follows "that" or a colon. «لأن» gives a reason and is part of its own sentence.
    [GeneratedRegex(@"(?<!\p{L})[وفب]?[أا]نّ?(?!\p{L})\s+|[:：]\s+|\b(?:explain|state|know|review|remember|remind|show|conclude|infer|recogni[sz]e|understand|tell|note|deduce|prove|discuss)\w*(?:\s+\w+){0,5}?\s+that\s+", RegexOptions.IgnoreCase)]
    private static partial Regex ClaimStart();

    // Matched against ArabicText.Normalize: what a teacher or a student does, in any subject.
    private const string Verbs = "راجع|اطلب|طلب|وزع|اشرح|شرح|وضح|اسال|سال|ناقش|اعرض|عرض|اكتب|كتب|قارن|حدد|ميز|احسب|حسب|طبق|فسر|استنتج|ستنتج|صف|اذكر|ذكر|قس|قيس|سجل|لاحظ|ارسم|رسم|حل|اجب|جيب|نفذ|استمع|ستمع|" +
        "اختر|ختار|اجمع|جمع|ضع|استخدم|ستخدم|حول|صنف|رتب|حلل|قدم|ابدا|بدا|اختم|ختم|لخص|وجه|راقب|تابع|شارك|تعاون|صمم|ابحث|بحث|اقرا|قرا|شاهد|ساعد|كرر|اطرح|طرح|نمذج|درب|صحح|حاور|فكر|كلف|شجع|استكشف|ستكشف|عبر|وظف|" +
        "ذكّر|تعرف|توقع|تحقق|تبادل|تدرب|برر|علل|قيم|قوم|ادر|دير|هيئ|حضر|انشئ|نشئ";
    private const string Suffix = @"(?:وا|ون|ي|ين|ه|ها|هم)?(?!\p{L})";
    [GeneratedRegex(@"^(?:و|ف|ثم\s+)?(?:(?!تعرف|توقع|تحقق)(?:" + Verbs + @")|س?[ين](?:" + Verbs + @"))" + Suffix +
        @"|^[يت]\p{L}{2,}(?:ون|وا)(?!\p{L})|^(?:تحديد|تمييز|حساب|استنتاج|تطبيق|تفسير|توضيح|التعرف|استخدام|معرفه|فهم)(?!\p{L})" +
        @"|^(?:\p{L}+\s+){0,3}?(?:ال)?(?:طالب|طالبه|طلاب|طلبه|متعلم\p{L}*|معلم|معلمه|مجموعات)(?!\p{L})" +
        @"|^(?:the\s+)?(?:students?|teachers?|learners?|pupils?|groups?|class)\b" +
        @"|^(?:review|ask|hand|explain|describe|discuss|show|write|compare|identify|distinguish|calculate|apply|interpret|conclude|list|name|measure|record|observe|draw|solve|answer|carry|listen|choose|collect|put|use|convert|classify|order|" +
        @"analy[sz]e|present|begin|start|close|summari[sz]e|guide|monitor|follow|work|design|predict|search|read|watch|help|repeat|model|practi[sc]e|correct|think|define|state|recogni[sz]e|understand|know|remind|invite|give|check|evaluate|create|explore)(?:e?s|ing)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Action();
    // «أن تقيس كل مجموعة»: after "that" the same verbs may also have the feminine form.
    [GeneratedRegex(@"^ت(?:" + Verbs + @")" + Suffix)] private static partial Regex FeminineAction();

    // Somebody acts: in Arabic the verb comes before the person ("أن يقارن الطالب ..."), in English after ("Students compare ..."). Such a line says what is
    // done in class, whatever words of the subject it contains. "The mass of the student is ..." has another order, and a number makes it a fact.
    [GeneratedRegex(@"^(?:ان\s+)?[يت]\p{L}{2,}\s+(?:كل\s+)?(?:ال)?(?:طالب|طالبه|طلاب|طلبه|متعلم\p{L}*|معلم|معلمه|مجموعه|مجموعات)(?!\p{L})[^\p{Nd}]*$" +
        @"|^(?:the\s+)?(?:students?|teachers?|learners?|pupils?|groups?)\s+(?!(?:is|are|was|were|has|have|had)\b)[a-z]+\b[^\p{Nd}]*$", RegexOptions.IgnoreCase)]
    private static partial Regex PersonActs();

    /// <summary>Whether the sentence that starts at <paramref name="start"/> stands in a learning objective, a role, a question or a step of the practical activity.</summary>
    public static bool Is(string text, int start)
    {
        var from = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var line = text[from..(text.IndexOf('\n', start) is >= 0 and var end ? end : text.Length)];
        if (Label().IsMatch(line)) return true;
        if (ObjectivesHeading().Match(text) is { Success: true } heading && heading.Index + heading.Length <= from &&
            (SecondHeading().Match(text, heading.Index + heading.Length) is not { Success: true } next || from < next.Index)) return true;
        static string? Name(string x) => ExampleLabel().Match(x) is { Success: true } m ? m.Groups["name"].Value.ToLowerInvariant() : null;
        // A step of a worked example is part of its solution.
        if (Name(line) != "step") return false;
        foreach (var before in text[..from].TrimEnd().Split('\n').Reverse())
            if (Name(before) is not ("step" or "find")) return Name(before) != "given";
        return true;
    }

    /// <summary>Whether a line, without its label and markers, says what somebody does.</summary>
    public static bool IsAction(string line) => Action().IsMatch(Plain(line));

    [GeneratedRegex(@"^\s*(?:[-*•–]+|\d{1,2}[.)])\s+")] private static partial Regex ListMark();
    private static string Plain(string line) => ArabicText.Normalize(LessonClaimSupport.StripLabel(ListMark().Replace(LessonContentCheck.Label().Replace(LessonClaimSupport.WithoutMarkers(line), ""), ""))).Trim();

    /// <summary>Where the statement inside an action begins ("explains that | the force is ..."), or -1 when the sentence has none.</summary>
    public static int ClaimIndex(string sentence)
    {
        if (!IsAction(sentence)) return -1;
        var from = LessonContentCheck.Label().Match(sentence) is { Success: true } label ? label.Index + label.Length : 0;
        foreach (Match match in ClaimStart().Matches(sentence))
        {
            if (match.Index < from) continue;
            var rest = Plain(sentence[(match.Index + match.Length)..]);
            if (rest.Length > 0 && !Action().IsMatch(rest) && !FeminineAction().IsMatch(rest)) return match.Index + match.Length;
        }
        return -1;
    }

    /// <summary>What a classroom sentence states about the subject, to be compared with the source, or null when it only says what people do or ask.</summary>
    public static string? Claim(string sentence)
    {
        if (ClaimIndex(sentence) is >= 0 and var at) return sentence[at..] is var claim && (claim.Contains('?') || claim.Contains('؟')) ? null : LessonClaimSupport.WithoutMarkers(claim).Trim();
        if (PersonActs().IsMatch(Plain(sentence))) return null;
        if ((IsAction(sentence) || StatesNothing().IsMatch(sentence)) && !LessonClaimSupport.IsScientificStatement(sentence)) return null;
        // A bare fact, even as a role or an objective, is a statement like any other.
        return LessonClaimSupport.WithoutMarkers(LessonContentCheck.Label().Replace(sentence, "")).Trim();
    }
}
