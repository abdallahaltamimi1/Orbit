using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Orbit.Web.Ai.TeacherStudio;

namespace Orbit.Web.Controllers;

/// <summary>Entry point and separate saved lists for private Word preparations and lesson content.</summary>
[Authorize(Roles = "Teacher")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("teacher/lesson-workspace")]
public sealed class TeacherLessonWorkspaceController(TeacherStudioAccess studioAccess, TeacherStudioService studio) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        // Both AI workflows follow the existing access policy.
        var studioAvailable = await studioAccess.EnterAsync(User, ct) is not null;
        return View(studioAvailable);
    }

    [HttpGet("preparations")]
    public Task<IActionResult> Preparations(CancellationToken ct) => SavedAsync("Prepare", ct);

    [HttpGet("studio")]
    public Task<IActionResult> Studio(CancellationToken ct) => SavedAsync("Create", ct);

    private async Task<IActionResult> SavedAsync(string workflow, CancellationToken ct)
    {
        var who = await studioAccess.EnterAsync(User, ct);
        if (who is null) return NotFound();
        ViewData["Workflow"] = workflow;
        return View("Saved", (await studio.ListAsync(who, ct)).Where(x => x.Workflow == workflow).ToList());
    }
}
