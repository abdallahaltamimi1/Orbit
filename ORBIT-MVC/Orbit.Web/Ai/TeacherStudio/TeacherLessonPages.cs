namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// The saved lesson page (preview, edit, download) with the readable names and the state of the official Word template.
/// <c>UnitTitle</c> is the curriculum Unit's name for an Official lesson, or the teacher's own typed unit for a Custom one; null when
/// neither is known. <c>SectionName</c>, <c>Period</c> and <c>Attendance</c> come from the teacher's real teaching assignment, the
/// real published timetable and real recorded attendance (see TeacherAiStudioController.DeliveryContextAsync) - every one is null
/// until the underlying real fact exists.
/// </summary>
public sealed record TeacherDraftView(TeacherStudioPage Page, string SubjectName, string GradeName, PreparationTemplateStatus Template,
    string? UnitTitle, string? SectionName = null, (byte Day, byte Period)? Period = null, (int Present, int Absent, int Late)? Attendance = null,
    IReadOnlyList<LessonShareTarget>? ShareTargets = null, Guid? SharedChannelId = null)
{
    /// <summary>A created lesson only: whether its present content is approved, which of its two pages is shown, and its official preparation.</summary>
    public bool Approved { get; init; }
    public bool ShowDocuments { get; init; }
    public PreparationState? Preparation { get; init; }
    /// <summary>The lesson as its documents show it, without the parts the teacher left out.</summary>
    public TeacherStudioPage? Documents { get; init; }
};

/// <summary>
/// One of the two lesson forms. <c>Template</c> (the status for the selected language) and <c>TemplatesByLanguage</c> (Arabic and English,
/// so the page can follow the teacher's language choice) are set only for Prepare Lesson. <c>Form</c> holds what the teacher typed before a failed
/// submission (or the defaults), so the page can show it again.
/// </summary>
public sealed record TeacherLessonFormPage(string Workflow, LessonCatalog Catalog, TeacherStudioFormState Form, string? Status,
    PreparationTemplateStatus? Template, string DefaultLanguage,
    IReadOnlyDictionary<string, PreparationTemplateStatus>? TemplatesByLanguage = null);
