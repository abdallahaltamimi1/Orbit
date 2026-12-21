using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.School.Controllers;

[Area("School")]
[Authorize(Roles = "School")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("schools/{schoolId:guid}/teachers/{teacherId:guid}/subscription-permissions")]
public sealed class TeacherSubscriptionPermissionsController(
    OrbitIdentityContext db, SchoolAccess schools, UserManager<OrbitUser> users) : Controller
{
    private async Task<bool> Manager(Guid schoolId, Guid userId, CancellationToken ct)
    {
        var activeRole = await (from account in db.Users.AsNoTracking()
            join grant in db.UserRoles.AsNoTracking() on account.Id equals grant.UserId
            join role in db.Roles.AsNoTracking() on grant.RoleId equals role.Id
            where account.Id == userId && account.AccountStatus == "Active" &&
                  !account.MustChangePassword && role.NormalizedName == "SCHOOL"
            select account.Id).AnyAsync(ct);
        return activeRole && await schools.IsManagerAsync(schoolId, userId, ct);
    }

    private async Task<bool> Ready(CancellationToken ct) => await db.Database.SqlQueryRaw<int>("""
        SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
            WHERE MigrationId=N'20261125065402_SubscriptionFoundation')
            AND OBJECT_ID(N'dbo.SchoolTeacherSubscriptionPermissions',N'U') IS NOT NULL
            THEN 1 ELSE 0 END AS [Value]
        """).SingleAsync(ct) == 1;

    private Task<TeacherInfo?> ActiveTeacher(Guid schoolId, Guid teacherId, CancellationToken ct) =>
        (from roster in db.Set<SchoolTeacher>().AsNoTracking()
         join teacher in db.Set<TeacherRecord>().AsNoTracking() on roster.TeacherId equals teacher.Id
         where roster.Id == teacherId && roster.SchoolId == schoolId && roster.Status == "Active"
         select new TeacherInfo(teacher.FullName)).SingleOrDefaultAsync(ct);

    [HttpGet("")]
    public async Task<IActionResult> Index(Guid schoolId, Guid teacherId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var managerId) ||
            !await Manager(schoolId, managerId, ct)) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var teacher = await ActiveTeacher(schoolId, teacherId, ct);
        if (teacher is null) return NotFound();
        var row = await db.Set<SchoolTeacherSubscriptionPermission>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.SchoolTeacherId == teacherId, ct);
        return View(new PermissionForm(schoolId, teacherId, teacher.Name,
            row is null ? "none" : Convert.ToHexString(row.Version),
            row?.Publishing ?? true, row?.Assignments ?? true, row?.LessonPublishing ?? true,
            row?.Planning ?? true, row?.Labs ?? true, row?.Classes ?? true,
            row?.BasicReports ?? true, row?.AdvancedReports ?? true, row?.Productivity ?? true,
            row?.UpdatedAt, row?.UpdatedByUserId));
    }

    [HttpPost("")]
    public async Task<IActionResult> Save(Guid schoolId, Guid teacherId, PermissionInput input,
        CancellationToken ct)
    {
        if (!input.Confirmed || string.IsNullOrWhiteSpace(input.Version) ||
            (input.Version != "none" && (input.Version.Length != 16 || !input.Version.All(Uri.IsHexDigit))))
            return BadRequest();
        if (!Guid.TryParse(users.GetUserId(User), out var managerId)) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Manager(schoolId, managerId, ct)) return Forbid();
        var locked = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.SchoolTeachers WITH (UPDLOCK,HOLDLOCK)
            WHERE Id={teacherId} AND SchoolId={schoolId} AND Status={"Active"}
            """).AnyAsync(ct);
        if (!locked || await ActiveTeacher(schoolId, teacherId, ct) is null) return NotFound();
        var row = await db.Set<SchoolTeacherSubscriptionPermission>()
            .SingleOrDefaultAsync(x => x.SchoolTeacherId == teacherId, ct);
        if (row is null && input.Version != "none" || row is not null &&
            !string.Equals(Convert.ToHexString(row.Version), input.Version, StringComparison.OrdinalIgnoreCase))
            return Conflict(Orbit.Web.ServerText.Say("تغيرت الصلاحيات. أعد تحميل الصفحة.", "The permissions changed. Reload the page."));
        if (row is null)
        {
            row = new SchoolTeacherSubscriptionPermission { SchoolTeacherId = teacherId };
            db.Add(row);
        }
        row.Publishing = input.Publishing;
        row.Assignments = input.Assignments;
        row.LessonPublishing = input.LessonPublishing;
        row.Planning = input.Planning;
        row.Labs = input.Labs;
        row.Classes = input.Classes;
        row.BasicReports = input.BasicReports;
        row.AdvancedReports = input.AdvancedReports;
        row.Productivity = input.Productivity;
        row.UpdatedByUserId = managerId;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Orbit.Web.ServerText.Say("تغيرت الصلاحيات. أعد تحميل الصفحة.", "The permissions changed. Reload the page.")); }
        catch (DbUpdateException) { return Conflict(Orbit.Web.ServerText.Say("تعذر حفظ الصلاحيات. أعد تحميل الصفحة.", "The permissions could not be saved. Reload the page.")); }
        return Redirect($"/schools/{schoolId}/teachers/{teacherId}/subscription-permissions");
    }

    private sealed record TeacherInfo(string Name);
    public sealed record PermissionForm(Guid SchoolId, Guid TeacherId, string TeacherName, string Version,
        bool Publishing, bool Assignments, bool LessonPublishing, bool Planning, bool Labs,
        bool Classes, bool BasicReports, bool AdvancedReports, bool Productivity,
        DateTimeOffset? UpdatedAt, Guid? UpdatedByUserId);
    public sealed class PermissionInput
    {
        public string Version { get; set; } = "";
        public bool Confirmed { get; set; }
        public bool Publishing { get; set; }
        public bool Assignments { get; set; }
        public bool LessonPublishing { get; set; }
        public bool Planning { get; set; }
        public bool Labs { get; set; }
        public bool Classes { get; set; }
        public bool BasicReports { get; set; }
        public bool AdvancedReports { get; set; }
        public bool Productivity { get; set; }
    }
}
