using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

/// <summary>
/// Issues one invoice per successfully paid order, copying its lines at that exact moment. The invoice's own
/// lines are never re-read from CommercialOrderLines after issuance, so a later price change in
/// CommercialPlanPrices/CommercialExtensionPackageDefs/ai.CreditPackages can never rewrite a past invoice - the
/// "preserve historical purchase prices" policy is this frozen copy, not a reference back to a mutable table.
/// </summary>
public sealed class CommercialInvoiceService(OrbitIdentityContext db)
{
    public async Task<CommercialInvoice> IssueAsync(CommercialOrder order, IReadOnlyList<CommercialOrderLine> lines,
        DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Set<CommercialInvoice>().AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == order.Id, ct);
        if (existing is not null) return existing;

        var invoice = new CommercialInvoice
        {
            Id = Guid.NewGuid(), OrderId = order.Id, OwnerKind = order.OwnerKind, OwnerId = order.OwnerId,
            InvoiceNumber = $"INV-{now:yyyy}-{order.Id:N}"[..24].ToUpperInvariant(),
            IssuedAt = now, Currency = order.Currency, TotalCents = order.TotalCents
        };
        db.Add(invoice);
        foreach (var line in lines)
            db.Add(new CommercialInvoiceLine
            {
                Id = Guid.NewGuid(), InvoiceId = invoice.Id, Description = line.Description,
                Quantity = line.Quantity, UnitPriceCents = line.UnitPriceCents, LineTotalCents = line.LineTotalCents
            });
        return invoice;
    }

    public async Task<CommercialInvoice?> FindAsync(Guid invoiceId, string ownerKind, Guid ownerId, CancellationToken ct) =>
        await db.Set<CommercialInvoice>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == invoiceId && x.OwnerKind == ownerKind && x.OwnerId == ownerId, ct);

    public async Task<IReadOnlyList<CommercialInvoiceLine>> LinesAsync(Guid invoiceId, CancellationToken ct) =>
        await db.Set<CommercialInvoiceLine>().AsNoTracking().Where(x => x.InvoiceId == invoiceId).ToListAsync(ct);

    public async Task<IReadOnlyList<CommercialInvoice>> HistoryAsync(string ownerKind, Guid ownerId, CancellationToken ct) =>
        await db.Set<CommercialInvoice>().AsNoTracking()
            .Where(x => x.OwnerKind == ownerKind && x.OwnerId == ownerId)
            .OrderByDescending(x => x.IssuedAt).ToListAsync(ct);
}
