using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Jobs;

/// <summary>
/// A teacher's Prepare Lesson (official Word template) or Create Lesson (presentation) generation, run in the background.
/// The PowerPoint file itself is rendered from the saved draft when it is downloaded (fast, no model), so "PowerPoint generation" is
/// this job with Workflow = Create and Format = pptx.
/// </summary>
public sealed class TeacherLessonJobHandler(TeacherStudioAccess access, TeacherStudioService studio, OrbitIdentityContext db) : IAiJobHandler
{
    public const string KindName = "TeacherLesson";
    public string Kind => KindName;
    public string OwnerRole => "Teacher";
    public string ResultUrl(AiJob job) => $"/teacher/ai-studio/{job.ResultId}";

    public Task<AiPrincipal?> EnterAsync(ClaimsPrincipal owner, CancellationToken ct) => access.EnterAsync(owner, ct);

    public Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct)
    {
        TeacherStudioInput? form;
        try { form = input.Deserialize<TeacherStudioInput>(AiJobJson.Options); }
        catch (JsonException) { return Task.FromResult(AiJobPlan.Refused("Invalid")); }
        // The same annotations the page's form binding enforces; the service checks everything again when it runs.
        if (form is null || !Validator.TryValidateObject(form, new ValidationContext(form), null, validateAllProperties: true))
            return Task.FromResult(AiJobPlan.Refused("Invalid"));
        // A new draft id per job: the job can only ever create this one draft.
        return Task.FromResult(new AiJobPlan(null, JsonSerializer.Serialize(form, AiJobJson.Options), Guid.NewGuid()));
    }

    public async Task<AiJobRunResult> RunAsync(AiPrincipal who, AiJob job, IAiJobProgress progress, CancellationToken ct)
    {
        var form = JsonSerializer.Deserialize<TeacherStudioInput>(job.InputJson, AiJobJson.Options)!;
        await progress.ReportAsync(10, "Generating", ct);
        var result = await studio.GenerateAsync(who, form, ct, job.ResultId);
        // The documents are made later, from the content the teacher has reviewed and approved.
        return new AiJobRunResult(result.Status == "Ok" && result.Id == job.ResultId, result.Status);
    }

    public Task<bool> ResultExistsAsync(AiJob job, CancellationToken ct) =>
        db.Set<TeacherAiDraft>().AsNoTracking().AnyAsync(x => x.Id == job.ResultId && x.TeacherUserId == job.OwnerUserId, ct);

    /// <summary>A planned lesson is saved first and gets its questions afterwards, so a shutdown can fall between the two.</summary>
    public async Task<bool> ResultCompleteAsync(AiJob job, CancellationToken ct)
    {
        var saved = await db.Set<TeacherAiDraft>().AsNoTracking().Where(x => x.Id == job.ResultId && x.TeacherUserId == job.OwnerUserId)
            .Select(x => new { x.AssessmentJson }).SingleOrDefaultAsync(ct);
        return saved is not null && !TeacherAssessment.Read(saved.AssessmentJson).QuestionsPending;
    }
}

/// <summary>
/// A student's personal lesson (Stage 4): the structured lesson for a new session, or the full lesson that replaces a fallback
/// explanation. The result is the learning session itself, so a second open job for the same session is impossible (unique index).
/// </summary>
public sealed class StudentLessonJobHandler(AiFeatureService features, IAiPrincipalResolver principals, StudentAiLearningService learning,
    OrbitIdentityContext db) : IAiJobHandler
{
    public const string KindName = "StudentLesson";
    public string Kind => KindName;
    public string OwnerRole => "Student";
    public string ResultUrl(AiJob job) => $"/student/ai-learning/{job.ResultId}";

    private sealed record Input(Guid SessionId, string Length, bool ReplacesFallback);

    public async Task<AiPrincipal?> EnterAsync(ClaimsPrincipal owner, CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.StudentLearning, ct)) return null;
        var who = await principals.ResolveAsync(owner, ct);
        return who.Role == AiRole.Student ? who : null;
    }

    public async Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct)
    {
        if (input.ValueKind != JsonValueKind.Object ||
            !input.TryGetProperty("sessionId", out var idValue) || !idValue.TryGetGuid(out var sessionId)) return AiJobPlan.Refused("Invalid");
        var length = input.TryGetProperty("length", out var lengthValue) && lengthValue.ValueKind == JsonValueKind.String
            ? lengthValue.GetString() : null;
        if (length is not null && !PersonalLessonBuilder.Lengths.Contains(length)) return AiJobPlan.Refused("Invalid");
        // The service's own owner, school and curriculum checks: another student's session is simply "not found".
        var page = await learning.GetAsync(who, sessionId, ct);
        if (page is null) return AiJobPlan.Refused("NotFound");
        if (!page.ContentAvailable) return AiJobPlan.Refused("SourcesChanged");
        var replacesFallback = page.Session.Stage == "Learn" && page.State.Lesson is { IsStructured: false };
        if (page.Session.Stage != "Discover" && !replacesFallback) return AiJobPlan.Refused("Invalid");
        return new AiJobPlan(null, JsonSerializer.Serialize(new Input(sessionId, length ?? PersonalLessonBuilder.LengthFor(page.Session.Mode), replacesFallback), AiJobJson.Options), sessionId);
    }

    public async Task<AiJobRunResult> RunAsync(AiPrincipal who, AiJob job, IAiJobProgress progress, CancellationToken ct)
    {
        var input = JsonSerializer.Deserialize<Input>(job.InputJson, AiJobJson.Options)!;
        await progress.ReportAsync(10, "Generating", ct);
        var result = await learning.GenerateLessonAsync(who, input.SessionId, input.Length, ct);
        // A fallback explanation is a verified, saved result for a NEW session; when the job was meant to replace a fallback, only a
        // structured lesson counts.
        var succeeded = result.Status == "LessonReady" || (result.Status == "LessonFallback" && !input.ReplacesFallback);
        return new AiJobRunResult(succeeded, result.Status);
    }

    public async Task<bool> ResultExistsAsync(AiJob job, CancellationToken ct)
    {
        var input = JsonSerializer.Deserialize<Input>(job.InputJson, AiJobJson.Options)!;
        var stateJson = await db.Set<AiLearningSession>().AsNoTracking()
            .Where(x => x.Id == input.SessionId && x.StudentUserId == job.OwnerUserId).Select(x => x.StateJson).SingleOrDefaultAsync(ct);
        if (stateJson is null) return false;
        var lesson = JsonSerializer.Deserialize<LearningState>(stateJson, AiJobJson.Options)?.Lesson;
        return input.ReplacesFallback ? lesson is { IsStructured: true } : lesson is not null;
    }
}

