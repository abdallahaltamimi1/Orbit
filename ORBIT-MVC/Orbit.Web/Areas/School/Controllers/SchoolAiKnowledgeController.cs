using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Areas.School.Models;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Areas.School.Controllers;

/// <summary>
/// The School AI Workspace (Phase 5.2.4): a school admin manages their OWN school's private knowledge sources. The
/// controller stays thin - it only decides "may this person be here?" and translates results. The real work (upload rules,
/// ingestion, approval, versions, tenant isolation) is done by <see cref="AiSourceAdminService"/>, the same service the
/// platform admin pages use.
///
/// Every action goes through <see cref="EnterAsync"/> first:
///  1. the school AI feature must be switched on (master switch + "SchoolWorkspace" switch), otherwise the page does not
///     exist (404) for everybody, exactly like any other AI surface;
///  2. <see cref="SchoolAiAccess"/> must confirm from the database that the signed-in person is an active manager of the
///     school in the URL - and of no other school. Otherwise 403. The school id in the URL is only ever a request.
/// The school that owns a new source always comes from that server-side check, never from the form.
/// </summary>
[Area("School")]
[Authorize(Roles = "School")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("schools/{schoolId:guid}/ai/knowledge")]
public sealed class SchoolAiKnowledgeController(SchoolAiAccess access, AiFeatureService features, AiSourceAdminService sources,
    AiCurriculumService curriculum, IOptions<AiIngestionOptions> ingestion, IStringLocalizer<AiAdminResource> errors) : Controller
{
    // Hard ceiling for the web server (the real, configurable limit - default 25 MB - is checked by the service).
    private const long RequestCeilingBytes = 110L * 1024 * 1024;
    private const string SchoolScope = "School";

    // ---- pages ----------------------------------------------------------------------------------------------------

    [HttpGet("")]
    public async Task<IActionResult> Index([FromRoute] Guid schoolId, string? kind, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;

        var all = await sources.ListAsync(actor, ct);
        // The filter is only a convenience; an unknown value simply shows everything.
        var filter = Enum.GetNames<SchoolSourceKind>().Contains(kind) ? kind : null;
        var shown = filter is null ? all : all.Where(row => row.Source.SchoolKind == filter).ToList();
        var materials = filter == nameof(SchoolSourceKind.EducationalMaterial)
            ? new SchoolMaterialsPage(schoolId, await sources.ListAsync(actor, ct, learningMaterial: true),
                await sources.MaterialPlacesAsync(actor, ct), await sources.RecentJobsAsync(actor, 15, ct, learningMaterial: true),
                await sources.MaterialChoicesAsync(actor, ct), await sources.MaterialSettingsAsync(actor, ct),
                ingestion.Value.MaxFileBytes)
            : null;
        return View(new SchoolKnowledgePage(schoolId, shown, all, filter, await sources.RecentJobsAsync(actor, 15, ct),
            await ChoicesAsync(ct), ingestion.Value.MaxFileBytes) { Materials = materials });
    }

    /// <summary>
    /// The processing table on its own. The page asks for it every few seconds while a file is still being processed.
    /// With a source id it shows that source's jobs (details page), without one the school's newest jobs (list page).
    /// </summary>
    [HttpGet("jobs")]
    public async Task<IActionResult> Jobs([FromRoute] Guid schoolId, string? sourceId, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        ViewData["RetryBase"] = JobsPath(schoolId);
        IReadOnlyList<AiIngestionJob> jobs;
        if (sourceId is null) jobs = await sources.RecentJobsAsync(actor, 15, ct);
        else if (await sources.GetAsync(actor, sourceId, ct) is { } details) jobs = details.Jobs;
        else return NotFound();
        return PartialView("~/Areas/Admin/Views/Shared/_Jobs.cshtml", jobs);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Details([FromRoute] Guid schoolId, string id, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        if (await sources.IsMaterialAsync(actor, id, ct))
        {
            var material = await sources.GetAsync(actor, id, ct);
            var place = (await sources.MaterialPlacesAsync(actor, ct)).GetValueOrDefault(id);
            return material is null || place is null ? NotFound() : View(new SchoolSourceDetailsPage(schoolId, material, [],
                ingestion.Value.MaxFileBytes, new SchoolMaterialFields("source-edit", await sources.MaterialChoicesAsync(actor, ct),
                    material.Source, place)));
        }
        var details = await sources.GetAsync(actor, id, ct);
        return details is null ? NotFound() : View(new SchoolSourceDetailsPage(schoolId, details, await ChoicesAsync(ct), ingestion.Value.MaxFileBytes));
    }

    /// <summary>Originals are private: every request rechecks the school, and the source must belong to it.</summary>
    [HttpGet("{id}/versions/{number:int}/original")]
    public async Task<IActionResult> Original([FromRoute] Guid schoolId, string id, int number, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        var download = await sources.OpenOriginalAsync(actor, id, number, ct);
        if (download is null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        return File(download.Content, download.ContentType, download.FileName);
    }

    // ---- changes (all POST) ---------------------------------------------------------------------------------------

    /// <summary>Creates a source and queues its first file. The scope is fixed to "School" here, whatever the form says.</summary>
    [HttpPost("")]
    [RequestSizeLimit(RequestCeilingBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestCeilingBytes)]
    public async Task<IActionResult> Create([FromRoute] Guid schoolId, string title, string schoolKind, string[]? audience, Guid? curriculumNodeId, string language,
        string? publisher, string? edition, IFormFile? file, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        // Who may use the source is the manager's explicit choice: at least one of management, teachers, students.
        if (!SourceAudienceDefaults.TryParse(audience, out var chosenAudience)) return Failure(AiAdminResult.Fail("Error.Source.Audience"));
        if (file is null) return Failure(AiAdminResult.Fail("Error.Upload.Size"));
        await using var content = file.OpenReadStream();
        var result = await sources.CreateAsync(actor,
            new SourceInput(title ?? "", SchoolScope, curriculumNodeId, language ?? "", publisher, edition, schoolKind, chosenAudience),
            new UploadedFile(file.FileName, file.Length, content), ct);
        return result.Ok ? Succeeded($"{RootPath(schoolId)}/{Uri.EscapeDataString(result.Value!)}") : Failure(result);
    }

    [HttpPost("{id}/versions")]
    [RequestSizeLimit(RequestCeilingBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestCeilingBytes)]
    public async Task<IActionResult> AddVersion([FromRoute] Guid schoolId, string id, IFormFile? file, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        if (file is null) return Failure(AiAdminResult.Fail("Error.Upload.Size"));
        await using var content = file.OpenReadStream();
        return Respond(await sources.AddVersionAsync(actor, id, new UploadedFile(file.FileName, file.Length, content), ct), DetailsPath(schoolId, id));
    }

    /// <summary>
    /// Edits the descriptive fields. The scope and the classification are NOT read from the form: they are taken from the
    /// stored source, so they cannot be changed from the browser (the service refuses a different value anyway).
    /// </summary>
    [HttpPost("{id}/edit")]
    public async Task<IActionResult> Edit([FromRoute] Guid schoolId, string id, string title, Guid? curriculumNodeId, string language,
        string? publisher, string? edition, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        var current = await sources.GetAsync(actor, id, ct);
        if (current is null) return NotFound();
        var input = new SourceInput(title ?? "", current.Source.Scope, curriculumNodeId, language ?? "", publisher, edition, current.Source.SchoolKind);
        return Respond(await sources.UpdateAsync(actor, id, input, ct), DetailsPath(schoolId, id));
    }

    /// <summary>
    /// Changes who in the school may use the source. The school comes from the verified manager check, never from the form; the
    /// service saves the change, the audit row and the revision bump together, so the next AI request already follows it.
    /// </summary>
    [HttpPost("{id}/audience")]
    public async Task<IActionResult> ChangeAudience([FromRoute] Guid schoolId, string id, string[]? audience, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        if (!SourceAudienceDefaults.TryParse(audience, out var chosenAudience)) return Failure(AiAdminResult.Fail("Error.Source.Audience"));
        return Respond(await sources.ChangeAudienceAsync(actor, id, chosenAudience, ct), DetailsPath(schoolId, id));
    }

    [HttpPost("{id}/versions/{number:int}/approve")]
    public async Task<IActionResult> Approve([FromRoute] Guid schoolId, string id, int number, string? licenseNote, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        return Respond(await sources.ApproveVersionAsync(actor, id, number, licenseNote, ct), DetailsPath(schoolId, id));
    }

    [HttpPost("{id}/versions/{number:int}/reject")]
    public async Task<IActionResult> Reject([FromRoute] Guid schoolId, string id, int number, string? reason, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        return Respond(await sources.RejectVersionAsync(actor, id, number, reason, ct), DetailsPath(schoolId, id));
    }

    [HttpPost("{id}/revoke")]
    public async Task<IActionResult> Revoke([FromRoute] Guid schoolId, string id, string? reason, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        return Respond(await sources.RevokeAuthorizationAsync(actor, id, reason, ct), DetailsPath(schoolId, id));
    }

    [HttpPost("{id}/restore")]
    public async Task<IActionResult> Restore([FromRoute] Guid schoolId, string id, string? licenseNote, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        return Respond(await sources.RestoreAuthorizationAsync(actor, id, licenseNote, ct), DetailsPath(schoolId, id));
    }

    [HttpPost("{id}/retire")]
    public async Task<IActionResult> Retire([FromRoute] Guid schoolId, string id, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        return Respond(await sources.RetireAsync(actor, id, ct), RootPath(schoolId));
    }

    /// <summary>Queues a failed job again. Only temporary failures with a kept upload can be retried (checked by the service).</summary>
    [HttpPost("jobs/{jobId:guid}/retry")]
    public async Task<IActionResult> RetryJob([FromRoute] Guid schoolId, Guid jobId, CancellationToken ct)
    {
        var entry = await EnterAsync(schoolId, ct);
        if (entry.Actor is not { } actor) return entry.Denied!;
        var result = await sources.RetryJobAsync(actor, jobId, ct);
        return result.Ok ? Succeeded(RootPath(schoolId)) : Failure(result);
    }

    // ---- shared guard and small helpers ---------------------------------------------------------------------------

    /// <summary>Either the school admin's server-side identity, or the answer to send instead (404 feature off, 403 not allowed).</summary>
    private sealed record Entry(AiPrincipal? Actor, IActionResult? Denied);

    private async Task<Entry> EnterAsync([FromRoute] Guid schoolId, CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.SchoolWorkspace, ct)) return new Entry(null, NotFound());
        var actor = await access.GetManagerAsync(User, schoolId, ct);
        return actor is null ? new Entry(null, Forbid()) : new Entry(actor, null);
    }

    /// <summary>A failed action as the modal dialogs expect it: HTTP 400 with a plain-text message in the user's language.</summary>
    private IActionResult Failure(AiAdminResult result) => BadRequest(errors[result.ErrorKey ?? "Error.Generic"].Value);

    /// <summary>A successful action: send the browser to one of our own fixed paths (never user input).</summary>
    private IActionResult Succeeded(string localPath) => LocalRedirect(localPath);

    private IActionResult Respond(AiAdminResult result, string successPath) => result.Ok ? Succeeded(successPath) : Failure(result);

    private static string RootPath(Guid schoolId) => $"/schools/{schoolId}/ai/knowledge";
    private static string JobsPath(Guid schoolId) => $"{RootPath(schoolId)}/jobs";
    // Source ids are 32 hex characters we generated, but escape anyway: the id comes from the URL.
    private static string DetailsPath([FromRoute] Guid schoolId, string id) => $"{RootPath(schoolId)}/{Uri.EscapeDataString(id)}";

    /// <summary>The curriculum items a source may be attached to: active Subject, Unit and Lesson nodes (a grade alone is too broad).</summary>
    private async Task<IReadOnlyList<SchoolAiChoice>> ChoicesAsync(CancellationToken ct) =>
        (await curriculum.ListAsync(ct)).Where(row => row.Node.IsActive && IsPickableKind(row))
            .Select(row => new SchoolAiChoice(row.Node.Id, row.PathEn, row.PathAr)).ToList();

    /// <summary>A node is only pickable when it is a Subject, Unit or Lesson (the only kinds that have a grade and an edition above them).</summary>
    private static bool IsPickableKind(CurriculumRow row) => row.Node.Kind is "Subject" or "Unit" or "Lesson";
}
