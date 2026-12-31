using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Orbit.Web.Ai.TeacherStudio.Planning;

namespace Orbit.Web.Ai.TeacherStudio.Model;

/// <summary>
/// The canonical lesson: every part of a lesson as a typed item with its own id and its own check. It is stored with the lesson
/// (TeacherAiDraft.AssessmentJson, "lesson"), so no table was added. The lesson's text sections are the written form of these items
/// (<see cref="LessonTextAdapter.Write(EducationalLesson)"/>), so the pages and documents that read sections keep working.
///
/// Nothing in it is about one subject or language: formulas, experiments and diagrams are lists that may be empty, and the language is only a code.
/// What already has a typed home is stored there once and only referred to here: the phases and strategies (<see cref="LessonTeachingPlan"/>), the
/// questions and worksheet activities (<see cref="TeacherAssessment"/>), the sources and the identity of the lesson (the draft).
/// </summary>
public sealed record EducationalLesson
{
    /// <summary>Raised when the stored form changes in a way an older reader would misread. A lesson of a newer version is read from its text instead.</summary>
    public const int CurrentVersion = 1;

    public int SchemaVersion { get; init; } = CurrentVersion;
    /// <summary>Fingerprint of the text this model was written with. Another value means that the text was changed without the model.</summary>
    public string TextHash { get; init; } = "";

    public IReadOnlyList<LearningObjective> Objectives { get; init; } = [];
    public IReadOnlyList<ScientificClaim> Claims { get; init; } = [];
    public IReadOnlyList<Explanation> Explanations { get; init; } = [];
    public IReadOnlyList<Definition> Definitions { get; init; } = [];
    public IReadOnlyList<Formula> Formulas { get; init; } = [];
    public IReadOnlyList<WorkedExample> Examples { get; init; } = [];
    public IReadOnlyList<Misconception> Misconceptions { get; init; } = [];
    public IReadOnlyList<Diagram> Diagrams { get; init; } = [];
    public IReadOnlyList<PracticalActivity> Experiments { get; init; } = [];
    public IReadOnlyList<TeachingNote> Notes { get; init; } = [];
    public IReadOnlyList<PhaseItem> Phases { get; init; } = [];
    public IReadOnlyList<AssessmentItem> Assessment { get; init; } = [];
    public IReadOnlyList<WorksheetItem> Worksheet { get; init; } = [];
    /// <summary>The sections in their order, each with the ids of its items in their order.</summary>
    public IReadOnlyList<LessonSectionOutline> Outline { get; init; } = [];

    // Stored elsewhere and filled in when the lesson is read.
    [JsonIgnore] public LessonProfile Profile { get; init; } = new("", "", "", "", 0);
    [JsonIgnore] public IReadOnlyList<CurriculumReference> References { get; init; } = [];
    /// <summary>The strategies (one, several combined, or the teacher's own) with the timed phases. Null for a lesson made without a plan.</summary>
    [JsonIgnore] public LessonTeachingPlan? Plan { get; init; }

    /// <summary>Every item, in no particular order.</summary>
    public IEnumerable<LessonItem> Items() =>
        [.. Objectives, .. Claims, .. Explanations, .. Definitions, .. Formulas, .. Examples, .. Misconceptions, .. Diagrams, .. Experiments, .. Notes, .. Phases, .. Assessment, .. Worksheet];

    /// <summary>The same lesson and checks without the copied source sentences, for a lesson that would be too long to store.</summary>
    public EducationalLesson WithoutEvidence()
    {
        static List<T> Each<T>(IReadOnlyList<T> items) where T : LessonItem => items.Select(x => x.Check.Evidence is null ? x : (T)((LessonItem)x with { Check = x.Check with { Evidence = null } })).ToList();
        return this with
        {
            Claims = Each(Claims), Explanations = Each(Explanations), Definitions = Each(Definitions), Formulas = Each(Formulas), Examples = Each(Examples), Misconceptions = Each(Misconceptions), Experiments = Each(Experiments)
        };
    }

