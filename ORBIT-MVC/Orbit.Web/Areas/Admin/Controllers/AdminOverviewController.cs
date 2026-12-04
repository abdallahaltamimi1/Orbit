using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin")]
public sealed class AdminOverviewController(OrbitIdentityContext db, UserManager<OrbitUser> users) : Controller
{
    private async Task<bool> ActiveAdmin(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return false;
        return await (from account in db.Users.AsNoTracking()
            join member in db.UserRoles.AsNoTracking() on account.Id equals member.UserId
            join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
            where account.Id == id && account.AccountStatus == "Active" && !account.MustChangePassword &&
                  role.NormalizedName == "ADMIN"
            select account.Id).AnyAsync(ct);
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!await ActiveAdmin(ct)) return Forbid();
        var usersCount = await db.Users.CountAsync(ct);
        var schoolCounts = await db.Set<Orbit.Web.Data.School>().AsNoTracking().GroupBy(x => x.Status)
            .Select(x => new { Status = x.Key, Count = x.Count() }).ToListAsync(ct);
        var countByStatus = schoolCounts.ToDictionary(x => x.Status, x => x.Count);
        var pendingReviews = await (from review in db.Set<SchoolRegistrationReview>().AsNoTracking()
            join school in db.Set<Orbit.Web.Data.School>().AsNoTracking() on review.SchoolId equals school.Id
            where review.Status == "Pending" && school.Status == "Pending"
            select review.Id).CountAsync(ct);
        var roleCounts = await (from member in db.UserRoles.AsNoTracking()
            join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
            group member by role.Name into grouped
            select new { Role = grouped.Key, Count = grouped.Count() }).ToListAsync(ct);
        var roles = roleCounts.Select(x => new RoleCount(x.Role ?? "Unknown", x.Count))
            .OrderBy(x => x.Role).ToList();
        var recentSchools = await db.Set<Orbit.Web.Data.School>().AsNoTracking()
            .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Take(6)
            .Select(x => new SchoolRow(x.Id, x.Name, x.Location, x.Status, x.CreatedAt))
            .ToListAsync(ct);
        var recentActions = await AdminInsightsController.AuditEvents(db)
            .OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(6).ToListAsync(ct);
        var pendingReports = await db.Set<ChannelPost>().AsNoTracking().CountAsync(post => !post.IsHidden && post.DeletedAt == null &&
            db.Set<ChannelPostReport>().Any(report => report.PostId == post.Id && report.ResolvedAt == null), ct);

