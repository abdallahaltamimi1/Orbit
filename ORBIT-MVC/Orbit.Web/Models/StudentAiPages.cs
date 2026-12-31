using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Data;

namespace Orbit.Web.Models;

/// <summary>
/// What the setup dialog sends. A student chooses a grade with its subject (Place = "grade|subject") and writes a title; the controller finds the
/// curriculum node. NodeId is still accepted from pages that already know the lesson.
/// </summary>
public sealed class LessonSetup
{
    public const string LearnTogether = "Together", Explanation = "Smart", Review = "QuickReview";
    public static readonly string[] Ways = [LearnTogether, Explanation, Review];

    public Guid? NodeId { get; set; }
    public string? Place { get; set; }
    public string? Subject { get; set; }
    public string? Topic { get; set; }
    /// <summary>One of <see cref="Ways"/>, or an older mode of the learning service.</summary>
    public string? Mode { get; set; }
    public string? Prior { get; set; }
    public string? LessonLanguage { get; set; }
    public string? Length { get; set; }
    public bool Together => Mode == LearnTogether;
    /// <summary>Interactive learning is an ordinary learning session that the adaptive tutor leads.</summary>
    public string? LessonMode => Together ? Explanation : Mode;
}

/// <summary>What another ORBIT page already asked the student: it is filled in and the setup dialog opens at once.</summary>
public sealed record LessonRequest(string? Topic, string? Subject, string? Prior);

/// <summary>
/// Choices are every active curriculum node, whatever the student's grade or school; only those that can start a lesson are offered.
/// </summary>
public sealed record StudentAiHomePage(IReadOnlyList<AiLearningSession> History, string? VerifiedGrade, string? Status,
    IReadOnlyList<StudentCurriculumChoice> Choices, LessonRequest Request)
{
    /// <summary>Why the last lesson did not start. Set only for a page without JavaScript; the script receives it as the answer of its request.</summary>
    public TopicFeedback? Feedback { get; init; }
    public LessonProgress? Progress(AiLearningSession session) => StudentAiLearningService.Progress(session);
    public TutorOverview? Tutoring(AiLearningSession session) => StudentAiLearningService.Tutoring(session);
    /// <summary>One entry per grade and subject, the student's own grade first.</summary>
    public IReadOnlyList<StudentCurriculumChoice> Places { get; } = Choices.Where(choice => choice.HasApprovedSources).DistinctBy(choice => (choice.GradeCode, choice.SubjectCode))
        .OrderByDescending(choice => choice.GradeCode == VerifiedGrade).ToList();
    /// <summary>The place to select first: the asked subject, or the only subject, of the student's own grade; otherwise the only place there is. Null when the student has to choose.</summary>
    public StudentCurriculumChoice? Preselected
    {
        get
        {
            var own = Places.Where(place => place.GradeCode == VerifiedGrade).ToList();
            var asked = (own.Count > 0 ? own : Places).Where(place => place.SubjectCode == Request.Subject).ToList();
            return asked.Count == 1 ? asked[0] : own.Count == 1 ? own[0] : Places.Count == 1 ? Places[0] : null;
        }
    }
    public bool HasChoices => Choices.Count > 0;
    public bool HasReadyChoice => Choices.Any(choice => choice.HasApprovedSources);
    /// <summary>The student's own grade has no approved book yet, while other grades do.</summary>
    public bool OwnGradeNotReady => VerifiedGrade is not null && HasReadyChoice && !Choices.Any(choice => choice.HasApprovedSources && choice.GradeCode == VerifiedGrade);
}

/// <summary>Razor receives question prompts and options, never the stored answer key of a question that can still be answered.</summary>
public sealed record StudentAiQuestionPage(int Number, string Kind, string Prompt, IReadOnlyList<string> Options,
    string Hint, string Misconception, IReadOnlyList<LearningAttempt> Attempts, bool Solved, bool CanRetry)
{
    /// <summary>The correct answer, why it is right (a sentence of the lesson) and the idea it belongs to. Null while the question is open.</summary>
    public string? Answer { get; init; }
    public string? Why { get; init; }
    public string? Idea { get; init; }
    public int TriesLeft => CanRetry ? StudentAiLearningService.PracticeTries - Attempts.Count : 0;
    /// <summary>Whether the student chose this option (numbered from 1) in a wrong attempt.</summary>
    public bool WrongChoice(int number) => Attempts.Any(attempt => !attempt.Correct && attempt.GivenAnswer == number.ToString());
}

public sealed record StudentAiSessionPage(AiLearningSession Session, string? Explanation,
    IReadOnlyList<LearningCitation> ExplanationCitations, string? Summary,
    IReadOnlyList<LearningCitation> SummaryCitations, IReadOnlyList<StudentAiQuestionPage> Questions,
    IReadOnlyList<LearningTurn> Turns, string? AlternativeExplanation, string? LabHref,
    bool ContentAvailable, string? Status, StudentCurriculumChoice? Curriculum = null,
    string? WorkedExample = null, IReadOnlyList<LearningCitation>? WorkedExampleCitations = null,
    PersonalLesson? Lesson = null, int SceneIndex = 0, IReadOnlyDictionary<string, SceneHelp>? SceneHelp = null, bool General = false,
    TutorOverview? Tutoring = null, IReadOnlyList<PracticeResult>? EarlierPractice = null)
{
    /// <summary>Where the school's material and ORBIT's curriculum disagree about this lesson.</summary>
    public IReadOnlyList<Orbit.Web.Ai.Materials.SourceDifference> Differences { get; init; } = [];
    /// <summary>Every practice question is solved or has no attempts left.</summary>
    public bool PracticeFinished => Questions.Count > 0 && Questions.All(question => !question.CanRetry);
    public int Solved => Questions.Count(question => question.Solved);
    public int Percent => Questions.Count == 0 ? 0 : (int)Math.Round(100.0 * Solved / Questions.Count);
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
            var open = attempts.Count < StudentAiLearningService.PracticeTries && attempts.All(x => !x.Correct);
            return new StudentAiQuestionPage(question.Number, question.Kind, question.Prompt, question.Options,
                question.Hint, question.Misconception, attempts, attempts.Any(x => x.Correct),
                open)
            {
                Answer = open ? null : PracticeReview.Answer(question),
                Why = open ? null : PracticeReview.Why(page.State, question),
                Idea = open ? null : PracticeReview.Idea(page.State, question)
            };
        }).ToList();
        return new(page.Session, page.State.Explanation, page.State.ExplanationCitations,
            page.State.Summary, page.State.SummaryCitations, questions, page.State.Turns,
            page.State.AlternativeExplanation, page.LabHref, true, status, curriculum,
            page.State.WorkedExample, page.State.WorkedExampleCitations,
            page.State.Lesson, Math.Clamp(page.State.SceneIndex, 0, Math.Max(0, (page.State.Lesson?.Scenes.Count ?? 1) - 1)), page.State.SceneHelp, page.State.General,
            StudentAiLearningService.Tutoring(page.State), page.State.PracticeHistory) { Differences = page.State.Differences ?? [] };
    }
}
