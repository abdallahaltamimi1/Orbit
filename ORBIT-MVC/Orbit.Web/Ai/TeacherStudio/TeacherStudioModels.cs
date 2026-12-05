using System.ComponentModel.DataAnnotations;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

public sealed class TeacherStudioInput
{
    public Guid NodeId { get; set; }
    [Required, StringLength(200, MinimumLength = 2)] public string Topic { get; set; } = "";
    [Range(10, 240)] public int DurationMinutes { get; set; } = 45;
    [RegularExpression("ar|en")] public string Language { get; set; } = "ar";
    [RegularExpression("Create|Prepare")] public string Workflow { get; set; } = "Create";
    [RegularExpression("direct|cooperative|inquiry|problems|flipped|recommend")]
    public string Strategy { get; set; } = "recommend";
    [RegularExpression("docx|pptx|pdf")] public string Format { get; set; } = "docx";
}

public sealed record TeacherStudioSection(string Key, string Heading, string Body);
public sealed class TeacherStudioSectionInput
{
    public string Key { get; set; } = "";
    public string Heading { get; set; } = "";
    public string Body { get; set; } = "";
}
public sealed record TeacherStudioSource(string SourceId, int Version, string Title, int PageStart, int PageEnd);
public sealed record TeacherStudioPage(TeacherAiDraft Draft, IReadOnlyList<TeacherStudioSection> Sections,
    IReadOnlyList<TeacherStudioSource> Sources, bool SourcesReadable, string? Status);
/// <summary>
/// What the "new lesson" form shows again after a failed submission: the values the teacher typed (as the text that was sent, so
/// even a wrong number is shown as typed) and one message KEY per wrong field. The keys are translated by the page, never the text.
/// It travels through TempData (one redirect), so refreshing the page cannot send the lesson request a second time.
/// </summary>
public sealed class TeacherStudioFormState
{
    public string Workflow { get; set; } = "Create";
    public string NodeId { get; set; } = "";
    public string Topic { get; set; } = "";
    public string DurationMinutes { get; set; } = "45";
    public string Language { get; set; } = "ar";
    public string Strategy { get; set; } = "recommend";
    public string Format { get; set; } = "docx";
    /// <summary>Field name (NodeId, Topic, DurationMinutes, Choice) -> resource key such as "Field.Topic".</summary>
    public Dictionary<string, string> Errors { get; set; } = [];
}

public sealed record TeacherStudioHome(IReadOnlyList<CurriculumRow> Curriculum,
    IReadOnlyList<TeacherAiDraft> Drafts, string? Status, TeacherStudioFormState? Form = null);
public sealed record TeacherStudioResult(string Status, Guid? Id = null);
