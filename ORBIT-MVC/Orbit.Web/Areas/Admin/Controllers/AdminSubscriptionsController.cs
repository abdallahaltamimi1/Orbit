using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin/subscriptions")]
public sealed class AdminSubscriptionsController(OrbitIdentityContext db, UserManager<OrbitUser> users) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string kind = "School", string? search = null, int page = 1,
        CancellationToken ct = default)
    {
        if (kind is not ("School" or "Teacher") || search?.Length > 100 || page is < 1 or > 100000)
            return BadRequest();
        if (!Guid.TryParse(users.GetUserId(User), out var adminId)) return Forbid();
        var activeAdmin = await (from user in db.Users.AsNoTracking()
            join grant in db.UserRoles.AsNoTracking() on user.Id equals grant.UserId
            join role in db.Roles.AsNoTracking() on grant.RoleId equals role.Id
            where user.Id == adminId && user.AccountStatus == "Active" &&
                  !user.MustChangePassword && role.NormalizedName == "ADMIN"
            select user.Id).AnyAsync(ct);
        if (!activeAdmin) return Forbid();
        var ready = await db.Database.SqlQueryRaw<int>("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
                WHERE MigrationId=N'20261125065402_SubscriptionFoundation')
                AND OBJECT_ID(N'dbo.Subscriptions',N'U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]
            """).SingleAsync(ct);
        if (ready != 1) return StatusCode(503);

        const int size = 20;
        var term = search?.Trim();
        List<OwnerRecord> owners;
        int total;
        if (kind == "Teacher")
        {
            var query = from user in db.Users.AsNoTracking()
                join grant in db.UserRoles.AsNoTracking() on user.Id equals grant.UserId
                join role in db.Roles.AsNoTracking() on grant.RoleId equals role.Id
                where role.NormalizedName == "TEACHER" && user.AccountStatus == "Active" &&
                      !user.MustChangePassword &&
                      (term == null || user.DisplayName.Contains(term) || (user.Email ?? "").Contains(term))
                select user;
            total = await query.CountAsync(ct);
            owners = await (from user in query.OrderBy(x => x.DisplayName).ThenBy(x => x.Id)
                    .Skip((page - 1) * size).Take(size)
                from subscription in db.Set<OrbitSubscription>().AsNoTracking()
                    .Where(x => x.TeacherUserId == user.Id).DefaultIfEmpty()
                select new OwnerRecord(user.Id, user.DisplayName, subscription)).ToListAsync(ct);
        }
        else
        {
            var query = db.Set<Orbit.Web.Data.School>().AsNoTracking().Where(x => x.Status == "Approved" &&
                (term == null || x.Name.Contains(term)));
            total = await query.CountAsync(ct);
            owners = await (from school in query.OrderBy(x => x.Name).ThenBy(x => x.Id)
                    .Skip((page - 1) * size).Take(size)
                from subscription in db.Set<OrbitSubscription>().AsNoTracking()
                    .Where(x => x.SchoolId == school.Id).DefaultIfEmpty()
                select new OwnerRecord(school.Id, school.Name, subscription)).ToListAsync(ct);
        }

        var now = DateTimeOffset.UtcNow;
        var rows = owners.Select(x => new SubscriptionRow(x.Id, x.Name,
            SubscriptionCatalog.Effective(x.Subscription, kind, now).Name,
            x.Subscription?.ProExpiresAt, x.Subscription is not null,
            x.Subscription?.PlanId is SubscriptionCatalog.TeacherProId or SubscriptionCatalog.SchoolProId,
            SubscriptionCatalog.Effective(x.Subscription, kind, now).Id,
            x.Subscription is null ? "none" : Convert.ToHexString(x.Subscription.Version))).ToList();
        return View(new SubscriptionDirectory(kind, term, page, size, total, rows));
    }

    private sealed record OwnerRecord(Guid Id, string Name, OrbitSubscription? Subscription);
    public sealed record SubscriptionRow(Guid Id, string Name, string EffectivePlan,
        DateTimeOffset? ProExpiresAt, bool HasRecord, bool HasProRecord, string EffectivePlanId, string Version);
    public sealed record SubscriptionDirectory(string Kind, string? Search, int Page, int PageSize,
        int Total, IReadOnlyList<SubscriptionRow> Rows);
}
