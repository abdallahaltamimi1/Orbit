using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio.General;

/// <summary>
/// A lesson that a model wrote from its title and learning objectives, because no textbook passage may be sent to the hosted model or none covers the title.
/// It has no source, so it is never called verified, and every page and document says what it is. The words are kept here, so they are the same everywhere.
/// </summary>
public static class GeneralLesson
{
    /// <summary>The open point every such lesson starts with. The teacher accepts it after reading the lesson; until then the lesson is not shared.</summary>
    public const string Finding = "GeneralLesson";
    /// <summary>Why a proposed question waits for the teacher: there is no source its answer could be confirmed from.</summary>
    public const string QuestionReason = "GeneralQuestion";

    /// <summary>The marker is stored with the lesson (<see cref="TeacherAssessment.General"/>), so no column was needed.</summary>
    public static bool Is(TeacherAiDraft draft) => TeacherAssessment.Read(draft.AssessmentJson).General;

    public static string Label(bool arabic) => arabic ? "درس عام بالذكاء الاصطناعي، غير مستند إلى كتاب" : "General AI lesson, not based on a textbook";
    public static string ShortLabel(bool arabic) => arabic ? "درس عام دون كتاب" : "general AI lesson";
    public static string Note(bool arabic) => arabic
        ? "أُعدّ هذا الدرس من عنوانه وأهدافه، وليس من كتاب معتمد. يراجعه المعلم قبل استخدامه."
        : "This lesson was prepared from its title and objectives, not from an approved textbook. The teacher reviews it before use.";
}
