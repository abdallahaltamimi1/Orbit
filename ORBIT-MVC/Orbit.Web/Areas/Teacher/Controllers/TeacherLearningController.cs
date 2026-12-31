using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

using Orbit.Web.Areas.Teacher.Models.TeacherLearning;
using Orbit.Web.Routing;

namespace Orbit.Web.Areas.Teacher.Controllers;

[Area("Teacher")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeacherLearningController(
    OrbitIdentityContext db,
    DbContextOptions<OrbitIdentityContext> databaseOptions,
    UserManager<OrbitUser> users) : Controller
{
    private bool HasDatabaseProvider => databaseOptions.Extensions.Any(extension => extension.Info.IsDatabaseProvider);

    [Authorize(Roles = "Teacher")]
    [HttpGet(AppRoutes.TeacherStudio)]
    public async Task<IActionResult> TeacherStudio(CancellationToken ct)
    {
        if (!HasDatabaseProvider) return StatusCode(503);
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();

        var channels = await db.Database.SqlQuery<ChannelCard>($"""
            SELECT COALESCE(NameAr, NameEn) AS Name,
                   COALESCE(DescriptionAr, DescriptionEn) AS Description, IsPrivate
            FROM dbo.Channels
            WHERE OwnerUserId = {userId} AND Kind = 'Independent' AND Status = 'Active'
            ORDER BY Name, Id
            """).ToListAsync(ct);
        return View(channels);
    }


}
