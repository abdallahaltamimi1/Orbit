using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Areas.Admin.Models;
using Orbit.Web.Resources;

namespace Orbit.Web.Areas.Admin.Controllers;

/// <summary>The global curriculum tree: Grade > Subject > Unit > Lesson.</summary>
[Route("admin/ai/curriculum")]
public sealed class AdminAiCurriculumController(AiAdminAccess access, IStringLocalizer<AiAdminResource> text, AiCurriculumService curriculum)
    : AdminAiControllerBase(access, text)
{
    private const string ListPath = "/admin/ai/curriculum";

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (await ActiveAdminAsync(ct) is null) return Forbid();
        return View(new AiCurriculumPage(await curriculum.ListAsync(ct)));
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
