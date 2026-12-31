using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Areas.Admin.Models;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin/subscriptions")]
public sealed class AdminSubscriptionActionsController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    IStringLocalizer<AdminPagesResource> err, SubscriptionActivationService activation) : Controller
{
    private static string? OwnerKind(string kind) => kind switch
    {
        "teacher" => "Teacher",
        "school" => "School",
        _ => null
    };

    private IQueryable<Guid> ActiveAdmins(Guid id) =>
        from account in db.Users
        join grant in db.UserRoles on account.Id equals grant.UserId
        join role in db.Roles on grant.RoleId equals role.Id
        where account.Id == id && account.AccountStatus == "Active" &&
              !account.MustChangePassword && role.NormalizedName == "ADMIN"
        select account.Id;

    private async Task<bool> Ready(CancellationToken ct) => await db.Database.SqlQueryRaw<int>("""
        SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
            WHERE MigrationId=N'20261125065402_SubscriptionFoundation')
            AND OBJECT_ID(N'dbo.Subscriptions',N'U') IS NOT NULL
            AND OBJECT_ID(N'dbo.SubscriptionAdminAudits',N'U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]
        """).SingleAsync(ct) == 1;

    private async Task<string?> EligibleOwner(string kind, Guid ownerId, CancellationToken ct)
    {
        if (kind == "Teacher")
            return await (from account in db.Users.AsNoTracking()
                join grant in db.UserRoles.AsNoTracking() on account.Id equals grant.UserId
                join role in db.Roles.AsNoTracking() on grant.RoleId equals role.Id
                where account.Id == ownerId && account.AccountStatus == "Active" &&
                      !account.MustChangePassword && role.NormalizedName == "TEACHER"
                select account.DisplayName).SingleOrDefaultAsync(ct);
        return await db.Set<Orbit.Web.Data.School>().AsNoTracking()
            .Where(x => x.Id == ownerId && x.Status == "Approved")
            .Select(x => x.Name).SingleOrDefaultAsync(ct);
    }

    private async Task<string?> OwnerName(string kind, Guid ownerId, CancellationToken ct) => kind == "Teacher"
        ? await db.Users.AsNoTracking().Where(x => x.Id == ownerId)
            .Select(x => x.DisplayName).SingleOrDefaultAsync(ct)
        : await db.Set<Orbit.Web.Data.School>().AsNoTracking().Where(x => x.Id == ownerId)
            .Select(x => x.Name).SingleOrDefaultAsync(ct);

    private IQueryable<OrbitSubscription> Subscription(string kind, Guid ownerId) =>
        db.Set<OrbitSubscription>().Where(x => kind == "Teacher"
            ? x.TeacherUserId == ownerId : x.SchoolId == ownerId);

    [HttpGet("{kind}/{ownerId:guid}/activate")]
    public async Task<IActionResult> Confirm(string kind, Guid ownerId, CancellationToken ct)
    {
        var ownerKind = OwnerKind(kind);
        if (ownerKind is null) return NotFound();
        if (!Guid.TryParse(users.GetUserId(User), out var adminId) || !await ActiveAdmins(adminId).AnyAsync(ct))
            return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var name = await EligibleOwner(ownerKind, ownerId, ct);
        if (name is null) return NotFound();
        var row = await Subscription(ownerKind, ownerId).AsNoTracking().SingleOrDefaultAsync(ct);
        var now = DateTimeOffset.UtcNow;
        if (ProActions.Of(row, ownerKind, now).Intent is not { } intent) return Conflict(err["Err.ProNoEnd"].Value);
        var current = SubscriptionCatalog.Effective(row, ownerKind, now);
        return View(new ActivationForm(kind, ownerId, name, current.Name,
            row?.ProExpiresAt, row is null ? "none" : Convert.ToHexString(row.Version), intent));
    }

