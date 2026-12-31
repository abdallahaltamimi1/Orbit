using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Admin.Controllers;

public sealed partial class AdminInsightsController
{
    /// <summary>The old address of the analytics page. It is now the first tab of Analytics and Reports; the school and the period are kept.</summary>
    [HttpGet("reports")]
    public IActionResult Reports(Guid? schoolId, DateOnly? from, DateOnly? to) =>
        RedirectToAction(nameof(Overview), new { schoolId, from = from?.ToString("yyyy-MM-dd"), to = to?.ToString("yyyy-MM-dd") });

    /// <summary>The platform at a glance: totals, new accounts per day, recruitment and moderation. Detail is in the report library beside it.</summary>
    [HttpGet("~/admin/reports/overview")]
    public async Task<IActionResult> Overview(Guid? schoolId, DateOnly? from, DateOnly? to, string? lang = null, CancellationToken ct = default)
    {
        if (!await ActiveAdmin(ct)) return Forbid();
        if (!UseLanguage(lang) || !ModelState.IsValid || !await ValidReportFilters(schoolId, from, to, "all", 1, ct)) return BadRequest();
        return View(await BuildReport(schoolId, from, to, "all", 1, ct));
    }

    [HttpGet("reports.csv")]
    public async Task<IActionResult> Export(Guid? schoolId, DateOnly? from, DateOnly? to,
        string category = "all", int page = 1, string? lang = null, CancellationToken ct = default)
    {
        if (!await ActiveAdmin(ct)) return Forbid();
        if (!UseLanguage(lang) || !ModelState.IsValid || !await ValidReportFilters(schoolId, from, to, category, page, ct)) return BadRequest();
        var report = await BuildReport(schoolId, from, to, category, page, ct);
        var csv = new StringBuilder("\uFEFFsection,metric,label,value,period_start_utc,period_end_utc\r\n");
        void Line(string section, string metric, string label, int value) => csv.AppendJoin(',',
            SafeCell(section), SafeCell(metric), SafeCell(label), value.ToString(), SafeCell(report.From.ToString("yyyy-MM-dd")),
            SafeCell(report.To.ToString("yyyy-MM-dd"))).Append("\r\n");
        if (category is "all" or "schools")
        {
            Line("current", "schools_total", "All schools", report.CurrentSchools);
            Line("current", "schools_active", "Approved schools", report.ActiveSchools);
            Line("current", "schools_inactive", "Other school statuses", report.InactiveSchools);
            Line("activity", "schools_registered", "Schools registered in range", report.SchoolsRegistered);
            foreach (var row in report.Schools)
            {
                Line("school", "students_current", row.Name, row.Students);
                Line("school", "teachers_current", row.Name, row.Teachers);
                Line("school", "vacancies_current", row.Name, row.Vacancies);
                Line("school", "applications_in_range", row.Name, row.ApplicationsInRange);
            }
        }
        if (category is "all" or "users")
        {
            Line("current", "students", "Student accounts or school links", report.Students);
            Line("current", "teachers", "Teacher accounts or school links", report.Teachers);
            Line("current", "school_admins", "School admins or active managers", report.SchoolAdmins);
            if (schoolId is null)
                foreach (var day in report.Registrations) Line("activity", "user_registrations", day.Day.ToString("yyyy-MM-dd"), day.Count);
        }
        if (category is "all" or "recruitment")
        {
            Line("current", "vacancies", "Vacancies", report.Vacancies);
            Line("current", "applications", "Applications", report.Applications);
            Line("activity", "vacancies_created", "Vacancies created in range", report.VacanciesCreated);
            Line("activity", "applications_created", "Applications created in range", report.ApplicationsCreated);
        }
        if (category is "all" or "moderation")
        {
            Line("current", "reports", "Post reports", report.PostReports);
            Line("current", "pending_reports", "Pending reports", report.PendingReports);
            Line("current", "hidden_posts", "Hidden posts", report.HiddenPosts);
            Line("activity", "moderation_actions", "Moderation actions in range", report.ModerationActions);
        }
        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv; charset=utf-8", "orbit-aggregate-report.csv");
    }

    private async Task<bool> ValidReportFilters(Guid? schoolId, DateOnly? from, DateOnly? to,
        string category, int page, CancellationToken ct)
    {
        if (!Dates(from, to, out _, out _) || category is not ("all" or "schools" or "users" or "recruitment" or "moderation") ||
            page is < 1 or > 1000) return false;
        return schoolId is null || await db.Set<Orbit.Web.Data.School>().AsNoTracking().AnyAsync(x => x.Id == schoolId, ct);
    }

