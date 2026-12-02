using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin/settings")]
public sealed class AdminSettingsController(OrbitIdentityContext db, UserManager<OrbitUser> users) : Controller
{
    private async Task<bool> Active(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return false;
        return await (from user in db.Users.AsNoTracking()
            join member in db.UserRoles.AsNoTracking() on user.Id equals member.UserId
            join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
            where user.Id == id && user.AccountStatus == "Active" && !user.MustChangePassword &&
                  role.NormalizedName == "ADMIN"
            select user.Id).AnyAsync(ct);
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!await Active(ct)) return Forbid();
        return View(AdminWorkspacePreferences.Read(Request.Cookies[AdminWorkspacePreferences.NameCookie],
            Request.Cookies[AdminWorkspacePreferences.PageSizeCookie]));
    }

    [HttpPost("")]
    public async Task<IActionResult> Save(string? name, int pageSize, CancellationToken ct)
    {
        if (!await Active(ct)) return Forbid();
        if (!AdminWorkspacePreferences.TryCreate(name, pageSize, out var preferences)) return BadRequest();
        var options = new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict,
            Path = "/admin", MaxAge = TimeSpan.FromDays(365), IsEssential = true };
        Response.Cookies.Append(AdminWorkspacePreferences.NameCookie, preferences!.Name, options);
        Response.Cookies.Append(AdminWorkspacePreferences.PageSizeCookie, preferences.PageSize.ToString(), options);
        return RedirectToAction(nameof(Index));
    }
}
