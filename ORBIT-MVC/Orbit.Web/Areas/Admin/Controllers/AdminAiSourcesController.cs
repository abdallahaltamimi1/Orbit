using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Areas.Admin.Models;
using Orbit.Web.Resources;
using Orbit.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Areas.Admin.Controllers;

/// <summary>Global knowledge sources: upload, ingestion status, details, versions and authorization.</summary>
[Route("admin/ai/sources")]
public sealed class AdminAiSourcesController(AiAdminAccess access, IStringLocalizer<AiAdminResource> text, AiSourceAdminService sources,
    AiCurriculumService curriculum, IOptions<AiIngestionOptions> ingestion, OrbitIdentityContext db,
    AiUploadStorage storage, AiCurriculumExtractionService extraction) : AdminAiControllerBase(access, text)
{
    // Hard ceiling for the web server (the largest value the settings allow plus room for the form fields).
    // The real, configurable limit (default 25 MB) is checked by the service.
    private const long RequestCeilingBytes = 110L * 1024 * 1024;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        return View(new AiSourcesPage(await sources.ListAsync(ct), await sources.RecentJobsAsync(15, ct),
            await ChoicesAsync(ct), await curriculum.ListAsync(ct), ingestion.Value.MaxFileBytes));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Details(string id, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        var details = await sources.GetAsync(id, ct);
        if (details is null) return NotFound();
        // The "Curriculum structure" card is offered only for national textbooks that sit in the curriculum tree.
        var canExtract = details.Source.Scope is "Curriculum" or "TeacherOnly" && !details.Source.IsRetired && details.Source.CurriculumNodeId is not null;
        return View(new AiSourceDetailsPage(details, await ChoicesAsync(ct), ingestion.Value.MaxFileBytes,
            await extraction.ForSourceAsync(id, ct), canExtract));
    }

    /// <summary>Originals are private; every request rechecks the admin role and source visibility.</summary>
    [HttpGet("{id}/versions/{number:int}/original")]
    public async Task<IActionResult> Original(string id, int number, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        if (await sources.GetAsync(id, ct) is null) return NotFound();
        var original = await db.Set<AiOriginalDocument>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.SourceId == id && x.VersionNumber == number, ct);
        if (original is null) return NotFound();
        try
        {
            Response.Headers.CacheControl = "no-store";
            return File(storage.OpenOriginal(original.Id),
                original.FileExtension == ".pdf" ? "application/pdf" : "text/plain",
                $"orbit-source-{number}{original.FileExtension}");
        }
        catch (FileNotFoundException) { return NotFound(); }
    }

    /// <summary>Creates a source and queues its first file. Only the TeacherOnly / Curriculum scopes exist on this page.</summary>
    [HttpPost("")]
    [RequestSizeLimit(RequestCeilingBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestCeilingBytes)]
    public async Task<IActionResult> Create(string title, string scope, Guid curriculumNodeId, string language, string? publisher, string? edition,
        string? semester, string? bookType,
        IFormFile? file, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        if (file is null) return Failure(AiAdminResult.Fail("Error.Upload.Size"));
        await using var content = file.OpenReadStream();
        var result = await sources.CreateAsync(adminId, new SourceInput(title ?? "", scope ?? "", curriculumNodeId, language ?? "", publisher, edition,
            Semester: semester, BookType: bookType),
            new UploadedFile(file.FileName, file.Length, content), ct);
        return result.Ok ? Succeeded($"/admin/ai/sources/{Uri.EscapeDataString(result.Value!)}") : Failure(result);
    }

    /// <summary>The textbook wizard reuses selected nodes and creates missing ones only after the review confirmation.</summary>
    [HttpPost("textbooks")]
    [RequestSizeLimit(RequestCeilingBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestCeilingBytes)]
    public async Task<IActionResult> CreateTextbook([FromForm] TextbookCreateInput input, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid) return Failure(AiAdminResult.Fail("Error.Curriculum.Parent"));
        if (!input.Confirmed) return Failure(AiAdminResult.Fail("Error.Textbook.Confirm"));
        if (input.File is null || input.File.Length == 0 || input.File.Length > ingestion.Value.MaxFileBytes)
            return Failure(AiAdminResult.Fail("Error.Upload.Size"));
        if (Path.GetExtension(input.File.FileName).ToLowerInvariant() is not (".pdf" or ".txt"))
            return Failure(AiAdminResult.Fail("Error.Upload.Type"));
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 300)
            return Failure(AiAdminResult.Fail("Error.Source.Title"));
        if (input.Publisher?.Length > 200) return Failure(AiAdminResult.Fail("Error.Source.Text"));
        if (input.Scope is not ("Curriculum" or "TeacherOnly") || input.Language is not ("ar" or "en") ||
            input.Semester is not (null or "" or "First" or "Second" or "FullYear") ||
            input.BookType is not (null or "" or "StudentBook" or "Workbook" or "TeacherGuide"))
            return Failure(AiAdminResult.Fail("Error.Source.Text"));
        await using var content = input.File.OpenReadStream();
        var upload = new UploadedFile(input.File.FileName, input.File.Length, content);
        var checkedUpload = await sources.CheckUploadAsync(adminId, upload, ct);
        if (!checkedUpload.Ok) return Failure(checkedUpload);
        var path = await curriculum.EnsureTextbookSubjectAsync(adminId, input.Path, ct);
        if (!path.Ok) return Failure(path);
        var editionName = input.EditionId is { } editionId && editionId != Guid.Empty
            ? (await curriculum.ListAsync(ct)).FirstOrDefault(row => row.Node.Id == editionId)?.Node.NameEn
            : input.EditionNameEn;
        if (editionName?.Length > 100) editionName = null; // the curriculum node still carries the complete edition identity
        var source = new SourceInput(input.Title, input.Scope ?? "Curriculum", Guid.Parse(path.Value!), input.Language ?? "ar",
            input.Publisher, editionName, Semester: input.Semester, BookType: input.BookType);
        var result = await sources.CreateAsync(adminId, source, upload, ct);
        return result.Ok ? Succeeded($"/admin/ai/sources/{Uri.EscapeDataString(result.Value!)}") : Failure(result);
    }

    [HttpPost("{id}/versions")]
    [RequestSizeLimit(RequestCeilingBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestCeilingBytes)]
    public async Task<IActionResult> AddVersion(string id, IFormFile? file, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        if (file is null) return Failure(AiAdminResult.Fail("Error.Upload.Size"));
        await using var content = file.OpenReadStream();
        return Respond(await sources.AddVersionAsync(adminId, id, new UploadedFile(file.FileName, file.Length, content), ct), DetailsPath(id));
    }

    [HttpPost("{id}/edit")]
    public async Task<IActionResult> Edit(string id, string title, string scope, Guid curriculumNodeId, string language, string? publisher, string? edition,
        string? semester, string? bookType, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        return Respond(await sources.UpdateAsync(adminId, id, new SourceInput(title ?? "", scope ?? "", curriculumNodeId, language ?? "", publisher, edition,
            Semester: semester ?? "", BookType: bookType ?? ""), ct), DetailsPath(id));
    }

    /// <summary>The one approval of a source. For a curriculum textbook the form must state the licence basis, so a missing one is an error here.</summary>
    [HttpPost("{id}/versions/{number:int}/approve")]
    public async Task<IActionResult> Approve(string id, int number, string? licenseNote, string? basis, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        return Respond(await sources.ApproveVersionAsync(adminId, id, number, licenseNote, ct, basis ?? ""), DetailsPath(id));
    }

    [HttpPost("{id}/versions/{number:int}/reject")]
    public async Task<IActionResult> Reject(string id, int number, string? reason, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        return Respond(await sources.RejectVersionAsync(adminId, id, number, reason, ct), DetailsPath(id));
    }

    [HttpPost("{id}/revoke")]
    public async Task<IActionResult> Revoke(string id, string? reason, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        return Respond(await sources.RevokeAuthorizationAsync(adminId, id, reason, ct), DetailsPath(id));
    }

    [HttpPost("{id}/restore")]
    public async Task<IActionResult> Restore(string id, string? licenseNote, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        return Respond(await sources.RestoreAuthorizationAsync(adminId, id, licenseNote, ct), DetailsPath(id));
    }

    [HttpPost("{id}/retire")]
    public async Task<IActionResult> Retire(string id, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        return Respond(await sources.RetireAsync(adminId, id, ct), "/admin/ai/sources");
    }

    // Source ids are 32 hex characters we generated, but escape anyway: the id comes from the URL.
    private static string DetailsPath(string id) => $"/admin/ai/sources/{Uri.EscapeDataString(id)}";

    /// <summary>The curriculum nodes a source may be attached to (active Subject, Unit and Lesson nodes) as drop-down choices.</summary>
    private async Task<IReadOnlyList<CurriculumChoice>> ChoicesAsync(CancellationToken ct) =>
        (await curriculum.ListAsync(ct)).Where(row => row.Node.IsActive && row.Node.Kind is "Subject" or "Unit" or "Lesson")
            .Select(row => new CurriculumChoice(row.Node.Id, row.PathEn)).ToList();
}
