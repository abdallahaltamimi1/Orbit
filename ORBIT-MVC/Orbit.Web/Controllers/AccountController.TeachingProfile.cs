using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

public sealed partial class AccountController
{
    [Authorize(Roles = "Teacher"), HttpGet("/account/teaching-profile")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> TeachingProfile(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return Challenge();
        var row = await db.Set<TeacherRecord>().AsNoTracking().SingleOrDefaultAsync(teacher => teacher.UserId == id, ct);
        if (row is null) return NotFound();
        ViewBag.Subjects = await db.Set<SubjectCatalogEntry>().AsNoTracking().Where(item => item.IsActive)
            .OrderBy(item => item.NameEn).ToListAsync(ct);
        return View(new TeachingProfileInput
        {
            Bio = row.Bio, Qualification = row.Qualification, ExperienceYears = row.ExperienceYears,
            Education = row.Education, Positions = row.Positions, Certifications = row.Certifications,
            Skills = row.Skills, PrimarySubjectId = row.PrimarySubjectId,
            Available = row.Available, ShareWithSchools = row.ShareWithSchools, ShareCV = row.ShareCV,
            NotifyInterest = row.NotifyInterest, Version = Convert.ToHexString(row.Version),
            HasCv = await db.Set<TeacherCv>().AnyAsync(item => item.TeacherId == row.Id, ct)
        });
    }

    [Authorize(Roles = "Teacher"), HttpPost("/account/teaching-profile")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> TeachingProfile(TeachingProfileInput input, IFormFile? cv, bool removeCv,
        [FromServices] IStringLocalizer<TeacherPagesResource> text, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return Challenge();
        if (!ModelState.IsValid)
        {
            ViewBag.Subjects = await db.Set<SubjectCatalogEntry>().AsNoTracking().Where(item => item.IsActive)
                .OrderBy(item => item.NameEn).ToListAsync(ct);
            return View(input);
        }
        if (input.Version is not { Length: 16 } || !input.Version.All(Uri.IsHexDigit)) return BadRequest();
        if (cv is not null && (cv.Length is < 1 or > 5_242_880 ||
            !cv.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
            cv.ContentType != "application/pdf")) return this.FieldError(nameof(cv), text["Profile.CvInvalid"]);
        byte[]? document = null;
        if (cv is not null)
        {
            await using var stream = new MemoryStream();
            await cv.CopyToAsync(stream, ct);
            document = stream.ToArray();
            if (document.Length < 5 || !document.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
                return this.FieldError(nameof(cv), text["Profile.CvInvalid"]);
        }
        if (input.PrimarySubjectId is Guid subject &&
            !await db.Set<SubjectCatalogEntry>().AnyAsync(item => item.Id == subject && item.IsActive, ct))
            return this.FieldError(nameof(input.PrimarySubjectId), text["Profile.SubjectInvalid"]);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var account = await users.GetUserAsync(User);
        if (account is not { AccountStatus: "Active", MustChangePassword: false }) return Forbid();
        var row = await db.Set<TeacherRecord>().SingleOrDefaultAsync(item => item.UserId == id, ct);
        if (row is null) return NotFound();
        if (Convert.ToHexString(row.Version) != input.Version) return Conflict(text["Profile.Changed"].Value);
        row.Bio = Clean(input.Bio); row.Qualification = Clean(input.Qualification);
        row.Education = Clean(input.Education); row.Positions = Clean(input.Positions);
        row.Certifications = Clean(input.Certifications); row.Skills = Clean(input.Skills);
        row.ExperienceYears = input.ExperienceYears; row.PrimarySubjectId = input.PrimarySubjectId;
        row.Available = input.Available; row.ShareWithSchools = input.ShareWithSchools;
        row.ShareCV = input.ShareCV; row.NotifyInterest = input.NotifyInterest;
        row.UpdatedAt = DateTime.UtcNow;
        var existing = await db.Set<TeacherCv>().SingleOrDefaultAsync(item => item.TeacherId == row.Id, ct);
        if (document is not null)
        {
            var delta = document.Length - (existing?.Size ?? 0);
            if (!await entitlements.CanUploadFile("Teacher", id, delta, DateTimeOffset.UtcNow, ct))
                return BadRequest(text["Profile.StorageExceeded"].Value);
            if (existing is not null)
            {
                existing.Content = document; existing.Size = document.Length; existing.UploadedAt = DateTime.UtcNow;
            }
            else db.Add(new TeacherCv { TeacherId = row.Id, Content = document,
                Size = document.Length, UploadedAt = DateTime.UtcNow });
        }
        else if (removeCv && existing is not null) db.Remove(existing);
        // Contact details belong to the account. They are sent only when the teacher took them over from the CV, and an empty field changes nothing.
        if (Clean(input.Contact) is not null || Clean(input.Location) is not null)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.UserProfiles SET Contact = COALESCE({Clean(input.Contact)}, Contact), Location = COALESCE({Clean(input.Location)}, Location),
                    UpdatedAt = SYSUTCDATETIME() WHERE UserId = {id}
                """, ct);
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(text["Profile.Changed"].Value); }
        // The teacher stays in the editor. Only the way back to a vacancy goes through the account page, which reads it from the address.
        return Request.Query.ContainsKey("opportunity") ? RedirectToAction(nameof(Profile)) : LocalRedirect("/account/teaching-profile");
    }

    public sealed class TeachingProfileInput
    {
        [StringLength(3000)] public string? Bio { get; set; }
        [StringLength(800)] public string? Qualification { get; set; }
        [StringLength(1000)] public string? Education { get; set; }
        [StringLength(1000)] public string? Positions { get; set; }
        [StringLength(2000)] public string? Certifications { get; set; }
        [StringLength(1000)] public string? Skills { get; set; }
        public Guid? PrimarySubjectId { get; set; }
        [Range(0, 60)] public byte? ExperienceYears { get; set; }
        public bool Available { get; set; }
        public bool ShareWithSchools { get; set; }
        public bool ShareCV { get; set; }
        public bool NotifyInterest { get; set; }
        public bool HasCv { get; set; }
        [StringLength(200)] public string? Contact { get; set; }
        [StringLength(200)] public string? Location { get; set; }
        [Required] public string? Version { get; set; }
    }
}

