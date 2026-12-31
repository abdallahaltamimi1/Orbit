using System.Data;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

public sealed partial class ExchangeController
{
    [HttpPost("{id:guid}/report")]
    public async Task<IActionResult> Report(Guid id, string reason, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500) return BadRequest();
        var listing = await db.Set<ExchangeListing>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == id && row.DeletedAt == null && row.OwnerId != actor.Id, ct);
        if (listing is null || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        if (await db.Set<ExchangeReport>().AnyAsync(row => row.ListingId == id && row.ReporterId == actor.Id, ct))
            return Conflict();
        db.Add(new ExchangeReport { Id = Guid.NewGuid(), ListingId = id, ReporterId = actor.Id,
            Reason = reason.Trim(), CreatedAt = DateTimeOffset.UtcNow });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return Conflict(); }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/requests")]
    public async Task<IActionResult> RequestItem(Guid id, string? contact, string? message, bool consent, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!consent || contact?.Length > 30 || message?.Length > 1000 ||
            !string.IsNullOrWhiteSpace(contact) && !Regex.IsMatch(contact.Trim(), @"^\+?[\p{Nd}\s()\-]{7,30}$"))
            return BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var listing = await db.Set<ExchangeListing>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);
        if (listing is null || !MarketTypes.Contains(listing.Type) || listing.OwnerId == actor.Id ||
            !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        if (await db.Set<ExchangeRequest>().AnyAsync(x => x.ListingId == id && x.RequesterId == actor.Id, ct)) return Conflict(text["Exchange.DuplicateRequest"].Value);
        var accepted = await db.Set<ExchangeRequest>().CountAsync(x => x.ListingId == id && x.Status == "Accepted", ct);
        if (accepted >= listing.Quantity) return Conflict(text["Exchange.NoLongerAvailable"].Value);
        var request = new ExchangeRequest { Id = Guid.NewGuid(), ListingId = id, RequesterId = actor.Id,
            Contact = contact?.Trim() ?? "", Message = message?.Trim() ?? "", CreatedAt = DateTimeOffset.UtcNow };
        db.Add(request);
        await db.SaveChangesAsync(ct);
        await notifications.ExchangeRequested(listing, request, ct);
        await tx.CommitAsync(ct);
        TempData["ExchangeSuccess"] = text["Exchange.RequestSubmitted"].Value;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{listingId:guid}/requests/{requestId:guid}/decision")]
    public async Task<IActionResult> Decide(Guid listingId, Guid requestId, string decision, string version, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (decision is not ("Accepted" or "Rejected")) return BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(listingId, ct)) return NotFound();
        var listing = await db.Set<ExchangeListing>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == listingId &&
            x.OwnerId == actor.Id && x.DeletedAt == null, ct);
        // Existing requests retain their decision workflow even if the type has since retired.
        if (listing is null || (!MarketTypes.Contains(listing.Type) && listing.Type != "exchange") ||
            !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        var request = await db.Set<ExchangeRequest>().SingleOrDefaultAsync(x => x.Id == requestId && x.ListingId == listingId, ct);
        if (request is null || request.Status != "Pending") return NotFound();
        if (Convert.ToHexString(request.Version) != version) return Conflict(text["Exchange.Changed"].Value);
        if (decision == "Accepted" && !await Eligible(request.RequesterId, listing.SchoolId, ct))
            return Conflict(text["Exchange.RequesterIneligible"].Value);
        if (decision == "Accepted" && await db.Set<ExchangeRequest>().CountAsync(x => x.ListingId == listingId &&
            x.Status == "Accepted", ct) >= listing.Quantity) return Conflict(text["Exchange.NoLongerAvailable"].Value);
        request.Status = decision; request.DecidedAt = DateTimeOffset.UtcNow;
        try
        {
            await db.SaveChangesAsync(ct);
            await notifications.ExchangeDecided(listing, request, ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return Conflict(text["Exchange.Changed"].Value); }
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("{listingId:guid}/images/{imageId:guid}")]
    public async Task<IActionResult> Image(Guid listingId, Guid imageId, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var listing = await db.Set<ExchangeListing>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == listingId && x.DeletedAt == null, ct);
        if (listing is null || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        if (!MarketTypes.Contains(listing.Type) && listing.OwnerId != actor.Id &&
            !await db.Set<ExchangeRequest>().AnyAsync(r => r.ListingId == listingId && r.RequesterId == actor.Id, ct))
            return NotFound();
        var image = await db.Set<ExchangeImage>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == imageId && x.ListingId == listingId, ct);
        if (image is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        Response.Headers.CacheControl = "no-store";
        return File(image.Content, image.ContentType);
    }
}
