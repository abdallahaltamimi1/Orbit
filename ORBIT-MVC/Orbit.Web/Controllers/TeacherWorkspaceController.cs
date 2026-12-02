using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeacherWorkspaceController(OrbitIdentityContext db, SchoolAccess schools, UserManager<OrbitUser> users) : Controller
{
    [Authorize(Roles = "Teacher,School")]
    [HttpGet("/teacher-profile/teacher-profile.html")]
    public async Task<IActionResult> Profile(Guid? id, Guid? schoolId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();

        var owner = User.IsInRole("Teacher");
        if (!owner && (id is null || schoolId is null || !await schools.IsManagerAsync(schoolId.Value, userId, ct)))
            return Forbid();

        var profile = await db.Database.SqlQuery<ProfileModel>($"""
            SELECT teacher.FullName, subject.NameAr AS Subject, teacher.Qualification, teacher.ExperienceYears, teacher.Bio
            FROM dbo.Teachers teacher
            JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId AND account.AccountStatus = 'Active'
            LEFT JOIN dbo.SubjectCatalog subject ON subject.Id = teacher.PrimarySubjectId
            WHERE ({owner} = 1 AND teacher.UserId = {userId} AND ({id} IS NULL OR teacher.Id = {id}))
               OR ({owner} = 0 AND teacher.Id = {id} AND teacher.Available = 1 AND teacher.ShareWithSchools = 1)
            """).SingleOrDefaultAsync(ct);
        return profile is null ? NotFound() : View(profile);
    }

    [Authorize(Roles = "School")]
    [HttpGet("/teacher-directory/teacher-directory.html")]
    public async Task<IActionResult> Directory(Guid schoolId, string? query, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId) ||
            !await schools.IsManagerAsync(schoolId, userId, ct)) return Forbid();

        query = query?.Trim();
        if (query?.Length > 160) return BadRequest();

        var teachers = await db.Database.SqlQuery<DirectoryEntry>($"""
            SELECT teacher.Id, teacher.FullName, subject.NameAr AS Subject, teacher.ExperienceYears
            FROM dbo.Teachers teacher
            JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId AND account.AccountStatus = 'Active'
            LEFT JOIN dbo.SubjectCatalog subject ON subject.Id = teacher.PrimarySubjectId
            WHERE teacher.Available = 1 AND teacher.ShareWithSchools = 1
                AND ({query} IS NULL OR {query} = N'' OR CHARINDEX({query}, teacher.FullName) > 0
                    OR CHARINDEX({query}, subject.NameAr) > 0 OR CHARINDEX({query}, subject.NameEn) > 0)
            ORDER BY teacher.FullName, teacher.Id
            """).ToListAsync(ct);
        return View(new DirectoryModel(schoolId, query, teachers));
    }

    public sealed record ProfileModel(string FullName, string? Subject, string? Qualification, byte? ExperienceYears, string? Bio);
    public sealed record DirectoryEntry(Guid Id, string FullName, string? Subject, byte? ExperienceYears);
    public sealed record DirectoryModel(Guid SchoolId, string? Query, IReadOnlyList<DirectoryEntry> Teachers);
}
