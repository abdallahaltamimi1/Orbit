using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Areas.Admin.Models;
using Orbit.Web.Resources;

namespace Orbit.Web.Areas.Admin.Controllers;

/// <summary>AI overview (settings, feature switches, health, usage, recent changes) and quota rules.</summary>
[Route("admin/ai")]
public sealed class AdminAiController(AiAdminAccess access, IStringLocalizer<AiAdminResource> text, AiFeatureService features,
    AiHealthService health, AiUsageReportService usage, AiQuotaService quotas) : AdminAiControllerBase(access, text)
{
    private const int UsageDays = 30;

    /// <summary>The model service is contacted only when the admin asks (check=true), so opening the page is always fast.</summary>
    [HttpGet("")]
    public async Task<IActionResult> Overview(bool check, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        return View(new AiOverviewPage(health.Describe(), await features.ListAsync(ct), check ? await health.CheckAsync(ct) : null,
            await usage.SummaryAsync(UsageDays, ct), await usage.RecentAuditAsync(10, ct)));
    }

    [HttpPost("features/{feature}")]
    public async Task<IActionResult> SetFeature(string feature, bool enabled, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        if (!Enum.TryParse<AiFeature>(feature, out var parsed) || !Enum.IsDefined(parsed)) return NotFound();
        return Respond(await features.SetAsync(adminId, parsed, enabled, ct), "/admin/ai");
    }

    [HttpGet("quotas")]
    public async Task<IActionResult> Quotas(CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        return View(new AiQuotaPage(await quotas.ListAsync(ct)));
    }

    /// <summary>Creates a rule (no id) or changes the number of an existing one (id given).</summary>
    [HttpPost("quotas")]
    public async Task<IActionResult> SaveQuota(Guid? id, string role, string plan, string feature, string period, int maxRequests, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid) return Failure(AiAdminResult.Fail("Error.Quota.Limit"));
        return Respond(await quotas.SaveAsync(adminId, new QuotaInput(id, role, plan, feature, period, maxRequests), ct), "/admin/ai/quotas");
    }

    [HttpPost("quotas/{id:guid}/delete")]
    public async Task<IActionResult> DeleteQuota(Guid id, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        return Respond(await quotas.DeleteAsync(adminId, id, ct), "/admin/ai/quotas");
    }
}
