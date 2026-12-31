using System.Text.RegularExpressions;
using Orbit.Ai.Rag;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>Only the server reads this JSON. Correct answers are never copied into a browser model.</summary>
public sealed class LearningState
{
    /// <summary>True when this session is written from the lesson title, without a textbook. Decided by its first text and never changed, so a session is always
    /// one or the other and the page can say which.</summary>
    public bool General { get; set; }
    /// <summary>The proof that the topic is part of the curriculum. Null for sessions from before this check; they are checked before their next text.</summary>
    public Validation.TopicCheck? Topic { get; set; }
    /// <summary>What the student said they know before the lesson, see <see cref="PriorKnowledge"/>. Null for sessions made without this choice.</summary>
    public string? Prior { get; set; }
    /// <summary>The student ticked the agreement for interactive learning in the setup dialog of this session. It is never assumed.</summary>
    public bool TutorAgreed { get; set; }
    public string? Explanation { get; set; }
    public List<LearningCitation> ExplanationCitations { get; set; } = [];
    public string? Summary { get; set; }
    public List<LearningCitation> SummaryCitations { get; set; } = [];
    public List<LearningQuestion> Questions { get; set; } = [];
    public List<LearningAttempt> Attempts { get; set; } = [];
    /// <summary>The results of earlier practice sets of this lesson.</summary>
    public List<PracticeResult> PracticeHistory { get; set; } = [];
    public List<LearningTurn> Turns { get; set; } = [];
    public List<LearningSourceStamp> Sources { get; set; } = [];
    public const int MaxDifferences = 5;
    /// <summary>Where the school's material and ORBIT's curriculum say different things about this lesson. Null when nothing was found.</summary>
    public List<Materials.SourceDifference>? Differences { get; set; }
    public string? AlternativeExplanation { get; set; }
    /// <summary>One solved example taken from the approved sources (asked for on demand from the Learn stage).</summary>
    public string? WorkedExample { get; set; }
    public List<LearningCitation> WorkedExampleCitations { get; set; } = [];
    /// <summary>The personal lesson (structured scenes, or the clearly labelled fallback). Null for sessions made before Stage 4.</summary>
    public PersonalLesson? Lesson { get; set; }
    /// <summary>The scene the student last had open: where "continue" resumes.</summary>
    public int SceneIndex { get; set; }
    /// <summary>Simpler explanations asked for on single scenes, by scene id.</summary>
    public Dictionary<string, SceneHelp> SceneHelp { get; set; } = [];
    /// <summary>The lesson's current AI quiz (keys, explanations and evidence stay here, on the server). A new quiz replaces it; the
    /// attempts at earlier quizzes keep their own snapshots in ai.LearningQuizAttempts.</summary>
    public LearningQuiz? Quiz { get; set; }
    /// <summary>How many quizzes this lesson has had (the next quiz's number is this plus one).</summary>
    public int QuizCount { get; set; }
    /// <summary>When the student started the current attempt (set by "start", cleared by submission and by a new quiz).</summary>
    public DateTimeOffset? QuizAttemptStartedAt { get; set; }
    /// <summary>The adaptive tutor of this session, when the student has used it.</summary>
    public Tutor.TutorState? Tutor { get; set; }
}

/// <summary>A verified quiz: only questions whose keys passed every check (see RagService.CheckQuizAsync). <see cref="Requested"/> is
/// how many were asked for, so the page can say "3 of 5 questions could be verified".</summary>
public sealed record LearningQuiz(string Id, int Number, string Language, DateTimeOffset CreatedAt, int Requested, List<LearningQuizQuestion> Questions);

/// <summary>
/// One verified question. Kind: "mcq" (Key = 1-based option), "tf" (Key = "true"/"false"), "num" (Key = the quantity with its unit).
/// Explanation is null when the model's explanation could not be verified (then only the evidence passage is shown). Corrected: the true
/// version of a false statement. Relation: the relation ORBIT evaluated for a numerical question.
/// </summary>
public sealed record LearningQuizQuestion(string Id, string Kind, string Prompt, List<string> Options, string Key, string? Explanation,
    string? Corrected, string? Relation, LearningQuizEvidence Evidence);

