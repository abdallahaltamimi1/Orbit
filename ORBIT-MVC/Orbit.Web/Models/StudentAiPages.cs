using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Data;

namespace Orbit.Web.Models;

public sealed record StudentAiHomePage(IReadOnlyList<CurriculumRow> Curriculum,
    IReadOnlyList<AiLearningSession> History, string? VerifiedGrade, string? Status,
    IReadOnlySet<Guid> SelectableNodeIds, string? RequestedTopic = null);

/// <summary>Razor receives question prompts and options, never the stored answer keys.</summary>
public sealed record StudentAiQuestionPage(int Number, string Kind, string Prompt, IReadOnlyList<string> Options,
    string Hint, string Misconception, IReadOnlyList<LearningAttempt> Attempts, bool Solved, bool CanRetry);

public sealed record StudentAiSessionPage(AiLearningSession Session, string? Explanation,
    IReadOnlyList<LearningCitation> ExplanationCitations, string? Summary,
    IReadOnlyList<LearningCitation> SummaryCitations, IReadOnlyList<StudentAiQuestionPage> Questions,
    IReadOnlyList<LearningTurn> Turns, string? AlternativeExplanation, string? LabHref,
    bool ContentAvailable, string? Status)
{
    public static StudentAiSessionPage From(LearningPage page, string? status)
    {
        if (!page.ContentAvailable)
            return new(page.Session, null, [], null, [], [], [], null, null, false, status);
        var questions = page.State.Questions.Select(question =>
        {
            var attempts = page.State.Attempts.Where(x => x.Number == question.Number).ToList();
            return new StudentAiQuestionPage(question.Number, question.Kind, question.Prompt, question.Options,
                question.Hint, question.Misconception, attempts, attempts.Any(x => x.Correct),
                attempts.Count < 3 && attempts.All(x => !x.Correct));
        }).ToList();
        return new(page.Session, page.State.Explanation, page.State.ExplanationCitations,
            page.State.Summary, page.State.SummaryCitations, questions, page.State.Turns,
            page.State.AlternativeExplanation, page.LabHref, true, status);
    }
}
