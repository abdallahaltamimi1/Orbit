using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Areas.Admin.Models;
using Orbit.Web.Resources;

namespace Orbit.Web.Areas.Admin.Controllers;

/// <summary>The global curriculum tree: Grade > Subject > Unit > Lesson.</summary>
[Route("admin/ai/curriculum")]
public sealed class AdminAiCurriculumController(AiAdminAccess access, IStringLocalizer<AiAdminResource> text, AiCurriculumService curriculum,
    AiCurriculumExtractionService extraction) : AdminAiControllerBase(access, text)
{
    private const string ListPath = "/admin/ai/curriculum";
    private static string ReviewPath(Guid id) => $"{ListPath}/extractions/{id}";

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        return View(new AiCurriculumPage(await curriculum.ListAsync(ct), await extraction.SourcesBySubjectAsync(ct)));
    }

    // ---- Curriculum extraction: review the proposed units and lessons of a textbook, then publish them -------------

    /// <summary>The review page of one proposed hierarchy. Nothing on it changes the curriculum until the admin publishes.</summary>
    [HttpGet("extractions/{id:guid}")]
    public async Task<IActionResult> Extraction(Guid id, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        var review = await extraction.GetAsync(id, ct);
        return review is null ? NotFound() : View(review);
    }

    /// <summary>Reads a textbook that is already stored (no new upload) and prepares a draft for review.</summary>
    [HttpPost("extractions")]
    public async Task<IActionResult> Extract(string sourceId, int? version, bool replace, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        var result = await extraction.ExtractAsync(adminId, sourceId ?? "", version, replace, ct);
        return result.Ok ? Succeeded(ReviewPath(Guid.Parse(result.Value!))) : Failure(result);
    }

    [HttpPost("extractions/{id:guid}/save")]
    public async Task<IActionResult> SaveExtraction(Guid id, string draftJson, string version, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        return Respond(await extraction.SaveDraftAsync(adminId, id, draftJson ?? "", version ?? "", ct), ReviewPath(id));
    }

    /// <summary>Saves the last edits and publishes in one step, so what the admin sees is exactly what is added.</summary>
    [HttpPost("extractions/{id:guid}/publish")]
    public async Task<IActionResult> PublishExtraction(Guid id, string draftJson, string version, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        var saved = await extraction.SaveDraftAsync(adminId, id, draftJson ?? "", version ?? "", ct);
        if (!saved.Ok) return Failure(saved);
        return Respond(await extraction.PublishAsync(adminId, id, saved.Value!, ct), ListPath);
    }

    [HttpPost("extractions/{id:guid}/discard")]
    public async Task<IActionResult> DiscardExtraction(Guid id, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        return Respond(await extraction.DiscardAsync(adminId, id, ct), ListPath);
    }

    [HttpPost("")]
    public async Task<IActionResult> Add(Guid? parentId, string kind, string code, string nameAr, string nameEn, int sortOrder, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid) return Failure(AiAdminResult.Fail("Error.Curriculum.Order"));
        var input = new CurriculumNodeInput(parentId, kind, code, nameAr, nameEn, sortOrder);
        var result = code == "auto" ? await curriculum.AddWithSuggestedCodeAsync(adminId, input, ct)
            : await curriculum.AddAsync(adminId, input, ct);
        return Respond(result, ListPath);
    }

    [HttpPost("{id:guid}")]
    public async Task<IActionResult> Edit(Guid id, string nameAr, string nameEn, int sortOrder, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid) return Failure(AiAdminResult.Fail("Error.Curriculum.Order"));
        return Respond(await curriculum.UpdateAsync(adminId, id, nameAr, nameEn, sortOrder, ct), ListPath);
    }

    [HttpPost("{id:guid}/active")]
    public async Task<IActionResult> SetActive(Guid id, bool active, CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is not { } adminId) return Forbid();
        return Respond(await curriculum.SetActiveAsync(adminId, id, active, ct), ListPath);
    }
}
