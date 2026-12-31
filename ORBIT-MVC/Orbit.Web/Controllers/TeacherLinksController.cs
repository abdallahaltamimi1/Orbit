using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeacherLinksController(OrbitIdentityContext db, SchoolAccess access, UserManager<OrbitUser> users, AccountMail mail) : Controller
{
    [Authorize(Roles = "School")]
    [HttpGet("/schools/{schoolId:guid}/academic-years/{yearId:guid}/teachers/invitations")]
    public async Task<IActionResult> SchoolInvitations(Guid schoolId, Guid yearId, CancellationToken ct)
    {
        if (!TryUserId(out var manager) || !await access.IsManagerAsync(schoolId, manager, ct)) return Forbid();
        var year = await ReadYear(schoolId, yearId, ct);
        if (year is null) return NotFound();
        var rows = await (
            from invitation in db.Set<TeacherLinkInvitation>().AsNoTracking()
            join teacher in db.Set<TeacherRecord>().AsNoTracking() on invitation.TeacherId equals teacher.Id
            where invitation.SchoolId == schoolId && invitation.AcademicYearId == yearId
            orderby invitation.CreatedAt descending, invitation.Id descending
            // The teacher's name, never the e-mail: a teacher invited from Teacher Discovery keeps their address private.
            select new InvitationRow(invitation.Id, teacher.FullName, invitation.Status, invitation.Version))
            .ToListAsync(ct);
        return View(new SchoolInvitationsPage(schoolId, yearId, year.Name, year.Status == "Archived", rows));
    }

    [Authorize(Roles = "School")]
    [HttpPost("/schools/{schoolId:guid}/academic-years/{yearId:guid}/teachers/invitations")]
    public async Task<IActionResult> Invite(Guid schoolId, Guid yearId, InviteInput input, CancellationToken ct)
    {
        if (!TryUserId(out var manager)) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId, ct) || !await access.IsManagerAsync(schoolId, manager, ct)) return Forbid();
        var year = await ReadYear(schoolId, yearId, ct);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict(Orbit.Web.ServerText.Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        var email = input.Email?.Trim() ?? "";
        if (!ModelState.IsValid || !input.Confirmed || (email.Length == 0) == (input.TeacherId is null))
            return BadRequest(Orbit.Web.ServerText.Say("راجع البريد وأكّد إرسال الدعوة.", "Check the e-mail and confirm sending the invitation."));

        OrbitUser? target;
        if (input.TeacherId is Guid discovered)
        {
            // Invited from Teacher Discovery: only a teacher who is available and chose to share their profile with schools.
            var userId = await db.Set<TeacherRecord>().Where(row => row.Id == discovered && row.Available && row.ShareWithSchools)
                .Select(row => row.UserId).SingleOrDefaultAsync(ct);
            target = userId is Guid id ? await users.FindByIdAsync(id.ToString()) : null;
        }
        else
        {
            target = await users.FindByNameAsync(email);
            if (target is not null && target.NormalizedEmail != users.NormalizeEmail(email)) target = null;
        }
        if (target is null || target.Id == manager || target.AccountStatus != "Active" || target.MustChangePassword ||
            !await users.IsInRoleAsync(target, "Teacher"))
            return Conflict(Orbit.Web.ServerText.Say("لا يمكن إرسال دعوة إلى هذا الحساب.", "An invitation cannot be sent to this account."));
        var teacherId = await db.Set<TeacherRecord>().Where(row => row.UserId == target.Id)
            .Select(row => row.Id).SingleOrDefaultAsync(ct);
        if (teacherId == Guid.Empty || await HasRosterEntry(schoolId, teacherId, ct) ||
            await db.Set<TeacherLinkInvitation>().AnyAsync(row =>
                row.SchoolId == schoolId && row.TargetUserId == target.Id && row.Status == "Pending", ct))
            return Conflict(Orbit.Web.ServerText.Say("لا يمكن إرسال دعوة جديدة إلى هذا الحساب.", "A new invitation cannot be sent to this account."));

        db.Add(new TeacherLinkInvitation
        {
            SchoolId = schoolId, AcademicYearId = yearId, TeacherId = teacherId,
            TargetUserId = target.Id, RequestedById = manager
        });
        var sent = RedirectToAction(nameof(SchoolInvitations), new { schoolId, yearId });
        var result = await Commit(transaction, sent, ct);
        if (result == sent) await mail.TeacherInvitation(target.Id);   // only when the invitation was saved
        return result;
    }

    [Authorize(Roles = "School")]
    [HttpPost("/schools/{schoolId:guid}/academic-years/{yearId:guid}/teachers/invitations/{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid schoolId, Guid yearId, Guid id, string? version, CancellationToken ct)
    {
        if (!TryUserId(out var manager)) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId, ct) || !await access.IsManagerAsync(schoolId, manager, ct)) return Forbid();
        var invitation = await db.Set<TeacherLinkInvitation>().SingleOrDefaultAsync(row =>
            row.Id == id && row.SchoolId == schoolId && row.AcademicYearId == yearId, ct);
        if (invitation is null) return NotFound();
        if (!IsPendingVersion(invitation, version)) return Conflict(Orbit.Web.ServerText.Say("تغيّرت حالة الدعوة.", "The invitation status changed."));
        SetDecision(invitation, manager, "Cancelled");
        return await Commit(transaction, RedirectToAction(nameof(SchoolInvitations), new { schoolId, yearId }), ct);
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

    public sealed class InviteInput
    {
        // Either the teacher's e-mail, or (from Teacher Discovery) the discovered teacher's record.
        [EmailAddress, StringLength(256)] public string? Email { get; set; }
        public Guid? TeacherId { get; set; }
        public bool Confirmed { get; set; }
    }

    public sealed record InvitationRow(Guid Id, string Label, string Status, byte[] Version)
    {
        public string StatusLabel => Status switch
        {
            "Pending" => "معلقة",
            "Approved" => "مقبولة",
            "Declined" => "مرفوضة",
            "Cancelled" => "ملغاة",
            _ => Status
        };
    }

    public sealed record SchoolInvitationsPage(Guid SchoolId, Guid YearId, string YearName, bool Archived,
        IReadOnlyList<InvitationRow> Invitations);
}
