using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Orbit.Web.Controllers;

/// <summary>
/// The shared component showcase: every approved component of the ORBIT design system, live, with its usage rules. It only shows static
/// examples (no data, no database), and it is for ORBIT administrators because it is developer documentation.
/// </summary>
[Authorize(Roles = "Admin")]
[Route("design-system")]
public sealed class DesignSystemController : Controller
{
    [HttpGet("")]
    public IActionResult Index() => View();
}
