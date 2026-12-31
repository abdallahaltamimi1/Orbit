using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Ai.Classroom;
using Orbit.Web.Data;
using Orbit.Web.Documents;
using Orbit.Web.Infrastructure;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

/// <summary>
/// Reads a CV for the editor of the teacher portfolio and answers with suggestions. Nothing is written here: the page shows the suggestions, the teacher
/// chooses, and the portfolio form saves them. The file comes from the request, or is the teacher's own saved CV, never somebody else's.
/// </summary>
[Authorize(Roles = "Teacher"), AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("account/teaching-profile/cv")]
public sealed class TeacherCvController(OrbitIdentityContext db, IStringLocalizer<TeacherPagesResource> text) : Controller
{
    [HttpPost("")]
    [EnableRateLimiting(WorkRateLimits.CvReading)]
    [RequestSizeLimit(CvFile.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> Read(IFormFile? file, CancellationToken ct)
    {
        if (await TeacherAsync(ct) is not { } teacher) return NotFound();
        byte[]? content;
        if (file is null) content = await db.Set<TeacherCv>().AsNoTracking().Where(cv => cv.TeacherId == teacher.Id).Select(cv => cv.Content).SingleOrDefaultAsync(ct);
        else
        {
            if (file.Length is < 1 or > CvFile.MaxBytes) return Refuse("Cv.NotSupported");
            await using var stream = new MemoryStream();
            await file.CopyToAsync(stream, ct);
            content = stream.ToArray();
        }
        if (content is null) return Refuse("Cv.Choose");
        var (cvText, problem) = CvFile.Read(content);
        if (problem != CvFileProblem.None) return Refuse("Cv." + problem);

        var found = CvParser.Parse(cvText, await SubjectsAsync(ct));
        var current = await db.Database.SqlQuery<ContactRow>($"SELECT Contact, Location FROM dbo.UserProfiles WHERE UserId = {teacher.UserId}").SingleOrDefaultAsync(ct);
        // The text for the AI reading goes to the page only when the rules left something open. The page shows it before anything is sent.
        return Json(new { found, current, shared = found.Complete ? null : CvParser.Shared(cvText, teacher.Name) });
    }

    /// <summary>The second reading, only after the teacher agreed to send exactly this text.</summary>
    [HttpPost("ai")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> ReadWithAi(string? shared, bool agreed, [FromServices] CvAssistant assistant, CancellationToken ct)
    {
        if (await TeacherAsync(ct) is null) return NotFound();
        if (!agreed) return Refuse("Cv.AiConsentMissing");
        var (status, found) = await assistant.ReadAsync(User, shared, await SubjectsAsync(ct), ct);
        return found is not null ? Json(new { found }) : Refuse(status switch
        {
            "QuotaClosed" => "Ai.Quota", "PersonalDetails" => "Cv.AiPersonal", "ProviderBusy" => "Cv.AiBusy", CvAssistant.Empty => "Cv.AiEmpty",
            CvAssistant.NotAvailable or "ExternalNotAllowed" => "Cv.AiUnavailable", _ => "Cv.AiFailed"
        });
    }

    private UnprocessableEntityObjectResult Refuse(string key) => UnprocessableEntity(new { message = text[key].Value });

    private async Task<(Guid Id, Guid UserId, string? Name)?> TeacherAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        var row = await (from teacher in db.Set<TeacherRecord>() join user in db.Users on teacher.UserId equals user.Id
            where user.Id == id && user.AccountStatus == "Active" && !user.MustChangePassword select new { teacher.Id, user.DisplayName }).AsNoTracking().SingleOrDefaultAsync(ct);
        return row is null ? null : (row.Id, id, row.DisplayName);
    }

    private async Task<List<CvSubject>> SubjectsAsync(CancellationToken ct) => await db.Set<SubjectCatalogEntry>().AsNoTracking().Where(row => row.IsActive)
        .Select(row => new CvSubject(row.Id, row.NameEn, row.NameAr)).ToListAsync(ct);

    public sealed record ContactRow(string? Contact, string? Location);
}
