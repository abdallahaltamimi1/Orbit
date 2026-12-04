using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Resources;

using Orbit.Web.Areas.Admin.Models.SchoolReview;

namespace Orbit.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SchoolReviewController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    IStringLocalizer<AdminPagesResource> err) : Controller
{
    [HttpGet("/admin/school-reviews"), HttpGet("/admin/admin.html")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor) || !await CurrentAdmin(actor).AnyAsync(cancellationToken))
            return Forbid();
        var pending = await db.Database.SqlQuery<PendingSchool>($"""
            SELECT review.Id, school.Name, school.Location, school.Type, school.Contact,
                   account.DisplayName AS RequestedBy, review.CreatedAt
            FROM dbo.SchoolRegistrationReviews AS review
            INNER JOIN dbo.Schools AS school ON school.Id = review.SchoolId
            INNER JOIN dbo.AspNetUsers AS account ON account.Id = review.RequestedById
            WHERE review.Status = 'Pending' AND school.Status = 'Pending'
            ORDER BY school.Name, review.Id
            """).ToListAsync(cancellationToken);
        return View(pending);
    }

    [HttpPost("/admin/school-reviews/{id:guid}/approve")]
    public Task<IActionResult> Approve(Guid id, string? reason, CancellationToken cancellationToken) =>
        Decide(id, reason, approved: true, cancellationToken);

    [HttpPost("/admin/school-reviews/{id:guid}/reject")]
    public Task<IActionResult> Reject(Guid id, string? reason, CancellationToken cancellationToken) =>
        Decide(id, reason, approved: false, cancellationToken);

    private async Task<IActionResult> Decide(Guid id, string? reason, bool approved, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var reviewer)) return Forbid();
        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 500)
            return BadRequest(err["Err.ReviewReason"].Value);

        var decision = approved ? "Approved" : "Rejected";
        var membershipStatus = approved ? "Active" : "Removed";
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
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
                """, cancellationToken);
        }
        catch (SqlException error) when (error.Number == 51002)
        {
            return Forbid();
        }
        catch (SqlException error) when (error.Number == 51001)
        {
            return Conflict(err["Err.ReviewChanged"].Value);
        }
        await transaction.CommitAsync(cancellationToken);
        return RedirectToAction(nameof(Index));
    }

    private IQueryable<Guid> CurrentAdmin(Guid actor) =>
        from user in db.Users
        join membership in db.UserRoles on user.Id equals membership.UserId
        join role in db.Roles on membership.RoleId equals role.Id
        where user.Id == actor && user.AccountStatus == "Active" && !user.MustChangePassword && role.NormalizedName == "ADMIN"
        select user.Id;


}
