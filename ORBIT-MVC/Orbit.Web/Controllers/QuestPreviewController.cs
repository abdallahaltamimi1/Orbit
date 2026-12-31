using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Orbit.Web.Controllers;

/// <summary>
/// ORBIT Quest, Phase 1: a frontend-only preview of the learning galaxy, kept apart from the real student pages for design approval.
/// It reads and writes no data (everything on screen is sample content held in the browser), nothing links to it,
/// and it does not exist in Production.
/// </summary>
[AllowAnonymous]
[Route("preview/quest")]
public sealed class QuestPreviewController(IWebHostEnvironment environment) : Controller
{
    [HttpGet("")]
    public IActionResult Index() => environment.IsProduction() ? NotFound() : View();
}
