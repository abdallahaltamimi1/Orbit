namespace Orbit.Web.Data;

public sealed record LessonWorksheetAssignmentDraft(string Title, string Instructions)
{
    public static LessonWorksheetAssignmentDraft? FromPlan(LessonPlan plan)
    {
        if (string.IsNullOrWhiteSpace(plan.Worksheet)) return null;
        const string prefix = "ورقة عمل: ";
        var title = prefix + plan.Topic.Trim();
        return new(title[..Math.Min(title.Length, 160)], plan.Worksheet.Trim());
    }

    /// <summary>
    /// The worksheet of a teacher's AI lesson draft (questions and activities, never the answer key), in the draft's own language.
    /// Null when the draft has no questions or activities yet.
    /// </summary>
    public static LessonWorksheetAssignmentDraft? FromAiDraft(TeacherAiDraft draft)
    {
        var assessment = Orbit.Web.Ai.TeacherStudio.TeacherAssessment.Read(draft.AssessmentJson);
        if (assessment.IsEmpty) return null;
        var arabic = draft.Language == "ar";
        var title = (arabic ? "ورقة عمل: " : "Worksheet: ") + draft.Topic.Trim();
        var instructions = assessment.StudentWorksheet(arabic);
        return instructions.Length > 8000 ? null : new(title[..Math.Min(title.Length, 160)], instructions);
    }
}
