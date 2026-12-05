using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.ViewComponents;

/// <summary>
/// The shared ORBIT workspace sidebar for Student, Teacher and School accounts. Role, name, enrollment and managed school
/// come from the authenticated account and the database, never from the browser. A school link is only ever built for a
/// school the caller manages, so another school's id in the URL cannot leak into the navigation.
/// </summary>
public sealed class WorkspaceRailViewComponent(UserManager<OrbitUser> users, OrbitIdentityContext db, SchoolAccess schools,
    DbContextOptions<OrbitIdentityContext> options, AiFeatureService aiFeatures) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var role = WorkspaceShell.RoleOf(HttpContext.User, HttpContext);
        if (role is null || !options.Extensions.Any(extension => extension.Info.IsDatabaseProvider) ||
            await users.GetUserAsync(HttpContext.User) is not { AccountStatus: "Active" } user)
            return Content("");

        var ct = HttpContext.RequestAborted;
        var name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email ?? "" : user.DisplayName;
        var enrolled = false;
        Guid? schoolId = null;
        var schoolAiEnabled = false;
        var teacherAiEnabled = role == "teacher" && await aiFeatures.IsEnabledAsync(AiFeature.TeacherLessonStudio, ct);
        var subtitleKey = role == "teacher" ? "Role.Teacher" : role == "admin" ? "Role.PlatformAdmin" : "Role.Student";

        if (role == "student")
        {
            var now = DateTime.UtcNow;
            // Same eligibility the exchange applies: an active enrollment in an approved school with an active academic year.
            enrolled = await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value]
                FROM dbo.Students student
                JOIN dbo.StudentEnrollments enrollment ON enrollment.StudentId = student.Id
                JOIN dbo.SchoolStudents member ON member.SchoolId = enrollment.SchoolId
                    AND member.Id = enrollment.SchoolStudentId AND member.StudentId = student.Id
                JOIN dbo.Schools school ON school.Id = enrollment.SchoolId
                JOIN dbo.AcademicYears year ON year.Id = enrollment.AcademicYearId AND year.SchoolId = enrollment.SchoolId
                WHERE student.UserId = {user.Id} AND member.Status = 'Enrolled' AND school.Status = 'Approved'
                    AND year.Status = 'Active' AND enrollment.Status = 'Enrolled' AND enrollment.EndedAt IS NULL
                    AND enrollment.EnrolledAt <= {now}
                """).AnyAsync(ct);
        }
        else if (role == "school")
        {
            subtitleKey = "Role.SchoolWorkspace";
            var managed = await schools.ManagedSchools(user.Id).ToListAsync(ct);
            managed.Sort();
            var requested = HttpContext.GetRouteValue("schoolId")?.ToString() ?? HttpContext.Request.Query["schoolId"].ToString();
            schoolId = Guid.TryParse(requested, out var asked) && managed.Contains(asked) ? asked : managed.Count > 0 ? managed[0] : null;
            // The AI knowledge link needs the feature switched on and exactly one managed school (several schools fail closed).
            schoolAiEnabled = managed.Count == 1 && await aiFeatures.IsEnabledAsync(AiFeature.SchoolWorkspace, ct);
            if (schoolId is { } current)
            {
                var schoolName = await db.Database.SqlQuery<string>($"SELECT Name AS [Value] FROM dbo.Schools WHERE Id = {current}")
                    .FirstOrDefaultAsync(ct);
                if (!string.IsNullOrWhiteSpace(schoolName)) name = schoolName;
            }
        }

        var (home, groups) = WorkspaceNavigation.For(role, schoolId, enrolled, schoolAiEnabled, teacherAiEnabled);
        var initials = string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(part => part[0]));
        var path = HttpContext.Request.Path.Value ?? "";
        return View(new WorkspaceRailModel(role, name, initials, subtitleKey, home, groups,
            WorkspaceNavigation.Current(groups, path)));
    }
}
