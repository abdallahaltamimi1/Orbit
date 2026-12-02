using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Orbit.Web.Controllers;

/// <summary>
/// Branded error pages. Used by the status-code re-execute middleware and the production exception handler.
/// The original HTTP status code is always preserved (any 4xx or 5xx) and nothing about the failure (exception, stack,
/// request data) is rendered.
/// </summary>
[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ErrorPagesController : Controller
{
    [Route("/error/{code:int}")]
    public IActionResult Show(int code)
    {
        // A direct visit to /error/<anything outside 400-599> is treated as an unknown page.
        var shown = code is >= 400 and <= 599 ? code : 404;
        Response.StatusCode = shown;
        return View(shown);
    }
}
