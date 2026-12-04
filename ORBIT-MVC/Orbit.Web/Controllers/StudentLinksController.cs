using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudentLinksController(OrbitIdentityContext db, SchoolAccess schools,
    SubscriptionEntitlements entitlements, UserManager<OrbitUser> users,
    IStringLocalizer<SchoolPagesResource> text) : Controller
{
    [Authorize(Roles = "School")]
    [HttpGet("/schools/{schoolId:guid}/academic-years/{yearId:guid}/roster/invitations")]
    public async Task<IActionResult> SchoolInvitations(Guid schoolId, Guid yearId, CancellationToken ct)
    {
        if (!Actor(out var manager) || !await schools.IsManagerAsync(schoolId, manager, ct)) return Forbid();
        var year = await db.Set<AcademicYear>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.SchoolId == schoolId && row.Id == yearId, ct);
        if (year is null) return NotFound();
        var invitations = await (from invitation in db.Set<StudentLinkInvitation>().AsNoTracking()
            join account in db.Users.AsNoTracking() on invitation.TargetUserId equals account.Id
            join section in db.Set<Section>().AsNoTracking() on invitation.SectionId equals section.Id
            where invitation.SchoolId == schoolId && invitation.AcademicYearId == yearId
            orderby invitation.CreatedAt descending
            select new InvitationRow(invitation.Id, account.Email ?? "", section.Name,
                invitation.Status, invitation.Version)).ToListAsync(ct);
        var destinations = await (from section in db.Set<Section>().AsNoTracking()
            join grade in db.Set<Grade>().AsNoTracking() on section.GradeId equals grade.Id
            where section.SchoolId == schoolId && section.AcademicYearId == yearId && section.Status == "Active" &&
                grade.SchoolId == schoolId && grade.Status == "Active"
            select new Destination(section.Id, grade.Name + " · " + section.Name)).ToListAsync(ct);
        return View(new SchoolInvitationPage(schoolId, yearId, year.Status == "Archived", destinations, invitations));
    }

    [Authorize(Roles = "School")]
    [HttpPost("/schools/{schoolId:guid}/academic-years/{yearId:guid}/roster/invitations")]
    public async Task<IActionResult> Invite(Guid schoolId, Guid yearId, InviteInput input, CancellationToken ct)
    {
        if (!Actor(out var manager)) return Forbid();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId, ct) || !await schools.IsManagerAsync(schoolId, manager, ct)) return Forbid();
        if (!ModelState.IsValid || !input.Confirmed) return BadRequest(text["School.Roster.InviteInvalid"].Value);
        var year = await db.Set<AcademicYear>().AsNoTracking().SingleOrDefaultAsync(row =>
            row.SchoolId == schoolId && row.Id == yearId && row.Status != "Archived", ct);
        var section = await db.Set<Section>().AsNoTracking().SingleOrDefaultAsync(row =>
            row.SchoolId == schoolId && row.AcademicYearId == yearId && row.Id == input.SectionId && row.Status == "Active", ct);
        if (year is null || section is null) return NotFound();
        var account = await users.FindByEmailAsync(input.Email.Trim());
        if (account is null || account.AccountStatus != "Active" || account.MustChangePassword ||
            !await users.IsInRoleAsync(account, "Student")) return Conflict(text["School.Roster.InviteUnavailable"].Value);
        var studentId = await db.Set<StudentRecord>().Where(row => row.UserId == account.Id)
            .Select(row => row.Id).SingleOrDefaultAsync(ct);
        if (studentId == Guid.Empty || await db.Set<StudentLinkInvitation>().AnyAsync(row =>
                row.SchoolId == schoolId && row.TargetUserId == account.Id && row.Status == "Pending", ct) ||
            await db.Set<StudentEnrollment>().AnyAsync(row => row.SchoolId == schoolId && row.AcademicYearId == yearId &&
                row.StudentId == studentId, ct)) return Conflict(text["School.Roster.InviteUnavailable"].Value);
        db.Add(new StudentLinkInvitation { Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId,
            SectionId = section.Id, StudentId = studentId, TargetUserId = account.Id, RequestedById = manager,
            CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return RedirectToAction(nameof(SchoolInvitations), new { schoolId, yearId });
    }

    [Authorize(Roles = "School")]
    [HttpPost("/schools/{schoolId:guid}/academic-years/{yearId:guid}/roster/invitations/{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid schoolId, Guid yearId, Guid id, string? version, CancellationToken ct)
    {
        if (!Actor(out var manager)) return Forbid();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId, ct) || !await schools.IsManagerAsync(schoolId, manager, ct)) return Forbid();
        var invitation = await db.Set<StudentLinkInvitation>().SingleOrDefaultAsync(row =>
            row.Id == id && row.SchoolId == schoolId && row.AcademicYearId == yearId, ct);
        if (invitation is null) return NotFound();
        if (invitation.Status != "Pending" || Convert.ToHexString(invitation.Version) != version)
            return Conflict(text["School.Roster.InviteChanged"].Value);
        invitation.Status = "Cancelled"; invitation.DecidedById = manager; invitation.DecidedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return RedirectToAction(nameof(SchoolInvitations), new { schoolId, yearId });
    }

    [Authorize(Roles = "Student")]
    [HttpGet("/account/student-invitations")]
    public async Task<IActionResult> Inbox(CancellationToken ct)
    {
        if (!Actor(out var student)) return Forbid();
        var invitations = await (from invitation in db.Set<StudentLinkInvitation>().AsNoTracking()
            join school in db.Set<School>().AsNoTracking() on invitation.SchoolId equals school.Id
            join section in db.Set<Section>().AsNoTracking() on invitation.SectionId equals section.Id
            where invitation.TargetUserId == student
            orderby invitation.CreatedAt descending
            select new InboxRow(invitation.Id, school.Name, section.Name,
                invitation.Status, invitation.Version)).ToListAsync(ct);
        return View(invitations);
    }

    [Authorize(Roles = "Student")]
    [HttpPost("/account/student-invitations/{id:guid}/decide")]
    public async Task<IActionResult> Decide(Guid id, string? version, string? decision, CancellationToken ct)
    {
        if (!Actor(out var actor)) return Forbid();
        if (decision is not ("approve" or "decline")) return BadRequest();
        var schoolId = await db.Set<StudentLinkInvitation>().AsNoTracking().Where(row =>
            row.Id == id && row.TargetUserId == actor).Select(row => row.SchoolId).SingleOrDefaultAsync(ct);
        if (schoolId == Guid.Empty) return NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // The account lock serializes simultaneous approvals for different schools.
        if (!await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id={actor}").AnyAsync(ct))
            return Forbid();
        if (!await LockSchool(schoolId, ct)) return NotFound();
        var invitation = await db.Set<StudentLinkInvitation>().SingleOrDefaultAsync(row =>
            row.Id == id && row.TargetUserId == actor && row.SchoolId == schoolId, ct);
        if (invitation is null) return NotFound();
        if (invitation.Status != "Pending" || Convert.ToHexString(invitation.Version) != version)
            return Conflict(text["School.Roster.InviteChanged"].Value);
        if (decision == "approve")
        {
            var year = await db.Set<AcademicYear>().AsNoTracking().SingleOrDefaultAsync(row =>
                row.Id == invitation.AcademicYearId && row.SchoolId == schoolId && row.Status != "Archived", ct);
            var target = await (from section in db.Set<Section>().AsNoTracking()
                join grade in db.Set<Grade>().AsNoTracking() on section.GradeId equals grade.Id
                where section.Id == invitation.SectionId && section.SchoolId == schoolId &&
                    section.AcademicYearId == invitation.AcademicYearId && section.Status == "Active" &&
                    grade.SchoolId == schoolId && grade.Status == "Active"
                select new { section.Id, GradeName = grade.Name, SectionName = section.Name }).SingleOrDefaultAsync(ct);
            var account = await users.FindByIdAsync(actor.ToString());
            if (year is null || target is null || account is not { AccountStatus: "Active", MustChangePassword: false } ||
                !await users.IsInRoleAsync(account, "Student") ||
                !await schools.IsManagerAsync(schoolId, invitation.RequestedById, ct) ||
                !await db.Set<StudentRecord>().AnyAsync(row => row.Id == invitation.StudentId && row.UserId == actor, ct) ||
                await db.Set<StudentEnrollment>().AnyAsync(row => row.SchoolId == schoolId &&
                    row.AcademicYearId == invitation.AcademicYearId && row.StudentId == invitation.StudentId, ct) ||
                !await entitlements.CanAddStudent(schoolId, invitation.AcademicYearId, target.Id, ct))
                return Conflict(text["School.Roster.InviteUnavailable"].Value);
            var now = DateTime.UtcNow;
            var active = await db.Set<StudentEnrollment>().Where(row => row.StudentId == invitation.StudentId &&
                row.Status == "Enrolled" && row.EndedAt == null).ToListAsync(ct);
            foreach (var old in active)
            {
                old.Status = "TransferredOut"; old.EndedAt = now; old.UpdatedAt = now;
                var placement = await db.Set<EnrollmentPlacement>().SingleOrDefaultAsync(row =>
                    row.EnrollmentId == old.Id && row.EffectiveTo == null, ct);
                if (placement is not null)
                {
                    if (placement.EffectiveFrom >= now) return Conflict(text["School.Roster.InviteUnavailable"].Value);
                    placement.EffectiveTo = now;
                }
                var oldMember = await db.Set<SchoolStudent>().SingleAsync(row => row.Id == old.SchoolStudentId, ct);
                if (oldMember.SchoolId != schoolId) { oldMember.Status = "TransferredOut"; oldMember.UpdatedAt = now; }
            }
            var member = await db.Set<SchoolStudent>().SingleOrDefaultAsync(row =>
                row.SchoolId == schoolId && row.StudentId == invitation.StudentId, ct);
            if (member is null)
            {
                var code = "ST-" + Guid.NewGuid().ToString("N");
                member = new SchoolStudent { Id = Guid.NewGuid(), SchoolId = schoolId,
                    StudentId = invitation.StudentId, StudentCode = code, NormalizedCode = code.ToUpperInvariant() };
                db.Add(member);
            }
            else { member.Status = "Enrolled"; member.UpdatedAt = now; }
            var enrollment = new StudentEnrollment { Id = Guid.NewGuid(), SchoolId = schoolId,
                AcademicYearId = invitation.AcademicYearId, SchoolStudentId = member.Id,
                StudentId = invitation.StudentId, EnrolledAt = now };
            db.Add(enrollment);
            db.Add(new EnrollmentPlacement { SchoolId = schoolId, AcademicYearId = invitation.AcademicYearId,
                EnrollmentId = enrollment.Id, SectionId = target.Id, EffectiveFrom = now,
                GradeNameSnapshot = target.GradeName, SectionNameSnapshot = target.SectionName, ActorId = actor });
        }
        invitation.Status = decision == "approve" ? "Approved" : "Declined";
        invitation.DecidedById = actor; invitation.DecidedAt = DateTime.UtcNow;
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException) { return Conflict(text["School.Roster.InviteChanged"].Value); }
        return RedirectToAction(nameof(Inbox));
    }

    private bool Actor(out Guid actor) => Guid.TryParse(users.GetUserId(User), out actor);
    private Task<bool> LockSchool(Guid id, CancellationToken ct) => db.Database.SqlQuery<int>($"""
        SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK,HOLDLOCK) WHERE Id={id}
        """).AnyAsync(ct);

    public sealed class InviteInput
    {
        [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
        public Guid SectionId { get; set; }
        public bool Confirmed { get; set; }
    }
    public sealed record Destination(Guid Id, string Name);
    public sealed record InvitationRow(Guid Id, string Email, string Section, string Status, byte[] Version);
    public sealed record SchoolInvitationPage(Guid SchoolId, Guid YearId, bool Archived,
        IReadOnlyList<Destination> Destinations, IReadOnlyList<InvitationRow> Invitations);
    public sealed record InboxRow(Guid Id, string School, string Section, string Status, byte[] Version);
}
