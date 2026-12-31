using Orbit.Ai.Abstractions;
using Orbit.Ai.Security;

namespace Orbit.Ai.Rag;

/// <summary>Chat (Phase 5.2.5) is the floating assistant: a read-only conversation, available to every signed-in role.</summary>
/// <summary>ReportAnalysis words the figures of reports. It never goes through the lesson engine: the value exists so that it can have its own provider route and usage record.</summary>
/// <summary>Tutor is one small step of the adaptive student tutor: short labelled lines, checked claim by claim like a teacher lesson.</summary>
public enum EducationalTask { AnswerQuestion, Explain, PracticeQuestions, Hint, Summarize, TeacherLessonPlan, Chat, Tutor, ReportAnalysis }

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
    int? MaxPassages = null,
    /// <summary>Tutor only: the student explicitly approved the experimental hosted model for THIS session. Needed in addition to the
    /// source approval; without it a tutor that is routed to a hosted model does not answer (<see cref="AnswerProblem.ConsentNeeded"/>).</summary>
    bool HostedSessionApproved = false,
    /// <summary>Tutor only: the question and its answer were written from the lesson title alone, so no textbook approval is needed to judge an answer.
    /// It has no effect when the caller names a source. The account, the student's agreement and the check for personal details still count.</summary>
    bool WithoutTextbook = false,
    /// <summary>Teacher question sets only: leave out a question line with an unexpected character instead of refusing the whole set.</summary>
    bool DropUnreadableLines = false,
    /// <summary>
    /// Teacher question keys only: the independent answer is compared afterwards with the key and with the sentence of the source that states it
    /// (or with its checked calculation), so the engine returns the model's own short answer. The student solvers, which answer with a whole
    /// sentence, and the rewrite into whole sentences are left out: both made right answers look different from the key.
    /// </summary>
    bool KeyCheckedByCaller = false,
    /// <summary>
    /// Create Lesson only: what the lesson is written for. When the provider of this task can write nested JSON
    /// (<see cref="ProviderCapabilities.NestedJson"/>), the lesson is generated, checked and corrected as typed parts and returned in
    /// <see cref="AiAnswer.Lesson"/>. Any other provider answers <see cref="Input"/> in text, exactly as before.
    /// </summary>
    Lessons.LessonDesign? Design = null,
    /// <summary>
    /// This request reads learning material of a school that has not allowed external processing, so only the local model may answer it. When there is no
    /// local model the request is refused.
    /// </summary>
    bool KeepLocal = false,
    /// <summary>The caller chose <see cref="SourceIds"/> itself. Subject and grade then only describe the reader, and neither they nor the edition narrow the sources:
    /// a school's material belongs to no curriculum edition. The access rules apply as always.</summary>
    bool ChosenSources = false);

/// <summary>Exact reasons for a refused or failed request. Codes only: the pages hold the texts.</summary>
public static class AnswerProblem
{
    /// <summary>The account's role may not use the hosted model for this task.</summary>
    public const string ExternalNotAllowed = "ExternalNotAllowed";
    /// <summary>The student has not agreed yet that this tutor session is sent to the hosted model.</summary>
    public const string ConsentNeeded = "ConsentNeeded";
    /// <summary>The typed text holds an e-mail address, a phone number, an identity number or a name.</summary>
    public const string PersonalDetails = "PersonalDetails";
    /// <summary>The curriculum text is not approved for the hosted model.</summary>
    public const string TextbookNotApproved = "TextbookNotApproved";
    /// <summary>The request found a school's own document. It leaves ORBIT only when it is learning material and the school has allowed that.</summary>
    public const string SchoolMaterialPrivate = "SchoolMaterialPrivate";
    /// <summary>The hosted provider's key is missing or was refused.</summary>
    public const string ProviderKey = "ProviderKey";
    /// <summary>The hosted provider limits requests at the moment.</summary>
    public const string ProviderBusy = "ProviderBusy";
}

public enum AnswerStatus { Grounded, NoRelevantSources, ProviderUnavailable, Timeout, Cancelled, ModelMissing, Rejected, Error }

/// <param name="Cited">True when the generated text actually referenced this source marker; false for "related reading" attached by the system.</param>
public sealed record Citation(string Marker, string SourceId, string SourceTitle, int Version, int PageStart, int PageEnd,
    string? Heading, string Excerpt, bool Cited, string? RegionMetadata = null)
{
    /// <summary>The whole passage the model read; <see cref="Excerpt"/> is only its beginning. For checks on the server, never part of a response.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? Passage { get; init; }
}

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

    /// <summary>Why a request could not be answered, when that is known more exactly than <see cref="Status"/>. One of <see cref="AnswerProblem"/>.</summary>
    public string? Problem { get; init; }
    /// <summary>The code a page explains to the person: the exact problem when there is one, otherwise the status.</summary>
    public string Code => Problem ?? Status.ToString();

    /// <summary>
    /// Teacher documents in the evidence format only: the verified curriculum facts the document relies on, each with its source
    /// number and supporting passage. Kept apart from the document text (it is never exported), so callers can store the provenance.
    /// </summary>
    public IReadOnlyList<LessonEvidence>? Evidence { get; init; }

    /// <summary>What a teacher has to look at in an accepted Create lesson. Empty when nothing is open.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<ContentFinding> Findings { get; init; } = [];

    /// <summary>The lesson as checked typed parts, when it was generated as such; otherwise null.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Lessons.CheckedLesson? Lesson { get; init; }

    /// <summary>Every passage the model read, cited or not. For checks on the server, never part of a response.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<string> Passages { get; init; } = [];
}
