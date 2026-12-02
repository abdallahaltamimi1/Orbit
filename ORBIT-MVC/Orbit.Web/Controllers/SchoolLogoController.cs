using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

public sealed class SchoolLogoController(OrbitIdentityContext db, SchoolLogoStorage schoolLogos) : Controller
{
    [HttpGet("/schools/{schoolId:guid}/logo")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Show(Guid schoolId, CancellationToken ct)
    {
        if (!await db.Set<School>().AsNoTracking().AnyAsync(school => school.Id == schoolId && school.Status == "Approved", ct))
            return NotFound();
        var image = schoolLogos.Open(schoolId);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return image is null ? NotFound() : File(image.Value.Stream, image.Value.ContentType);
    }
}
