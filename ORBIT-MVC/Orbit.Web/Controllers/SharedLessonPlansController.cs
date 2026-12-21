using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Areas.Teacher.Models.TeacherLearning;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "Student")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SharedLessonPlansController(OrbitIdentityContext db,
    DbContextOptions<OrbitIdentityContext> options, UserManager<OrbitUser> users,
    SchoolChannelAccess channelAccess) : Controller
{
    [HttpGet("/school-channels/{channelId:guid}/lesson-plans")]
    public async Task<IActionResult> Index(Guid channelId, CancellationToken ct)
    {
        var student = await users.GetUserAsync(User);
        if (student is not { AccountStatus: "Active" }) return Forbid();

        var now = DateTime.UtcNow;
        var channel = await db.Set<EducationalChannel>().AsNoTracking()
            .Where(row => row.Id == channelId && row.Kind == "School" && row.Status == "Active" &&
                row.SchoolId != null && row.AcademicYearId != null &&
                db.Set<School>().Any(school => school.Id == row.SchoolId && school.Status == "Approved") &&
                db.Set<AcademicYear>().Any(year => year.Id == row.AcademicYearId &&
                    year.SchoolId == row.SchoolId && year.Status == "Active") &&
                channelAccess.StudentChannels(student.Id, now).Contains(row.Id))
            .Select(row => new { row.Id, Name = row.NameAr ?? row.NameEn })
            .SingleOrDefaultAsync(ct);
        if (channel is null) return NotFound();

        if (!await LessonPlannerAvailability.IsReady(db, options, ct))
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View(new SharedLessonPlanList(channel.Id, channel.Name, [], false));
        }

        var eligibleChannelIds = channelAccess.StudentChannels(student.Id, DateTime.UtcNow);
        var plans = await (from share in db.Set<LessonPlanShare>().AsNoTracking()
                           join plan in db.Set<LessonPlan>().AsNoTracking() on share.LessonPlanId equals plan.Id
                           where share.ChannelId == channelId && share.RevokedAt == null &&
                               eligibleChannelIds.Contains(share.ChannelId) &&
                               plan.Status == "Ready" && plan.DeletedAt == null
                           orderby plan.UpdatedAt descending, share.Id descending
                           select new SharedLessonPlanItem(share.Id, plan.Title, plan.Subject, plan.Topic))
            .ToListAsync(ct);
        return View(new SharedLessonPlanList(channel.Id, channel.Name, plans, true));
    }

    [HttpGet("/lesson-planner/shared/{shareId:guid}")]
    public async Task<IActionResult> Show(Guid shareId, CancellationToken ct)
    {
        if (!await LessonPlannerAvailability.IsReady(db, options, ct))
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return Content(Orbit.Web.ServerText.Say("عرض تحضيرات الدروس غير متاح حاليًا. حاول مرة أخرى لاحقًا.", "Viewing lesson preparations is not available right now. Try again later."));
        }
        var student = await users.GetUserAsync(User);
        if (student is not { AccountStatus: "Active" }) return Forbid();

        var now = DateTime.UtcNow;
        var eligibleChannelIds = channelAccess.StudentChannels(student.Id, now);
        var row = await (from share in db.Set<LessonPlanShare>().AsNoTracking()
                         join plan in db.Set<LessonPlan>().AsNoTracking() on share.LessonPlanId equals plan.Id
                         join channel in db.Set<EducationalChannel>().AsNoTracking() on share.ChannelId equals channel.Id
                         where share.Id == shareId && share.RevokedAt == null && plan.DeletedAt == null &&
                             plan.Status == "Ready" && channel.Kind == "School" && channel.Status == "Active" &&
                             channel.AcademicYearId != null &&
                             db.Set<AcademicYear>().Any(year => year.Id == channel.AcademicYearId &&
                                 year.SchoolId == channel.SchoolId && year.Status == "Active") &&
                             eligibleChannelIds.Contains(channel.Id)
                         select plan).SingleOrDefaultAsync(ct);
        if (row is null) return NotFound();
        var resources = await LessonPlannerPhaseTwoAvailability.IsReady(db, ct)
            ? await db.Set<LessonPlanResource>().AsNoTracking().Where(file => file.LessonPlanId == row.Id)
                .OrderBy(file => file.UploadedAt)
                .Select(file => new LessonResourcesController.ResourceItem(file.Id, file.DisplayName, file.Size))
                .ToListAsync(ct)
            : [];
        return View("~/Areas/Teacher/Views/LessonPlans/Preview.cshtml",
            new LessonPlanPreview(row.Id, row.Title, row.Subject, row.Topic, row.GradeLevel,
                row.DurationMinutes, row.Objectives, row.Strategies, row.Activities,
                row.Materials, row.Assessment, row.Status, "", [], [], false, resources, shareId,
                row.Worksheet, null, row.VideoLinks,
                LessonPlannerManualMapping.Preview(row, false)));
    }

    public sealed record SharedLessonPlanList(Guid ChannelId, string ChannelName,
        IReadOnlyList<SharedLessonPlanItem> Plans, bool Available);

    public sealed record SharedLessonPlanItem(Guid ShareId, string Title, string Subject, string Topic);
}
