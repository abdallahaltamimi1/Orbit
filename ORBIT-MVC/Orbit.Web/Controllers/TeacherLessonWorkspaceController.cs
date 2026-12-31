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
        // Keep the sidebar and bookmarked URL. Teachers without Studio access still have
        // their manual plans and resources, without opening a gated creation form.
        if (await studioAccess.EnterAsync(User, ct) is null) return View();
        return Redirect("/teacher/lessons/create");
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
        var saved = drafts.Where(x => x.Workflow == workflow).ToList();
        // The drawer uses the same authorized records and existing actions as the saved page.
        if (workflow == "Create" && Request.Query["drawer"] == "true") return PartialView("_SavedDrawer", saved);
        return View("Saved", saved);
    }
}
