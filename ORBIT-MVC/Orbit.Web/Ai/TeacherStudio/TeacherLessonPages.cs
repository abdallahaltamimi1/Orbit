namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>The saved lesson page (preview, edit, download) with the readable names and the state of the official Word template.</summary>
public sealed record TeacherDraftView(TeacherStudioPage Page, string SubjectName, string GradeName, PreparationTemplateStatus Template);

/// <summary>
/// One of the two lesson forms. <c>Template</c> is set only for Prepare Lesson. <c>Form</c> holds what the teacher typed before a failed
/// submission (or the defaults), so the page can show it again.
/// </summary>
public sealed record TeacherLessonFormPage(string Workflow, LessonCatalog Catalog, TeacherStudioFormState Form, string? Status,
    PreparationTemplateStatus? Template, string DefaultLanguage);
