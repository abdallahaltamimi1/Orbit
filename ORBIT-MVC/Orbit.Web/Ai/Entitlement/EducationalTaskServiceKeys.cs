using Orbit.Ai.Rag;

namespace Orbit.Web.Ai.Entitlement;

/// <summary>
/// The one place that maps the AI engine's <see cref="EducationalTask"/> to the commercial system's
/// <c>ai.ServicePricing.ServiceKey</c> string. Only a task with a row here CAN ever be credit-metered -
/// everything else is deliberately left unmapped, the same way Exam/Presentation/FileAnalysis generation are
/// deliberately never seeded in <c>CommercialFixture</c> (no row means "never purchasable or chargeable", not
/// "free forever" and not "blocked"): it simply stays under whichever environment-based <c>IAiQuotaPolicy</c>
/// already governs it, unaffected by this mapping.
///
/// Today: Chat, Explain, PracticeQuestions and TeacherLessonPlan match the four services already priced in
/// <c>ai.ServicePricing</c> (Chat/Explain/Practice/LessonPrep). AnswerQuestion, Hint and Summarize - all real,
/// already-used sub-steps of Student Learning - have no mapping yet. Adding one is a product/pricing decision
/// for an Admin (a new <c>ai.ServicePricing</c> row), not a code change here.
/// </summary>
public static class EducationalTaskServiceKeys
{
    public static string? ServiceKeyFor(EducationalTask task) => task switch
    {
        EducationalTask.Chat => "Chat",
        EducationalTask.Explain => "Explain",
        // A tutor explanation is an explanation. The tutor's free steps (checking answers, next questions) are never confirmed as a use.
        EducationalTask.Tutor => "Explain",
        EducationalTask.PracticeQuestions => "Practice",
        EducationalTask.TeacherLessonPlan => "LessonPrep",
        _ => null
    };
}
