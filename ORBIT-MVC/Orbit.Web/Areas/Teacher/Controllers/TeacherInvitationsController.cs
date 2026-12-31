using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Controllers;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Teacher.Controllers;

[Area("Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeacherInvitationsController(OrbitIdentityContext db, SchoolAccess access, UserManager<OrbitUser> users) : Controller
{
    [Authorize(Roles = "Teacher")]
    [HttpGet("/account/teacher-invitations")]
    public async Task<IActionResult> Inbox(CancellationToken ct)
    {
        if (!TryUserId(out var teacher)) return Forbid();
        var rows = await (
            from invitation in db.Set<TeacherLinkInvitation>().AsNoTracking()
            join school in db.Set<Orbit.Web.Data.School>().AsNoTracking() on invitation.SchoolId equals school.Id
            where invitation.TargetUserId == teacher
            orderby invitation.CreatedAt descending, invitation.Id descending
            select new TeacherLinksController.InvitationRow(invitation.Id, school.Name, invitation.Status, invitation.Version))
            .ToListAsync(ct);
        return View(rows);
    }

    [Authorize(Roles = "Teacher")]
    [HttpPost("/account/teacher-invitations/{id:guid}/decide")]
    public async Task<IActionResult> Decide(Guid id, string? version, string? decision, CancellationToken ct)
    {
        if (!TryUserId(out var teacher)) return Forbid();
        if (decision is not ("approve" or "decline")) return BadRequest();

        // Read the scope before taking the lock, then reread the invitation under the lock.
        var schoolId = await db.Set<TeacherLinkInvitation>().AsNoTracking()
            .Where(row => row.Id == id && row.TargetUserId == teacher).Select(row => row.SchoolId).SingleOrDefaultAsync(ct);
        if (schoolId == Guid.Empty) return NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId, ct)) return NotFound();
        var invitation = await db.Set<TeacherLinkInvitation>().SingleOrDefaultAsync(row =>
            row.Id == id && row.SchoolId == schoolId && row.TargetUserId == teacher, ct);
        if (invitation is null) return NotFound();
        if (!IsPendingVersion(invitation, version)) return Conflict(Orbit.Web.ServerText.Say("تغيّرت حالة الدعوة.", "The invitation status changed."));

        if (decision == "approve")
        {
            var year = await ReadYear(schoolId, invitation.AcademicYearId, ct);
            if (year is null || year.Status == "Archived" ||
                !await access.IsManagerAsync(schoolId, invitation.RequestedById, ct))
                return Conflict(Orbit.Web.ServerText.Say("لم تعد الدعوة متاحة للموافقة.", "The invitation is no longer available for approval."));
            var eligibleAccount = await (
                from account in db.Users
                join grant in db.UserRoles on account.Id equals grant.UserId
                join role in db.Roles on grant.RoleId equals role.Id
                where account.Id == teacher && account.AccountStatus == "Active" && !account.MustChangePassword
                    && role.NormalizedName == "TEACHER"
                select account.Id).AnyAsync(ct);
            if (!eligibleAccount || !await db.Set<TeacherRecord>().AnyAsync(row => row.Id == invitation.TeacherId && row.UserId == teacher, ct) ||
                await HasRosterEntry(schoolId, invitation.TeacherId, ct))
                return Conflict(Orbit.Web.ServerText.Say("لا يمكن ربط حساب المعلم بهذه المدرسة.", "This teacher account cannot be linked to this school."));

            db.Add(new SchoolTeacher { SchoolId = schoolId, TeacherId = invitation.TeacherId });
        }

        SetDecision(invitation, teacher, decision == "approve" ? "Approved" : "Declined");
        return await Commit(transaction, RedirectToAction(nameof(Inbox)), ct);
    }

    private bool TryUserId(out Guid id) => Guid.TryParse(users.GetUserId(User), out id);

    private Task<bool> LockSchool(Guid schoolId, CancellationToken ct) =>
        db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK) WHERE Id = {schoolId}
            """).AnyAsync(ct);

    private Task<AcademicYear?> ReadYear(Guid schoolId, Guid yearId, CancellationToken ct) =>
        db.Set<AcademicYear>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == yearId && row.SchoolId == schoolId, ct);

    private Task<bool> HasRosterEntry(Guid schoolId, Guid teacherId, CancellationToken ct) =>
        db.Set<SchoolTeacher>().AnyAsync(row => row.SchoolId == schoolId && row.TeacherId == teacherId, ct);

    private static bool IsPendingVersion(TeacherLinkInvitation invitation, string? version) =>
        invitation.Status == "Pending" && Convert.ToHexString(invitation.Version) == version;

    private static void SetDecision(TeacherLinkInvitation invitation, Guid actor, string status)
    {
        invitation.Status = status;
        invitation.DecidedById = actor;
        invitation.DecidedAt = DateTime.UtcNow;
    }

    private async Task<IActionResult> Commit(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        IActionResult success, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return success;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(Orbit.Web.ServerText.Say("تغيّرت حالة الدعوة.", "The invitation status changed."));
        }
        catch (DbUpdateException error) when (error.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 or 1205 })
        {
            return Conflict(Orbit.Web.ServerText.Say("تغيّرت حالة الدعوة.", "The invitation status changed."));
        }
    }

}
