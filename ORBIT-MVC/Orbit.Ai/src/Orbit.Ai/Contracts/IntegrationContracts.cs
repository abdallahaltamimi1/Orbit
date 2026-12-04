using Orbit.Ai.Rag;
using Orbit.Ai.Security;

namespace Orbit.Ai.Contracts;

// ---------------------------------------------------------------------------------------------------------------
// Integration contracts for the four planned ORBIT surfaces. They are interfaces only: the host application (after
// Phase 4 is integrated) registers implementations that translate an authenticated ORBIT user into an AiPrincipal and
// delegate to RagService. Nothing here references MVC, EF Core or Orbit.Web, so the AI layer stays independently testable.
// ---------------------------------------------------------------------------------------------------------------

/// <summary>Builds the principal from the host identity. The ONLY place that knows how ORBIT claims map to AI roles.</summary>
public interface IAiPrincipalFactory { AiPrincipal Create(System.Security.Claims.ClaimsPrincipal user); }

/// <summary>Records who asked what, for admin review, quotas and abuse handling. Must not store raw student PII beyond the user id.</summary>
public interface IAiUsageLog { Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default); }
public sealed record AiUsageEntry(string UserId, string? SchoolId, AiRole Role, EducationalTask Task, AnswerStatus Status, string? Model, TimeSpan Elapsed, int SourceCount, DateTimeOffset At);

/// <summary>Per-user/per-school quota hook so plan limits (Free/Pro) can be enforced without the AI layer knowing about subscriptions.</summary>
public interface IAiQuotaPolicy { Task<bool> TryConsumeAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default); }

/// <summary>Student AI Learning: answers, explanations, hints, practice. Students never receive TeacherLessonPlan or TeacherOnly sources.</summary>
public interface IStudentAiLearningService
{
    Task<AiAnswer> AskAsync(AiPrincipal student, string question, string? subject, string? gradeLevel, CancellationToken ct = default);
    Task<AiAnswer> ExplainAsync(AiPrincipal student, string lessonTopic, string? subject, string? gradeLevel, CancellationToken ct = default);
    Task<AiAnswer> HintAsync(AiPrincipal student, string problem, string? subject, string? gradeLevel, CancellationToken ct = default);
    Task<AiAnswer> PracticeAsync(AiPrincipal student, string topic, int count, string? subject, string? gradeLevel, CancellationToken ct = default);
    Task<AiAnswer> SummarizeAsync(AiPrincipal student, string lessonTopic, string? subject, string? gradeLevel, CancellationToken ct = default);
}

/// <summary>Teacher AI Lesson Studio: drafts that a teacher reviews and may save into the existing manual Lesson Planner.</summary>
public interface ITeacherLessonStudioService
{
    Task<AiAnswer> DraftLessonPlanAsync(AiPrincipal teacher, string lessonTopic, string? subject, string? gradeLevel, CancellationToken ct = default);
    Task<AiAnswer> DraftPracticeSetAsync(AiPrincipal teacher, string topic, int count, string? subject, string? gradeLevel, CancellationToken ct = default);
}

/// <summary>School AI Assistant: school-scoped helper over the school's own approved material. Never sees other schools' data.</summary>
public interface ISchoolAiAssistantService
{
    Task<AiAnswer> AskAsync(AiPrincipal schoolAdmin, string question, CancellationToken ct = default);
}

/// <summary>Admin AI Management: sources, versions, models and health. All write operations go through AccessPolicy.CanManage.</summary>
public interface IAiAdministrationService
{
    Task<Knowledge.KnowledgeSource> RegisterSourceAsync(AiPrincipal admin, Knowledge.KnowledgeSource source, Stream content, string fileName, CancellationToken ct = default);
    Task RetireSourceAsync(AiPrincipal admin, string sourceId, CancellationToken ct = default);
    Task<IReadOnlyList<Knowledge.KnowledgeSource>> ListSourcesAsync(AiPrincipal admin, CancellationToken ct = default);
    Task<Abstractions.ProviderHealth> GetHealthAsync(AiPrincipal admin, CancellationToken ct = default);
}
