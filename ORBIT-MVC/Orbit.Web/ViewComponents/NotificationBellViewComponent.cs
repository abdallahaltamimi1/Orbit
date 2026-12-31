using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.ViewComponents;

public sealed class NotificationBellViewComponent(NotificationReader notifications, UserManager<OrbitUser> users,
    DbContextOptions<OrbitIdentityContext> options) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!options.Extensions.Any(extension => extension.Info.IsDatabaseProvider) ||
            HttpContext.Items.ContainsKey(typeof(OrbitUser)) ||
            !Guid.TryParse(users.GetUserId(HttpContext.User), out var recipient))
            return Content("");
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        return View(await notifications.MenuAsync(recipient, HttpContext.User.IsInRole("School"), HttpContext.RequestAborted));
    }
}