    private async Task<ReportPage> BuildReport(Guid? schoolId, DateOnly? from, DateOnly? to,
        string category, int page, CancellationToken ct)
    {
        Dates(from, to, out var start, out var end);
        var startOffset = new DateTimeOffset(start);
        var endOffset = new DateTimeOffset(end);
        var schools = db.Set<Orbit.Web.Data.School>().AsNoTracking().Where(x => schoolId == null || x.Id == schoolId);
        var vacancies = db.Set<RecruitmentOpportunity>().AsNoTracking().Where(x => schoolId == null || x.SchoolId == schoolId);
        var applications = db.Set<RecruitmentApplication>().AsNoTracking().Where(x => schoolId == null || x.SchoolId == schoolId);
        var reports = from report in db.Set<ChannelPostReport>().AsNoTracking()
                      join post in db.Set<ChannelPost>().AsNoTracking() on report.PostId equals post.Id
                      join channel in db.Set<EducationalChannel>().AsNoTracking() on post.ChannelId equals channel.Id
                      where schoolId == null || channel.SchoolId == schoolId
                      select new { report.ResolvedAt, post.IsHidden };
        var moderation = db.Set<AdminModerationAudit>().AsNoTracking().Where(x => schoolId == null || x.SchoolId == schoolId);

        int students, teachers, schoolAdmins;
        if (schoolId is null)
        {
            var roleCounts = await (from link in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on link.RoleId equals role.Id
                where role.NormalizedName == "STUDENT" || role.NormalizedName == "TEACHER" || role.NormalizedName == "SCHOOL"
                group link by role.NormalizedName into groupRows
                select new { Role = groupRows.Key, Count = groupRows.Count() }).ToListAsync(ct);
            students = roleCounts.FirstOrDefault(x => x.Role == "STUDENT")?.Count ?? 0;
            teachers = roleCounts.FirstOrDefault(x => x.Role == "TEACHER")?.Count ?? 0;
            schoolAdmins = roleCounts.FirstOrDefault(x => x.Role == "SCHOOL")?.Count ?? 0;
        }
        else
        {
            students = await db.Set<SchoolStudent>().AsNoTracking().CountAsync(x => x.SchoolId == schoolId && x.Status == "Enrolled", ct);
            teachers = await db.Set<SchoolTeacher>().AsNoTracking().CountAsync(x => x.SchoolId == schoolId && x.Status == "Active", ct);
            schoolAdmins = await db.Set<SchoolMembership>().AsNoTracking().CountAsync(x => x.SchoolId == schoolId && x.MembershipRole == "Manager" && x.Status == "Active", ct);
        }
        var schoolTotal = await schools.CountAsync(ct);
        var active = await schools.CountAsync(x => x.Status == "Approved", ct);
        var schoolRows = await (from school in schools
            orderby school.Name, school.Id
            select new SchoolComparison(school.Id, school.Name, school.Status,
                db.Set<SchoolStudent>().Count(x => x.SchoolId == school.Id && x.Status == "Enrolled"),
                db.Set<SchoolTeacher>().Count(x => x.SchoolId == school.Id && x.Status == "Active"),
                db.Set<RecruitmentOpportunity>().Count(x => x.SchoolId == school.Id),
                db.Set<RecruitmentApplication>().Count(x => x.SchoolId == school.Id && x.CreatedAt >= startOffset && x.CreatedAt < endOffset)))
            .Skip((page - 1) * 20).Take(20).ToListAsync(ct);
        var trends = schoolId is null ? await db.Users.AsNoTracking()
            .Where(x => x.CreatedAt >= start && x.CreatedAt < end)
            .GroupBy(x => x.CreatedAt.Date).OrderBy(x => x.Key)
            .Select(x => new RegistrationDay(x.Key, x.Count())).ToListAsync(ct) : [];
        var options = await db.Set<Orbit.Web.Data.School>().AsNoTracking().OrderBy(x => x.Name)
            .Select(x => new SchoolOption(x.Id, x.Name)).Take(200).ToListAsync(ct);
        return new ReportPage(schoolId, from ?? DateOnly.FromDateTime(start),
            to ?? DateOnly.FromDateTime(end.AddDays(-1)), category, page, schoolTotal, active, schoolTotal - active,
            await schools.CountAsync(x => x.CreatedAt >= start && x.CreatedAt < end, ct),
            students, teachers, schoolAdmins,
            await vacancies.CountAsync(ct), await applications.CountAsync(ct),
            await vacancies.CountAsync(x => x.CreatedAt >= startOffset && x.CreatedAt < endOffset, ct),
            await applications.CountAsync(x => x.CreatedAt >= startOffset && x.CreatedAt < endOffset, ct),
            await reports.CountAsync(ct), await reports.CountAsync(x => x.ResolvedAt == null, ct),
            await (from post in db.Set<ChannelPost>().AsNoTracking()
                   join channel in db.Set<EducationalChannel>().AsNoTracking() on post.ChannelId equals channel.Id
                   // A post that waits for its publication time is hidden too. Only a reported post was hidden by moderation.
                   where post.IsHidden && db.Set<ChannelPostReport>().Any(report => report.PostId == post.Id) && (schoolId == null || channel.SchoolId == schoolId)
                   select post.Id).CountAsync(ct),
            await moderation.CountAsync(x => x.OccurredAt >= startOffset && x.OccurredAt < endOffset, ct),
            schoolRows, trends, options);
    }

    public sealed record SchoolOption(Guid Id, string Name);
    public sealed record SchoolComparison(Guid Id, string Name, string Status, int Students, int Teachers, int Vacancies, int ApplicationsInRange);
    public sealed record RegistrationDay(DateTime Day, int Count);
    public sealed record ReportPage(Guid? SchoolId, DateOnly From, DateOnly To, string Category, int Page,
        int CurrentSchools, int ActiveSchools, int InactiveSchools, int SchoolsRegistered,
        int Students, int Teachers, int SchoolAdmins, int Vacancies, int Applications,
        int VacanciesCreated, int ApplicationsCreated, int PostReports, int PendingReports, int HiddenPosts,
        int ModerationActions, IReadOnlyList<SchoolComparison> Schools, IReadOnlyList<RegistrationDay> Registrations,
        IReadOnlyList<SchoolOption> SchoolOptions);
}
