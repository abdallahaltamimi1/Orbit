using System.Text;
using System.Text.RegularExpressions;

namespace Orbit.Web.Ai.TeacherStudio.Planning;

/// <summary>What a recommendation looks at. The lesson objectives come from the lesson's own source passages, which the model reads.</summary>
public sealed record StrategyFacts(string Topic, string GradeCode, string SubjectCode, int Duration, string Language, string? AvailableResources);

public sealed record StrategyChoice(IReadOnlyList<string> Codes, string Reason, string ChosenBy);

/// <summary>
/// Recommends one or two strategies. The model is asked first: it reads the lesson's sources, names the objectives and chooses from ORBIT's list.
/// Its answer passes the same source verification as every teacher document. When it cannot be used, fixed rules choose, and the plan says so.
/// </summary>
public static partial class StrategyRecommendation
{
    [GeneratedRegex(@"(?m)^[\s>*#_\-•]*(?<label>Strategy|Reason|Objectives|Evidence)\**[ \t]*[:：][ \t]*\**", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Label();
    [GeneratedRegex(@"[a-z]+", RegexOptions.IgnoreCase)] private static partial Regex Word();

    public static string Request(StrategyFacts facts)
    {
        var text = new StringBuilder($"SECTION_ONLY for {facts.Topic}: choose the teaching strategy for this lesson. ");
        text.Append($"Consider the grade ({facts.GradeCode}), the subject ({facts.SubjectCode}), the lesson objectives in the sources, a duration of {facts.Duration} minutes and the available resources: ");
        text.Append(string.IsNullOrWhiteSpace(facts.AvailableResources) ? "textbook only. " : $"textbook, \"{facts.AvailableResources.Replace('"', '\'')}\". ");
        text.Append("Choose one or two codes from this list: ").Append(string.Join(", ", TeacherLessonOptions.Strategies.Select(x => $"{x.Code} ({x.Name})"))).Append(". ");
        text.Append("Write exactly these labelled lines: 'Objectives:' the main objectives of the lesson in one line; 'Strategy:' the codes only; 'Reason:' one sentence that explains the choice; ");
        text.Append("then 'Evidence:' and 1 or 2 lines '- [S#] fact', each copied word for word from that source. The labels stay in English; the text is in ");
        return text.Append(facts.Language == "ar" ? "Arabic." : "English.").ToString();
    }

    /// <summary>The model's choice, or null when it named no strategy of the list or gave no reason.</summary>
    public static StrategyChoice? Read(string answer)
    {
        var labels = Label().Matches(answer);
        string Value(string name)
        {
            for (var i = 0; i < labels.Count; i++)
                if (labels[i].Groups["label"].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return answer[(labels[i].Index + labels[i].Length)..(i + 1 < labels.Count ? labels[i + 1].Index : answer.Length)].Trim();
            return "";
        }
        var codes = Word().Matches(Value("Strategy")).Select(x => x.Value.ToLowerInvariant()).Where(code => TeacherLessonOptions.Strategies.Any(x => x.Code == code)).Distinct().Take(2).ToList();
        var reason = string.Join(' ', TeacherStudioService.WithoutMarkers(Value("Reason")).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return codes.Count == 0 || reason.Length is < 10 or > LessonTeachingPlan.MaxReason ? null : new(codes, reason, LessonTeachingPlan.ByAi);
    }

    /// <summary>Fixed rules on duration, resources, subject and grade. They do not read the objectives, and the reason says what they used.</summary>
    public static StrategyChoice ByRules(StrategyFacts facts)
    {
        var arabic = facts.Language == "ar";
        var subject = facts.SubjectCode.ToLowerInvariant();
        var resources = (facts.AvailableResources ?? "").ToLowerInvariant();
        bool Has(string text, params string[] words) => words.Any(text.Contains);
        var science = Has(subject, "phys", "physc", "chem", "bio", "sci");
        var laboratory = Has(resources, "lab", "مختبر", "أدوات", "ادوات", "تجربة", "experiment");
        StrategyChoice Choose(string ar, string en, params string[] codes) => new(codes, arabic ? ar : en, LessonTeachingPlan.ByRules);
        if (facts.Duration < 30)
            return Choose("اختيار بقواعد ORBIT: مدة الحصة قصيرة، والتدريس المباشر يترك وقتًا للتدريب.", "Chosen by ORBIT's rules: the lesson is short, and direct instruction leaves time for practice.", "direct");
        if (int.TryParse(facts.GradeCode, out var grade) && grade is >= 1 and <= 4)
            return Choose("اختيار بقواعد ORBIT: يناسب اللعب مع الشرح القصير الصفوف الأولى.", "Chosen by ORBIT's rules: play with short explanations suits the early grades.", "direct", "game");
        if (science && laboratory)
            return Choose("اختيار بقواعد ORBIT: المبحث علمي والأدوات متوفرة، فيمكن للطلبة البحث بأنفسهم.", "Chosen by ORBIT's rules: this is a science subject and equipment is available, so students can investigate.", "inq");
        if (facts.Duration >= 90)
            return Choose("اختيار بقواعد ORBIT: مدة الدرس طويلة وتكفي لإنجاز منتج.", "Chosen by ORBIT's rules: the lesson is long enough to make a product.", "proj");
        if (Has(subject, "math", "algebra", "geometry"))
            return Choose("اختيار بقواعد ORBIT: يناسب حل المشكلات مبحث الرياضيات.", "Chosen by ORBIT's rules: problem solving suits mathematics.", "direct", "pbl");
        if (science)
            return Choose("اختيار بقواعد ORBIT: مبحث علمي دون أدوات مذكورة، فيجمع الدرس الشرح مع عمل المجموعات.", "Chosen by ORBIT's rules: a science subject with no equipment listed, so the lesson combines explanation with group work.", "direct", "coop");
        return Choose("اختيار بقواعد ORBIT: تناسب المناقشة في مجموعات هذا المبحث.", "Chosen by ORBIT's rules: discussion and group work suit this subject.", "talk", "coop");
    }
}
