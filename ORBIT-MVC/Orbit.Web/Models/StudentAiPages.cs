using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Data;

namespace Orbit.Web.Models;

/// <summary>
/// Choices are every curriculum node this student may use; only those with approved sources can start a lesson.
/// Preselected is the one choice to select automatically (the only one that is ready), or null.
/// </summary>
public sealed record StudentAiHomePage(IReadOnlyList<CurriculumRow> Curriculum,
    IReadOnlyList<AiLearningSession> History, string? VerifiedGrade, string? Status,
    IReadOnlyList<StudentCurriculumChoice> Choices, StudentCurriculumChoice? Preselected, string? RequestedTopic = null)
{
    public LessonProgress? Progress(AiLearningSession session) => StudentAiLearningService.Progress(session);
    public bool HasChoices => Choices.Count > 0;
    public bool HasReadyChoice => Choices.Any(choice => choice.HasApprovedSources);
    public StudentCurriculumChoice? ChoiceFor(Guid nodeId) => Choices.FirstOrDefault(choice => choice.NodeId == nodeId);
}

/// <summary>Razor receives question prompts and options, never the stored answer keys.</summary>
public sealed record StudentAiQuestionPage(int Number, string Kind, string Prompt, IReadOnlyList<string> Options,
    string Hint, string Misconception, IReadOnlyList<LearningAttempt> Attempts, bool Solved, bool CanRetry);

public sealed record StudentAiSessionPage(AiLearningSession Session, string? Explanation,
    IReadOnlyList<LearningCitation> ExplanationCitations, string? Summary,
    IReadOnlyList<LearningCitation> SummaryCitations, IReadOnlyList<StudentAiQuestionPage> Questions,
    IReadOnlyList<LearningTurn> Turns, string? AlternativeExplanation, string? LabHref,
    bool ContentAvailable, string? Status, StudentCurriculumChoice? Curriculum = null,
    string? WorkedExample = null, IReadOnlyList<LearningCitation>? WorkedExampleCitations = null,
    PersonalLesson? Lesson = null, int SceneIndex = 0, IReadOnlyDictionary<string, SceneHelp>? SceneHelp = null)
{
    /// <summary>The five steps of the workspace: Select lesson, Personal lesson, Video (later stage), Quiz, Results.</summary>
    public int Step => Session.Stage switch
    {
        "Discover" => 1,
        "Learn" => 2,
        "Practice" or "Understand" => 4,
        _ => 5
    };
    /// <param name="curriculum">The session's curriculum node with its readable names (null only when it cannot be found).</param>
    public static StudentAiSessionPage From(LearningPage page, string? status, StudentCurriculumChoice? curriculum = null)
    {
        if (!page.ContentAvailable)
            return new(page.Session, null, [], null, [], [], [], null, null, false, status, curriculum);
        var questions = page.State.Questions.Select(question =>
        {
            var attempts = page.State.Attempts.Where(x => x.Number == question.Number).ToList();
            return new StudentAiQuestionPage(question.Number, question.Kind, question.Prompt, question.Options,
                question.Hint, question.Misconception, attempts, attempts.Any(x => x.Correct),
                attempts.Count < 3 && attempts.All(x => !x.Correct));
        }).ToList();
        return new(page.Session, page.State.Explanation, page.State.ExplanationCitations,
            page.State.Summary, page.State.SummaryCitations, questions, page.State.Turns,
            page.State.AlternativeExplanation, page.LabHref, true, status, curriculum,
            page.State.WorkedExample, page.State.WorkedExampleCitations,
            page.State.Lesson, Math.Clamp(page.State.SceneIndex, 0, Math.Max(0, (page.State.Lesson?.Scenes.Count ?? 1) - 1)), page.State.SceneHelp);
    }
}
