using System.ComponentModel.DataAnnotations;

namespace Orbit.Web.Areas.Teacher.Models.TeacherLearning;

public sealed class LessonPlanInput : IValidatableObject
{
    [Required, StringLength(160)] public string Title { get; set; } = "";
    [Required, StringLength(160)] public string Subject { get; set; } = "";
    [Required, StringLength(160)] public string Topic { get; set; } = "";
    [Required, StringLength(80)] public string GradeLevel { get; set; } = "";
    [Range(10, 240)] public int DurationMinutes { get; set; } = 45;
    [Required, StringLength(4000)] public string Objectives { get; set; } = "";
    [Required, StringLength(4000)] public string Strategies { get; set; } = "";
    [Required, StringLength(8000)] public string Activities { get; set; } = "";
    [StringLength(4000)] public string? Materials { get; set; }
    [StringLength(4000)] public string? Assessment { get; set; }
    [StringLength(8000)] public string? Worksheet { get; set; }
    [StringLength(8000)] public string? AnswerKey { get; set; }
    [StringLength(4000)] public string? VideoLinks { get; set; }
    [StringLength(100)] public string? UnitTitle { get; set; }
    [StringLength(160)] public string? Curriculum { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    [StringLength(1000)] public string? Equipment { get; set; }
    [StringLength(4000)] public string? StudentNeeds { get; set; }
    [StringLength(4000)] public string? PriorLearning { get; set; }
    [StringLength(4000)] public string? VerticalIntegration { get; set; }
    [StringLength(4000)] public string? HorizontalIntegration { get; set; }
    [StringLength(4000)] public string? ReflectionSatisfied { get; set; }
    [StringLength(4000)] public string? ReflectionChallenges { get; set; }
    [StringLength(4000)] public string? ReflectionImprovements { get; set; }
    public string? StrategyCode { get; set; } = "cooperative";
    [Range(1, 4)] public int SessionCount { get; set; } = 1;
    public List<LessonStageRow> StageRows { get; set; } = [];
    public List<LessonFollowUpRow> FollowUps { get; set; } = [];
    public Guid? TeachingAssignmentId { get; set; }
    [Required] public string Status { get; set; } = "Draft";
    public string? Version { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FromDate.HasValue && ToDate.HasValue && ToDate.Value < FromDate.Value)
            yield return new ValidationResult(ServerText.Say("تاريخ النهاية يجب ألا يسبق البداية.", "The end date cannot be before the start date."), [nameof(ToDate)]);
        if (StrategyCode is not null && !LessonPlannerManual.StrategyCodes.Contains(StrategyCode))
            yield return new ValidationResult(ServerText.Say("استراتيجية التدريس غير صالحة.", "Choose an available teaching strategy."), [nameof(StrategyCode)]);
        if (!LessonPlannerManual.ValidRows(StageRows, SessionCount, DurationMinutes))
            yield return new ValidationResult(ServerText.Say("اضبط أزمنة المراحل لتساوي مدة كل حصة.", "Stage minutes must add up to the duration of each session."), [nameof(StageRows)]);
        if (!LessonPlannerManual.ValidFollowUps(FollowUps))
            yield return new ValidationResult(ServerText.Say("جدول المتابعة غير صالح.", "Check the entries in the follow-up table."), [nameof(FollowUps)]);
        if (VideoLinks is null) yield break;
        foreach (var line in VideoLinks.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Uri.TryCreate(line, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(uri.UserInfo))
            {
                yield return new ValidationResult(ServerText.Say("استخدم رابط HTTPS لكل سطر.", "Use one HTTPS link per line."), [nameof(VideoLinks)]);
                yield break;
            }
        }
    }
}

public sealed record LessonPlanListItem(Guid Id, string Title, string Subject, string Topic,
    string Status, DateTimeOffset UpdatedAt, string Version);

public sealed record LessonPlanEditor(Guid? Id, LessonPlanInput Input,
    IReadOnlyList<LessonPlanAssignmentOption> Assignments);

public sealed record LessonPlanAssignmentOption(Guid Id, string Label);

public sealed record LessonPlanPreview(Guid Id, string Title, string Subject, string Topic,
    string GradeLevel, int DurationMinutes, string Objectives, string Strategies,
    string Activities, string? Materials, string? Assessment, string Status,
    string Version, IReadOnlyList<LessonPlanChannelOption> Channels,
    IReadOnlyList<LessonPlanShareItem> Shares, bool IsOwner,
    IReadOnlyList<Orbit.Web.Controllers.LessonResourcesController.ResourceItem>? Resources = null,
    Guid? ShareId = null, string? Worksheet = null, string? AnswerKey = null,
    string? VideoLinks = null, LessonPlanManualPreview? Manual = null);

public sealed record LessonPlanManualPreview(string? UnitTitle, string? Curriculum,
    DateOnly? FromDate, DateOnly? ToDate, string? Equipment, string? StudentNeeds,
    string? PriorLearning, string? VerticalIntegration, string? HorizontalIntegration,
    string? ReflectionSatisfied, string? ReflectionChallenges, string? ReflectionImprovements,
    int SessionCount, IReadOnlyList<LessonStageRow> StageRows,
    IReadOnlyList<LessonFollowUpRow> FollowUps);

public sealed record LessonPlanChannelOption(Guid Id, string Name);
public sealed record LessonPlanShareItem(Guid Id, Guid ChannelId, string Name, string Version);
