using Orbit.Ai.Security;

namespace Orbit.Ai.Rag;

public enum EducationalTask { AnswerQuestion, Explain, PracticeQuestions, Hint, Summarize, TeacherLessonPlan }

public sealed record AiRequest(
    AiPrincipal Principal,
    EducationalTask Task,
    string Input,
    string? Subject = null,
    string? GradeLevel = null,
    /// <summary>"ar", "en" or null to follow the language of <see cref="Input"/>.</summary>
    string? ResponseLanguage = null,
    IReadOnlyCollection<string>? SourceIds = null,
    int Count = 3,
    string? Model = null,
    string? CurriculumEditionId = null);

public enum AnswerStatus { Grounded, NoRelevantSources, ProviderUnavailable, Timeout, Cancelled, ModelMissing, Rejected, Error }

/// <param name="Cited">True when the generated text actually referenced this source marker; false for "related reading" attached by the system.</param>
public sealed record Citation(string Marker, string SourceId, string SourceTitle, int Version, int PageStart, int PageEnd, string? Heading, string Excerpt, bool Cited);

public sealed record AiAnswer(
    AnswerStatus Status,
    string Text,
    IReadOnlyList<Citation> Citations,
    string Language,
    string? Model,
    TimeSpan Elapsed,
    string RetrievalMode,
    double TermCoverage,
    IReadOnlyList<string> Warnings,
    double? GroundingScore = null)
{
    public bool IsSuccess => Status == AnswerStatus.Grounded;
}
