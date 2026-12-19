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
    public Task<IActionResult> Preparations(string? view, CancellationToken ct) => SavedAsync("Prepare", view == "archived", ct);

    [HttpGet("studio")]
    public Task<IActionResult> Studio(string? view, CancellationToken ct) => SavedAsync("Create", view == "archived", ct);

    private async Task<IActionResult> SavedAsync(string workflow, bool archived, CancellationToken ct)
    {
        var who = await studioAccess.EnterAsync(User, ct);
        if (who is null) return NotFound();
        ViewData["Workflow"] = workflow;
        ViewData["Archived"] = archived;
        ViewData["Status"] = TempData["TeacherStudioStatus"] as string;
        var drafts = archived ? await studio.ListArchivedAsync(who, ct) : await studio.ListAsync(who, ct);
        return View("Saved", drafts.Where(x => x.Workflow == workflow).ToList());
    }
}
