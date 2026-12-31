using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

/// <summary>
/// The signed-in person's profile photo and professional title (JSON endpoints; the controls on the profile pages are Codex's).
/// Existing profile data (contact, location, address, teaching profile, CV) is untouched: each endpoint here changes only its own field.
///
/// Who may see a photo, checked at every request:
///  - the owner;
///  - platform administrators;
///  - a person who has an Active membership in the same approved school as the owner; a student's photo only to that school's
///    managers and teachers, never to other students;
///  - a school manager, for a teacher who is available and shares their profile with schools (the same rule as the teacher directory).
/// Anyone else gets 404, the same answer as for a person with no photo.
/// </summary>
[Authorize, AutoValidateAntiforgeryToken]
public sealed class ProfileDetailsController(OrbitIdentityContext db, UserManager<OrbitUser> users) : Controller
{
    public const int TitleMaxLength = 120;

    [HttpGet("/account/profile-details")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Details(CancellationToken ct)
    {
        if (await ActiveUserAsync() is not { } user) return Refused();
        var profile = await db.Set<UserProfile>().AsNoTracking().SingleOrDefaultAsync(x => x.UserId == user.Id, ct);
        var photo = await db.Set<UserPhoto>().AsNoTracking().Where(x => x.UserId == user.Id).Select(x => new { x.UploadedAt }).SingleOrDefaultAsync(ct);
        return Json(new
        {
            title = profile?.ProfessionalTitle,
            titleMaxLength = TitleMaxLength,
            canEditTitle = profile is not null && !User.IsInRole("Student"),
            version = profile is null ? null : Convert.ToHexString(profile.Version),
            photoUrl = photo is null ? null : PhotoUrl(user.Id, photo.UploadedAt),
            photoMaxBytes = UserPhoto.MaxBytes,
            photoTypes = new[] { "image/png", "image/jpeg", "image/webp" }
        });
    }

    /// <summary>Sets or clears (empty) the professional title. Students have none: their profile details are managed by their school.</summary>
    [HttpPost("/account/title")]
    public async Task<IActionResult> Title([FromForm] TitleInput input, CancellationToken ct)
    {
        if (await ActiveUserAsync() is not { } user) return Refused();
        if (User.IsInRole("Student")) return Refused();
        if (!ModelState.IsValid) return BadRequest(new { error = ServerText.Say("يجب ألا يزيد المسمى المهني عن 120 حرفًا.", "The professional title must be at most 120 characters.") });
        if (input.Version is not { Length: 16 } || !input.Version.All(Uri.IsHexDigit)) return BadRequest();
        var profile = await db.Set<UserProfile>().SingleOrDefaultAsync(x => x.UserId == user.Id, ct);
        if (profile is null) return NotFound();
        if (Convert.ToHexString(profile.Version) != input.Version) return Changed();
        var title = string.Join(' ', (input.Title ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        profile.ProfessionalTitle = title.Length == 0 ? null : title;
        profile.UpdatedAt = DateTime.UtcNow;
        db.Entry(profile).Property(x => x.Version).OriginalValue = Convert.FromHexString(input.Version);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Changed(); }
        return Json(new { title = profile.ProfessionalTitle, version = Convert.ToHexString(profile.Version) });
    }

    /// <summary>Uploads or replaces the photo. The type comes from the file's bytes; the uploaded name and header are ignored.</summary>
    [HttpPost("/account/photo")]
    [RequestSizeLimit(UserPhoto.MaxBytes + 65_536)]
    public async Task<IActionResult> Upload(IFormFile? photo, CancellationToken ct)
    {
        if (await ActiveUserAsync() is not { } user) return Refused();
        if (photo is null || photo.Length is < 1 or > UserPhoto.MaxBytes) return Invalid();
        await using var stream = new MemoryStream();
        await photo.CopyToAsync(stream, ct);
        var bytes = stream.ToArray();
        if (ImageType(bytes) is not { } type) return Invalid();
        var row = await db.Set<UserPhoto>().SingleOrDefaultAsync(x => x.UserId == user.Id, ct);
        if (row is null) db.Add(row = new UserPhoto { UserId = user.Id });
        row.Content = bytes; row.ContentType = type; row.Size = bytes.Length; row.UploadedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Json(new { photoUrl = PhotoUrl(user.Id, row.UploadedAt) });
    }

    [HttpPost("/account/photo/delete")]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        if (await ActiveUserAsync() is not { } user) return Refused();
        await db.Set<UserPhoto>().Where(x => x.UserId == user.Id).ExecuteDeleteAsync(ct);
        return Json(new { photoUrl = (string?)null });
    }

    [HttpGet("/people/{userId:guid}/photo")]
    public async Task<IActionResult> Photo(Guid userId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var viewer)) return Refused();
        if (!await CanSeeAsync(viewer, userId, ct)) return NotFound();
        var photo = await db.Set<UserPhoto>().AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (photo is null) return NotFound();
        // The URL carries the upload time (?v=), so a replaced photo is a new URL; nothing is shared between people (private cache).
        Response.Headers.CacheControl = "private, max-age=86400";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox";
        return File(photo.Content, photo.ContentType);
    }

    private async Task<bool> CanSeeAsync(Guid viewer, Guid owner, CancellationToken ct)
    {
        if (viewer == owner) return true;
        if (User.IsInRole("Admin")) return true;
        var target = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == owner && x.AccountStatus == "Active", ct);
        if (target is null) return false;
        var targetIsStudent = await users.IsInRoleAsync(target, "Student");
        // Same approved school, by the links the application maintains: a manager's membership, a teacher's active school link and
        // a student's enrolled school link (students created by the roster import or one by one have no membership row).
        var viewerLinks = await SchoolLinksAsync(viewer, ct); var ownerLinks = await SchoolLinksAsync(owner, ct);
        if (viewerLinks.Any(m => ownerLinks.Any(t => t.School == m.School) && (!targetIsStudent || m.Kind != "Student"))) return true;
        // School managers see teachers who are available and share their profile with schools (the teacher directory rule).
        if (!User.IsInRole("School")) return false;
        var manages = await (from mine in db.Set<SchoolMembership>()
                             join school in db.Set<School>() on mine.SchoolId equals school.Id
                             where mine.UserId == viewer && mine.Status == "Active" && mine.MembershipRole == "Manager" && school.Status == "Approved"
                             select mine.Id).AnyAsync(ct);
        return manages && await db.Set<TeacherRecord>().AnyAsync(x => x.UserId == owner && x.Available && x.ShareWithSchools, ct);
    }

    /// <summary>The approved schools a person belongs to and how (Manager, Teacher or Student).</summary>
    private async Task<List<(Guid School, string Kind)>> SchoolLinksAsync(Guid userId, CancellationToken ct)
    {
        var approved = db.Set<School>().Where(school => school.Status == "Approved").Select(school => school.Id);
        var memberships = await db.Set<SchoolMembership>().AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == "Active" && m.EndedAt == null && approved.Contains(m.SchoolId))
            .Select(m => new { m.SchoolId, m.MembershipRole }).ToListAsync(ct);
        var teaching = await (from link in db.Set<SchoolTeacher>().AsNoTracking()
                              join teacher in db.Set<TeacherRecord>().AsNoTracking() on link.TeacherId equals teacher.Id
                              where teacher.UserId == userId && link.Status == "Active" && approved.Contains(link.SchoolId)
                              select link.SchoolId).ToListAsync(ct);
        var enrolled = await (from link in db.Set<SchoolStudent>().AsNoTracking()
                              join student in db.Set<StudentRecord>().AsNoTracking() on link.StudentId equals student.Id
                              where student.UserId == userId && link.Status == "Enrolled" && approved.Contains(link.SchoolId)
                              select link.SchoolId).ToListAsync(ct);
        return [.. memberships.Select(m => (m.SchoolId, m.MembershipRole)), .. teaching.Select(id => (id, "Teacher")), .. enrolled.Select(id => (id, "Student"))];
    }

    internal static string? ImageType(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 8 && bytes[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) ? "image/png"
        : bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF ? "image/jpeg"
        : bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8) ? "image/webp"
        : null;

    internal static string PhotoUrl(Guid userId, DateTime uploadedAt) => $"/people/{userId}/photo?v={uploadedAt.Ticks}";

    private async Task<OrbitUser?> ActiveUserAsync()
    {
        var user = await users.GetUserAsync(User);
        return user is { AccountStatus: "Active", MustChangePassword: false } ? user : null;
    }

    // JSON endpoints answer 403 themselves: Forbid() would redirect a cookie sign-in to the access-denied page.
    private StatusCodeResult Refused() => StatusCode(StatusCodes.Status403Forbidden);

    private ObjectResult Changed() => Conflict(new { error = ServerText.Say("تغيّر الملف الشخصي. أعد تحميل الصفحة.", "The profile changed. Reload the page.") });

    private BadRequestObjectResult Invalid() => BadRequest(new { error = ServerText.Say(
        "اختر صورة PNG أو JPEG أو WebP لا يزيد حجمها عن 2 ميغابايت.", "Choose a PNG, JPEG or WebP image of at most 2 MB.") });

    public sealed class TitleInput
    {
        [StringLength(TitleMaxLength)] public string? Title { get; set; }
        public string? Version { get; set; }
    }
}
