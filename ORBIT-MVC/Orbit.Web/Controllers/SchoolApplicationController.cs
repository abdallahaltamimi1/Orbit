using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

/// <summary>The applicant's own school application: its status, the admin's message, and resubmission when information was requested.</summary>
[Authorize(Roles = "School")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("school-application")]
public sealed class SchoolApplicationController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    SchoolApplicationService applications, AccountMail accountMail, IStringLocalizer<RegistrationResource> text) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var own = await OwnAsync(ct);
        if (own is null) return NotFound();
        return View(await PageAsync(own, new SchoolApplicationInput
        {
            Name = own.School.Name, SchoolType = own.School.Type, Address = own.School.Address, Phone = own.School.Phone,
            Governorate = own.Application?.Governorate, EducationDirectorate = own.Application?.EducationDirectorate,
            OfficialEmail = own.Application?.OfficialEmail ?? own.AccountEmail, ApplicantName = own.Application?.ApplicantName,
            ApplicantJobTitle = own.Application?.ApplicantJobTitle, LicenseNumber = own.Application?.LicenseNumber,
            NationalNumber = own.Application?.NationalNumber
        }, ct));
    }

    [HttpPost("")]
    [RequestSizeLimit(24 * 1024 * 1024)]   // two documents of up to 5 MB each; the extra room lets a larger file get a message
    public async Task<IActionResult> Resubmit(SchoolApplicationInput input, CancellationToken ct)
    {
        if (await LatestReviewIdAsync(ct) is not { } reviewId) return NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await applications.LockReviewAsync(reviewId, ct);
        var own = await OwnAsync(ct);
        if (own is null) return NotFound();
        if (!own.CanEdit) return Conflict(text["SchoolApplication.NotEditable"].Value);

        // MVC already localizes binding and annotation errors. Preserve each field message.
        SchoolApplicationRules.Normalize(input);
        SchoolApplicationRules.AddErrors(ModelState, input, text, nameof(input.OfficialEmail));

        var documents = await applications.DocumentsAsync(own.School.Id, ct);
        var evidence = await ReadAsync(input.Evidence, nameof(input.Evidence), ct);
        var letter = await ReadAsync(input.AuthorizationLetter, nameof(input.AuthorizationLetter), ct);
        // A school that changes between government and private or foreign needs the other kind of evidence.
        var sameEvidence = own.Application is not null && documents.Any(x => x.Kind == SchoolApplicationDocument.Evidence) &&
            SchoolApplicationRules.NeedsLicense(own.School.Type) == SchoolApplicationRules.NeedsLicense(input.SchoolType);
        if (input.Evidence is null && !sameEvidence)
            ModelState.AddModelError(nameof(input.Evidence), text["SchoolApplication.EvidenceRequired"]);
        if (ModelState.IsValid && await applications.IsDuplicateAsync(input, own.School.Id, ct))
            ModelState.AddModelError("", text["SchoolApplication.Duplicate"]);
        if (!ModelState.IsValid) return View("Index", await PageAsync(own, input, ct));

        try
        {
            if (own.Request is not null) own.Request.AnsweredAt = DateTime.UtcNow;
            await applications.SaveAsync(own.School, input, evidence, letter, ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (SchoolApplicationService.IsDuplicateError(error))
        {
            ModelState.AddModelError("", text["SchoolApplication.Duplicate"]);
            return View("Index", new ApplicationPage(own.School.Name, "InformationRequested", own.Request?.Message, true, input, documents));
        }
        await accountMail.ApplicationSubmitted(own.Review.RequestedById);
        TempData["SchoolApplicationSent"] = true;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("documents/{documentId:guid}")]
    public async Task<IActionResult> Document(Guid documentId, CancellationToken ct)
    {
        var own = await OwnAsync(ct);
        return own is null ? NotFound() : await SchoolDocumentResult.OpenAsync(this, db, own.School.Id, documentId, ct);
    }

    private async Task<SubmissionAttachment?> ReadAsync(IFormFile? file, string field, CancellationToken ct)
    {
        if (file is null) return null;
        var (document, error) = await SchoolApplicationService.ReadDocumentAsync(file, ct);
        if (error is not null) ModelState.AddModelError(field, text[error]);
        return document;
    }

    /// <summary>The latest application this account submitted. The review, not the membership, proves ownership: a rejection removes the membership.</summary>
    private async Task<Own?> OwnAsync(CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is not { AccountStatus: "Active", MustChangePassword: false } || await LatestReviewIdAsync(ct) is not { } reviewId) return null;
        var review = await db.Set<SchoolRegistrationReview>().SingleAsync(x => x.Id == reviewId, ct);
        return new Own(review, await db.Set<School>().SingleAsync(x => x.Id == review.SchoolId, ct),
            await db.Set<SchoolApplication>().SingleOrDefaultAsync(x => x.SchoolId == review.SchoolId, ct),
            await db.Set<SchoolInformationRequest>().SingleOrDefaultAsync(x => x.ReviewId == review.Id && x.AnsweredAt == null, ct), user.Email);
    }

    private async Task<Guid?> LatestReviewIdAsync(CancellationToken ct) => Guid.TryParse(users.GetUserId(User), out var id)
        ? await db.Set<SchoolRegistrationReview>().Where(x => x.RequestedById == id)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
        : null;

    private async Task<ApplicationPage> PageAsync(Own own, SchoolApplicationInput input, CancellationToken ct) =>
        new(own.School.Name, own.CanEdit ? "InformationRequested" : own.Review.Status,
            own.Review.Status == "Pending" ? own.Request?.Message : own.Review.Reason,
            own.CanEdit, input, await applications.DocumentsAsync(own.School.Id, ct));

    private sealed record Own(SchoolRegistrationReview Review, School School, SchoolApplication? Application, SchoolInformationRequest? Request, string? AccountEmail)
    {
        /// <summary>Editable when information was requested, or when the request is older than this workflow and has no details yet.</summary>
        public bool CanEdit => Review.Status == "Pending" && (Request is not null || Application is null);
    }

    public sealed record ApplicationPage(string SchoolName, string Status, string? Message, bool CanEdit, SchoolApplicationInput Input,
        IReadOnlyList<SchoolApplicationService.DocumentRow> Documents);
}

/// <summary>Sends one private document for inline viewing. The caller has already checked who may see this school's documents.</summary>
internal static class SchoolDocumentResult
{
    public static async Task<IActionResult> OpenAsync(Controller controller, OrbitIdentityContext db, Guid schoolId, Guid documentId, CancellationToken ct)
    {
        var file = await db.Set<SchoolApplicationDocument>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == documentId && x.SchoolId == schoolId, ct);
        if (file is null) return controller.NotFound();
        var headers = controller.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.ContentSecurityPolicy = "frame-ancestors 'self'";
        headers["Referrer-Policy"] = "no-referrer";
        var disposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
        disposition.SetHttpFileName(file.DisplayName);
        headers.ContentDisposition = disposition.ToString();
        return controller.File(file.Content, file.ContentType);
    }
}
