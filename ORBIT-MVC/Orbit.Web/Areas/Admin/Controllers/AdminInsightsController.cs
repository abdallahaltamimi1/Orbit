using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin/insights")]
public sealed partial class AdminInsightsController(OrbitIdentityContext db, UserManager<OrbitUser> users) : Controller
{
    private async Task<bool> ActiveAdmin(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return false;
        return await (from account in db.Users.AsNoTracking()
            join link in db.UserRoles.AsNoTracking() on account.Id equals link.UserId
            join role in db.Roles.AsNoTracking() on link.RoleId equals role.Id
            where account.Id == id && account.AccountStatus == "Active" && !account.MustChangePassword &&
                  role.NormalizedName == "ADMIN"
            select account.Id).AnyAsync(ct);
    }

    private bool UseLanguage(string? lang)
    {
        if (lang is not (null or "ar" or "en")) return false;
        ViewData["AdminLang"] = lang ?? "ar";
        return true;
    }

    private static bool Dates(DateOnly? from, DateOnly? to, out DateTime start, out DateTime end)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var first = from ?? today.AddDays(-29);
        var last = to ?? today;
        start = first.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        end = last.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        return first <= last && last <= today && last.DayNumber - first.DayNumber <= 365;
    }

    private static string SafeCell(string? value) => AdminCsvCell.Escape(value);
}
