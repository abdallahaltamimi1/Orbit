using System.Text;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>One question of a worksheet with the id of the objective it checks.</summary>
public sealed record WorksheetQuestion(int Number, string QuestionId, string? ObjectiveId);

/// <summary>
/// The worksheet of a lesson as students receive it: the confirmed questions with the objective each one checks, the practical activity with its empty results
/// table, and the learning activities. There is no answer, expected conclusion or measurement in it.
/// </summary>
public sealed record LessonWorksheet(IReadOnlyList<WorksheetQuestion> Questions, string Text)
{
    public const int Trials = 4;

    /// <param name="maxLength">When the whole text is longer, the practical activity is left out: it is in the lesson and on the slides too.</param>
    public static LessonWorksheet? Of(LessonDocument lesson, int maxLength)
    {
        if (lesson.Audience != LessonAudience.Students) throw new ArgumentException("A worksheet is made from the students' view of a lesson.", nameof(lesson));
        if (lesson.Assessment.IsEmpty) return null;
        var questions = lesson.Assessment.Questions.Select((x, i) => new WorksheetQuestion(i + 1, x.Id, lesson.Lesson.Assessment.FirstOrDefault(y => y.Id == x.Id)?.ObjectiveId)).ToList();
        var tasks = lesson.Assessment.StudentWorksheet(lesson.Arabic, showObjectives: lesson.Objectives.Count > 0);
        var whole = lesson.Teaching.Investigation is { } work ? tasks + "\n\n" + Activity(work, lesson.Arabic) : tasks;
        return whole.Length <= maxLength ? new(questions, whole) : tasks.Length <= maxLength ? new(questions, tasks) : null;
    }

    /// <summary>
    /// The text of an assignment made from the parts the teacher chose: ids of questions and learning activities, the practical activity, and the homework.
    /// It has the same limits as the worksheet: nothing that waits for the teacher, and no answer.
    /// </summary>
    public static string Of(LessonDocument lesson, IReadOnlyCollection<string> items)
    {
        if (lesson.Audience != LessonAudience.Students) throw new ArgumentException("An assignment is made from the students' view of a lesson.", nameof(lesson));
        var chosen = new TeacherAssessment
        {
            Questions = lesson.Assessment.Questions.Where(x => items.Contains(x.Id)).ToList(), Activities = lesson.Assessment.Activities.Where(x => items.Contains(x.Id)).ToList()
        };
        var parts = new List<string> { chosen.StudentWorksheet(lesson.Arabic) };
        if (items.Contains(Content.LessonParts.Investigation) && lesson.Teaching.Investigation is { } work) parts.Add(Activity(work, lesson.Arabic));
        if (items.Contains(Content.LessonParts.Homework))
        {
            var tasks = Content.LessonParts.Blocks(lesson.Lesson, Content.LessonParts.Homework).Where(x => x.Item?.Check.Status != ItemStatus.NeedsReview)
                .Select(x => TeacherStudioService.WithoutMarkers(Content.LessonParts.HomeworkText(x.Text))).Where(x => x.Length > 0).ToList();
            if (tasks.Count > 0) parts.Add((lesson.Arabic ? "الواجب المنزلي" : "Homework") + "\n" + string.Join('\n', tasks.Select(x => "- " + x)));
        }
        return string.Join("\n\n", parts.Where(x => x.Length > 0));
    }

    private static string Activity(ClassInvestigation work, bool arabic)
    {
        string Say(string ar, string en) => arabic ? ar : en;
        const string line = "________________________";
        var comma = Say("، ", ", ");
        var text = new StringBuilder().AppendLine(Say("نشاط عملي", "Practical activity") + (work.Suggested ? Say(" (نشاط مقترح)", " (suggested activity)") : "")).AppendLine(work.Question);
        text.AppendLine(Say("توقعي: ", "My prediction: ") + (work.Prediction.Length > 0 ? work.Prediction + " " : "") + line);
        if (work.Materials.Count > 0) text.AppendLine(Say("المواد: ", "Materials: ") + string.Join(comma, work.Materials));
        for (var i = 0; i < work.Steps.Count; i++) text.AppendLine($"  {i + 1}. {work.Steps[i]}");
        if (work.Independent.Count > 0) text.AppendLine(Say("نغيّر: ", "We change: ") + string.Join(comma, work.Independent));
        if (work.Dependent.Count > 0) text.AppendLine(Say("نقيس: ", "We measure: ") + string.Join(comma, work.Dependent));
        if (work.Controlled.Count > 0) text.AppendLine(Say("نُبقي ثابتًا: ", "We keep the same: ") + string.Join(comma, work.Controlled));
        if (work.Columns.Count > 0)
        {
            text.AppendLine(Say("نتائجي", "My results")).AppendLine(string.Join(" | ", work.Columns.Prepend(Say("المحاولة", "Trial"))));
            for (var i = 1; i <= Trials; i++) text.AppendLine(string.Join(" | ", work.Columns.Select(_ => "______").Prepend(i.ToString())));
        }
        foreach (var task in work.Analysis) text.AppendLine("- " + task).AppendLine("  " + line);
        return text.Append(Say("استنتاجي: ", "My conclusion: ") + line).ToString();
    }
}
