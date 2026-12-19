using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai;
using Orbit.Ai.Security;

using Orbit.Web.Areas.Teacher.Models.TeacherDashboard;

namespace Orbit.Web.Areas.Teacher.Controllers;

public sealed record ProfileRow(string? Bio, string? Qualification, byte? ExperienceYears, Guid? PrimarySubjectId, bool Available);

[Area("Teacher")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeacherDashboardController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    NotificationReader notifications, SubscriptionEntitlements entitlements,
    DbContextOptions<OrbitIdentityContext> dbOptions, AiFeatureService aiFeatures,
    IAiPrincipalResolver aiPrincipals,
    Microsoft.Extensions.Localization.IStringLocalizer<Orbit.Web.Resources.PublicPagesResource> planText) : Controller
{
    [Authorize(Roles = "Teacher")]
    [HttpGet("/teacher-index.html")]
    public IActionResult Index() => LocalRedirect("/teacher-dashboard/teacher-dashboard.html");

    [Authorize(Roles = "Teacher")]
    [HttpGet("/teacher-dashboard/teacher-dashboard.html")]
    public async Task<IActionResult> Dashboard(CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();

        var assignments = await db.Database.SqlQuery<Assignment>($"""
            SELECT school.Name AS School, year.Name AS AcademicYear, grade.Name AS Grade,
                   section.Name AS Section, subject.Name AS Subject
            FROM dbo.Teachers teacher
            JOIN dbo.SchoolTeachers roster ON roster.TeacherId = teacher.Id
            JOIN dbo.TeachingAssignments assignment ON assignment.SchoolId = roster.SchoolId AND assignment.SchoolTeacherId = roster.Id
            JOIN dbo.Schools school ON school.Id = assignment.SchoolId
            JOIN dbo.AcademicYears year ON year.SchoolId = assignment.SchoolId AND year.Id = assignment.AcademicYearId
            JOIN dbo.Sections section ON section.SchoolId = assignment.SchoolId AND section.AcademicYearId = year.Id AND section.Id = assignment.SectionId
            JOIN dbo.Grades grade ON grade.SchoolId = section.SchoolId AND grade.Id = section.GradeId
            JOIN dbo.SchoolSubjects subject ON subject.SchoolId = assignment.SchoolId AND subject.Id = assignment.SubjectId
            WHERE teacher.UserId = {user.Id} AND roster.Status = 'Active' AND assignment.Status = 'Active'
                AND school.Status = 'Approved' AND year.Status = 'Active'
                AND section.Status = 'Active' AND grade.Status = 'Active' AND subject.Status = 'Active'
            ORDER BY school.Name, grade.NumericLevel, section.Name, subject.Name, assignment.Id
            """).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        // Independent teaching channels the teacher owns, with their active learners.
        var channels = await db.Database.SqlQuery<TeachingChannel>($"""
            SELECT TOP (6) channel.Id, COALESCE(channel.NameAr, channel.NameEn) AS Name, channel.IsPrivate,
                   (SELECT COUNT(*) FROM dbo.ChannelMemberships membership
                    WHERE membership.ChannelId = channel.Id AND membership.Status = 'Active' AND membership.LeftAt IS NULL
                        AND membership.UserId <> channel.OwnerUserId) AS Members
            FROM dbo.Channels channel
            WHERE channel.OwnerUserId = {user.Id} AND channel.Kind = 'Independent' AND channel.Status = 'Active'
            ORDER BY channel.CreatedAt DESC, channel.Id
            """).ToListAsync(ct);
        var learners = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(DISTINCT membership.UserId) AS [Value]
            FROM dbo.Channels channel
            JOIN dbo.ChannelMemberships membership ON membership.ChannelId = channel.Id
            WHERE channel.OwnerUserId = {user.Id} AND channel.Kind = 'Independent' AND channel.Status = 'Active'
                AND membership.Status = 'Active' AND membership.LeftAt IS NULL AND membership.UserId <> channel.OwnerUserId
            """).SingleAsync(ct);
        var meetings = new List<UpcomingMeeting>();
        if (await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] WHERE OBJECT_ID('dbo.LearningMeetings','U') IS NOT NULL").AnyAsync(ct))
            meetings = await db.Database.SqlQuery<UpcomingMeeting>($"""
                SELECT TOP (4) meeting.Id, meeting.Title, meeting.StartAt
                FROM dbo.LearningMeetings meeting
                JOIN dbo.Channels channel ON channel.Id = meeting.ChannelId AND channel.Status = 'Active'
                WHERE meeting.OrganizerId = {user.Id} AND meeting.Status = 'Scheduled' AND meeting.StartAt >= {now.UtcDateTime}
                ORDER BY meeting.StartAt, meeting.Id
                """).ToListAsync(ct);
        // Profile completeness from the stored teaching profile: bio, qualification, experience, subject and availability.
        var profile = await db.Database.SqlQuery<ProfileRow>($"""
            SELECT teacher.Bio, teacher.Qualification, teacher.ExperienceYears, teacher.PrimarySubjectId, teacher.Available
            FROM dbo.Teachers teacher WHERE teacher.UserId = {user.Id}
            """).FirstOrDefaultAsync(ct);
        var filled = profile is null ? 0 : new[]
        {
            !string.IsNullOrWhiteSpace(profile.Bio), !string.IsNullOrWhiteSpace(profile.Qualification),
            profile.ExperienceYears is > 0, profile.PrimarySubjectId is not null, profile.Available
        }.Count(done => done);
        var unread = await notifications.Owned(user.Id, false).CountAsync(row => row.ReadAt == null, ct);
        var entitlement = await entitlements.PersonalTeacher(user.Id, now, ct);
        var usage = new List<UsageItem>();
        if (entitlement is not null)
        {
            var limits = entitlement.Plan.Limits;
            // No lessons tile: publishing lessons has no commercial quota (owner decision 2026-12-18).
            usage.Add(new("Teacher.Dashboard.UsageLabs",
                await entitlements.MonthlyUsage("Teacher", user.Id, SubscriptionResourceKind.Lab, now, ct), limits.Labs));
            // The allowance (Free 1, Pro 10) counts PRIVATE channels only, so count exactly what the limit counts
            // (the same rule CanCreatePrivateChannel enforces) instead of every channel the teacher owns.
            var privateChannels = await db.Set<EducationalChannel>().AsNoTracking().CountAsync(row =>
                row.Kind == "Independent" && row.OwnerUserId == user.Id && row.IsPrivate && row.Status == "Active", ct);
            usage.Add(new("Teacher.Dashboard.UsageClasses", privateChannels, limits.Classes));
        }
        var resources = await LessonPlannerAvailability.IsReady(db, dbOptions, ct) &&
            await LessonPlannerPhaseTwoAvailability.IsReady(db, ct)
            ? await OwnedResources(user.Id).Take(4).ToListAsync(ct)
            : [];
        return View(new DashboardModel(user.DisplayName, assignments, channels, meetings, learners, filled * 20, unread,
            // The plan name is shown to the teacher, so it is localized (the catalog name is English internally).
            Orbit.Web.Commercial.PlanNames.Display(planText, entitlement?.Plan.Id ?? SubscriptionCatalog.TeacherFreeId,
                entitlement?.Plan.Name ?? "Teacher Free"), usage, resources));
    }

    [Authorize(Roles = "Teacher")]
    [HttpGet("/teacher/resources")]
    public async Task<IActionResult> Resources(CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!await LessonPlannerAvailability.IsReady(db, dbOptions, ct) ||
            !await LessonPlannerPhaseTwoAvailability.IsReady(db, ct))
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        var items = await OwnedResources(user.Id).ToListAsync(ct);
        var principal = await aiPrincipals.ResolveAsync(User, ct);
        Guid? currentSchool = Guid.TryParse(principal.SchoolId, out var school) ? school : null;
        var aiDrafts = principal.Role == AiRole.Teacher && await aiFeatures.IsEnabledAsync(AiFeature.TeacherLessonStudio, ct) &&
            await Orbit.Web.Ai.TeacherStudio.TeacherStudioAccess.SchemaReadyAsync(db, ct)
            ? await db.Set<TeacherAiDraft>().AsNoTracking().Where(x => x.TeacherUserId == user.Id && x.SchoolId == currentSchool && x.ArchivedAt == null)
                .OrderByDescending(x => x.UpdatedAt).Take(100).ToListAsync(ct)
            : [];
        return View(new TeacherResourcesPage(items, aiDrafts));
    }

    private IQueryable<RecentResource> OwnedResources(Guid userId) =>
        from plan in db.Set<LessonPlan>().AsNoTracking()
        join file in db.Set<LessonPlanResource>().AsNoTracking() on plan.Id equals file.LessonPlanId
        where plan.TeacherId == userId && plan.DeletedAt == null
        orderby file.UploadedAt descending, file.Id
        select new RecentResource(plan.Id, file.Id, file.DisplayName, file.UploadedAt);


}
