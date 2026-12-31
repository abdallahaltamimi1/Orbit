using System.Text.Json.Serialization;

namespace Orbit.Web.Ai.TeacherStudio.Planning;

/// <summary>
/// One timed phase of a lesson. Stage is the stage of the official preparation it belongs to. General is true while the text is ORBIT's
/// general wording for the strategy, not yet written for this lesson by the model or the teacher.
/// </summary>
public sealed record LessonPhase(string Stage, string Strategy, string Name, int Minutes, string Teacher, string Students, bool General = false);

/// <summary>
/// The teaching plan of a saved lesson: which strategies, who chose them, and the timed phases. It is stored with the lesson
/// (TeacherAiDraft.AssessmentJson), so no table was added. The Activities section of the lesson is always written from these phases, and the
/// official preparation and the slides read them, so all three show the same plan.
/// </summary>
public sealed class LessonTeachingPlan
{
    public const string ByTeacher = "Teacher", ByAi = "Ai", ByRules = "Rules";
    public const int MinPhases = 4, MaxPhases = 10, MaxName = 100, MaxAction = 500, MaxCheck = 400, MaxReason = 400, MaxResources = 200;
    /// <summary>The four stages of the official preparation, in order.</summary>
    public static readonly string[] Stages = ["Engagement", "Explanation", "Elaboration", "Closing"];

    public List<string> Strategies { get; set; } = [];
    public string? CustomStrategy { get; set; }
    /// <summary>Teacher, Ai (the model read the lesson's source) or Rules (ORBIT's own rules, used when the model gave no usable answer).</summary>
    public string ChosenBy { get; set; } = ByTeacher;
    public string? Reason { get; set; }
    /// <summary>What the teacher said is available in the classroom.</summary>
    public string? AvailableResources { get; set; }
    public List<LessonPhase> Phases { get; set; } = [];
    /// <summary>How understanding is checked during the lesson.</summary>
    public string Check { get; set; } = "";

    /// <summary>The documents the teacher asked for: "preparation", "pptx".</summary>
    public List<string> Outputs { get; set; } = [];
    /// <summary>The reason code of each document that could not be made.</summary>
    public Dictionary<string, string> OutputErrors { get; set; } = [];
    public Guid? PreparationId { get; set; }
    /// <summary>Fingerprint of the lesson when its preparation was made; another value now means the lesson changed afterwards.</summary>
    public string? PreparationLessonHash { get; set; }
    /// <summary>Fingerprint of the preparation when it was made; another value now means the teacher edited the preparation.</summary>
    public string? PreparationHash { get; set; }

    [JsonIgnore] public string StrategyColumn => Strategies.Count == 0 ? "recommend" : string.Join(',', Strategies);

    /// <summary>
    /// The strategy that leads the lesson: the one of its first explanation phase. The lesson's sections, the official preparation and the slides
    /// all take their order from the phases, so a teacher's change of the phases changes all of them.
    /// </summary>
    [JsonIgnore] public string LeadStrategy => Phases.FirstOrDefault(x => x.Stage == "Explanation")?.Strategy ?? Strategies.FirstOrDefault() ?? "";
    /// <summary>Students investigate before anything is explained. Every other strategy explains (or starts from a problem) first.</summary>
    [JsonIgnore] public bool InvestigatesFirst => TeachingStrategies.InvestigatesFirst(LeadStrategy);

    /// <summary>
    /// Students say what they expect before they work: in an investigation, and in strategies that start from a problem or an open question.
    /// Direct instruction and guided work explain and practise, so they get no prediction stage.
    /// </summary>
    [JsonIgnore] public bool Predicts => InvestigatesFirst || LeadStrategy is "pbl" or "proj" or "talk" or "brain";

    /// <summary>The names of the strategies in the lesson's language.</summary>
    public IReadOnlyList<string> StrategyNames(bool arabic) =>
        [.. Strategies.Select(code => TeachingStrategies.Find(code)?.Name.In(arabic)).OfType<string>(), .. string.IsNullOrWhiteSpace(CustomStrategy) ? [] : new[] { CustomStrategy }];

    /// <summary>"Ok", "StageDurationMismatch" when the minutes do not add up, or "PlanInvalid".</summary>
    public string Problem(int duration)
    {
        if (Phases.Count is < MinPhases or > MaxPhases || Check.Length > MaxCheck ||
            Phases.Any(x => string.IsNullOrWhiteSpace(x.Name) || x.Name.Length > MaxName || x.Minutes < 1 ||
                            string.IsNullOrWhiteSpace(x.Teacher) || x.Teacher.Length > MaxAction ||
                            string.IsNullOrWhiteSpace(x.Students) || x.Students.Length > MaxAction)) return "PlanInvalid";
        // The stages keep the order of the official form, and none is missing.
        var stages = Phases.Select(x => Array.IndexOf(Stages, x.Stage)).ToList();
        if (stages.Contains(-1) || stages.Distinct().Count() != Stages.Length || !stages.SequenceEqual(stages.Order())) return "PlanInvalid";
        return Phases.Sum(x => x.Minutes) == duration ? "Ok" : "StageDurationMismatch";
    }
}
