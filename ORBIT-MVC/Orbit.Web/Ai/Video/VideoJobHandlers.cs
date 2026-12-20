using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Video;

/// <summary>
/// The parts both video handlers share: the job's result id is the new video's id, a result "exists" when its files are in place, and
/// deleting an expired job deletes its video. A video is made from a lesson the owner already has, so it makes no model call and is not
/// charged (pricing for video is a later, separate decision).
/// </summary>
public abstract class LessonVideoJobHandler(VideoStorage storage, LessonVideoRenderer renderer, IOptions<VideoOptions> options) : IAiJobHandler, IAiJobResultCleanup
{
    public abstract string Kind { get; }
    public abstract string OwnerRole { get; }
    public string ResultUrl(AiJob job) => $"/ai/videos/{job.ResultId}";
    public abstract Task<AiPrincipal?> EnterAsync(ClaimsPrincipal owner, CancellationToken ct);
    public abstract Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct);

    /// <summary>The lesson to film, re-checked for the owner at run time (null: it is gone or no longer readable).</summary>
    protected abstract Task<(Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model.LessonDeckSpec? Deck, string Problem)> LessonAsync(AiPrincipal who, JsonElement input, CancellationToken ct);

    protected bool VideoEnabled => options.Value.Enabled;

    public async Task<AiJobRunResult> RunAsync(AiPrincipal who, AiJob job, IAiJobProgress progress, CancellationToken ct)
    {
        await progress.ReportAsync(5, "Script", ct);
        using var input = JsonDocument.Parse(job.InputJson);
        var (deck, problem) = await LessonAsync(who, input.RootElement, ct);
        if (deck is null) return new AiJobRunResult(false, problem);
        var script = VideoScriptBuilder.Build(deck, options.Value.MaxScenes, options.Value.MaxNarrationChars);
        var result = await renderer.RenderAsync(job.ResultId, script, progress, ct);
        return new AiJobRunResult(result.Succeeded, result.Outcome);
    }

    public Task<bool> ResultExistsAsync(AiJob job, CancellationToken ct) => Task.FromResult(storage.Exists(job.ResultId));

    public Task DeleteResultAsync(AiJob job, CancellationToken ct)
    {
        storage.Delete(job.ResultId);
        return Task.CompletedTask;
    }

    protected static Guid? IdFrom(JsonElement input, string name) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.TryGetGuid(out var id) ? id : null;
}

/// <summary>A video of a teacher's Create Lesson (the same slides as its PowerPoint), narrated in the lesson's language.</summary>
public sealed class TeacherLessonVideoJobHandler(TeacherStudioAccess access, TeacherStudioService studio, AiCurriculumService curriculum,
    VideoStorage storage, LessonVideoRenderer renderer, IOptions<VideoOptions> options) : LessonVideoJobHandler(storage, renderer, options)
{
    public const string KindName = "TeacherLessonVideo";
    public override string Kind => KindName;
    public override string OwnerRole => "Teacher";

    public override async Task<AiPrincipal?> EnterAsync(ClaimsPrincipal owner, CancellationToken ct) =>
        VideoEnabled ? await access.EnterAsync(owner, ct) : null;

    public override async Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct)
    {
        if (IdFrom(input, "draftId") is not { } draftId) return AiJobPlan.Refused("Invalid");
        var (deck, problem) = await LessonAsync(who, input, ct);
        if (deck is null) return AiJobPlan.Refused(problem);
        return new AiJobPlan(null, JsonSerializer.Serialize(new { draftId }, AiJobJson.Options), Guid.NewGuid());
    }

    protected override async Task<(Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model.LessonDeckSpec?, string)> LessonAsync(AiPrincipal who, JsonElement input, CancellationToken ct)
    {
        if (IdFrom(input, "draftId") is not { } draftId) return (null, "Invalid");
        // The studio's own owner and school checks: another teacher's draft is simply not found.
        var page = await studio.GetAsync(who, draftId, ct);
        if (page is null) return (null, "NotFound");
        if (page.Draft.Workflow != "Create" || page.Draft.ArchivedAt is not null) return (null, "Invalid");
        // A lesson whose sources were withdrawn since it was written is not turned into a new video.
        if (!page.SourcesReadable) return (null, "SourcesChanged");
        var arabic = page.Draft.Language == "ar";
        var where = StudentCurriculumChoices.Build(await curriculum.ListAsync(ct), null).FirstOrDefault(c => c.NodeId == page.Draft.CurriculumNodeId);
        return (TeacherStudioDeckAdapter.Build(page, where?.Subject(arabic) ?? page.Draft.SubjectCode, where?.Grade(arabic) ?? page.Draft.GradeCode), "Ok");
    }
}

/// <summary>A video of a student's personal lesson (Stage 4 scenes), narrated in the lesson's language. Owner-only, like the lesson.</summary>
public sealed class StudentLessonVideoJobHandler(AiFeatureService features, IAiPrincipalResolver principals, StudentAiLearningService learning,
    VideoStorage storage, LessonVideoRenderer renderer, IOptions<VideoOptions> options) : LessonVideoJobHandler(storage, renderer, options)
{
    public const string KindName = "StudentLessonVideo";
    public override string Kind => KindName;
    public override string OwnerRole => "Student";

    public override async Task<AiPrincipal?> EnterAsync(ClaimsPrincipal owner, CancellationToken ct)
    {
        if (!VideoEnabled || !await features.IsEnabledAsync(AiFeature.StudentLearning, ct)) return null;
        var who = await principals.ResolveAsync(owner, ct);
        return who.Role == AiRole.Student ? who : null;
    }

    public override async Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct)
    {
        if (IdFrom(input, "sessionId") is not { } sessionId) return AiJobPlan.Refused("Invalid");
        var (deck, problem) = await LessonAsync(who, input, ct);
        if (deck is null) return AiJobPlan.Refused(problem);
        return new AiJobPlan(null, JsonSerializer.Serialize(new { sessionId }, AiJobJson.Options), Guid.NewGuid());
    }

    protected override async Task<(Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model.LessonDeckSpec?, string)> LessonAsync(AiPrincipal who, JsonElement input, CancellationToken ct)
    {
        if (IdFrom(input, "sessionId") is not { } sessionId) return (null, "Invalid");
        var page = await learning.GetAsync(who, sessionId, ct);
        if (page is null) return (null, "NotFound");
        if (!page.ContentAvailable) return (null, "SourcesChanged");
        return page.State.Lesson is { } lesson ? (lesson.Deck, "Ok") : (null, "NoLesson");
    }
}
