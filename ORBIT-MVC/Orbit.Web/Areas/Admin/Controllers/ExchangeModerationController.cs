using System.Data;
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
[Route("admin/moderation/exchange")]
public sealed class ExchangeModerationController(OrbitIdentityContext db, UserManager<OrbitUser> users) : Controller
{
    private const string Page = "/admin/moderation?tab=exchange";

    /// <summary>The old address of this queue. It is now a tab of the moderation page.</summary>
    [HttpGet("")]
    public IActionResult Index() => LocalRedirect(Page);

    /// <summary>The Book Exchange reports, open ones first. The moderation page checks the admin before it reads them.</summary>
    internal static Task<List<ReportRow>> ReportsAsync(OrbitIdentityContext db, CancellationToken ct) =>
        (from report in db.Set<ExchangeReport>().AsNoTracking()
            join listing in db.Set<ExchangeListing>().AsNoTracking() on report.ListingId equals listing.Id
            join student in db.Users.AsNoTracking() on report.ReporterId equals student.Id
            orderby report.ResolvedAt == null descending, report.CreatedAt descending
            select new ReportRow(report.Id, listing.Id, listing.Title, listing.Description,
                listing.DeletedAt != null, student.DisplayName, report.Reason, report.CreatedAt,
                report.ResolvedAt, report.Resolution)).Take(100).ToListAsync(ct);

    [HttpPost("{id:guid}/resolve")]
    public async Task<IActionResult> Resolve(Guid id, string decision, string reason, CancellationToken ct)
    {
        var actor = await users.GetUserAsync(User);
        if (actor is not { AccountStatus: "Active", MustChangePassword: false }) return Forbid();
        if (decision is not ("Dismiss" or "Close") || string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
            return BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var report = await db.Set<ExchangeReport>().SingleOrDefaultAsync(row => row.Id == id && row.ResolvedAt == null, ct);
        if (report is null) return NotFound();
        var listing = await db.Set<ExchangeListing>().SingleOrDefaultAsync(row => row.Id == report.ListingId, ct);
        if (listing is null) return NotFound();
        var now = DateTimeOffset.UtcNow;
        if (decision == "Close") { listing.DeletedAt ??= now; listing.UpdatedAt = now; }
        var related = await db.Set<ExchangeReport>().Where(row => row.ListingId == listing.Id && row.ResolvedAt == null)
            .ToListAsync(ct);
        foreach (var item in related)
        {
            item.ResolvedAt = now;
            item.ResolvedById = actor.Id;
            item.Resolution = decision + ": " + reason.Trim();
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return LocalRedirect(Page);
    }

    public sealed record ReportRow(Guid Id, Guid ListingId, string Title, string Description, bool Closed,
        string Reporter, string Reason, DateTimeOffset CreatedAt, DateTimeOffset? ResolvedAt, string? Resolution);
}
