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

        var profile = await db.Database.SqlQuery<ProfileRow>($"""
            SELECT teacher.Id, teacher.UserId, teacher.FullName, subject.NameAr AS SubjectAr, subject.NameEn AS SubjectEn, teacher.Qualification, teacher.ExperienceYears, teacher.Bio, teacher.Education, teacher.Positions, teacher.Certifications, teacher.Skills, teacher.ShareCV
            FROM dbo.Teachers teacher
            JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId AND account.AccountStatus = 'Active'
            LEFT JOIN dbo.SubjectCatalog subject ON subject.Id = teacher.PrimarySubjectId
            WHERE ({owner} = 1 AND teacher.UserId = {userId} AND ({id} IS NULL OR teacher.Id = {id}))
               OR ({owner} = 0 AND teacher.Id = {id} AND teacher.Available = 1 AND teacher.ShareWithSchools = 1)
            """).SingleOrDefaultAsync(ct);
        if (profile is null) return NotFound();
        var channels = await db.Set<EducationalChannel>().AsNoTracking()
            .Where(row => row.OwnerUserId == profile.UserId && row.Kind == "Independent" &&
                !row.IsPrivate && row.Status == "Active")
            .OrderByDescending(row => row.CreatedAt).Take(6)
            .Select(row => new PublicChannel(row.Id, row.NameEn, row.NameAr, row.DescriptionEn, row.DescriptionAr))
            .ToListAsync(ct);
        var posts = await (from post in db.Set<ChannelPost>().AsNoTracking()
                           join channel in db.Set<EducationalChannel>().AsNoTracking() on post.ChannelId equals channel.Id
                           where post.AuthorId == profile.UserId && post.DeletedAt == null && !post.IsHidden &&
                               channel.OwnerUserId == profile.UserId && channel.Kind == "Independent" &&
                               !channel.IsPrivate && channel.Status == "Active"
                           orderby post.CreatedAt descending
                           select new PublicContribution(channel.Id, post.Id, post.Title, post.Kind, post.CreatedAt))
            .Take(6).ToListAsync(ct);
        var hasCv = await db.Set<TeacherCv>().AnyAsync(item => item.TeacherId == profile.Id, ct);
        // This page is shown only to the owner or to a school manager for an available teacher who shares with schools: the same
        // people the photo route (/people/{id}/photo) allows, so the photo and title can be shown here.
        var title = await db.Set<UserProfile>().AsNoTracking().Where(x => x.UserId == profile.UserId).Select(x => x.ProfessionalTitle).SingleOrDefaultAsync(ct);
        var photo = await db.Set<UserPhoto>().AsNoTracking().Where(x => x.UserId == profile.UserId).Select(x => (DateTime?)x.UploadedAt).SingleOrDefaultAsync(ct);
        // A school manager may invite this (discoverable) teacher to the school's active year.
        var inviteYear = owner || schoolId is null ? null : await db.Set<AcademicYear>().AsNoTracking()
            .Where(year => year.SchoolId == schoolId && year.Status == "Active").Select(year => (Guid?)year.Id).FirstOrDefaultAsync(ct);
        return View(new ProfileModel(profile.Id, schoolId, profile.FullName, profile.SubjectAr, profile.SubjectEn,
            profile.Qualification, profile.ExperienceYears, profile.Bio, profile.Education, profile.Positions,
            profile.Certifications, profile.Skills, hasCv && (owner || profile.ShareCV), channels, posts,
            title, photo is DateTime at ? ProfileDetailsController.PhotoUrl(profile.UserId, at) : null, inviteYear));
    }

    [Authorize(Roles = "Teacher,School")]
    [HttpGet("/teacher-profile/cv")]
    public async Task<IActionResult> Cv(Guid? id, Guid? schoolId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var owner = User.IsInRole("Teacher");
        if (!owner && (id is null || schoolId is null ||
            !await schools.IsManagerAsync(schoolId.Value, userId, ct))) return Forbid();
        var teacher = await db.Set<TeacherRecord>().AsNoTracking().SingleOrDefaultAsync(row =>
            owner ? row.UserId == userId && (id == null || row.Id == id) :
                row.Id == id && row.Available && row.ShareWithSchools && row.ShareCV, ct);
        if (teacher is null) return NotFound();
        var cv = await db.Set<TeacherCv>().AsNoTracking().SingleOrDefaultAsync(row => row.TeacherId == teacher.Id, ct);
        if (cv is null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox";
        return File(cv.Content, "application/pdf", "orbit-teacher-cv.pdf");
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
            SELECT teacher.Id, teacher.FullName, subject.NameAr AS SubjectAr, subject.NameEn AS SubjectEn, teacher.ExperienceYears,
                account.Id AS UserId, profile.ProfessionalTitle, photo.UploadedAt AS PhotoUploadedAt
            FROM dbo.Teachers teacher
            JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId AND account.AccountStatus = 'Active'
            LEFT JOIN dbo.SubjectCatalog subject ON subject.Id = teacher.PrimarySubjectId
            LEFT JOIN dbo.UserProfiles profile ON profile.UserId = teacher.UserId
            LEFT JOIN dbo.UserPhotos photo ON photo.UserId = teacher.UserId
            WHERE teacher.Available = 1 AND teacher.ShareWithSchools = 1
                AND ({query} IS NULL OR {query} = N'' OR CHARINDEX({query}, teacher.FullName) > 0
                    OR CHARINDEX({query}, subject.NameAr) > 0 OR CHARINDEX({query}, subject.NameEn) > 0)
            ORDER BY teacher.FullName, teacher.Id
            """).ToListAsync(ct);
        return View(new DirectoryModel(schoolId, query, teachers));
    }

    public sealed record ProfileRow(Guid Id, Guid UserId, string FullName, string? SubjectAr, string? SubjectEn,
        string? Qualification, byte? ExperienceYears, string? Bio, string? Education, string? Positions,
        string? Certifications, string? Skills, bool ShareCV);
    public sealed record PublicChannel(Guid Id, string NameEn, string? NameAr, string? DescriptionEn, string? DescriptionAr);
    public sealed record PublicContribution(Guid ChannelId, Guid Id, string Title, string Kind, DateTimeOffset CreatedAt);
    public sealed record ProfileModel(Guid Id, Guid? SchoolId, string FullName, string? SubjectAr, string? SubjectEn,
        string? Qualification, byte? ExperienceYears, string? Bio, string? Education, string? Positions,
        string? Certifications, string? Skills, bool HasCv,
        IReadOnlyList<PublicChannel> PublicChannels, IReadOnlyList<PublicContribution> Contributions,
        string? ProfessionalTitle = null, string? PhotoUrl = null, Guid? InviteYearId = null);
    /// <summary>A directory row lists only available teachers who share with schools, whom the manager may also see in photo.</summary>
    public sealed record DirectoryEntry(Guid Id, string FullName, string? SubjectAr, string? SubjectEn, byte? ExperienceYears,
        Guid UserId, string? ProfessionalTitle, DateTime? PhotoUploadedAt)
    {
        public string? PhotoUrl => PhotoUploadedAt is DateTime at ? ProfileDetailsController.PhotoUrl(UserId, at) : null;
    }
    public sealed record DirectoryModel(Guid SchoolId, string? Query, IReadOnlyList<DirectoryEntry> Teachers);
}