/// <summary>The printed source that confirms the key: shown to the student after submission, with its book, version and pages.</summary>
public sealed record LearningQuizEvidence(string SourceTitle, int Version, int PageStart, int PageEnd, string Quote, string Passage);

public sealed record LearningCitation(string Marker, string SourceTitle, int Version, int PageStart, int PageEnd);
public sealed record LearningSourceStamp(string SourceId, int Version);
public sealed record LearningQuestion(int Number, string Kind, string Prompt, List<string> Options,
    string CorrectAnswer, string Hint, string Misconception);
public sealed record LearningAttempt(int Number, string GivenAnswer, bool Correct, DateTimeOffset At);
public sealed record PracticeResult(int Questions, int Correct, int Attempts, DateTimeOffset At);
/// <summary>A tutor question and its answer; SceneId is the lesson scene it was asked about (null for questions about the whole topic).</summary>
public sealed record LearningTurn(string Question, string Answer, List<LearningCitation> Citations, string? SceneId = null);

/// <summary>Rejects malformed model output instead of showing a question with a missing or exposed answer.</summary>
public static partial class LearningPracticeParser
{
    [GeneratedRegex(@"\[S\d+\]")]
    private static partial Regex CitationMarker();

    /// <summary>
    /// Reads the model's two practice-question lines. The question, the choices or expected answer and the citation marker are
    /// required. The hint and the common misconception are optional because the small local model often leaves the last field
    /// out: they become empty (the page then shows a default hint and the "simpler explanation" button still gives grounded
    /// help). A hint that would reveal the answer is dropped, never shown. Lines that are not MC or SHORT lines (a title,
    /// for example) are ignored.
    /// </summary>
    /// <param name="sourced">False for questions written without a textbook: they have no source marker.</param>
    /// <param name="bothKinds">Student practice needs one question of each kind. A teacher's set is read line by line and does not.</param>
    public static IReadOnlyList<LearningQuestion> Parse(string text, int expectedCount, bool bothKinds = true, bool sourced = true)
    {
        if (text.Length > 6000) return [];
        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.StartsWith("MC|", StringComparison.Ordinal) || line.StartsWith("SHORT|", StringComparison.Ordinal))
            .ToList();
        if (lines.Count != expectedCount) return [];
        var questions = new List<LearningQuestion>();
        foreach (var line in lines)
        {
            if (sourced && !CitationMarker().IsMatch(line)) return [];
            var parts = CitationMarker().Replace(line, "").Trim().Split('|', StringSplitOptions.TrimEntries);
            string Optional(int index) => parts.Length > index && parts[index].Length is >= 2 and <= 300 ? parts[index] : "";
            if (parts[0] == "MC" && parts.Length is >= 6 and <= 8)
            {
                var options = parts.Skip(2).Take(3).ToList();
                if (!int.TryParse(parts[5], out var choice) || choice is < 1 or > 3 ||
                    parts[1].Length is < 2 or > 300 || options.Any(p => p.Length is < 1 or > 300) ||
                    new HashSet<string>(options, StringComparer.OrdinalIgnoreCase).Count != 3) return [];
                var hint = Optional(6);
                if (hint.Contains(options[choice - 1], StringComparison.OrdinalIgnoreCase)) hint = "";
                questions.Add(new LearningQuestion(questions.Count + 1, "MC", parts[1], options, choice.ToString(), hint, Optional(7)));
            }
            else if (parts[0] == "SHORT" && parts.Length is >= 3 and <= 5)
            {
                if (parts[1].Length is < 2 or > 300 || parts[2].Length is < 1 or > 300) return [];
                var hint = Optional(3);
                if (hint.Contains(parts[2], StringComparison.OrdinalIgnoreCase)) hint = "";
                questions.Add(new LearningQuestion(questions.Count + 1, "SHORT", parts[1], [], parts[2], hint, Optional(4)));
            }
            else return [];
        }
        return !bothKinds || questions.Any(q => q.Kind == "MC") && questions.Any(q => q.Kind == "SHORT") ? questions : [];
    }

    public static List<LearningCitation> Citations(AiAnswer answer) =>
        answer.Citations.Where(c => c.Cited).Take(5)
            .Select(c => new LearningCitation(c.Marker, c.SourceTitle, c.Version, c.PageStart, c.PageEnd)).ToList();
}
