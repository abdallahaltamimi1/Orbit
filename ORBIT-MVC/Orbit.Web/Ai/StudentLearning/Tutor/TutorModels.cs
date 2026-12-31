namespace Orbit.Web.Ai.StudentLearning.Tutor;

/// <summary>
/// "Orbit:Ai:Tutor". The numbers behind the estimated understanding and the limits of one session. Mastery is always an estimate from the
/// student's answers; it is never written to grades.
/// </summary>
public sealed class TutorOptions
{
    public const string SectionName = "Orbit:Ai:Tutor";
    /// <summary>How many of the latest answers of a concept count.</summary>
    public int AnswerWindow { get; set; } = 8;
    /// <summary>With fewer counted answers the page says "not enough evidence".</summary>
    public int MinAnswers { get; set; } = 3;
    /// <summary>What a correct answer after a hint is worth (1 = the same as without a hint).</summary>
    public double HintCredit { get; set; } = 0.5;
    /// <summary>Longest answer to ask the model for, in tokens. Short on purpose: one idea at a time.</summary>
    public int MaxOutputTokens { get; set; } = 550;
    public int MaxConcepts { get; set; } = 6;
    /// <summary>Correct answers in a row, without help and at the current level, before the next question becomes harder.</summary>
    public int AnswersToRaiseLevel { get; set; } = 2;
    /// <summary>After this many wrong answers in a row the student may leave an idea that is not corrected yet.</summary>
    public int WrongBeforeLeaving { get; set; } = 3;
}

/// <summary>The tutor's part of a learning session, stored in the session's StateJson. Expected answers never leave the server while a question is open.</summary>
public sealed class TutorState
{
    public List<TutorConcept> Concepts { get; set; } = [];
    public string Current { get; set; } = "";
    public List<TutorStep> Steps { get; set; } = [];
    public List<TutorQuestion> Questions { get; set; } = [];
    public List<TutorAnswerRecord> Answers { get; set; } = [];
    /// <summary>The last turn ids, so a repeated click or a retried request does not answer twice.</summary>
    public List<string> Turns { get; set; } = [];
    /// <summary>The last answer was wrong: "continue" explains again before it asks again.</summary>
    public bool ExplainAgain { get; set; }
    public int WrongInRow { get; set; }
    public bool Completed { get; set; }
    /// <summary>The student approved the experimental hosted model for this session. The engine still checks the account and every source.</summary>
    public bool Experimental { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    /// <summary>The lesson is led idea by idea: after a right answer "continue" goes to the next idea, and after the last one to the summary.</summary>
    public bool Guided { get; set; }
    /// <summary>The titles of the ideas that follow, in teaching order. Null until the first step has made the plan.</summary>
    public List<string>? Upcoming { get; set; }
}

public sealed class TutorConcept
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The title of the lesson when this concept is one idea of it, otherwise null.</summary>
    public string? Lesson { get; set; }
    /// <summary>The name with its lesson: "the pair of forces" alone does not say which law it belongs to.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Subject => Lesson is null ? Name : Lesson + ": " + Name;
    /// <summary>The student answered this idea correctly and moved on.</summary>
    public bool Passed { get; set; }
    /// <summary>What the student said is unclear, in the student's words. Null when the student gave only a topic.</summary>
    public string? Doubt { get; set; }
    /// <summary>Difficulty of the next question: 1 direct, 2 rearranged or applied, 3 harder.</summary>
    public int Level { get; set; } = 1;
    /// <summary>Relations ("F = m a") the verified explanation states: ORBIT can write and mark calculation questions for them itself.</summary>
    public List<string> Relations { get; set; } = [];
    /// <summary>Every wrong idea found in this concept. The newest one that is not corrected decides what is explained and asked next.</summary>
    public List<TutorMisconception> Misconceptions { get; set; } = [];
}

/// <summary>
/// One wrong idea, tied to the question whose answer showed it. It is kept until the student answers a new question about the SAME idea
/// correctly and without help. It describes the idea, never the student. Fields that an older session does not have stay empty.
/// </summary>
public sealed class TutorMisconception
{
    public string Id { get; set; } = "";
    public string ConceptId { get; set; } = "";
    /// <summary>The exact point of the lesson ("third-size"), see <see cref="TutorPoint"/>. Null when ORBIT does not know the idea.</summary>
    public string? Point { get; set; }
    /// <summary>The wrong idea as one full claim: "the heavier object exerts the larger force".</summary>
    public string? Statement { get; set; }
    /// <summary>What the student wrote, and the wrong reasoning behind it in the judge's words (null when the answer gave no reason).</summary>
    public string StudentAnswer { get; set; } = "";
    public string? Reasoning { get; set; }
    /// <summary>The scientific understanding that has to replace the wrong idea.</summary>
    public string Understanding { get; set; } = "";
    /// <summary>Every question that checked this idea, and the step numbers of the examples given for it.</summary>
    public List<string> QuestionIds { get; set; } = [];
    public List<int> ExampleSteps { get; set; } = [];
    /// <summary>Correct answers without help so far. A calculation or a repeated question alone does not show that the idea is understood.</summary>
    public int RightChecks { get; set; }
    /// <summary>Open, Rechecking (answered correctly once, not yet proven) or Corrected.</summary>
    public string Status => Corrected ? "Corrected" : RightChecks > 0 ? "Rechecking" : "Open";
    public string QuestionId { get; set; } = "";
    public string Question { get; set; } = "";
    /// <summary>The verified correct answer to <see cref="Question"/>.</summary>
    public string Expected { get; set; } = "";
    /// <summary>The wrong idea in words, or null when the answer was wrong without showing one.</summary>
    public string? Gap { get; set; }
    /// <summary>The two quantities and the constant one, when ORBIT can read them. Then it can write a comparison about exactly this idea.</summary>
    public TutorIdea? Idea { get; set; }
    /// <summary>For a calculation: its relation and what was asked for.</summary>
    public string? Relation { get; set; }
    public string? Unknown { get; set; }
    public int Level { get; set; } = 1;
    public int WrongAnswers { get; set; } = 1;
    public bool Corrected { get; set; }
    public DateTimeOffset FoundAt { get; set; }
}

