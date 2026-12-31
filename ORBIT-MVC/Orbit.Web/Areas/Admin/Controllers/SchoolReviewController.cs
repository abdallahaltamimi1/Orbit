using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Areas.Admin.Models.SchoolReview;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Resources;
using Orbit.Web.Routing;

namespace Orbit.Web.Areas.Admin.Controllers;

/// <summary>
/// ORBIT verification of school applications (not government licensing). The admin opens one application, records three checks,
/// then approves, rejects with a reason, or asks the applicant for missing information.
/// </summary>
[Area("Admin")]
[Authorize(Roles = "Admin")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin/school-reviews")]
public sealed class SchoolReviewController(OrbitIdentityContext db, UserManager<OrbitUser> users, SchoolApplicationService applications,
    NotificationWriter notifications, AccountMail mail, IStringLocalizer<AdminPagesResource> err) : Controller
{
    /// <summary>School Management, tab "Registration Requests". The other tab is AdminOverviewController.Schools.</summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        var rows = await (from review in db.Set<SchoolRegistrationReview>().AsNoTracking()
            join school in db.Set<Orbit.Web.Data.School>().AsNoTracking() on review.SchoolId equals school.Id
            join account in db.Users.AsNoTracking() on review.RequestedById equals account.Id
            join details in db.Set<SchoolApplication>().AsNoTracking() on school.Id equals details.SchoolId into found
            from details in found.DefaultIfEmpty()
            where review.Status == "Pending" && school.Status == "Pending"
            select new PendingSchool(review.Id, school.Name, school.Location, school.Type,
                details == null ? account.DisplayName : details.ApplicantName, details == null ? review.CreatedAt : details.SubmittedAt,
                db.Set<SchoolInformationRequest>().Any(x => x.ReviewId == review.Id && x.AnsweredAt == null) ? "InformationRequested" :
                details == null ? "Incomplete" : "Ready")).ToListAsync(ct);
        return View(rows.OrderBy(x => x.State == "Ready" ? 0 : 1).ThenBy(x => x.SubmittedAt).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        var review = await db.Set<SchoolRegistrationReview>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (review is null) return NotFound();
        var school = await db.Set<Orbit.Web.Data.School>().AsNoTracking().SingleAsync(x => x.Id == review.SchoolId, ct);
        var people = await db.Users.AsNoTracking().Where(x => x.Id == review.RequestedById || x.Id == review.DecidedById)
            .Select(x => new { x.Id, x.DisplayName, x.Email }).ToListAsync(ct);
        var requests = await db.Set<SchoolInformationRequest>().AsNoTracking().Where(x => x.ReviewId == id).OrderByDescending(x => x.RequestedAt)
            .Select(x => new InformationRequestRow(x.Message, x.RequestedAt, x.AnsweredAt)).ToListAsync(ct);
        // Same name anywhere is only a hint for the admin: government schools in different directorates may share one.
        var name = SchoolApplicationRules.NameKey(school.Name);
        var similar = review.Status != "Pending" ? [] : (await db.Set<Orbit.Web.Data.School>().AsNoTracking().Where(x => x.Id != school.Id)
                .Select(x => new PossibleDuplicate(x.Id, x.Name, x.Location, x.Status)).ToListAsync(ct))
            .Where(x => SchoolApplicationRules.NameKey(x.Name) == name).ToList();
        return View(new SchoolReviewPage(review, school,
            await db.Set<SchoolApplication>().AsNoTracking().SingleOrDefaultAsync(x => x.SchoolId == school.Id, ct),
            people.Single(x => x.Id == review.RequestedById).Email ?? "", people.FirstOrDefault(x => x.Id == review.DecidedById)?.DisplayName,
            await applications.DocumentsAsync(school.Id, ct), requests, similar));
    }

    [HttpGet("{id:guid}/documents/{documentId:guid}")]
    public async Task<IActionResult> Document(Guid id, Guid documentId, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        var schoolId = await db.Set<SchoolRegistrationReview>().Where(x => x.Id == id).Select(x => (Guid?)x.SchoolId).SingleOrDefaultAsync(ct);
        return schoolId is null ? NotFound() : await SchoolDocumentResult.OpenAsync(this, db, schoolId.Value, documentId, ct);
    }

    /// <summary>Records the three checks. The version proves the admin saw the values that are stored now.</summary>
    [HttpPost("{id:guid}/verify")]
    public async Task<IActionResult> Verify(Guid id, bool legitimacy, bool information, bool authorization, string? note, string? version, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } admin) return Forbid();
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note?.Length > 500 || version is not { Length: 16 } || !version.All(Uri.IsHexDigit)) return BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await OpenReviewAsync(id, ct) is not { } review) return Conflict(err["Err.ReviewChanged"].Value);
        var row = await db.Set<SchoolApplication>().SingleOrDefaultAsync(x => x.SchoolId == review.SchoolId, ct);
        if (row is null || Convert.ToHexString(row.Version) != version || await WaitingAsync(id, ct)) return Conflict(err["Err.ReviewChanged"].Value);
        var letter = await db.Set<SchoolApplicationDocument>().AnyAsync(x => x.SchoolId == review.SchoolId && x.Kind == SchoolApplicationDocument.Authorization, ct);
        if (authorization && !letter && note is null) return BadRequest(err["Err.AuthorizationNote"].Value);
        row.LegitimacyVerifiedById = legitimacy ? row.LegitimacyVerifiedById ?? admin : null;
        row.InformationVerifiedById = information ? row.InformationVerifiedById ?? admin : null;
        row.AuthorizationVerifiedById = authorization ? row.AuthorizationVerifiedById ?? admin : null;
        row.AuthorizationNote = note;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/request-information")]
    public async Task<IActionResult> RequestInformation(Guid id, string? message, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } admin) return Forbid();
        message = message?.Trim();
        if (string.IsNullOrEmpty(message) || message.Length > 1000) return BadRequest(err["Err.ReviewMessage"].Value);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await OpenReviewAsync(id, ct) is not { } review || await WaitingAsync(id, ct)) return Conflict(err["Err.ReviewChanged"].Value);
        db.Add(new SchoolInformationRequest { Id = Guid.NewGuid(), ReviewId = id, Message = message, RequestedById = admin, RequestedAt = DateTime.UtcNow });
        await notifications.SchoolApplication(review.RequestedById, "نحتاج معلومات إضافية لإكمال مراجعة طلب مدرستك.", ct);
        await tx.CommitAsync(ct);
        await mail.InformationRequested(review.RequestedById);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/approve")]
    public Task<IActionResult> Approve(Guid id, CancellationToken ct) => Decide(id, null, approved: true, ct);

    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, string? reason, CancellationToken ct)
    {
        reason = reason?.Trim();
        return string.IsNullOrEmpty(reason) || reason.Length > 500 ? BadRequest(err["Err.ReviewReason"].Value) : await Decide(id, reason, approved: false, ct);
    }

    private async Task<IActionResult> Decide(Guid id, string? reason, bool approved, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var reviewer)) return Forbid();
        var decision = approved ? "Approved" : "Rejected";
        var membershipStatus = approved ? "Active" : "Removed";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                SET XACT_ABORT ON;
                IF NOT EXISTS (
                    SELECT 1 FROM dbo.AspNetUsers u WITH (HOLDLOCK)
                    JOIN dbo.AspNetUserRoles ur WITH (HOLDLOCK) ON ur.UserId=u.Id
                    JOIN dbo.AspNetRoles r WITH (HOLDLOCK) ON r.Id=ur.RoleId
                    WHERE u.Id={reviewer} AND u.AccountStatus='Active' AND u.MustChangePassword=0 AND r.NormalizedName='ADMIN'
                ) THROW 51002, 'Admin authorization revoked.', 1;
                DECLARE @now datetime2(3) = SYSUTCDATETIME();
                DECLARE @decided TABLE (SchoolId uniqueidentifier, RequestedById uniqueidentifier);

                UPDATE review SET Status = {decision}, Reason = {reason}, DecidedAt = @now, DecidedById = {reviewer}
                OUTPUT inserted.SchoolId, inserted.RequestedById INTO @decided
                FROM dbo.SchoolRegistrationReviews AS review
                INNER JOIN dbo.Schools AS school ON school.Id = review.SchoolId
                WHERE review.Id = {id} AND review.Status = 'Pending' AND school.Status = 'Pending';

                IF @@ROWCOUNT <> 1 THROW 51001, 'Review no longer pending.', 1;

                -- Approval needs all three checks, the evidence, the numbers of a private or foreign school, an established authority
                -- (a letter or the admin's note) and no unanswered request. Nothing in the page can skip this.
                IF {approved} = 1 AND NOT EXISTS (
                    SELECT 1 FROM dbo.SchoolApplications a WITH (UPDLOCK, HOLDLOCK)
                    JOIN @decided d ON d.SchoolId = a.SchoolId
                    JOIN dbo.Schools s ON s.Id = a.SchoolId
                    WHERE a.IsActive = 1 AND a.LegitimacyVerifiedById IS NOT NULL AND a.InformationVerifiedById IS NOT NULL
                      AND a.AuthorizationVerifiedById IS NOT NULL
                      AND (s.Type = 'Public' OR (a.LicenseNumber IS NOT NULL AND a.NationalNumber IS NOT NULL))
                      AND EXISTS (SELECT 1 FROM dbo.SchoolApplicationDocuments f WHERE f.SchoolId = a.SchoolId AND f.Kind = 'Evidence')
                      AND (a.AuthorizationNote IS NOT NULL OR
                           EXISTS (SELECT 1 FROM dbo.SchoolApplicationDocuments f WHERE f.SchoolId = a.SchoolId AND f.Kind = 'Authorization'))
                      AND NOT EXISTS (SELECT 1 FROM dbo.SchoolInformationRequests q WITH (HOLDLOCK) WHERE q.ReviewId = {id} AND q.AnsweredAt IS NULL)
                ) THROW 51003, 'Verification incomplete.', 1;

                UPDATE school SET Status = {decision}, UpdatedAt = @now
                FROM dbo.Schools AS school INNER JOIN @decided AS decided ON decided.SchoolId = school.Id
                WHERE school.Status = 'Pending';
                IF @@ROWCOUNT <> 1 THROW 51001, 'School no longer pending.', 1;

                UPDATE membership SET Status = {membershipStatus},
                    JoinedAt = CASE WHEN {approved} = 1 THEN @now ELSE JoinedAt END, UpdatedAt = @now
                FROM dbo.SchoolMemberships AS membership
                INNER JOIN @decided AS decided ON decided.SchoolId = membership.SchoolId AND decided.RequestedById = membership.UserId
                WHERE membership.MembershipRole = 'Manager' AND membership.Status = 'Pending'
                    AND membership.EndedAt IS NULL;
                IF @@ROWCOUNT <> 1 THROW 51001, 'Manager membership no longer pending.', 1;

                -- A rejected application no longer reserves the school's name and numbers.
                IF {approved} = 0 UPDATE a SET IsActive = 0 FROM dbo.SchoolApplications a JOIN @decided d ON d.SchoolId = a.SchoolId;
                """, ct);
        }
        catch (SqlException error) when (error.Number == 51002)
        {
            return Forbid();
        }
        catch (SqlException error) when (error.Number == 51001)
        {
            return Conflict(err["Err.ReviewChanged"].Value);
        }
        catch (SqlException error) when (error.Number == 51003)
        {
            return Conflict(err["Err.ReviewIncomplete"].Value);
        }
        var applicant = await db.Set<SchoolRegistrationReview>().Where(x => x.Id == id).Select(x => x.RequestedById).SingleAsync(ct);
        await notifications.SchoolApplication(applicant, approved ? "تمت الموافقة على طلب مدرستك. يمكنك الآن إدارتها." : "لم تتم الموافقة على طلب مدرستك. افتح الطلب لقراءة السبب.", ct);
        await transaction.CommitAsync(ct);
        await (approved ? mail.ApplicationApproved(applicant) : mail.ApplicationRejected(applicant));
        return Redirect("/admin/school-reviews");
    }

    private async Task<SchoolRegistrationReview?> OpenReviewAsync(Guid id, CancellationToken ct)
    {
        await applications.LockReviewAsync(id, ct);
        return await db.Set<SchoolRegistrationReview>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Status == "Pending", ct);
    }

    private Task<bool> WaitingAsync(Guid reviewId, CancellationToken ct) =>
        db.Set<SchoolInformationRequest>().AnyAsync(x => x.ReviewId == reviewId && x.AnsweredAt == null, ct);

    /// <summary>The signed-in admin, checked against the database so a suspended or demoted admin loses access at once.</summary>
    private async Task<Guid?> ActiveAdminAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return null;
        var active = await (from user in db.Users
            join membership in db.UserRoles on user.Id equals membership.UserId
            join role in db.Roles on membership.RoleId equals role.Id
            where user.Id == actor && user.AccountStatus == "Active" && !user.MustChangePassword && role.NormalizedName == "ADMIN"
            select user.Id).AnyAsync(ct);
        return active ? actor : null;
    }
}
