using Orbit.Ai.Abstractions;
using Orbit.Ai.Security;

namespace Orbit.Ai.Rag;

/// <summary>Chat (Phase 5.2.5) is the floating assistant: a read-only conversation, available to every signed-in role.</summary>
public enum EducationalTask { AnswerQuestion, Explain, PracticeQuestions, Hint, Summarize, TeacherLessonPlan, Chat }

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
    string? CurriculumEditionId = null,
    /// <summary>Earlier messages of a chat (already bounded by the caller). They give follow-up questions their context; they never widen permissions.</summary>
    IReadOnlyList<ChatMessage>? History = null,
    /// <summary>Read only global sources (Curriculum / TeacherOnly), even if the principal could read more. Used for the platform admin's chat so it never shows a school's private material.</summary>
    bool GlobalOnly = false,
    /// <summary>Use only ONE curriculum edition in an answer (the edition of the best match), so two editions of the same book never mix.</summary>
    bool SingleEdition = false,
    /// <summary>Search terms when the generation prompt also contains task instructions. The same authorization filter still applies.</summary>
    string? RetrievalQuery = null,
    /// <summary>Prefer lesson content over contents pages, and the lesson's own pages when known. Null keeps plain ranking.</summary>
    Retrieval.PageHint? Pages = null,
    /// <summary>Longest answer to ask for. Null uses the provider's default. Long structured documents (a lesson plan) need more than a chat answer.</summary>
    int? MaxOutputTokens = null,
    /// <summary>
    /// Overrides the share of each cited sentence that must be found in its sources. The default suits answers made of facts. A teaching
    /// preparation also contains timing, activities and reflection that are not copied from a book, so it may ask for a lower bound.
    /// Null uses the configured default.
    /// </summary>
    double? MinGroundingScore = null,
    /// <summary>
    /// Teacher documents only. True when the CALLER's request names the exact structure of the document (Prepare Lesson's keyed
    /// fields), so the engine's own task text must not repeat or contradict it and the Arabic teacher rules are used. False (the default)
    /// keeps every existing prompt exactly as it was - in particular Create Lesson, whose seven-section structure lives in the engine.
    /// </summary>
    bool RequestOwnsStructure = false,
    /// <summary>
    /// Step 5. The keyed fields of a structured teacher document (Prepare Lesson). When set, and structured output is switched on
    /// (Orbit:Ai:Providers:StructuredOutput) and the provider for this task enforces JSON schemas, the provider is asked for JSON that
    /// <see cref="KeyedDocument"/> converts back into the same keyed text. Otherwise nothing changes: the request is answered in text.
    /// </summary>
    IReadOnlyList<string>? StructuredFields = null,
    /// <summary>S3 (quizzes): give the model only the best N retrieved passages. The answer-key checks retrieve the full set again, so
    /// every passage the model can quote is still available as evidence. Null keeps the usual number.</summary>
    int? MaxPassages = null);

public enum AnswerStatus { Grounded, NoRelevantSources, ProviderUnavailable, Timeout, Cancelled, ModelMissing, Rejected, Error }

/// <param name="Cited">True when the generated text actually referenced this source marker; false for "related reading" attached by the system.</param>
public sealed record Citation(string Marker, string SourceId, string SourceTitle, int Version, int PageStart, int PageEnd,
    string? Heading, string Excerpt, bool Cited, string? RegionMetadata = null);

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

    /// <summary>
    /// Teacher documents in the evidence format only: the verified curriculum facts the document relies on, each with its source
    /// number and supporting passage. Kept apart from the document text (it is never exported), so callers can store the provenance.
    /// </summary>
    public IReadOnlyList<LessonEvidence>? Evidence { get; init; }
}
