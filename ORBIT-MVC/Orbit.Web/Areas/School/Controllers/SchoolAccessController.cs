using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.School.Controllers;

[Area("School")]
[Authorize(Roles = "School")]
public sealed class SchoolAccessController(SchoolAccess access, UserManager<OrbitUser> users) : Controller
{
    [HttpGet("/schools/{schoolId:guid}/access")]
    public async Task<IActionResult> Check(Guid schoolId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var allowed = await access.IsManagerAsync(schoolId, userId, cancellationToken);
        return allowed ? NoContent() : Forbid();
    }
}
