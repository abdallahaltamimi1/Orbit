namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;

/// <summary>
/// Proposal-stage content contract (see docs/CREATE-LESSON-PRESENTATION-ENGINE-ARCHITECTURE.md). This is the
/// shape the rendering engine consumes; it does not decide how the shape gets filled (that is Codex's prompt
/// and parsing work). Every sample deck in SampleData/ is hand-authored test data, not AI output, so the
/// engine can be built and verified independently of that coordination.
/// </summary>
public sealed record LessonDeckSpec(DeckMeta Meta, IReadOnlyList<SlideSpec> Slides);

public sealed record DeckMeta(string Topic, string Subject, string Grade, string Language, int DurationMinutes, string LessonSource);

/// <summary>A citation to an already-approved source. Rendering only; which sources are cited is Codex's call.</summary>
public sealed record Citation(string Label, string Title, string? PageRange = null, string? Url = null);

/// <summary>
/// Teacher-only content. The parser-level guarantee that matters: nothing here may be copied onto the
/// student-visible slide by the renderer, and ModelAnswers in particular has no visible-side counterpart at all.
/// </summary>
public sealed record SlideNotes(
    int DurationMinutes,
    IReadOnlyList<string> TeachingSteps,
    string? CheckQuestion = null,
    string? CommonMisconception = null,
    IReadOnlyList<string>? ModelAnswers = null,
    IReadOnlyList<Citation>? References = null);

/// <summary>
/// One slide or scene. Exactly one of the Layout-named properties is non-null, matching <see cref="Layout"/>.
/// The model is renderer-independent: the PowerPoint renderer and the student lesson player (HTML) both read it, and later
/// narration, animation and quizzes attach to scenes through <see cref="Id"/> and <see cref="Meta"/> (null for teacher decks).
/// </summary>
public sealed record SlideSpec(
    SlideLayout Layout,
    SlideNotes Notes,
    IReadOnlyList<Citation>? Citations = null,
    TitleContent? Title = null,
    ObjectivesGridContent? ObjectivesGrid = null,
    ConceptTableContent? ConceptTable = null,
    FlowchartContent? Flowchart = null,
    WorkedExampleContent? WorkedExample = null,
    RealLifeSceneContent? RealLifeScene = null,
    ActivityContent? Activity = null,
    AssessmentContent? Assessment = null,
    SummaryContent? Summary = null,
    SectionContent? Section = null,
    string? Id = null,
    SceneMeta? Meta = null,
    QuestionContent? Question = null,
    DiagramContent? Diagram = null,
    ChartContent? Chart = null);

/// <summary>
/// Structured, renderer-independent facts about one scene, for the student lesson player now and for narration, animation and quiz
/// integration later. <c>Purpose</c> is the scene's role (hook, objectives, concept, diagram, example, activity, summary or explanation);
/// <c>SourceMarkers</c> are the citation markers its text uses; <c>EstimatedSeconds</c> is reading time. <c>Narration</c>,
/// <c>Animation</c> and <c>QuizItemIds</c> are reserved for the video and quiz stages and stay empty until then.
/// </summary>
public sealed record SceneMeta(
    string Purpose,
    IReadOnlyList<string> SourceMarkers,
    int EstimatedSeconds,
    string? Narration = null,
    string? Animation = null,
    IReadOnlyList<string>? QuizItemIds = null);

public enum SlideLayout
{
    Title, ObjectivesGrid, ConceptTable, Flowchart, WorkedExample,
    RealLifeScene, Activity, Assessment, Summary,
    /// <summary>
    /// Plain heading + paragraphs. Not part of the architecture doc's nine-layout AI content contract - it exists
    /// only so <see cref="Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters.TeacherStudioDeckAdapter"/> has an
    /// honest, non-fabricating fallback for today's flat, free-text TeacherStudioSection content (Introduction,
    /// Concepts, Examples, and any custom section) that has no real table/flowchart/worked-example structure to
    /// render into those richer layouts. A future Codex-produced LessonDeckSpec is not expected to use this value.
    /// </summary>
    Section,
    // Only in the student-facing PowerPoint of a planned lesson (StudentDeckBuilder); the student player and the video never receive them.
    Question, Diagram, Chart
}

public sealed record TitleContent(string Heading, string EnglishSubheading, string HookQuestion, string IconName);

public sealed record Objective(string IconName, string Text);
public sealed record ObjectivesGridContent(string Heading, IReadOnlyList<Objective> Objectives);

/// <summary>A real table (Rows includes the header row) plus an optional formula callout. FollowsDirection puts the first column on the right in Arabic.</summary>
public sealed record ConceptTableContent(string Heading, string Intro, IReadOnlyList<IReadOnlyList<string>> Rows,
    string? CalloutLabel = null, string? CalloutFormula = null, bool FollowsDirection = false);

public sealed record FlowchartNode(string Label);
/// <summary>A left-to-right (rendered RTL-mirrored for Arabic) chain. Operation labels go on the connecting arrows.</summary>
public sealed record FlowchartContent(string Heading, IReadOnlyList<FlowchartNode> Nodes,
    IReadOnlyList<string> EdgeLabels, IReadOnlyList<WorkedStep>? Examples = null);

public sealed record WorkedStep(string Text, bool IsFormula = false);
public sealed record WorkedExampleContent(string Heading, string Given, string Find, IReadOnlyList<WorkedStep> Steps, string Answer);

public sealed record SceneIcon(string IconName, string? Label = null);
/// <summary>A composed real-life scene: a handful of icons arranged on a simple backdrop. See SceneTemplate.</summary>
public sealed record RealLifeSceneContent(string Heading, SceneTemplate Template, IReadOnlyList<SceneIcon> Icons, string? Caption = null);

public enum SceneTemplate { Row, RadialWheel, ObjectWithReadout }

public sealed record ActivityContent(string Heading, string Instructions, IReadOnlyList<string> Steps);

public sealed record AssessmentQuestion(string Text);
public sealed record AssessmentContent(string Heading, IReadOnlyList<AssessmentQuestion> Questions);

public sealed record SummaryContent(string Heading, IReadOnlyList<string> Points);

/// <summary>One question for the students. Options is empty for a short answer; the answer itself is only in the speaker notes.</summary>
public sealed record QuestionContent(string Heading, string Text, IReadOnlyList<string> Options);

/// <summary>The diagrams ORBIT can draw correctly with native shapes. Each one belongs to one known relation.</summary>
public enum DiagramKind { NetForce, Work, Speed, Weight }
/// <summary>Main and Second are the labels of the two arrows (Second is empty for one arrow); Body is the label on the object.</summary>
public sealed record DiagramContent(string Heading, DiagramKind Kind, string Body, string Main, string Second, string Caption);

public sealed record ChartPoint(double X, double Y);
/// <summary>A straight-line relation calculated from the lesson's own law. Caption says that the points are calculated, not measured.</summary>
public sealed record ChartContent(string Heading, string XTitle, string YTitle, IReadOnlyList<ChartPoint> Points, string Caption);

/// <summary>Plain heading + paragraphs. See <see cref="SlideLayout.Section"/>.</summary>
public sealed record SectionContent(string Heading, IReadOnlyList<string> Paragraphs);
