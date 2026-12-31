using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

/// <summary>Hands a finished AI suggestion to the teacher who asked for it. The page puts it into a form, where the teacher reviews it.</summary>
[Authorize(Roles = "Teacher")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ClassroomSuggestionsController(OrbitIdentityContext db) : Controller
{
    [HttpGet("/classroom/suggestions/{id:guid}")]
    public async Task<IActionResult> Show(Guid id, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var teacher) || !await ClassroomAvailability.IsReadyAsync(db, ct)) return NotFound();
        var json = await db.Set<ContentSuggestion>().Where(row => row.Id == id && row.OwnerUserId == teacher).Select(row => row.ResultJson).SingleOrDefaultAsync(ct);
        return json is null ? NotFound() : Content(json, "application/json; charset=utf-8");
    }
}
