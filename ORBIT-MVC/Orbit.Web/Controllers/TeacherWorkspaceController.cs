using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Routing;

namespace Orbit.Web.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeacherWorkspaceController(OrbitIdentityContext db, SchoolAccess schools, UserManager<OrbitUser> users) : Controller
{
    [Authorize(Roles = "Teacher,School")]
    [HttpGet(AppRoutes.TeacherProfile)]
    public async Task<IActionResult> Profile(Guid? id, Guid? schoolId, CancellationToken ct, bool preview = false)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();

        var owner = User.IsInRole("Teacher");
        preview &= owner;   // the teacher looks at the own portfolio with the eyes of a school
        if (!owner && (id is null || schoolId is null || !await schools.IsManagerAsync(schoolId.Value, userId, ct)))
            return Forbid();

        var teachers = db.Set<TeacherRecord>().AsNoTracking().Where(teacher =>
            owner ? teacher.UserId == userId && (id == null || teacher.Id == id)
                  : teacher.Id == id && teacher.Available && teacher.ShareWithSchools);
        var profile = await Profiles(db, teachers).SingleOrDefaultAsync(ct);
        if (profile is null) return NotFound();
        var channels = await PublicChannelsOf(db, profile.UserId).ToListAsync(ct);
        var posts = await PublicPostsOf(db, profile.UserId).ToListAsync(ct);
        var hasCv = await db.Set<TeacherCv>().AnyAsync(item => item.TeacherId == profile.Id, ct);
        // A school manager may invite this (discoverable) teacher to the school's active year.
        var inviteYear = owner || schoolId is null ? null : await db.Set<AcademicYear>().AsNoTracking()
            .Where(year => year.SchoolId == schoolId && year.Status == "Active").Select(year => (Guid?)year.Id).FirstOrDefaultAsync(ct);
        List<InterviewOpportunity> opportunities = owner || schoolId is null ? [] : await db.Set<RecruitmentOpportunity>().AsNoTracking()
            .Where(job => job.SchoolId == schoolId && job.Status == "Published")
            .OrderByDescending(job => job.CreatedAt).Select(job => new InterviewOpportunity(job.Id, job.Title)).ToListAsync(ct);
        return View(profile.ToProfile(schoolId, hasCv && (owner && !preview || profile.ShareCV), channels, posts)
            with { InviteYearId = inviteYear, Preview = preview, InterviewOpportunities = opportunities });
    }

    // The caller scopes the teachers. Both profile views use the same active-account
    // check and select only the professional fields, never contact information or photo bytes.
    internal static IQueryable<ProfileRow> Profiles(OrbitIdentityContext db, IQueryable<TeacherRecord> teachers) =>
        from teacher in teachers
        join account in db.Users.AsNoTracking() on teacher.UserId equals account.Id
        join subject in db.Set<SubjectCatalogEntry>() on teacher.PrimarySubjectId equals subject.Id into subjects
        from subject in subjects.DefaultIfEmpty()
        where account.AccountStatus == "Active"
        select new ProfileRow(teacher.Id, account.Id, teacher.FullName,
            subject == null ? null : subject.NameAr, subject == null ? null : subject.NameEn,
            teacher.Qualification, teacher.ExperienceYears, teacher.Bio, teacher.Education,
            teacher.Positions, teacher.Certifications, teacher.Skills, teacher.ShareCV, teacher.Available && teacher.ShareWithSchools,
            db.Set<UserProfile>().Where(row => row.UserId == account.Id).Select(row => row.ProfessionalTitle).FirstOrDefault(),
            db.Set<UserPhoto>().Where(row => row.UserId == account.Id).Select(row => (DateTime?)row.UploadedAt).FirstOrDefault());

    /// <summary>What everybody may open: active independent channels that are not private. The portfolio and the applicant comparison of a school both use it.</summary>
    internal static IQueryable<PublicChannel> PublicChannelsOf(OrbitIdentityContext db, Guid owner) =>
        db.Set<EducationalChannel>().AsNoTracking()
            .Where(row => row.OwnerUserId == owner && row.Kind == "Independent" &&
                !row.IsPrivate && row.Status == "Active")
            .OrderByDescending(row => row.CreatedAt).Take(6)
            .Select(row => new PublicChannel(row.Id, row.NameEn, row.NameAr, row.DescriptionEn, row.DescriptionAr));

    /// <summary>Visible posts by the teacher in the teacher's own active public channels.</summary>
    internal static IQueryable<ChannelPost> PublicTeachingPosts(OrbitIdentityContext db, Guid owner) =>
        from post in db.Set<ChannelPost>().AsNoTracking()
        join channel in db.Set<EducationalChannel>().AsNoTracking() on post.ChannelId equals channel.Id
        where post.AuthorId == owner && post.DeletedAt == null && !post.IsHidden &&
            channel.OwnerUserId == owner && channel.Kind == "Independent" &&
            !channel.IsPrivate && channel.Status == "Active"
        select post;

    internal static IQueryable<PublicContribution> PublicPostsOf(OrbitIdentityContext db, Guid owner) =>
        PublicTeachingPosts(db, owner).OrderByDescending(post => post.CreatedAt).Take(6)
            .Select(post => new PublicContribution(post.ChannelId, post.Id, post.Title, post.Kind, post.CreatedAt));

    [Authorize(Roles = "Teacher,School")]
    [HttpGet(AppRoutes.TeacherCvFile)]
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
    [HttpGet(AppRoutes.SchoolTeachers)]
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
        string? Certifications, string? Skills, bool ShareCV, bool Discoverable,
        string? ProfessionalTitle, DateTime? PhotoUploadedAt)
    {
        public ProfileModel ToProfile(Guid? schoolId, bool hasCv, IReadOnlyList<PublicChannel> channels, IReadOnlyList<PublicContribution> posts) =>
            new(Id, schoolId, FullName, SubjectAr, SubjectEn, Qualification, ExperienceYears, Bio, Education, Positions,
                Certifications, Skills, hasCv, channels, posts, ProfessionalTitle,
                PhotoUploadedAt is DateTime at ? ProfileDetailsController.PhotoUrl(UserId, at) : null, Discoverable: Discoverable);
    }
    public sealed record InterviewOpportunity(Guid Id, string Title);
    public sealed record PublicChannel(Guid Id, string NameEn, string? NameAr, string? DescriptionEn, string? DescriptionAr);
    public sealed record PublicContribution(Guid ChannelId, Guid Id, string Title, string Kind, DateTimeOffset CreatedAt);
    public sealed record ProfileModel(Guid Id, Guid? SchoolId, string FullName, string? SubjectAr, string? SubjectEn,
        string? Qualification, byte? ExperienceYears, string? Bio, string? Education, string? Positions,
        string? Certifications, string? Skills, bool HasCv,
        IReadOnlyList<PublicChannel> PublicChannels, IReadOnlyList<PublicContribution> Contributions,
        string? ProfessionalTitle = null, string? PhotoUrl = null, Guid? InviteYearId = null,
        bool Preview = false, bool Discoverable = true)
    {
        public RecruitmentController.ApplicantWork? Applicant { get; init; }
        public IReadOnlyList<InterviewOpportunity> InterviewOpportunities { get; init; } = [];
    }
    /// <summary>A directory row lists only available teachers who share with schools, whom the manager may also see in photo.</summary>
    public sealed record DirectoryEntry(Guid Id, string FullName, string? SubjectAr, string? SubjectEn, byte? ExperienceYears,
        Guid UserId, string? ProfessionalTitle, DateTime? PhotoUploadedAt)
    {
        public string? PhotoUrl => PhotoUploadedAt is DateTime at ? ProfileDetailsController.PhotoUrl(UserId, at) : null;
    }
    public sealed record DirectoryModel(Guid SchoolId, string? Query, IReadOnlyList<DirectoryEntry> Teachers);
}