    /// <summary>Activates, extends or renews Pro. The version stops a second click from adding the period twice.
    /// <paramref name="intent"/> is the action the administrator saw; when the status has changed since (for example Pro
    /// expired while the dialog was open) nothing is saved.</summary>
    [HttpPost("{kind}/{ownerId:guid}/activate")]
    public async Task<IActionResult> Activate(string kind, Guid ownerId, string duration, string? reason,
        string version, bool confirmed, CancellationToken ct, ProIntent? intent = null)
    {
        var ownerKind = OwnerKind(kind);
        if (ownerKind is null) return NotFound();
        if (!ModelState.IsValid || !confirmed || duration is not ("ThirtyDays" or "NinetyDays" or "OneYear") ||
            string.IsNullOrWhiteSpace(reason) || reason.Length > 500 || string.IsNullOrWhiteSpace(version) ||
            (version != "none" && (version.Length != 16 || !version.All(Uri.IsHexDigit)))) return BadRequest();
        if (!Guid.TryParse(users.GetUserId(User), out var adminId)) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await ActiveAdmins(adminId).AnyAsync(ct)) return Forbid();
        // Lock the owner before checking or creating its unique subscription row.
        var ownerExists = ownerKind == "Teacher"
            ? await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id={ownerId}").AnyAsync(ct)
            : await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK,HOLDLOCK) WHERE Id={ownerId}").AnyAsync(ct);
        if (!ownerExists || await EligibleOwner(ownerKind, ownerId, ct) is null) return NotFound();

        var existing = await Subscription(ownerKind, ownerId).AsNoTracking().SingleOrDefaultAsync(ct);
        if (existing is null && version != "none" || existing is not null &&
            !string.Equals(Convert.ToHexString(existing.Version), version, StringComparison.OrdinalIgnoreCase))
            return Conflict(err["Err.SubChanged"].Value);

        var now = DateTimeOffset.UtcNow;
        var available = ProActions.Of(existing, ownerKind, now).Intent;
        // Pro without an end date: adding a period would shorten it instead of extending it.
        if (available is null) return Conflict(err["Err.ProNoEnd"].Value);
        if (intent is not null && intent != available) return Conflict(err["Err.SubChanged"].Value);
        var result = await activation.ActivateOrExtendAsync(ownerKind, ownerId, Enum.Parse<ProDuration>(duration), now, ct);
        db.Add(new SubscriptionAdminAudit { Id = Guid.NewGuid(), SubscriptionId = result.Row.Id,
            AdminId = adminId, Action = result.Action, Reason = reason.Trim(), PreviousPlanId = result.PreviousPlanId,
            NewPlanId = result.Row.PlanId, PreviousProExpiresAt = result.PreviousExpiry,
            NewProExpiresAt = result.Row.ProExpiresAt, OccurredAt = now });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return Conflict(err["Err.SubChanged"].Value); }
        catch (DbUpdateException) { return Conflict(err["Err.SubSave"].Value); }
        return Redirect($"/admin/subscriptions?kind={ownerKind}");
    }

    [HttpGet("{kind}/{ownerId:guid}/downgrade")]
    public async Task<IActionResult> ConfirmDowngrade(string kind, Guid ownerId, CancellationToken ct)
    {
        var ownerKind = OwnerKind(kind);
        if (ownerKind is null) return NotFound();
        if (!Guid.TryParse(users.GetUserId(User), out var adminId) || !await ActiveAdmins(adminId).AnyAsync(ct))
            return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var name = await EligibleOwner(ownerKind, ownerId, ct);
        if (name is null) return NotFound();
        var row = await Subscription(ownerKind, ownerId).AsNoTracking().SingleOrDefaultAsync(ct);
        if (row is null || row.PlanId is not (SubscriptionCatalog.TeacherProId or SubscriptionCatalog.SchoolProId))
            return Conflict(err["Err.NoPro"].Value);
        return View(new DowngradeForm(kind, ownerId, name, row.PlanId, row.ProExpiresAt,
            Convert.ToHexString(row.Version)));
    }

    [HttpPost("{kind}/{ownerId:guid}/downgrade")]
    public async Task<IActionResult> Downgrade(string kind, Guid ownerId, string? reason,
        string version, bool confirmed, CancellationToken ct)
    {
        var ownerKind = OwnerKind(kind);
        if (ownerKind is null) return NotFound();
        if (!confirmed || string.IsNullOrWhiteSpace(reason) || reason.Length > 500 ||
            string.IsNullOrWhiteSpace(version) || version.Length != 16 || !version.All(Uri.IsHexDigit))
            return BadRequest();
        if (!Guid.TryParse(users.GetUserId(User), out var adminId)) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await ActiveAdmins(adminId).AnyAsync(ct)) return Forbid();
        var ownerExists = ownerKind == "Teacher"
            ? await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id={ownerId}").AnyAsync(ct)
            : await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK,HOLDLOCK) WHERE Id={ownerId}").AnyAsync(ct);
        if (!ownerExists || await EligibleOwner(ownerKind, ownerId, ct) is null) return NotFound();
        var existing = await Subscription(ownerKind, ownerId).AsNoTracking().SingleOrDefaultAsync(ct);
        if (existing is null || !string.Equals(Convert.ToHexString(existing.Version), version,
            StringComparison.OrdinalIgnoreCase) ||
            existing.PlanId is not (SubscriptionCatalog.TeacherProId or SubscriptionCatalog.SchoolProId))
            return Conflict(err["Err.SubChanged"].Value);

        var now = DateTimeOffset.UtcNow;
        var result = await activation.DowngradeAsync(ownerKind, ownerId, now, ct);
        if (result is null) return Conflict(err["Err.SubChanged"].Value);
        db.Add(new SubscriptionAdminAudit { Id = Guid.NewGuid(), SubscriptionId = result.Row.Id,
            AdminId = adminId, Action = "Downgrade", Reason = reason.Trim(),
            PreviousPlanId = result.PreviousPlanId, NewPlanId = result.Row.PlanId,
            PreviousProExpiresAt = result.PreviousExpiry, NewProExpiresAt = null, OccurredAt = now });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return Conflict(err["Err.SubChanged"].Value); }
        catch (DbUpdateException) { return Conflict(err["Err.SubSave"].Value); }
        return Redirect($"/admin/subscriptions/{kind}/{ownerId}/history");
    }

    [HttpGet("{kind}/{ownerId:guid}/history")]
    public async Task<IActionResult> History(string kind, Guid ownerId, CancellationToken ct)
    {
        var ownerKind = OwnerKind(kind);
        if (ownerKind is null) return NotFound();
        if (!Guid.TryParse(users.GetUserId(User), out var adminId) || !await ActiveAdmins(adminId).AnyAsync(ct))
            return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var name = await OwnerName(ownerKind, ownerId, ct);
        if (name is null) return NotFound();
        var row = await Subscription(ownerKind, ownerId).AsNoTracking().SingleOrDefaultAsync(ct);
        if (row is null) return NotFound();
        var audits = await (from x in db.Set<SubscriptionAdminAudit>().AsNoTracking()
                join admin in db.Users.AsNoTracking() on x.AdminId equals admin.Id
                where x.SubscriptionId == row.Id
                orderby x.OccurredAt descending, x.Id descending
                select new AuditRow(x.OccurredAt, x.Action, x.PreviousPlanId,
                    x.NewPlanId, x.PreviousProExpiresAt, x.NewProExpiresAt, x.Reason, x.AdminId, admin.DisplayName))
            .Take(50).ToListAsync(ct);
        return View(new SubscriptionHistory(kind, ownerId, name, row.PlanId, audits));
    }

    public sealed record ActivationForm(string Kind, Guid OwnerId, string OwnerName,
        string CurrentPlan, DateTimeOffset? CurrentExpiry, string Version, ProIntent Intent);
    public sealed record DowngradeForm(string Kind, Guid OwnerId, string OwnerName,
        string CurrentPlan, DateTimeOffset? CurrentExpiry, string Version);
    public sealed record AuditRow(DateTimeOffset At, string Action, string PreviousPlan,
        string NewPlan, DateTimeOffset? PreviousExpiry, DateTimeOffset? NewExpiry,
        string Reason, Guid AdminId, string Admin);
    public sealed record SubscriptionHistory(string Kind, Guid OwnerId, string OwnerName,
        string StoredPlan, IReadOnlyList<AuditRow> Audits);
}
