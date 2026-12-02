using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SubscriptionsController(
    OrbitIdentityContext db,
    SubscriptionEntitlements entitlements,
    SchoolAccess schools,
    UserManager<OrbitUser> users) : Controller
{
    [Authorize(Roles = "Teacher")]
    [HttpGet("/subscriptions/teacher")]
    public async Task<IActionResult> Teacher(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var entitlement = await entitlements.PersonalTeacher(userId, DateTimeOffset.UtcNow, ct);
        if (entitlement is null) return Forbid();
        var affiliations = await (from teacher in db.Set<TeacherRecord>().AsNoTracking()
            join roster in db.Set<SchoolTeacher>().AsNoTracking() on teacher.Id equals roster.TeacherId
            join school in db.Set<Orbit.Web.Data.School>().AsNoTracking() on roster.SchoolId equals school.Id
            where teacher.UserId == userId && roster.Status == "Active" && school.Status == "Approved"
            orderby school.Name, school.Id
            select new SchoolSubscriptionLink(school.Id, school.Name)).ToListAsync(ct);
        return View("Details", new SubscriptionDetails("باقتي الشخصية كمعلم", entitlement,
            affiliations.DistinctBy(x => x.SchoolId).ToList(), false));
    }

    [Authorize(Roles = "Teacher")]
    [HttpGet("/schools/{schoolId:guid}/teacher-subscription")]
    public async Task<IActionResult> SchoolTeacher(Guid schoolId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var entitlement = await entitlements.SchoolTeacher(userId, schoolId, DateTimeOffset.UtcNow, ct);
        if (entitlement is null) return Forbid();
        var schoolName = await db.Set<Orbit.Web.Data.School>().AsNoTracking()
            .Where(x => x.Id == schoolId).Select(x => x.Name).SingleAsync(ct);
        return View("Details", new SubscriptionDetails(
            $"باقتي ضمن {schoolName}", entitlement, [], true));
    }

    [Authorize(Roles = "School")]
    [HttpGet("/schools/{schoolId:guid}/subscription")]
    public async Task<IActionResult> School(Guid schoolId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var activeSchoolAccount = await (from account in db.Users.AsNoTracking()
            join grant in db.UserRoles.AsNoTracking() on account.Id equals grant.UserId
            join role in db.Roles.AsNoTracking() on grant.RoleId equals role.Id
            where account.Id == userId && account.AccountStatus == "Active" &&
                  !account.MustChangePassword && role.NormalizedName == "SCHOOL"
            select account.Id).AnyAsync(ct);
        if (!activeSchoolAccount || !await schools.IsManagerAsync(schoolId, userId, ct)) return Forbid();
        var entitlement = await entitlements.School(schoolId, DateTimeOffset.UtcNow, ct);
        return entitlement is null ? NotFound() : View("Details", new SubscriptionDetails("باقة المدرسة", entitlement, [], false));
    }

    public sealed record SchoolSubscriptionLink(Guid SchoolId, string SchoolName);
    public sealed record SubscriptionDetails(string Title, SubscriptionEntitlement Entitlement,
        IReadOnlyList<SchoolSubscriptionLink> Schools, bool IsSchoolTeacher);
}