/// <summary>
/// A new AI quiz for a student's personal lesson (multiple choice, true/false, numerical; every key verified against the original source).
/// The job's result id is the quiz id, so a retried or recovered job never makes a second quiz. A quiz with fewer than three verified
/// questions is not saved and not charged (outcome QuizUnconfirmed).
/// </summary>
public sealed class StudentQuizJobHandler(AiFeatureService features, IAiPrincipalResolver principals, StudentAiLearningService learning,
    OrbitIdentityContext db, Microsoft.Extensions.Configuration.IConfiguration configuration) : IAiJobHandler
{
    public const string KindName = "StudentQuiz";
    public string Kind => KindName;
    public string OwnerRole => "Student";

    private sealed record Input(Guid SessionId);

    public string ResultUrl(AiJob job) =>
        $"/student/ai-learning/{JsonSerializer.Deserialize<Input>(job.InputJson, AiJobJson.Options)!.SessionId}#sa-quiz";

    public async Task<AiPrincipal?> EnterAsync(ClaimsPrincipal owner, CancellationToken ct)
    {
        if (!Orbit.Web.Ai.StudentLearning.StudentQuizSwitch.Enabled(configuration) || !await features.IsEnabledAsync(AiFeature.StudentLearning, ct)) return null;
        var who = await principals.ResolveAsync(owner, ct);
        return who.Role == AiRole.Student ? who : null;
    }

    public async Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct)
    {
        if (input.ValueKind != JsonValueKind.Object ||
            !input.TryGetProperty("sessionId", out var idValue) || !idValue.TryGetGuid(out var sessionId)) return AiJobPlan.Refused("Invalid");
        // The service's owner checks: another student's lesson is "not found".
        var page = await learning.GetAsync(who, sessionId, ct);
        if (page is null) return AiJobPlan.Refused("NotFound");
        if (!page.ContentAvailable) return AiJobPlan.Refused("SourcesChanged");
        if (page.State.Lesson is null && page.State.Explanation is null) return AiJobPlan.Refused("NoLesson");
        return new AiJobPlan(null, JsonSerializer.Serialize(new Input(sessionId), AiJobJson.Options), Guid.NewGuid());
    }

    public async Task<AiJobRunResult> RunAsync(AiPrincipal who, AiJob job, IAiJobProgress progress, CancellationToken ct)
    {
        var input = JsonSerializer.Deserialize<Input>(job.InputJson, AiJobJson.Options)!;
        await progress.ReportAsync(10, "Generating", ct);
        var result = await learning.GenerateQuizAsync(who, input.SessionId, job.ResultId, ct);
        return new AiJobRunResult(result.Status == "QuizReady", result.Status);
    }

    public async Task<bool> ResultExistsAsync(AiJob job, CancellationToken ct)
    {
        var input = JsonSerializer.Deserialize<Input>(job.InputJson, AiJobJson.Options)!;
        var stateJson = await db.Set<AiLearningSession>().AsNoTracking()
            .Where(x => x.Id == input.SessionId && x.StudentUserId == job.OwnerUserId).Select(x => x.StateJson).SingleOrDefaultAsync(ct);
        return stateJson is not null &&
               JsonSerializer.Deserialize<LearningState>(stateJson, AiJobJson.Options)?.Quiz?.Id == job.ResultId.ToString("N");
    }
}
