using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

public sealed record StrategyPreviewRequest(List<string>? Strategies, string? CustomStrategy, int DurationMinutes, string? Language);

/// <summary>
/// JSON endpoints for the teaching plan and the optional documents of a teacher's own lesson. None of them calls a model or uses credits.
/// The service checks owner, school, sources and the saved version on every request; another teacher's lesson answers 404.
/// </summary>
[Authorize(Roles = "Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeacherLessonPlanController(TeacherStudioAccess access, TeacherStudioService studio, LessonOutputService outputs,
    IStringLocalizer<TeacherAiResource> text) : Controller
{
    [HttpGet("teacher/lessons/strategies")]
    public async Task<IActionResult> Strategies(CancellationToken ct) => await access.EnterAsync(User, ct) is null ? NotFound() : Ok(new
    {
        maxStrategies = TeachingStrategies.MaxStrategies,
        strategies = TeacherLessonOptions.Strategies.Select(x => TeachingStrategies.Find(x.Code)!).Select(x => new { x.Code, ar = x.Name.Ar, en = x.Name.En })
    });

    /// <summary>The phases and minutes that a choice would give, before anything is generated.</summary>
    [HttpPost("teacher/lessons/strategies/preview")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Preview([FromBody] StrategyPreviewRequest? request, CancellationToken ct)
    {
        if (await access.EnterAsync(User, ct) is null) return NotFound();
        if (request is null) return Problem("Invalid");
        var codes = (request.Strategies ?? []).Distinct().ToList();
        var custom = TeacherLessonOptions.CleanText(request.CustomStrategy, TeacherLessonOptions.MaxCustomStrategyLength);
        if (request.DurationMinutes is < 10 or > 240 || codes.Count + custom.Length == 0 || codes.Count > TeachingStrategies.MaxStrategies ||
            codes.Any(code => TeachingStrategies.Find(code) is null)) return Problem("Invalid");
        return TeachingStrategies.Phases(codes, custom, request.DurationMinutes, request.Language != "en") is { } phases
            ? Ok(new { request.DurationMinutes, phases }) : Problem("StrategyTime");
    }

    [HttpGet("teacher/ai-studio/{id:guid}/plan")]
    public async Task<IActionResult> Plan(Guid id, CancellationToken ct) =>
        await access.EnterAsync(User, ct) is { } who && await studio.GetPlanAsync(who, id, ct) is { } plan ? Ok(plan) : NotFound();

    [HttpPost("teacher/ai-studio/{id:guid}/plan")]
    [RequestSizeLimit(128 * 1024)]
    public async Task<IActionResult> SavePlan(Guid id, [FromBody] LessonPlanEdit? edit, CancellationToken ct)
    {
        if (await access.EnterAsync(User, ct) is not { } who) return NotFound();
        if (edit?.Version is null) return Problem("Invalid");
        var result = await studio.SavePlanAsync(who, id, edit, ct);
        return result.Status == "Ok" ? Ok(await studio.GetPlanAsync(who, id, ct)) : Problem(result.Status);
    }

    [HttpPost("teacher/ai-studio/{id:guid}/plan/strategy")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> ChangeStrategy(Guid id, [FromBody] LessonStrategyChange? change, CancellationToken ct)
    {
        if (await access.EnterAsync(User, ct) is not { } who) return NotFound();
        if (change?.Version is null) return Problem("Invalid");
        var result = await studio.ChangeStrategyAsync(who, id, change, ct);
        return result.Status == "Ok" ? Ok(await studio.GetPlanAsync(who, id, ct)) : Problem(result.Status);
    }

    /// <summary>The teacher takes one line or question of "toReview" as it is. To correct it instead, the section or the question is edited.</summary>
    [HttpPost("teacher/ai-studio/{id:guid}/review/{itemId}/accept")]
    public async Task<IActionResult> Accept(Guid id, string itemId, string? version, CancellationToken ct)
    {
        if (await access.EnterAsync(User, ct) is not { } who) return NotFound();
        var result = await studio.AcceptReviewItemAsync(who, id, version ?? "", itemId, ct);
        return result.Status == "ReviewAccepted" ? Ok(await studio.GetPlanAsync(who, id, ct)) : Problem(result.Status);
    }

    [HttpGet("teacher/ai-studio/{id:guid}/outputs")]
    public async Task<IActionResult> Outputs(Guid id, CancellationToken ct) =>
        await access.EnterAsync(User, ct) is { } who && await outputs.GetAsync(who, id, ct) is { } list ? Ok(Described(list)) : NotFound();

    /// <summary>Makes one document or tries it again. replace=true also overwrites a preparation the teacher edited.</summary>
    [HttpPost("teacher/ai-studio/{id:guid}/outputs/{kind:regex(^(preparation|pptx)$)}")]
    [EnableRateLimiting(Orbit.Web.Infrastructure.WorkRateLimits.LessonFiles)]
    public async Task<IActionResult> Build(Guid id, string kind, bool replace, CancellationToken ct)
    {
        if (await access.EnterAsync(User, ct) is not { } who) return NotFound();
        var result = await outputs.BuildAsync(who, id, kind, replace, ct);
        return result.Status == "Ok" ? Ok(Described(await outputs.GetAsync(who, id, ct) ?? [])) : Problem(result.Status);
    }

    private object Described(IReadOnlyList<LessonOutput> list) =>
        list.Select(x => new { x.Kind, x.Status, x.Reason, message = x.Reason is null ? null : Message(x.Reason), x.Outdated, x.Edited, x.CanBuild, x.OpenUrl, x.DownloadUrl,
            x.Warning, warningMessage = x.Warning is null ? null : Message(x.Warning) });

    private string Message(string status) => text["Status." + status].Value;

    private IActionResult Problem(string status) => status switch
    {
        "NotFound" => NotFound(),
        "Busy" or "PreparationEdited" or "PreparationArchived" or "Archived" or "SourcesChanged" => Conflict(new { status, message = Message(status) }),
        _ => BadRequest(new { status, message = Message(status) })
    };
}
