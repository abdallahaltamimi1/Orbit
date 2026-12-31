using System.ComponentModel.DataAnnotations;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

public sealed class TeacherStudioInput
{
    /// <summary>The official curriculum Lesson node. For a custom lesson it is the SUBJECT node instead (it fixes the edition, grade and subject).</summary>
    public Guid NodeId { get; set; }
    /// <summary>"Official" (a curriculum lesson) or "Custom" (the teacher typed the lesson because the official list had no match).</summary>
    [RegularExpression("Official|Custom")] public string LessonSource { get; set; } = "Official";
    /// <summary>For a custom lesson: the unit the teacher chose or typed (optional). It is kept only in the teacher's private draft.</summary>
    [StringLength(TeacherLessonOptions.MaxUnitTitleLength)] public string? UnitTitle { get; set; }
    [Required, StringLength(200, MinimumLength = 2)] public string Topic { get; set; } = "";
    [Range(10, 240)] public int DurationMinutes { get; set; } = 45;
    [RegularExpression("ar|en")] public string Language { get; set; } = "ar";
    [RegularExpression("Create|Prepare")] public string Workflow { get; set; } = "Create";
    // "recommend", or short strategy codes joined with commas (see TeacherLessonOptions). The older single codes are still accepted.
    [RegularExpression("^(recommend|((coop|brain|inq|pbl|disc|direct|talk|proj|diff|game|flip|cooperative|inquiry|problems|flipped)(,|$))+)$"), StringLength(40)]
    public string Strategy { get; set; } = "recommend";
    [RegularExpression("docx|pptx|pdf")] public string Format { get; set; } = "docx";
    /// <summary>Ticked lesson components (Create only). Empty means "an older form that sends none": every section is kept.</summary>
    public List<string> Components { get; set; } = [];
    /// <summary>The teacher's own strategy wording, used only in the request text (it is not stored).</summary>
    [StringLength(TeacherLessonOptions.MaxCustomStrategyLength)] public string? CustomStrategy { get; set; }
    /// <summary>One optional free-text wish; length is limited and control characters are removed before it reaches the engine.</summary>
    [StringLength(TeacherLessonOptions.MaxInstructionsLength)] public string? Instructions { get; set; }
    /// <summary>The lesson's objectives in the teacher's words (optional). Without them the model proposes objectives for the title.</summary>
    [StringLength(TeacherLessonOptions.MaxObjectivesLength)] public string? LearningObjectives { get; set; }
    /// <summary>
    /// The teaching assignment the teacher picked in the "tl-assignment" selection-first picker (optional - only shown when the
    /// teacher has at least one active assignment). The server re-checks it is really one of this teacher's own active
    /// <see cref="TeachingAssignment"/> rows before trusting it for anything (see
    /// <see cref="TeacherStudioService.ResolveAssignmentAsync"/>); a value that is not genuinely theirs is refused, never silently
    /// dropped. Its Section becomes the draft's <see cref="TeacherAiDraft.SectionId"/>.
    /// </summary>
    public Guid? AssignmentId { get; set; }
    /// <summary>True for the unified lesson form: the lesson gets a teaching plan with timed phases. Older forms and saved jobs send nothing and work as before.</summary>
    public bool Planned { get; set; }
    /// <summary>Documents to make after the lesson is saved: "preparation", "pptx".</summary>
    public List<string> Outputs { get; set; } = [];
    /// <summary>What is available in the classroom, in the teacher's words. Used for the strategy and the activities.</summary>
    [StringLength(Planning.LessonTeachingPlan.MaxResources)] public string? AvailableResources { get; set; }
}

public sealed record TeacherStudioSection(string Key, string Heading, string Body);
public sealed class TeacherStudioSectionInput
{
    public string Key { get; set; } = "";
    public string Heading { get; set; } = "";
    public string Body { get; set; } = "";
}
/// <summary>
/// One cited passage of a draft. <paramref name="Marker"/> is its stable citation identifier ("S1", "S2", ...) as written in the
/// draft's text; it always equals the entry's position in the draft's list (see <see cref="LessonCitations"/>). Drafts saved before it
/// existed have null here and are read by position, which is what the page already showed.
/// </summary>
public sealed record TeacherStudioSource(string SourceId, int Version, string Title, int PageStart, int PageEnd, string? Marker = null)
{
    /// <summary>
    /// The verified curriculum facts of the draft that cite this passage, each with the passage text that supports it (Prepare Lesson's
    /// evidence list). Internal provenance only: it is never shown in an exported document. Null for drafts made before evidence existed.
    /// </summary>
    public IReadOnlyList<TeacherStudioEvidence>? Evidence { get; init; }
}

/// <summary>One verified curriculum fact a preparation relies on, and the passage window that supports it.</summary>
public sealed record TeacherStudioEvidence(string Fact, string Passage);
public sealed record TeacherStudioPage(TeacherAiDraft Draft, IReadOnlyList<TeacherStudioSection> Sections,
    IReadOnlyList<TeacherStudioSource> Sources, bool SourcesReadable, string? Status)
{
    /// <summary>Where the school's material behind this lesson and ORBIT's curriculum say different things. For the teacher only.</summary>
    public IReadOnlyList<Materials.SourceDifference> Differences { get; init; } = [];
    /// <summary>The canonical lesson of a Create draft as it was read; see <see cref="Model.LessonRevision.Of"/> for a page without it.</summary>
    public Model.EducationalLesson? Lesson { get; init; }

    /// <summary>The parts the teacher left out of the documents. Only set for the copy a document is made from (<see cref="TeacherStudioService.ForDocuments"/>).</summary>
    public IReadOnlyCollection<string> LeftOut { get; init; } = [];
}
/// <summary>
/// What the "new lesson" form shows again after a failed submission: the values the teacher typed (as the text that was sent, so
/// even a wrong number is shown as typed) and one message KEY per wrong field. The keys are translated by the page, never the text.
/// It travels through TempData (one redirect), so refreshing the page cannot send the lesson request a second time.
/// </summary>
public sealed class TeacherStudioFormState
{
    public string Workflow { get; set; } = "Create";
    public string NodeId { get; set; } = "";
    /// <summary>What the teacher had chosen above the lesson, so a failed submission shows the same choices again.</summary>
    public string GradeId { get; set; } = "";
    public string UnitId { get; set; } = "";
    public string CustomUnitTitle { get; set; } = "";
    public string CustomLessonTitle { get; set; } = "";
    public string AssignmentId { get; set; } = "";
    public string Topic { get; set; } = "";
    public string DurationMinutes { get; set; } = "45";
    public string Language { get; set; } = "ar";
    public string Strategy { get; set; } = "recommend";
    public string Format { get; set; } = "docx";
    public string CustomStrategy { get; set; } = "";
    public string Instructions { get; set; } = "";
    public string LearningObjectives { get; set; } = "";
    public List<string> Components { get; set; } = [];
    public List<string> Outputs { get; set; } = [];
    public string AvailableResources { get; set; } = "";
    /// <summary>Field name (NodeId, Topic, DurationMinutes, Choice) -> resource key such as "Field.Topic".</summary>
    public Dictionary<string, string> Errors { get; set; } = [];
}

public sealed record TeacherStudioHome(IReadOnlyList<CurriculumRow> Curriculum,
    IReadOnlyList<TeacherAiDraft> Drafts, string? Status, TeacherStudioFormState? Form = null);
public sealed record TeacherStudioResult(string Status, Guid? Id = null);