    public LessonItem? Find(string id) => Items().FirstOrDefault(x => x.Id == id);

    /// <summary>The curriculum references an item names in its text.</summary>
    public IReadOnlyList<CurriculumReference> ReferencesOf(LessonItem item)
    {
        var cited = item.Citations();
        return References.Where(x => cited.Contains(x.Id)).ToList();
    }

    /// <summary>
    /// What is wrong with the structure itself, as "Rule:id": DuplicateId, UnknownItem (an outline names an item that does not exist), UnknownObjective (a
    /// question names one), Unplaced (an item that no section shows). Empty for a sound lesson.
    /// </summary>
    public IReadOnlyList<string> Problems()
    {
        var ids = Items().Select(x => x.Id).ToList();
        var known = ids.ToHashSet();
        var placed = Outline.SelectMany(x => x.Items).Where(x => x.Length > 0).ToList();
        return [.. ids.GroupBy(x => x).Where(x => x.Count() > 1 || x.Key.Length == 0).Select(x => "DuplicateId:" + x.Key),
            .. placed.Where(x => !known.Contains(x)).Select(x => "UnknownItem:" + x),
            .. Assessment.Where(x => x.ObjectiveId is { } id && Objectives.All(y => y.Id != id)).Select(x => "UnknownObjective:" + x.Id),
            .. Items().Where(x => x is not (PhaseItem or AssessmentItem or WorksheetItem) && !placed.Contains(x.Id)).Select(x => "Unplaced:" + x.Id)];
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public JsonElement ToJson() => JsonSerializer.SerializeToElement(this, Json);

    /// <summary>The stored lesson, or null when there is none, it has a newer version, or it cannot be read. The lesson is then read from its text.</summary>
    public static EducationalLesson? FromJson(JsonElement? json)
    {
        if (json is not { ValueKind: JsonValueKind.Object } stored) return null;
        try
        {
            return stored.TryGetProperty("schemaVersion", out var version) && version.TryGetInt32(out var number) && number is >= 1 and <= CurrentVersion &&
                   stored.Deserialize<EducationalLesson>(Json) is { } lesson && lesson.Problems().Count == 0 ? lesson : null;
        }
        catch (Exception ex) when (ex is JsonException or NullReferenceException or ArgumentNullException) { return null; }
    }
}

/// <summary>Which lesson it is. The codes come from the curriculum, so any subject, grade and language fits.</summary>
public sealed record LessonProfile(string Topic, string Language, string Subject, string Grade, int DurationMinutes);

/// <summary>One passage of an approved source. Id is the stable citation id of the lesson ("S1"), as written in the text.</summary>
public sealed record CurriculumReference(string Id, string SourceId, int Version, string Title, int PageStart, int PageEnd);

/// <summary>One section: its items in order. An empty id is an empty line.</summary>
/// <param name="From">What the section is written from: its Items, the Plan, or the Questions.</param>
/// <param name="Saved">The text word for word, only when the items could not give it back exactly.</param>
public sealed record LessonSectionOutline(string Key, string Heading, IReadOnlyList<string> Items, string From = LessonSectionOutline.FromItems, string? Saved = null)
{
    public const string FromItems = "Items", FromPlan = "Plan", FromQuestions = "Questions";
}

// ---- The items ---------------------------------------------------------------------------------------------------------------------------

/// <summary>
/// One part of a lesson that is checked, edited and approved on its own. The texts keep their citation ids ("[S1]"), so the source of every sentence
/// stays with that sentence.
/// </summary>
public abstract partial record LessonItem
{
    /// <summary>Stays the same while the item is corrected; a text that is new gets a new one.</summary>
    public string Id { get; init; } = "";
    public ItemCheck Check { get; init; } = new(ItemStatus.NotRequired);
    /// <summary>The lines as the teacher or the model wrote them, only when they differ from the standard form. Leave it out when the item's fields are changed.</summary>
    public string? Saved { get; init; }
    /// <summary>The ids of the objectives this item serves. Null when it is not known, as in every lesson that was read from text.</summary>
    public IReadOnlyList<string>? Serves { get; init; }