/// <summary>Kind: Explain, Example, Question, Feedback, Reteach, Summary, StudentQuestion, TutorAnswer, NotCovered.</summary>
public sealed record TutorStep(int Number, string Concept, string Kind, string Text, List<LearningCitation> Citations, string? QuestionId,
    TutorFeedback? Feedback, DateTimeOffset At, string? Model = null);

/// <summary>Result: Correct, Partly, Incorrect, NotAssessed. Given is what the student answered.</summary>
public sealed record TutorFeedback(string Result, string Explanation, string? Gap, string? CorrectAnswer, string? Given = null);

public sealed class TutorQuestion
{
    public string Id { get; set; } = "";
    public string Concept { get; set; } = "";
    /// <summary>"short" (own words), "num" (a calculation ORBIT marks itself) or "reflect" (own words, not scored).</summary>
    public string Kind { get; set; } = "short";
    public string Prompt { get; set; } = "";
    public int Level { get; set; } = 1;
    public string Expected { get; set; } = "";
    public string? Hint { get; set; }
    /// <summary>The choices in the order they are shown, or empty for a typed answer. One of them is <see cref="Expected"/>.</summary>
    public List<string> Options { get; set; } = [];
    /// <summary>Why the expected answer is right, in one sentence.</summary>
    public string? Why { get; set; }
    /// <summary>For "num": the full working, shown when the question is closed.</summary>
    public string? Working { get; set; }
    /// <summary>For "num": the result of the usual wrong operation (with the unit), and what it shows.</summary>
    public string? SlipValue { get; set; }
    public string? SlipText { get; set; }
    /// <summary>For "num": the relation and the quantity asked for, or the idea a comparison checks.</summary>
    public string? Relation { get; set; }
    public string? Unknown { get; set; }
    public TutorIdea? Idea { get; set; }
    /// <summary>The misconception this question checks again.</summary>
    public string? Reassesses { get; set; }
    /// <summary>The exact point this question checks, when ORBIT wrote it for that point.</summary>
    public string? Point { get; set; }
    /// <summary>The student saw this question and its answer before.</summary>
    public bool Repeated { get; set; }
    public bool Hinted { get; set; }
    public int Tries { get; set; }
    public bool Closed { get; set; }
    public bool Scored => Kind != "reflect";
}

/// <summary>One answer as evidence. Only a <see cref="Counted"/> answer changes the estimate (a first partly correct try does not).</summary>
public sealed record TutorAnswerRecord(string QuestionId, string Concept, int Level, string Given, string Result, bool Hinted, bool Counted, string? Gap, DateTimeOffset At);

// ---- What the browser receives ---------------------------------------------------------------------------------------------------------

/// <summary>One action of the student. TurnId is a new GUID per click; Version is the last <see cref="TutorView.Version"/>.</summary>
public sealed record TutorTurn(Guid TurnId, string? Version, string? Action, string? Text, string? QuestionId);
public sealed record TutorStart(Guid NodeId, string? Topic, string? Doubt, string? Language, bool Experimental = false, string? Prior = null);

/// <param name="Upcoming">The titles of the ideas that follow.</param>
/// <param name="Html">Texts with formulas, units or source markers as encoded HTML, by their plain text. Texts without them are not listed.</param>
/// <param name="Next">What "Continue" does: Reteach, Question, Idea or Summary. Null while a question is open.</param>
public sealed record TutorView(Guid SessionId, string Topic, string Language, string Version, string State, string? CurrentConcept,
    IReadOnlyList<TutorConceptView> Concepts, IReadOnlyList<TutorStepView> Steps, IReadOnlyList<string> AllowedActions, string? Suggestion, string MasteryNote, bool Experimental,
    IReadOnlyDictionary<string, string>? Labels = null, IReadOnlyList<string>? Upcoming = null, string? Next = null, bool General = false, IReadOnlyDictionary<string, string>? Html = null);
public sealed record TutorConceptView(string Key, string Name, string Status, int Level, TutorMastery Mastery, IReadOnlyList<TutorMisconceptionView>? Misconceptions = null, IReadOnlyList<string>? Relations = null);
/// <summary>Status: Open, Rechecking, Corrected. Text is null when no wrong idea could be named.</summary>
public sealed record TutorMisconceptionView(string Id, string? Text, string Status);
/// <summary>Level: NotEnoughEvidence, Developing, Good, Strong. Percent is null without enough evidence.</summary>
public sealed record TutorMastery(string Level, int? Percent, int Answers, int Correct, bool Understood);
/// <summary>Model: which model wrote (or judged) this step. Null when ORBIT made it without a model.</summary>
public sealed record TutorStepView(int Number, string Concept, string Kind, string Text, IReadOnlyList<LearningCitation> Citations,
    TutorQuestionView? Question, TutorFeedback? Feedback, DateTimeOffset At, string? Model);
public sealed record TutorQuestionView(string Id, string Kind, string Prompt, int Level, bool Scored, bool Open, string? Hint, IReadOnlyList<string>? Options = null);
public sealed record TutorSessionSummary(Guid SessionId, string Topic, string Language, string State, IReadOnlyList<TutorConceptView> Concepts,
    int Answers, int Correct, DateTimeOffset StartedAt, DateTimeOffset LastActivityAt);
