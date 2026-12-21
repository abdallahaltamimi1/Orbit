using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[Authorize]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ActivityController(OrbitIdentityContext db, NotificationReader notifications, UserManager<OrbitUser> users) : Controller
{
    [HttpGet("/notifications/notifications.html")]
    public async Task<IActionResult> Notifications(int page, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var user)) return Challenge();
        if (!ModelState.IsValid || page is < 0 or > 100000) return BadRequest();
        page = Math.Max(1, page);
        const int size = 20;
        var items = await Owned(user).OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)
            .Skip((page - 1) * size).Take(size + 1).ToListAsync(ct);
        return View(new NotificationPage(items.Take(size).ToList(), page, items.Count > size));
    }

    [HttpPost("/notifications/{id:guid}/read")]
    public async Task<IActionResult> Read([FromRoute] Guid id, [FromForm] bool open, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var user)) return Challenge();
        var query = Owned(user).Where(row => row.Id == id);
        var row = await query.SingleOrDefaultAsync(ct);
        if (row is null) return NotFound();
        await Mark(query, ct);
        return open && Url.IsLocalUrl(row.Destination) ? LocalRedirect(row.Destination!) : RedirectToAction(nameof(Notifications));
    }

    [HttpPost("/notifications/read-all")]
    public async Task<IActionResult> ReadAll(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var user)) return Challenge();
        await Mark(Owned(user), ct);
        return RedirectToAction(nameof(Notifications));
    }

    [HttpGet("/account/notification-preferences")]
    public async Task<IActionResult> Preferences(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var user)) return Challenge();
        var row = await db.Set<NotificationPreference>().FindAsync([user], ct) ?? new NotificationPreference();
        return View(new PreferenceInput { Academic = row.Academic, Recruitment = row.Recruitment,
            Interviews = row.Interviews, Version = Convert.ToHexString(row.Version) });
    }

    [HttpPost("/account/notification-preferences")]
    public async Task<IActionResult> Preferences(PreferenceInput input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var user)) return Challenge();
        if (!ModelState.IsValid) return BadRequest();
        var row = await db.Set<NotificationPreference>().FindAsync([user], ct);
        if (Convert.ToHexString(row?.Version ?? []) != (input.Version ?? "")) return PreferenceConflict();
        if (row is null)
        {
            row = new NotificationPreference { UserId = user };
            db.Add(row);
        }
        row.Academic = input.Academic;
        row.Recruitment = input.Recruitment;
        row.Interviews = input.Interviews;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return PreferenceConflict(); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 }) { return PreferenceConflict(); }
        return RedirectToAction(nameof(Notifications));
    }

    private IActionResult PreferenceConflict() => Conflict(Orbit.Web.ServerText.Say("تغيّرت التفضيلات. أعد تحميل الصفحة.", "The preferences changed. Reload the page."));

    private IQueryable<OrbitNotification> Owned(Guid user) => notifications.Owned(user, User.IsInRole("School"));

    private static Task<int> Mark(IQueryable<OrbitNotification> rows, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return rows.Where(row => row.ReadAt == null).ExecuteUpdateAsync(update => update.SetProperty(row => row.ReadAt, now), ct);
    }

    public sealed record NotificationPage(List<OrbitNotification> Items, int Page, bool HasNext);
    public sealed class PreferenceInput
    {
        public bool Academic { get; set; }
        public bool Recruitment { get; set; }
        public bool Interviews { get; set; }
        public string? Version { get; set; }
    }
}

