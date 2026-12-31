using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Materials;
using Orbit.Web.Data;
using Orbit.Web.Models;
using Orbit.Web.Reports;

namespace Orbit.Web.ViewComponents;

/// <summary>
/// The shared ORBIT workspace sidebar for Student, Teacher and School accounts. Role, name and managed school
/// come from the authenticated account and the database, never from the browser. A school link is only ever built for a
/// school the caller manages, so another school's id in the URL cannot leak into the navigation.
/// </summary>
public sealed class WorkspaceRailViewComponent(UserManager<OrbitUser> users, OrbitIdentityContext db, SchoolAccess schools,
    DbContextOptions<OrbitIdentityContext> options, AiFeatureService aiFeatures, IAiPrincipalResolver principals, MaterialLibrary materials, ReportService reports) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var role = WorkspaceShell.RoleOf(HttpContext.User, HttpContext);
        if (role is null || !options.Extensions.Any(extension => extension.Info.IsDatabaseProvider) ||
            await users.GetUserAsync(HttpContext.User) is not { AccountStatus: "Active" } user)
            return Content("");

        var ct = HttpContext.RequestAborted;
        var name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email ?? "" : user.DisplayName;
        Guid? schoolId = null;
        var schoolAiEnabled = false;
        var teacherAiEnabled = role == "teacher" && await aiFeatures.IsEnabledAsync(AiFeature.TeacherLessonStudio, ct);
        // Only somebody who can open a material sees the link.
        var learningMaterials = role is "teacher" or "student" && await aiFeatures.IsEnabledAsync(AiFeature.SchoolWorkspace, ct) &&
            await materials.AnyAsync(await principals.ResolveAsync(HttpContext.User, ct), ct);
        // The same rule the report pages use: only a teacher of a school whose plan includes reports gets the link.
        var teacherReports = role == "teacher" && await reports.TeacherCanOpenReportsAsync(user.Id, ct);
        var subtitleKey = role == "teacher" ? "Role.Teacher" : role == "admin" ? "Role.PlatformAdmin" : "Role.Student";

        if (role == "school")
        {
            subtitleKey = "Role.SchoolWorkspace";
            var managed = await schools.ManagedSchools(user.Id).ToListAsync(ct);
            managed.Sort();
            var requested = HttpContext.GetRouteValue("schoolId")?.ToString() ?? HttpContext.Request.Query["schoolId"].FirstOrDefault()
                ?? HttpContext.Request.Query["school"].FirstOrDefault();   // the report pages name it "school"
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

        var (home, groups) = WorkspaceNavigation.For(role, schoolId, schoolAiEnabled, teacherAiEnabled, learningMaterials, teacherReports);
        groups = WorkspaceNavigation.Sidebar(groups);
        var initials = string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(part => part[0]));
        var path = HttpContext.Request.Path.Value ?? "";
        return View(new WorkspaceRailModel(role, name, initials, subtitleKey, home, groups,
            WorkspaceNavigation.Current(groups, path)));
    }
}