    /// <summary>The item in the lesson's text: a line label (null for a plain line) and its text.</summary>
    public abstract IReadOnlyList<(string? Label, string Text)> Lines();
    /// <summary>The parts that state something about the subject. Each must name its source before the item counts as verified. Empty for tasks and notes.</summary>
    public virtual IReadOnlyList<string> Statements() => [];

    [GeneratedRegex(@"\[(S\d+)\]")] private static partial Regex Marker();
    public static IReadOnlySet<string> CitationsIn(string text) => Marker().Matches(text).Select(x => x.Groups[1].Value).ToHashSet();
    public IReadOnlySet<string> Citations() => CitationsIn(Saved ?? string.Join('\n', Lines().Select(x => x.Text)));

    protected static (string?, string)[] Parts(params (string? Label, string Text)[] parts) => parts.Where(x => x.Text.Length > 0).ToArray();
}

public sealed record LearningObjective(string Text) : LessonItem
{
    public override IReadOnlyList<(string? Label, string Text)> Lines() => [(null, Text)];
}

/// <summary>A statement of the subject. Kind: PriorKnowledge, Law, Application (daily life), Summary or Statement.</summary>
public sealed record ScientificClaim(string Kind, string Text) : LessonItem
{
    public const string PriorKnowledge = "PriorKnowledge", Law = "Law", Application = "Application", Summary = "Summary", Statement = "Statement";
    public override IReadOnlyList<(string? Label, string Text)> Lines() => [(Kind switch { Law => "Law", Application => "Life", _ => null }, Text)];
    public override IReadOnlyList<string> Statements() => [Text];
}

/// <summary>Teaching text that explains an idea. Labelled is false for a plain line, for example one the teacher wrote.</summary>
public sealed record Explanation(string Text, bool Labelled) : LessonItem
{
    public override IReadOnlyList<(string? Label, string Text)> Lines() => [(Labelled ? "Idea" : null, Text)];
    public override IReadOnlyList<string> Statements() => [Text];
}

public sealed record Definition(string Term, string Meaning) : LessonItem
{
    public override IReadOnlyList<(string? Label, string Text)> Lines() => [("Term", $"{Term}: {Meaning}")];
    public override IReadOnlyList<string> Statements() => [Meaning];
}

/// <summary>A relation with its symbols. Expression is empty when the lesson only explains symbols.</summary>
public sealed record Formula(string Expression, IReadOnlyList<TeachingSymbol> Symbols) : LessonItem
{
    public override IReadOnlyList<(string? Label, string Text)> Lines() =>
        Parts(("Formula", Expression), ("Symbols", string.Join("; ", Symbols.Select(x => $"{x.Symbol} {x.Quantity}" + (x.Unit.Length > 0 ? $" ({x.Unit})" : "")))));
    public override IReadOnlyList<string> Statements() => Expression.Length > 0 ? [Expression] : [];
}

/// <summary>What is asked and what is answered are separate fields, so a document for students can leave the answer out.</summary>
public sealed record WorkedExample(string Given, string Asked, IReadOnlyList<string> Steps, string Answer) : LessonItem
{
    public override IReadOnlyList<(string? Label, string Text)> Lines() => Parts([("Given", Given), ("Find", Asked), .. Steps.Select(x => ((string?)"Step", x)), ("Answer", Answer)]);
    public override IReadOnlyList<string> Statements() => [Given, .. Steps, Answer];
}

/// <summary>A wrong idea and its correction. Only the correction is a statement of the lesson.</summary>
public sealed record Misconception(string Wrong, string Right) : LessonItem
{
    public override IReadOnlyList<(string? Label, string Text)> Lines() => Parts(("Mistake", Wrong), ("Correction", Right));
    public override IReadOnlyList<string> Statements() => [Right];
}

/// <summary>A picture the teacher can draw, described in words.</summary>
public sealed record Diagram(string Description) : LessonItem
{
    public override IReadOnlyList<(string? Label, string Text)> Lines() => [(null, "Illustrations: " + Description)];
}

public sealed record ActivityVariables(IReadOnlyList<string> Independent, IReadOnlyList<string> Dependent, IReadOnlyList<string> Controlled);
public sealed record ResultsColumn(string Name, string? Unit = null);
/// <summary>The columns students fill in. There is no field for values on purpose: ORBIT never writes results of an activity that was not done.</summary>
public sealed record ResultsTable(IReadOnlyList<ResultsColumn> Columns);

/// <summary>A practical activity. Variables and Results are null when nothing is measured. Origin says where it comes from, in the lesson's words.</summary>
public sealed record PracticalActivity(string Question, string Prediction, IReadOnlyList<string> Materials, IReadOnlyList<string> Steps, ActivityVariables? Variables,
    ResultsTable? Results, IReadOnlyList<string> Analysis, string Conclusion, string Outcome, string Origin) : LessonItem
{
    /// <summary>The variables with their ids and units, and the column each one is written in. Null when nothing is measured. Found again each time, so it always fits the text.</summary>
    [JsonIgnore] public Planning.ActivityMeasurements? Measurements => Variables is null ? null : Planning.ActivityMeasurements.Of(Variables.Independent, Variables.Dependent, Variables.Controlled,
        (Results?.Columns ?? []).Select(x => (x.Name, x.Unit)));

    public override IReadOnlyList<(string? Label, string Text)> Lines()
    {
        static string List(IEnumerable<string>? items) => string.Join("; ", items ?? []);
        return Parts([("Question", Question), ("Prediction", Prediction), ("Materials", List(Materials)), .. Steps.Select(x => ((string?)"Step", x)),
            ("Independent", List(Variables?.Independent)), ("Dependent", List(Variables?.Dependent)), ("Controlled", List(Variables?.Controlled)),
            ("Table", List(Results?.Columns.Select(x => x.Unit is null ? x.Name : $"{x.Name} ({x.Unit})"))), .. Analysis.Select(x => ((string?)"Analysis", x)),
            ("Conclusion", Conclusion), ("Outcome", Outcome), ("Origin", Origin)]);
    }
    public override IReadOnlyList<string> Statements() => Conclusion.Length > 0 ? [Conclusion] : [];
}

/// <summary>Any other line. Kind: Activity, Resource, Support, Assessment (free text of an older lesson), OrbitNote (a note to the teacher) or Other.</summary>
public sealed record TeachingNote(string Kind, string Text) : LessonItem
{
    public const string Activity = "Activity", Resource = "Resource", Support = "Support", AssessmentText = "Assessment", OrbitNote = "OrbitNote", Other = "Other";
    public override IReadOnlyList<(string? Label, string Text)> Lines() => [(null, Text)];
    public override IReadOnlyList<string> Statements() => Kind is AssessmentText or Other ? [Text] : [];
}

/// <summary>One timed phase of the plan. Only its id, its check and a fingerprint of its tasks are stored here.</summary>
public sealed record PhaseItem(string Print) : LessonItem
{
    [JsonIgnore] public LessonPhase? Phase { get; init; }
    public override IReadOnlyList<(string? Label, string Text)> Lines() => Phase is null ? [] : [(null, Phase.Teacher), (null, Phase.Students)];
}

/// <summary>A question of the lesson; its id is the id of the question. ObjectiveId is the objective it checks, whatever its place in the list.</summary>
public sealed record AssessmentItem(string? ObjectiveId) : LessonItem
{
    [JsonIgnore] public TeacherQuestion? Question { get; init; }
    public override IReadOnlyList<(string? Label, string Text)> Lines() => Question is null ? [] : [(null, Question.Prompt)];
}

/// <summary>An activity of the worksheet; its id is the id of the activity.</summary>
public sealed record WorksheetItem(string Print) : LessonItem
{
    [JsonIgnore] public TeacherActivity? Activity { get; init; }
    public override IReadOnlyList<(string? Label, string Text)> Lines() => Activity is null ? [] : [(null, Activity.Title), (null, Activity.Steps)];
}
