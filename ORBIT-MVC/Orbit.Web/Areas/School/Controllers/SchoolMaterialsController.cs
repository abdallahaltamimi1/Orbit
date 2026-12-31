using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Areas.School.Models;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Areas.School.Controllers;

/// <summary>
/// A school's own learning materials, each for one subject, grade and academic year, and the school's decision about how AI may use them. The same guard as the
/// Knowledge Base (<see cref="SchoolAiKnowledgeController"/>) and the same service for uploads, versions and approval, but separate pages: a Knowledge Base
/// document is not opened here and a material is not opened there.
/// </summary>
[Area("School")]
[Authorize(Roles = "School")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("schools/{schoolId:guid}/ai/materials")]
public sealed class SchoolMaterialsController(SchoolAiAccess access, AiFeatureService features, AiSourceAdminService sources,
    IStringLocalizer<AiAdminResource> errors) : Controller
{
    // Hard ceiling for the web server; the configurable limit is checked by the service.
    private const long RequestCeilingBytes = 110L * 1024 * 1024;

    // ---- pages ----------------------------------------------------------------------------------------------------

    [HttpGet("")]
    public async Task<IActionResult> Index([FromRoute] Guid schoolId, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, null, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        return LocalRedirect($"/schools/{schoolId}/ai/knowledge?kind=EducationalMaterial");
    }

    /// <summary>The processing table on its own; the page asks for it while a file is still being processed.</summary>
    [HttpGet("jobs")]
    public async Task<IActionResult> Jobs([FromRoute] Guid schoolId, string? sourceId, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, sourceId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        ViewData["RetryBase"] = $"{RootPath(schoolId)}/jobs";
        var jobs = sourceId is null ? await sources.RecentJobsAsync(actor, 15, ct, learningMaterial: true) : (await sources.GetAsync(actor, sourceId, ct))?.Jobs;
        return jobs is null ? NotFound() : PartialView("~/Areas/Admin/Views/Shared/_Jobs.cshtml", jobs);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Details([FromRoute] Guid schoolId, string id, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, id, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        return LocalRedirect($"/schools/{schoolId}/ai/knowledge/{Uri.EscapeDataString(id)}");
    }

    [HttpGet("{id}/versions/{number:int}/original")]
    public async Task<IActionResult> Original([FromRoute] Guid schoolId, string id, int number, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, id, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        return await sources.OpenOriginalAsync(actor, id, number, ct) is { } download ? File(download.Content, download.ContentType, download.FileName) : NotFound();
    }

    // ---- changes (all POST) ---------------------------------------------------------------------------------------

    /// <summary>Which sources AI uses for the school, and whether an external provider may process its materials.</summary>
    [HttpPost("settings")]
    public async Task<IActionResult> Settings([FromRoute] Guid schoolId, string? sourceMode, bool hostedAllowed, string? version, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, null, ct);
        return entry.Actor is { } actor ? Respond(await sources.SaveMaterialSettingsAsync(actor, sourceMode, hostedAllowed, version, ct), RootPath(schoolId)) : entry.Denied!;
    }

    [HttpPost("")]
    [RequestSizeLimit(RequestCeilingBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestCeilingBytes)]
    public async Task<IActionResult> Create([FromRoute] Guid schoolId, MaterialForm form, IFormFile? file, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, null, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        if (form.Read() is not { } input) return Failure(AiAdminResult.Fail("Error.Source.Audience"));
        if (file is null) return Failure(AiAdminResult.Fail("Error.Upload.Size"));
        await using var content = file.OpenReadStream();
        var result = await sources.CreateMaterialAsync(actor, input, new UploadedFile(file.FileName, file.Length, content), ct);
        return Respond(result, DetailsPath(schoolId, result.Value ?? ""));
    }

    [HttpPost("{id}/edit")]
    public async Task<IActionResult> Edit([FromRoute] Guid schoolId, string id, MaterialForm form, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, id, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        return form.Read() is { } input ? Respond(await sources.UpdateMaterialAsync(actor, id, input, ct), DetailsPath(schoolId, id))
            : Failure(AiAdminResult.Fail("Error.Source.Audience"));
    }

    [HttpPost("{id}/versions")]
    [RequestSizeLimit(RequestCeilingBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestCeilingBytes)]
    public async Task<IActionResult> AddVersion([FromRoute] Guid schoolId, string id, IFormFile? file, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, id, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        if (file is null) return Failure(AiAdminResult.Fail("Error.Upload.Size"));
        await using var content = file.OpenReadStream();
        return Respond(await sources.AddVersionAsync(actor, id, new UploadedFile(file.FileName, file.Length, content), ct), DetailsPath(schoolId, id));
    }

    [HttpPost("{id}/audience")]
    public Task<IActionResult> ChangeAudience([FromRoute] Guid schoolId, string id, string[]? audience, CancellationToken ct) =>
        ChangeAsync(schoolId, id, actor => SourceAudienceDefaults.TryParse(audience, out var chosen) ? sources.ChangeAudienceAsync(actor, id, chosen, ct)
            : Task.FromResult(AiAdminResult.Fail("Error.Source.Audience")), ct);

    [HttpPost("{id}/versions/{number:int}/approve")]
    public Task<IActionResult> Approve([FromRoute] Guid schoolId, string id, int number, string? licenseNote, CancellationToken ct) =>
        ChangeAsync(schoolId, id, actor => sources.ApproveVersionAsync(actor, id, number, licenseNote, ct), ct);

    [HttpPost("{id}/versions/{number:int}/reject")]
    public Task<IActionResult> Reject([FromRoute] Guid schoolId, string id, int number, string? reason, CancellationToken ct) =>
        ChangeAsync(schoolId, id, actor => sources.RejectVersionAsync(actor, id, number, reason, ct), ct);

    [HttpPost("{id}/revoke")]
    public Task<IActionResult> Revoke([FromRoute] Guid schoolId, string id, string? reason, CancellationToken ct) =>
        ChangeAsync(schoolId, id, actor => sources.RevokeAuthorizationAsync(actor, id, reason, ct), ct);

    [HttpPost("{id}/restore")]
    public Task<IActionResult> Restore([FromRoute] Guid schoolId, string id, string? licenseNote, CancellationToken ct) =>
        ChangeAsync(schoolId, id, actor => sources.RestoreAuthorizationAsync(actor, id, licenseNote, ct), ct);

    [HttpPost("{id}/retire")]
    public async Task<IActionResult> Retire([FromRoute] Guid schoolId, string id, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, id, ct);
        return entry.Actor is { } actor ? Respond(await sources.RetireAsync(actor, id, ct), RootPath(schoolId)) : entry.Denied!;
    }

    [HttpPost("jobs/{jobId:guid}/retry")]
    public async Task<IActionResult> RetryJob([FromRoute] Guid schoolId, Guid jobId, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, null, ct);
        return entry.Actor is { } actor ? Respond(await sources.RetryJobAsync(actor, jobId, ct), RootPath(schoolId)) : entry.Denied!;
    }

    // ---- shared guard and small helpers ---------------------------------------------------------------------------

    private sealed record Entry(AiPrincipal? Actor, IActionResult? Denied);

    /// <summary>
    /// Feature on (else 404), the signed-in person manages exactly the school in the address (else 403), and the named source is a learning material of that
    /// school (else 404).
    /// </summary>
    private async Task<Entry> EnterAsync(Guid schoolId, string? id, CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.SchoolWorkspace, ct)) return new Entry(null, NotFound());
        if (await access.GetManagerAsync(User, schoolId, ct) is not { } actor) return new Entry(null, Forbid());
        return id is null || await sources.IsMaterialAsync(actor, id, ct) ? new Entry(actor, null) : new Entry(null, NotFound());
    }

    private async Task<IActionResult> ChangeAsync(Guid schoolId, string id, Func<AiPrincipal, Task<AiAdminResult>> change, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, id, ct);
        return entry.Actor is { } actor ? Respond(await change(actor), DetailsPath(schoolId, id)) : entry.Denied!;
    }

    private IActionResult Failure(AiAdminResult result) => BadRequest(errors[result.ErrorKey ?? "Error.Generic"].Value);
    private IActionResult Respond(AiAdminResult result, string successPath) => result.Ok ? LocalRedirect(successPath) : Failure(result);
    private static string RootPath(Guid schoolId) => $"/schools/{schoolId}/ai/materials";
    private static string DetailsPath(Guid schoolId, string id) => $"{RootPath(schoolId)}/{Uri.EscapeDataString(id)}";
}

/// <summary>The posted fields of a material. The school is not among them.</summary>
public sealed class MaterialForm
{
    public string? Title { get; set; }
    public string? Language { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid GradeId { get; set; }
    public Guid[]? SectionIds { get; set; }
    public string[]? Audience { get; set; }

    /// <summary>Null when no valid audience was chosen; the service checks everything else.</summary>
    public MaterialInput? Read() => SourceAudienceDefaults.TryParse(Audience, out var audience)
        ? new(Title ?? "", Language ?? "", AcademicYearId, SubjectId, GradeId, SectionIds ?? [], audience) : null;
}
