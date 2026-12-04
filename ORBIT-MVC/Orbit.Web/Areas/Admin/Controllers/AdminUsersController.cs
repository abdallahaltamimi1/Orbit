using System.Data;
using System.Text;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin/users")]
public sealed class AdminUsersController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    IStringLocalizer<AdminPagesResource> err) : Controller
{
    private async Task<Guid?> Actor(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return null;
        return await CurrentAdmin(id).AnyAsync(ct) ? id : null;
    }

    private IQueryable<Guid> CurrentAdmin(Guid id) =>
        from user in db.Users
        join member in db.UserRoles on user.Id equals member.UserId
        join role in db.Roles on member.RoleId equals role.Id
        where user.Id == id && user.AccountStatus == "Active" && !user.MustChangePassword && role.NormalizedName == "ADMIN"
        select user.Id;

    private async Task<bool> Ready(CancellationToken ct) => await db.Database.SqlQueryRaw<int>(
        "SELECT CASE WHEN OBJECT_ID(N'dbo.AdminAccountAudits',N'U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]")
        .SingleAsync(ct) == 1;
    private async Task<bool> ProfileAuditReady(CancellationToken ct) => await db.Database.SqlQueryRaw<int>("""
        SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
            WHERE MigrationId=N'20261202104600_AdminProfileEditAudit') THEN 1 ELSE 0 END AS [Value]
        """).SingleAsync(ct) == 1;
    private async Task<bool> ArchiveAuditReady(CancellationToken ct) => await db.Database.SqlQueryRaw<int>("""
        SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
            WHERE MigrationId=N'20261202105005_AdminAccountArchiveAudit') THEN 1 ELSE 0 END AS [Value]
        """).SingleAsync(ct) == 1;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? search, string? role, string? status, int page = 1, CancellationToken ct = default)
    {
        if (await Actor(ct) is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (search?.Length > 100 || role is not (null or "Admin" or "School" or "Teacher" or "Student") ||
            status is not (null or "Active" or "Suspended" or "Archived") || page is < 1 or > 100000) return BadRequest();
        var size = AdminWorkspacePreferences.Read(Request.Cookies[AdminWorkspacePreferences.NameCookie],
            Request.Cookies[AdminWorkspacePreferences.PageSizeCookie]).PageSize;
        var query = db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.DisplayName.Contains(term) || x.Email!.Contains(term));
        }
        if (status is not null) query = query.Where(x => x.AccountStatus == status);
        if (role is not null) query = query.Where(x => db.UserRoles.Any(member => member.UserId == x.Id &&
            db.Roles.Any(r => r.Id == member.RoleId && r.NormalizedName == role.ToUpper())));
        var count = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((page - 1) * size).Take(size)
            .Select(x => new UserRow(x.Id, x.DisplayName, x.Email ?? "", x.AccountStatus, x.CreatedAt))
            .ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToArray();
        var roles = await (from member in db.UserRoles.AsNoTracking()
                           join r in db.Roles.AsNoTracking() on member.RoleId equals r.Id
                           where ids.Contains(member.UserId)
                           select new { member.UserId, Role = r.Name ?? "" }).ToListAsync(ct);
        var roleNames = roles.GroupBy(x => x.UserId).ToDictionary(x => x.Key, x => string.Join(", ", x.Select(y => y.Role)));
        // Row actions post the account version the page was rendered with (the same optimistic check as the confirmation page).
        var versions = (await db.Users.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Version }).ToListAsync(ct))
            .ToDictionary(x => x.Id, x => Convert.ToHexString(x.Version));
        return View(new UserDirectory(rows, roleNames, search, role, status, page, size, count, versions));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        ViewData["CanEditProfile"] = await ProfileAuditReady(ct);
        ViewData["CanArchive"] = await ArchiveAuditReady(ct);
        var account = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (account is null) return NotFound();
        var roles = await (from member in db.UserRoles.AsNoTracking()
                           join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
                           where member.UserId == id select role.Name ?? "").ToListAsync(ct);
        var schoolIds = await db.Set<SchoolMembership>().AsNoTracking().Where(x => x.UserId == id)
            .Select(x => x.SchoolId).Union(
                from student in db.Set<StudentRecord>().AsNoTracking()
                join membership in db.Set<SchoolStudent>().AsNoTracking() on student.Id equals membership.StudentId
                where student.UserId == id select membership.SchoolId).Union(
                from teacher in db.Set<TeacherRecord>().AsNoTracking()
                join roster in db.Set<SchoolTeacher>().AsNoTracking() on teacher.Id equals roster.TeacherId
                where teacher.UserId == id select roster.SchoolId).Distinct().ToListAsync(ct);
        var schools = await db.Set<Orbit.Web.Data.School>().AsNoTracking().Where(x => schoolIds.Contains(x.Id))
            .Select(x => new SchoolInfo(x.Name, x.Status)).ToListAsync(ct);
        var audits = await (from audit in db.Set<AdminAccountAudit>().AsNoTracking()
                            join actor in db.Users.AsNoTracking() on audit.ActorId equals actor.Id
                            where audit.TargetId == id
                            orderby audit.OccurredAt descending
                            select new AuditInfo(audit.ActorId, actor.DisplayName, audit.Action, audit.PreviousStatus,
                                audit.NewStatus, audit.OccurredAt, audit.Reason)).Take(20).ToListAsync(ct);
        var edit = ViewData["CanEditProfile"] is true ? await LoadProfileEdit(id, ct) : null;
        return View(new UserDetails(account.Id, account.DisplayName, account.Email ?? "", account.AccountStatus,
            account.CreatedAt, account.Version, roles, schools, audits, edit));
    }

    [HttpGet("export.csv")]
    public async Task<IActionResult> Export(CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        var accounts = await db.Users.AsNoTracking().OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new UserRow(x.Id, x.DisplayName, x.Email ?? "", x.AccountStatus, x.CreatedAt))
            .ToListAsync(ct);
        var roles = await (from member in db.UserRoles.AsNoTracking()
            join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
            select new { member.UserId, Role = role.Name ?? "" }).ToListAsync(ct);
        var names = roles.GroupBy(x => x.UserId)
            .ToDictionary(group => group.Key, group => string.Join("; ", group.Select(x => x.Role)));
        var csv = new StringBuilder("\uFEFFname,email,role,status,registered_at\r\n");
        foreach (var account in accounts)
            csv.AppendJoin(',', AdminCsvCell.Escape(account.Name), AdminCsvCell.Escape(account.Email),
                AdminCsvCell.Escape(names.GetValueOrDefault(account.Id)), AdminCsvCell.Escape(account.Status),
                AdminCsvCell.Escape(account.CreatedAt.ToString("O"))).Append("\r\n");
        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv; charset=utf-8", "orbit-account-report.csv");
    }


    [HttpGet("{id:guid}/confirm")]
    public async Task<IActionResult> Confirm(Guid id, string operation, CancellationToken ct)
    {
        var actor = await Actor(ct); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (id == actor || operation is not ("Suspend" or "Reactivate" or "Archive")) return BadRequest();
        if (operation == "Archive" && !await ArchiveAuditReady(ct))
            return StatusCode(503, err["Err.ArchiveNotReady"].Value);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (user is null) return NotFound();
        if (operation == "Archive" ? user.AccountStatus is not ("Active" or "Suspended") :
            user.AccountStatus != (operation == "Suspend" ? "Active" : "Suspended")) return Conflict();
        return View(new Confirmation(id, user.DisplayName, user.Email ?? "", operation, Convert.ToHexString(user.Version)));
    }

    [HttpGet("{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!await ProfileAuditReady(ct)) return StatusCode(503, err["Err.EditNotReady"].Value);
        var input = await LoadProfileEdit(id, ct);
        return input is null ? NotFound() : View(input);
    }

    /// <summary>The editable profile fields and concurrency versions, or null when the account has no editable profile.</summary>
    private async Task<ProfileEditInput?> LoadProfileEdit(Guid id, CancellationToken ct)
    {
        var account = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        var profile = await db.Set<UserProfile>().AsNoTracking().SingleOrDefaultAsync(x => x.UserId == id, ct);
        if (account is null || profile is null || account.AccountStatus == "Archived") return null;
        var role = await db.UserRoles.AsNoTracking().Where(x => x.UserId == id)
            .Join(db.Roles.AsNoTracking(), link => link.RoleId, role => role.Id,
                (link, role) => role.NormalizedName ?? "").FirstOrDefaultAsync(ct) ?? "";
        return new ProfileEditInput { Id = id, Name = account.DisplayName, Role = role,
            Contact = profile.Contact, Location = role == "STUDENT" ? profile.Address : profile.Location,
            Version = Convert.ToHexString(account.Version), ProfileVersion = Convert.ToHexString(profile.Version) };
    }

    [HttpPost("{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, ProfileEditInput input, CancellationToken ct)
    {
        var actor = await Actor(ct);
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!await ProfileAuditReady(ct)) return StatusCode(503, err["Err.EditNotReady"].Value);
        if (!ModelState.IsValid || input.Id != id || string.IsNullOrWhiteSpace(input.Name) ||
            !ValidVersion(input.Version) || !ValidVersion(input.ProfileVersion)) return BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id={id}")
            .AnyAsync(ct)) return NotFound();
        if (!await CurrentAdmin(actor.Value).AnyAsync(ct)) return Forbid();
        var account = await db.Users.SingleOrDefaultAsync(x => x.Id == id, ct);
        var profile = await db.Set<UserProfile>().SingleOrDefaultAsync(x => x.UserId == id, ct);
        if (account is null || profile is null || account.AccountStatus == "Archived") return NotFound();
        if (Convert.ToHexString(account.Version) != input.Version ||
            Convert.ToHexString(profile.Version) != input.ProfileVersion) return Conflict(err["Err.ProfileChanged"].Value);
        var role = await db.UserRoles.Where(x => x.UserId == id)
            .Join(db.Roles, link => link.RoleId, identityRole => identityRole.Id,
                (link, identityRole) => identityRole.NormalizedName ?? "").FirstOrDefaultAsync(ct) ?? "";
        var name = input.Name.Trim();
        var contact = Clean(input.Contact);
        var location = Clean(input.Location);
        if (role == "SCHOOL" && (contact is null || location is null))
            return BadRequest(err["Err.SchoolContact"].Value);
        var beforeLocation = role == "STUDENT" ? profile.Address : profile.Location;
        var changed = new List<string>();
        if (account.DisplayName != name) { account.DisplayName = name; changed.Add("Name"); }
        if (role != "ADMIN")
        {
            if (profile.Contact != contact) { profile.Contact = contact; changed.Add("Contact"); }
            if (beforeLocation != location)
            {
                if (role == "STUDENT") profile.Address = location;
                else profile.Location = location;
                changed.Add("Location");
            }
        }
        if (changed.Count == 0) return RedirectToAction(nameof(Details), new { id });
        var now = DateTime.UtcNow;
        account.UpdatedAt = now;
        profile.UpdatedAt = now;
        db.Add(new AdminAccountAudit { Id = Guid.NewGuid(), ActorId = actor.Value, TargetId = id,
            Action = "ProfileEdit", PreviousStatus = account.AccountStatus, NewStatus = account.AccountStatus,
            OccurredAt = DateTimeOffset.UtcNow, Reason = string.Join(",", changed) });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(err["Err.ProfileChanged"].Value); }
        return RedirectToAction(nameof(Details), new { id });
    }

    private static bool ValidVersion(string? value) => value is { Length: 16 } && value.All(Uri.IsHexDigit);
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public sealed class ProfileEditInput
    {
        public Guid Id { get; set; }
        [Required, StringLength(100)] public string Name { get; set; } = "";
        [StringLength(200)] public string? Contact { get; set; }
        [StringLength(200)] public string? Location { get; set; }
        public string Role { get; set; } = "";
        [Required] public string Version { get; set; } = "";
        [Required] public string ProfileVersion { get; set; } = "";
    }

    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, string operation, string version, bool confirmed,
        string? reason, string? confirmationEmail, CancellationToken ct)
    {
        if (!confirmed || operation is not ("Suspend" or "Reactivate" or "Archive") || reason?.Length > 500 ||
            string.IsNullOrWhiteSpace(version) || version.Length != 16) return BadRequest();
        if (!Guid.TryParse(users.GetUserId(User), out var actorId) || actorId == id) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (operation == "Archive" && !await ArchiveAuditReady(ct))
            return StatusCode(503, err["Err.ArchiveNotReady"].Value);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // Serialize all Admin status decisions, including last-admin checks.
        if (!await db.Database.SqlQuery<int>(
            $"SELECT 1 AS [Value] FROM dbo.AspNetRoles WITH (UPDLOCK,HOLDLOCK) WHERE NormalizedName={"ADMIN"}")
            .AnyAsync(ct)) return Conflict();
        if (!await CurrentAdmin(actorId).AnyAsync(ct)) return Forbid();
        if (!await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id={id}")
            .AnyAsync(ct)) return NotFound();
        var target = await db.Users.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (target is null) return NotFound();
        var previous = target.AccountStatus;
        var next = operation switch { "Suspend" => "Suspended", "Reactivate" => "Active", _ => "Archived" };
        if (operation == "Archive" ? previous is not ("Active" or "Suspended") :
            previous != (operation == "Suspend" ? "Active" : "Suspended")) return Conflict(err["Err.AccountChanged"].Value);
        if (Convert.ToHexString(target.Version) != version) return Conflict(err["Err.AccountChanged"].Value);
        if (operation == "Archive" && !string.Equals(confirmationEmail, target.Email, StringComparison.Ordinal))
            return BadRequest(err["Err.ArchiveEmail"].Value);
        if ((operation is "Suspend" or "Archive") && previous == "Active" && await (from member in db.UserRoles
            join role in db.Roles on member.RoleId equals role.Id
            where member.UserId == id && role.NormalizedName == "ADMIN"
            select member.UserId).AnyAsync(ct))
        {
            var activeAdmins = await (from user in db.Users
                join member in db.UserRoles on user.Id equals member.UserId
                join role in db.Roles on member.RoleId equals role.Id
                where user.AccountStatus == "Active" && role.NormalizedName == "ADMIN"
                select user.Id).Distinct().CountAsync(ct);
            if (activeAdmins <= 1) return Conflict(err["Err.LastAdmin"].Value);
        }
        target.AccountStatus = next;
        target.SecurityStamp = Guid.NewGuid().ToString("N");
        target.UpdatedAt = DateTime.UtcNow;
        db.Add(new AdminAccountAudit { Id = Guid.NewGuid(), ActorId = actorId, TargetId = id,
            Action = operation, PreviousStatus = previous, NewStatus = next,
            OccurredAt = DateTimeOffset.UtcNow, Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim() });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(err["Err.AccountChanged"].Value); }
        return RedirectToAction(nameof(Details), new { id });
    }

    public sealed record UserRow(Guid Id, string Name, string Email, string Status, DateTime CreatedAt);
    public sealed record UserDirectory(IReadOnlyList<UserRow> Users, IReadOnlyDictionary<Guid, string> Roles,
        string? Search, string? Role, string? Status, int Page, int PageSize, int Total,
        IReadOnlyDictionary<Guid, string> Versions);
    public sealed record SchoolInfo(string Name, string Status);
    public sealed record AuditInfo(Guid ActorId, string Actor, string Action, string PreviousStatus, string NewStatus, DateTimeOffset At, string? Reason);
    public sealed record UserDetails(Guid Id, string Name, string Email, string Status, DateTime CreatedAt,
        byte[] Version, IReadOnlyList<string> Roles, IReadOnlyList<SchoolInfo> Schools, IReadOnlyList<AuditInfo> Audits,
        ProfileEditInput? Edit);
    public sealed record Confirmation(Guid Id, string Name, string Email, string Action, string Version);
}
