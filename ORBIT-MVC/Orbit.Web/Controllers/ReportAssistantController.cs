using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Web.Ai;
using Orbit.Web.Infrastructure;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Controllers;

/// <summary>
/// Questions about the figures of ORBIT, for every role. The role comes from the sign-in and never from the request, and an account with two roles gets
/// nothing. All access checks are in <see cref="ReportService"/>; nothing here changes a record.
/// </summary>
[Authorize(Roles = "School,Teacher,Admin,Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("assistant")]
public sealed class ReportAssistantController(ReportAssistant assistant, IAiPrincipalResolver principals) : Controller
{
    /// <summary>The questions that fit a page, for the page to offer. 404 for a page of another role.</summary>
    [HttpGet("pages/{page}")]
    [EnableRateLimiting(WorkRateLimits.ReportRead)]
    public async Task<IActionResult> Page(string page, CancellationToken ct)
    {
        var who = await principals.ResolveAsync(User, ct);
        if (ReportAssistant.AudienceOf(who.Role) is not { } audience) return Forbid();
        return AssistantPages.Find(page, audience) is { } found ? Json(AssistantPages.View(found)) : NotFound();
    }

    [HttpPost("ask")]
    [MaxRequestBody(16 * 1024)]
    [EnableRateLimiting(WorkRateLimits.ReportAnalysis)]
    public async Task<IActionResult> Ask([FromBody] AssistantRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var (view, failure) = await assistant.AskAsync(await principals.ResolveAsync(User, ct), request, ct);
        if (view is not null) return Json(view);
        if (failure == ReportFailure.NoAccess) return Forbid();
        if (failure == ReportFailure.NotFound) return NotFound();
        ModelState.AddModelError("filters", Say("أحد الخيارات المحددة في الصفحة لم يعد صالحًا. اختر من جديد.", "One of the page's filters is no longer valid. Choose again."));
        return ValidationProblem(statusCode: StatusCodes.Status400BadRequest, modelStateDictionary: ModelState);
    }
}
