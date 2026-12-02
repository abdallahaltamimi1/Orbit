using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

public sealed partial class AccountController
{
    [Authorize(Roles = "Teacher"), HttpGet("/account/teaching-profile")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> TeachingProfile(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return Challenge();
        var row = await db.Set<TeacherRecord>().AsNoTracking().SingleOrDefaultAsync(teacher => teacher.UserId == id, ct);
        return row is null ? NotFound() : View(new TeachingProfileInput
        {
            Bio = row.Bio, Qualification = row.Qualification, ExperienceYears = row.ExperienceYears,
            Available = row.Available, NotifyInterest = row.NotifyInterest, Version = Convert.ToHexString(row.Version)
        });
    }

    [Authorize(Roles = "Teacher"), HttpPost("/account/teaching-profile")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> TeachingProfile(TeachingProfileInput input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return Challenge();
        if (!ModelState.IsValid) return View(input);
        if (input.Version is not { Length: 16 } || !input.Version.All(Uri.IsHexDigit)) return BadRequest();
        var version = Convert.FromHexString(input.Version);
        var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.Teachers SET Bio={Clean(input.Bio)}, Qualification={Clean(input.Qualification)},
                ExperienceYears={input.ExperienceYears}, Available={input.Available}, NotifyInterest={input.NotifyInterest},
                UpdatedAt=SYSUTCDATETIME()
            WHERE UserId={id} AND Version={version}
                AND EXISTS (SELECT 1 FROM dbo.AspNetUsers u JOIN dbo.AspNetUserRoles ur ON ur.UserId=u.Id
                    JOIN dbo.AspNetRoles r ON r.Id=ur.RoleId AND r.NormalizedName='TEACHER'
                    WHERE u.Id={id} AND u.AccountStatus='Active' AND u.MustChangePassword=0)
            """, ct);
        return updated == 1 ? RedirectToAction(nameof(Profile)) : Conflict("تغيّر الملف المهني. أعد تحميل الصفحة.");
    }

    public sealed class TeachingProfileInput
    {
        [StringLength(3000)] public string? Bio { get; set; }
        [StringLength(800)] public string? Qualification { get; set; }
        [Range(0, 60)] public byte? ExperienceYears { get; set; }
        public bool Available { get; set; }
        public bool NotifyInterest { get; set; }
        [Required] public string? Version { get; set; }
    }
}

