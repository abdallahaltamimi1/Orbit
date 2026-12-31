using System.Text.RegularExpressions;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;

namespace Orbit.Web.Ai.TeacherStudio.Content;

/// <summary>One line, example or activity of a part, with its text as it stands in the lesson.</summary>
public sealed record LessonBlock(LessonItem? Item, string Text);

/// <summary>
/// The parts of a lesson as the teacher reviews them. Most are sections of the lesson. The homework has no section of its own: it is the end of the summary,
/// from the line that starts with "Homework:". The class activities are those of the worksheet.
/// </summary>
public static partial class LessonParts
{
    public const string Objectives = "Objectives", Introduction = "Introduction", Concepts = "Concepts", Examples = "Examples", Phases = LessonPlanText.Activities,
        Investigation = LessonTeachingText.Investigation, Resources = LessonPlanText.Resources, Differentiation = LessonPlanText.Differentiation,
        Questions = "Assessment", ClassActivities = "ClassActivities", Homework = "Homework", Summary = "Summary";

    /// <summary>Every part in reading order.</summary>
    public static readonly string[] All =
        [Objectives, Introduction, Concepts, Examples, Phases, Investigation, Resources, Differentiation, Questions, ClassActivities, Homework, Summary];

    /// <summary>The parts a document can leave out. A lesson without its objectives is not a lesson.</summary>
    public static readonly string[] Optional = All[1..];

    [GeneratedRegex(@"^(?:Homework|الواجب(?:\s+المنزلي)?)\s*[:：]\s*", RegexOptions.IgnoreCase)] private static partial Regex Label();
    public static Regex HomeworkLabel => Label();

    [GeneratedRegex(@"^\s*\d{1,2}[.)]\s+")] private static partial Regex Number();
    [GeneratedRegex(@"^\s*(?:[-*•–]|\d{1,2}[.)])\s+")] private static partial Regex Mark();

    private static string SectionOf(string part) => part == Homework ? Summary : part;

    /// <summary>The items of a part, in their order. Empty for the phases of a planned lesson and for its questions, which are not lines of text.</summary>
    public static List<LessonBlock> Blocks(EducationalLesson lesson, string part)
    {
        var arabic = lesson.Profile.Language == "ar";
        if (lesson.Outline.FirstOrDefault(x => x.Key == SectionOf(part)) is not { From: LessonSectionOutline.FromItems } outline) return [];
        var blocks = outline.Items.Where(x => x.Length > 0).Select(x => lesson.Find(x)!)
            // ORBIT's own note that something is missing is not content.
            .Where(x => x is not TeachingNote { Kind: TeachingNote.OrbitNote }).Select(x => new LessonBlock(x, LessonTextAdapter.Write(x, arabic))).ToList();
        if (SectionOf(part) != Summary) return blocks;
        var at = blocks.FindIndex(x => HomeworkLabel.IsMatch(Plain(x.Text)));
        return part == Homework ? at < 0 ? [] : blocks[at..] : at < 0 ? blocks : blocks[..at];
    }

    /// <summary>A line without its list mark.</summary>
    public static string Plain(string line) => Mark().Replace(line, "").Trim();

    /// <summary>The text of a homework line without the word "Homework:".</summary>
    public static string HomeworkText(string line) => HomeworkLabel.Replace(Plain(line), "").Trim();

    /// <summary>The text of the section after its part got these lines. Empty when nothing is left of it.</summary>
    public static string Body(EducationalLesson lesson, string part, IEnumerable<string> lines)
    {
        var arabic = lesson.Profile.Language == "ar";
        List<string> own = lines.Where(x => x.Trim().Length > 0).ToList();
        if (part == Homework)
        {
            own = own.Select(HomeworkText).Where(x => x.Length > 0).Select((x, i) => "- " + (i == 0 ? arabic ? "الواجب المنزلي: " : "Homework: " : "") + x).ToList();
            return string.Join('\n', Blocks(lesson, Summary).Select(x => x.Text).Concat(own));
        }
        // A numbered list stays numbered in its new order.
        if (own.Count > 0 && own.All(x => !x.Contains('\n')) && Blocks(lesson, part).FirstOrDefault() is { } first && Number().IsMatch(first.Text))
            own = own.Select((x, i) => $"{i + 1}. {Plain(x)}").ToList();
        return string.Join('\n', part == Summary ? own.Concat(Blocks(lesson, Homework).Select(x => x.Text)) : own);
    }

    /// <summary>The sections with a new text for one of them. An empty text removes the section; a section the lesson does not have yet gets its place.</summary>
    public static IReadOnlyList<TeacherStudioSection> WithBody(IReadOnlyList<TeacherStudioSection> sections, string part, string body, bool arabic)
    {
        var key = SectionOf(part);
        if (body.Trim().Length == 0) return sections.Where(x => x.Key != key).ToList();
        var list = sections.ToList();
        if (list.FindIndex(x => x.Key == key) is >= 0 and var at) { list[at] = list[at] with { Body = body }; return list; }
        var place = Array.IndexOf(All, key);
        var before = list.FindIndex(x => Array.IndexOf(All, x.Key) > place);
        list.Insert(before < 0 ? list.Count : before, new(key, Heading(key, arabic), body));
        return list;
    }

    public static string Heading(string part, bool arabic) => part switch
    {
        Objectives => arabic ? "الأهداف" : "Objectives", Introduction => arabic ? "التمهيد والتعلم القبلي" : "Introduction and prior knowledge",
        Concepts => arabic ? "المفاهيم" : "Concepts", Examples => arabic ? "الأمثلة" : "Examples", Phases => arabic ? "الأنشطة" : "Activities",
        Investigation => arabic ? "النشاط العملي" : "Practical activity", Resources => arabic ? "المصادر والوسائل المطلوبة" : "Required resources",
        Differentiation => arabic ? "مراعاة مستويات الطلبة" : "Differentiated activities", Questions => arabic ? "التقويم" : "Formative assessment",
        ClassActivities => arabic ? "أنشطة التعلم" : "Learning activities", Homework => arabic ? "الواجب المنزلي" : "Homework", _ => arabic ? "الخلاصة" : "Summary"
    };

    /// <summary>The worksheet activities a document shows. One that only repeats a phase of the lesson is not shown a second time.</summary>
    public static IReadOnlyList<TeacherActivity> OwnActivities(TeacherAssessment assessment)
    {
        var phases = (assessment.Plan?.Phases ?? []).Select(x => LessonCitations.ForExport(x.Students)).ToList();
        return assessment.Activities.Where(x => !LessonTeachingText.Repeats(x.Steps, phases)).ToList();
    }
}
