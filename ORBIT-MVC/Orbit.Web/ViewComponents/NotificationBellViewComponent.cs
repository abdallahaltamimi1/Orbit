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
        var query = notifications.Owned(recipient, HttpContext.User.IsInRole("School"));
        var ct = HttpContext.RequestAborted;
        var unread = await query.CountAsync(row => row.ReadAt == null, ct);
        var recent = await query.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id).Take(5).ToListAsync(ct);
        return View(new Bell(unread, recent));
    }

    public sealed record Bell(int Unread, List<OrbitNotification> Recent);
}

