using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.ViewComponents;

public sealed record WorkspaceActionsModel(string Role, string DisplayName, string Initials, NotificationMenu Notifications);

/// <summary>
/// Top-bar actions of the ORBIT workspace: language, theme, notifications and the account menu. Notifications come from the
/// existing <see cref="NotificationReader"/> (the same rows as the notifications page); nothing is simulated.
/// </summary>
public sealed class WorkspaceActionsViewComponent(NotificationReader notifications, UserManager<OrbitUser> users,
    DbContextOptions<OrbitIdentityContext> options) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var role = WorkspaceShell.RoleOf(HttpContext.User, HttpContext);
        if (role is null || !options.Extensions.Any(extension => extension.Info.IsDatabaseProvider) ||
            await users.GetUserAsync(HttpContext.User) is not { AccountStatus: "Active" } user)
            return Content("");

        HttpContext.Response.Headers.CacheControl = "private, no-store";
        var menu = await notifications.MenuAsync(user.Id, role == "school", HttpContext.RequestAborted);
        var name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email ?? "" : user.DisplayName;
        var initials = string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(part => part[0]));
        return View(new WorkspaceActionsModel(role, name, initials, menu));
    }
}