        // Subscription figures exist only after the subscription foundation migration; otherwise they are shown as unavailable.
        int? activeSubscriptions = null, expiringSubscriptions = null;
        var subscriptionsReady = await db.Database.SqlQueryRaw<int>("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
                WHERE MigrationId=N'20261125065402_SubscriptionFoundation')
                AND OBJECT_ID(N'dbo.Subscriptions',N'U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]
            """).SingleAsync(ct) == 1;
        if (subscriptionsReady)
        {
            var now = DateTimeOffset.UtcNow;
            var soon = now.AddDays(7);
            var active = db.Set<OrbitSubscription>().AsNoTracking().Where(x =>
                (x.PlanId == SubscriptionCatalog.TeacherProId || x.PlanId == SubscriptionCatalog.SchoolProId) &&
                x.ProActivatedAt != null && x.ProActivatedAt <= now && (x.ProExpiresAt == null || x.ProExpiresAt > now));
            activeSubscriptions = await active.CountAsync(ct);
            expiringSubscriptions = await active.CountAsync(x => x.ProExpiresAt != null && x.ProExpiresAt <= soon, ct);
        }

        var recentUserRows = await db.Users.AsNoTracking().OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Take(5)
            .Select(x => new { x.Id, x.DisplayName, x.AccountStatus, x.CreatedAt }).ToListAsync(ct);
        var recentIds = recentUserRows.Select(x => x.Id).ToArray();
        var recentRoles = await (from member in db.UserRoles.AsNoTracking()
            join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
            where recentIds.Contains(member.UserId)
            select new { member.UserId, Role = role.Name ?? "" }).ToListAsync(ct);
        var recentUsers = recentUserRows.Select(x => new RecentUser(x.Id, x.DisplayName, x.AccountStatus,
            recentRoles.FirstOrDefault(r => r.UserId == x.Id)?.Role ?? "", x.CreatedAt)).ToList();

        var today = DateTime.UtcNow;
        var firstMonth = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-5);
        var perMonth = await db.Users.AsNoTracking().Where(x => x.CreatedAt >= firstMonth)
            .GroupBy(x => new { x.CreatedAt.Year, x.CreatedAt.Month })
            .Select(x => new { x.Key.Year, x.Key.Month, Count = x.Count() }).ToListAsync(ct);
        var months = Enumerable.Range(0, 6).Select(index => firstMonth.AddMonths(index))
            .Select(month => new MonthCount(month, perMonth.FirstOrDefault(x => x.Year == month.Year && x.Month == month.Month)?.Count ?? 0))
            .ToList();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        var health = await AdminInsightsController.Probe(db, timeout.Token, ct);
        return View(new Dashboard(usersCount, schoolCounts.Sum(x => x.Count), pendingReviews,
            countByStatus.GetValueOrDefault("Approved"), countByStatus.GetValueOrDefault("Rejected"),
            roles, recentSchools, recentActions, pendingReports, activeSubscriptions, expiringSubscriptions,
            recentUsers, months, health));
    }

    [HttpGet("schools")]
    public async Task<IActionResult> Schools(string? search, string? status, int page = 1, CancellationToken ct = default)
    {
        if (!await ActiveAdmin(ct)) return Forbid();
        if (search?.Length > 100 || status is not (null or "Pending" or "Approved" or "Rejected" or "Suspended" or "Archived") ||
            page is < 1 or > 100000) return BadRequest();
        const int size = 20;
        var query = db.Set<Orbit.Web.Data.School>().AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.Name.Contains(term) || x.Location.Contains(term));
        }
        if (status is not null) query = query.Where(x => x.Status == status);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((page - 1) * size).Take(size)
            .Select(x => new SchoolRow(x.Id, x.Name, x.Location, x.Status, x.CreatedAt))
            .ToListAsync(ct);
        return View(new SchoolDirectory(rows, search, status, page, size, count));
    }

    [HttpGet("schools/{id:guid}")]
    public async Task<IActionResult> School(Guid id, CancellationToken ct)
    {
        if (!await ActiveAdmin(ct)) return Forbid();
        var school = await db.Set<Orbit.Web.Data.School>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (school is null) return NotFound();
        var reviews = await (from review in db.Set<SchoolRegistrationReview>().AsNoTracking()
            join requester in db.Users.AsNoTracking() on review.RequestedById equals requester.Id
            where review.SchoolId == id
            orderby review.CreatedAt descending, review.Id descending
            select new ReviewRow(review.Id, review.Status, review.Reason, review.CreatedAt,
                review.DecidedAt, review.RequestedById, requester.DisplayName, review.DecidedById))
            .ToListAsync(ct);
        var reviewerIds = reviews.Where(x => x.DecidedById.HasValue).Select(x => x.DecidedById!.Value).Distinct().ToArray();
        var reviewerNames = await db.Users.AsNoTracking().Where(x => reviewerIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
        var managers = await (from member in db.Set<SchoolMembership>().AsNoTracking()
            join account in db.Users.AsNoTracking() on member.UserId equals account.Id
            where member.SchoolId == id && member.MembershipRole == "Manager"
            orderby account.DisplayName
            select new ManagerRow(account.Id, account.DisplayName, account.Email ?? "",
                account.AccountStatus, member.Status)).ToListAsync(ct);
        var levels = await db.Set<SchoolLevel>().AsNoTracking().Where(x => x.SchoolId == id)
            .OrderBy(x => x.LevelCode).Select(x => x.LevelCode).ToListAsync(ct);
        return View(new SchoolDetails(school.Id, school.Name, school.Status, school.Type,
            school.Location, school.Contact, school.Address, school.Phone, school.Website,
            school.CreatedAt, levels, reviews, reviewerNames, managers));
    }

    [HttpGet("audit-logs")]
    public async Task<IActionResult> AuditLogs(int page = 1, CancellationToken ct = default)
    {
        if (!await ActiveAdmin(ct)) return Forbid();
        if (page is < 1 or > 100000) return BadRequest();
        const int size = 30;
        var query = db.Set<AdminAccountAudit>().AsNoTracking();
        var count = await query.CountAsync(ct);
        var rows = await (from audit in query
            join actor in db.Users.AsNoTracking() on audit.ActorId equals actor.Id
            join target in db.Users.AsNoTracking() on audit.TargetId equals target.Id
            orderby audit.OccurredAt descending, audit.Id descending
            select new AuditRow(audit.Id, audit.ActorId, actor.DisplayName, audit.TargetId,
                target.DisplayName, audit.Action, audit.PreviousStatus, audit.NewStatus,
                audit.OccurredAt, audit.Reason)).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return View(new AuditDirectory(rows, page, size, count));
    }

    public sealed record RoleCount(string Role, int Count);
    public sealed record SchoolRow(Guid Id, string Name, string Location, string Status, DateTime CreatedAt);
    public sealed record AuditRow(Guid Id, Guid ActorId, string Actor, Guid TargetId, string Target,
        string Action, string PreviousStatus, string NewStatus, DateTimeOffset At, string? Reason);
    public sealed record RecentUser(Guid Id, string Name, string Status, string Role, DateTime CreatedAt);
    public sealed record MonthCount(DateTime Month, int Count);
    public sealed record Dashboard(int Users, int Schools, int PendingReviews, int ApprovedSchools,
        int RejectedSchools, IReadOnlyList<RoleCount> Roles, IReadOnlyList<SchoolRow> RecentSchools,
        IReadOnlyList<AdminInsightsController.AuditEvent> RecentActions, int PendingReports, int? ActiveSubscriptions,
        int? ExpiringSubscriptions, IReadOnlyList<RecentUser> RecentUsers, IReadOnlyList<MonthCount> Months,
        AdminInsightsController.HealthPage Health);
    public sealed record SchoolDirectory(IReadOnlyList<SchoolRow> Schools, string? Search, string? Status,
        int Page, int PageSize, int Total);
    public sealed record ReviewRow(Guid Id, string Status, string? Reason, DateTime CreatedAt,
        DateTime? DecidedAt, Guid RequestedById, string RequestedBy, Guid? DecidedById);
    public sealed record ManagerRow(Guid Id, string Name, string Email, string AccountStatus, string MembershipStatus);
    public sealed record SchoolDetails(Guid Id, string Name, string Status, string Type, string Location,
        string Contact, string? Address, string? Phone, string? Website, DateTime CreatedAt,
        IReadOnlyList<string> Levels, IReadOnlyList<ReviewRow> Reviews,
        IReadOnlyDictionary<Guid, string> ReviewerNames, IReadOnlyList<ManagerRow> Managers);
    public sealed record AuditDirectory(IReadOnlyList<AuditRow> Rows, int Page, int PageSize, int Total);
}
