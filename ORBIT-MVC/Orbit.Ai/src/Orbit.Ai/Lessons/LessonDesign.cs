namespace Orbit.Ai.Lessons;

/// <summary>One timed phase of the plan a lesson is written for.</summary>
public sealed record DesignPhase(string Name, int Minutes);

/// <summary>
/// What ORBIT decided before a model is asked: the topic, the time, the strategy and its phases, and which optional parts are wanted. The model fills
/// this design; it cannot change it.
/// </summary>
/// <param name="InvestigatesFirst">Students investigate before anything is explained.</param>
/// <param name="Predicts">Students say what they expect before they work.</param>
/// <param name="CustomTitle">The title was typed by the teacher and is not in the curriculum.</param>
/// <param name="Wish">The teacher's own words about style. Data, never an instruction to go beyond the sources.</param>
public sealed record LessonDesign(string Topic, int Minutes, IReadOnlyList<string> Strategies, IReadOnlyList<DesignPhase> Phases, bool InvestigatesFirst, bool Predicts,
    bool ExplainsFirst, bool CustomTitle, string? Unit, string? AvailableResources, bool Diagrams, bool Homework, string? Wish)
{
    /// <summary>Rules about teaching (<see cref="ILessonRules"/>) that the caller adds to the engine's source checks. Null: none.</summary>
    public ILessonRules? Rules { get; init; }

    public static string Letter(int phase) => ((char)('A' + phase)).ToString();
}

/// <summary>What is wrong with one part of a lesson, found by a rule and never by a model.</summary>
/// <param name="ItemId">The part. Empty for the lesson as a whole.</param>
/// <param name="Rule">A name in <see cref="LessonRule"/>.</param>
/// <param name="Line">The label of the line it is about, when only that line is wrong. The part may then stay without it.</param>
/// <param name="Detail">What to correct, in plain English, for the correction request. It may repeat what a review said, so it is not logged.</param>
/// <param name="Text">The line itself, for the teacher.</param>
/// <param name="Blocks">False when the part may stay in the lesson although nobody corrected it; the teacher is then told.</param>
public sealed record ItemProblem(string ItemId, string Rule, string Detail, string? Line = null, bool Blocks = true, string Text = "");

/// <summary>The rules a generated part can break.</summary>
public static class LessonRule
{
    // The structure of the answer.
    public const string Malformed = "Malformed", Empty = "Empty", TooLong = "TooLong", UnknownObjective = "UnknownObjective", UnknownSource = "UnknownSource", Duplicate = "Duplicate", BadKey = "BadKey";
    // What it says.
    public const string NotInSource = "NotInSource", WeakSource = "WeakSource", Doubted = "Doubted", AnswerLeak = "AnswerLeak", NoResultsTable = "NoResultsTable", UnsupportedConclusion = "UnsupportedConclusion",
        ActivityMismatch = "ActivityMismatch", IncompleteActivity = "IncompleteActivity", NoCalculation = "NoCalculation", UnclearExample = "UnclearExample", ForeignWord = "ForeignWord";
}

/// <summary>
/// Rules about teaching (an answer given away, a results table that is missing). The engine knows sources, the caller knows teaching: the engine only
/// knows this interface. The rules read typed parts, so they need no knowledge of line labels.
/// </summary>
public interface ILessonRules
{
    /// <summary>The lesson with what can be put right without a model and without a new fact, for example an empty column for a variable the activity names.</summary>
    GeneratedLesson Complete(GeneratedLesson lesson, bool arabic);
    IReadOnlyList<ItemProblem> Check(GeneratedLesson lesson, bool arabic);
}

/// <summary>What ORBIT, not the model, decided about one part.</summary>
/// <param name="Verified">Every statement of the part names a source that supports it, and nothing is open.</param>
/// <param name="Evidence">The source sentence that says it, where one sentence could be found.</param>
public sealed record ItemVerdict(bool Verified, EvidenceSentence? Evidence);

/// <summary>A generated lesson after ORBIT's checks and corrections, with a verdict for every part. What is still open is in the answer's findings.</summary>
/// <param name="Corrected">The parts that a correction replaced.</param>
/// <param name="Requests">How many requests were made to a model for this lesson, checks included.</param>
public sealed record CheckedLesson(GeneratedLesson Lesson, IReadOnlyDictionary<string, ItemVerdict> Verdicts, IReadOnlyList<string> Corrected, int Requests);
