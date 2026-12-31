namespace Orbit.Web.Data;

public sealed record LessonWorksheetAssignmentDraft(string Title, string Instructions)
{
    /// <summary>The longest instructions an assignment can hold.</summary>
    private const int MaxInstructions = 8000;

    public static LessonWorksheetAssignmentDraft? FromPlan(LessonPlan plan)
    {
        if (string.IsNullOrWhiteSpace(plan.Worksheet)) return null;
        const string prefix = "ورقة عمل: ";
        var title = prefix + plan.Topic.Trim();
        return new(title[..Math.Min(title.Length, 160)], plan.Worksheet.Trim());
    }

    /// <summary>
    /// The worksheet of a teacher's AI lesson draft (questions and activities, never the answer key), in the draft's own language.
    /// Null when the draft has no questions or activities that may be sent to students.
    /// </summary>
    /// <param name="items">The questions, activities and other parts the teacher chose (their ids, or a name of <see cref="Orbit.Web.Ai.TeacherStudio.Content.LessonParts"/>). Null for the whole worksheet.</param>
    public static LessonWorksheetAssignmentDraft? FromAiDraft(TeacherAiDraft draft, IReadOnlyCollection<string>? items = null)
    {
        if (items is not null && draft.Workflow == "Create") return FromItems(draft, items);
        // A lesson's worksheet is made from its canonical model. A preparation has none; its questions are its own.
        var instructions = draft.Workflow == "Create"
            ? Orbit.Web.Ai.TeacherStudio.LessonWorksheet.Of(Orbit.Web.Ai.TeacherStudio.Model.LessonDocument.Of(draft, Orbit.Web.Ai.TeacherStudio.Model.LessonAudience.Students), MaxInstructions)?.Text
            : Orbit.Web.Ai.TeacherStudio.TeacherAssessment.Read(draft.AssessmentJson).ForStudents() is { IsEmpty: false } own ? own.StudentWorksheet(draft.Language == "ar") : null;
        if (instructions is null || instructions.Length > MaxInstructions) return null;
        var arabic = draft.Language == "ar";
        var title = (arabic ? "ورقة عمل: " : "Worksheet: ") + draft.Topic.Trim();
        return new(title[..Math.Min(title.Length, 160)], instructions);
    }

    private static LessonWorksheetAssignmentDraft? FromItems(TeacherAiDraft draft, IReadOnlyCollection<string> items)
    {
        var lesson = Orbit.Web.Ai.TeacherStudio.Model.LessonDocument.Of(draft, Orbit.Web.Ai.TeacherStudio.Model.LessonAudience.Students);
        if (Orbit.Web.Ai.TeacherStudio.LessonWorksheet.Of(lesson, items) is not { Length: > 0 and <= MaxInstructions } instructions) return null;
        var homework = items.All(x => x == Orbit.Web.Ai.TeacherStudio.Content.LessonParts.Homework);
        var title = (homework ? lesson.Arabic ? "الواجب المنزلي: " : "Homework: " : lesson.Arabic ? "ورقة عمل: " : "Worksheet: ") + draft.Topic.Trim();
        return new(title[..Math.Min(title.Length, 160)], instructions);
    }
}
