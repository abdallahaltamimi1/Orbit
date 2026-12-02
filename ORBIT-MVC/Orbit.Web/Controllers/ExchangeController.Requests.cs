using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

public sealed partial class ExchangeController
{
    [HttpPost("{id:guid}/requests")]
    public async Task<IActionResult> RequestItem(Guid id, string contact, string message, bool consent, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!consent || string.IsNullOrWhiteSpace(contact) || contact.Trim().Length > 200 ||
            string.IsNullOrWhiteSpace(message) || message.Trim().Length > 1000) return BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var listing = await db.Set<ExchangeListing>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);
        if (listing is null || listing.OwnerId == actor.Id || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        if (await db.Set<ExchangeRequest>().AnyAsync(x => x.ListingId == id && x.RequesterId == actor.Id, ct)) return Conflict("طلبك محفوظ مسبقًا.");
        var accepted = await db.Set<ExchangeRequest>().CountAsync(x => x.ListingId == id && x.Status == "Accepted", ct);
        if (accepted >= listing.Quantity) return Conflict("لم يعد الإعلان متاحًا.");
        db.Add(new ExchangeRequest { Id = Guid.NewGuid(), ListingId = id, RequesterId = actor.Id,
            Contact = contact.Trim(), Message = message.Trim(), CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        TempData["ExchangeSuccess"] = "انحفظ طلبك. تواصل مع صاحب الإعلان للاتفاق على الاستلام.";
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
        if (listing is null || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        var request = await db.Set<ExchangeRequest>().SingleOrDefaultAsync(x => x.Id == requestId && x.ListingId == listingId, ct);
        if (request is null || request.Status != "Pending") return NotFound();
        if (Convert.ToHexString(request.Version) != version) return Conflict("تغير الطلب. أعد تحميل الصفحة.");
        if (decision == "Accepted" && !await Eligible(request.RequesterId, listing.SchoolId, ct))
            return Conflict("الطالب لم يعد مسجلاً في المدرسة.");
        if (decision == "Accepted" && await db.Set<ExchangeRequest>().CountAsync(x => x.ListingId == listingId &&
            x.Status == "Accepted", ct) >= listing.Quantity) return Conflict("اكتملت الكمية المتاحة.");
        request.Status = decision; request.DecidedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict("تغير الطلب. أعد تحميل الصفحة."); }
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("{listingId:guid}/images/{imageId:guid}")]
    public async Task<IActionResult> Image(Guid listingId, Guid imageId, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var listing = await db.Set<ExchangeListing>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == listingId && x.DeletedAt == null, ct);
        if (listing is null || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        var image = await db.Set<ExchangeImage>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == imageId && x.ListingId == listingId, ct);
        if (image is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        Response.Headers.CacheControl = "no-store";
        return File(image.Content, image.ContentType);
    }
}
