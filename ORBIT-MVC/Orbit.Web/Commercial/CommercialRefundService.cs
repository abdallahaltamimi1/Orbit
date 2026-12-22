using System.Data;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Commercial.Payments;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

/// <summary>
/// Refund requests and their admin approval, per the seven-day conditional policy and the separate
/// duplicate-payment case. Approving a request here actually executes the refund against the provider
/// that took the payment and
/// reverses the entitlement the refunded order granted (CommercialCheckoutService.RevertEffectForRefundAsync),
/// all inside one Serializable transaction with the order row locked - the same locking shape PayAsync uses, so
/// a refund can never race a still-in-flight payment or entitlement change on the same order.
/// </summary>
public sealed class CommercialRefundService(OrbitIdentityContext db, PaymentProviders providers, CommercialCheckoutService checkout)
{
    public const int SevenDayWindowDays = 7;

    public async Task<bool> IsWithinSevenDayWindowAsync(Guid invoiceId, DateTimeOffset now, CancellationToken ct)
    {
        var invoice = await db.Set<CommercialInvoice>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == invoiceId, ct);
        return invoice is not null && now <= invoice.IssuedAt.AddDays(SevenDayWindowDays);
    }

    public async Task<CommercialRefundRequest> RequestAsync(Guid invoiceId, Guid requestedByUserId, string reason,
        string kind, DateTimeOffset now, CancellationToken ct)
    {
        if (kind is not ("SevenDayWindow" or "DuplicatePayment")) throw new ArgumentOutOfRangeException(nameof(kind));
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A reason is required.", nameof(reason));

        // Locks the invoice row first, so two near-simultaneous "Request refund" submissions for the same
        // invoice can never both pass the "no other live request exists" check below - one blocks until the
        // other commits, then sees it and is refused. Without this, two Pending rows for one invoice could both
        // later be approved, double-refunding the same payment once a real gateway exists.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await db.Database.SqlQuery<int>(
            $"SELECT 1 AS [Value] FROM dbo.CommercialInvoices WITH (UPDLOCK,HOLDLOCK) WHERE Id={invoiceId}").ToListAsync(ct);

        if (kind == "SevenDayWindow" && !await IsWithinSevenDayWindowAsync(invoiceId, now, ct))
            throw new InvalidOperationException("This invoice is no longer within the seven-day refund window.");
        if (await db.Set<CommercialRefundRequest>().AsNoTracking()
            .AnyAsync(x => x.InvoiceId == invoiceId && x.Status != "Denied", ct))
            throw new InvalidOperationException("A refund request already exists for this invoice.");

        var request = new CommercialRefundRequest
        {
            Id = Guid.NewGuid(), InvoiceId = invoiceId, RequestedByUserId = requestedByUserId,
            Reason = reason.Trim(), Kind = kind, Status = "Pending", RequestedAt = now
        };
        db.Add(request);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return request;
    }

    public async Task<CommercialRefundRequest> DecideAsync(Guid requestId, Guid adminId, bool approve,
        int? refundAmountCents, string adminReason, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(adminReason)) throw new ArgumentException("A reason is required.", nameof(adminReason));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var request = await db.Set<CommercialRefundRequest>().SingleOrDefaultAsync(x => x.Id == requestId, ct)
            ?? throw new InvalidOperationException("Refund request not found.");
        if (request.Status != "Pending") throw new InvalidOperationException("This request was already decided.");
        var invoice = await db.Set<CommercialInvoice>().AsNoTracking().SingleAsync(x => x.Id == request.InvoiceId, ct);

        await db.Database.SqlQuery<int>(
            $"SELECT 1 AS [Value] FROM dbo.CommercialOrders WITH (UPDLOCK,HOLDLOCK) WHERE Id={invoice.OrderId}").ToListAsync(ct);
        var payment = await db.Set<CommercialPayment>().AsNoTracking().SingleAsync(x => x.OrderId == invoice.OrderId, ct);

        request.Status = approve ? "Approved" : "Denied";
        request.ReviewedByAdminId = adminId;
        request.ReviewedAt = now;
        request.RefundAmountCents = approve ? refundAmountCents ?? invoice.TotalCents : null;

        if (approve)
        {
            // Always the provider that took the money, never just the current default.
            var provider = providers.Find(payment.Provider)
                ?? throw new InvalidOperationException("The payment provider that took this payment is not active, so it cannot be refunded here.");
            var refund = await provider.RefundAsync(invoice.OrderId, payment.ProviderReference,
                request.RefundAmountCents!.Value, invoice.Currency, ct);
            if (!refund.Succeeded)
                throw new InvalidOperationException($"The payment provider refused the refund: {refund.FailureReason}");
            request.RefundProviderReference = refund.ProviderReference;
            request.RefundExecutedAt = now;

            var order = await db.Set<CommercialOrder>().SingleAsync(x => x.Id == invoice.OrderId, ct);
            var lines = await db.Set<CommercialOrderLine>().AsNoTracking().Where(x => x.OrderId == invoice.OrderId).ToListAsync(ct);
            await checkout.RevertEffectForRefundAsync(order, lines, adminId, now, ct);
        }

        db.Add(new CommercialAdminAudit
        {
            Id = Guid.NewGuid(), AdminId = adminId, Action = approve ? "ApproveRefund" : "DenyRefund",
            EntityKind = "CommercialRefundRequest", EntityId = requestId.ToString(),
            Reason = adminReason.Trim(), Details = approve ? $"Refunded {request.RefundAmountCents} {invoice.Currency}, provider ref {request.RefundProviderReference}" : null,
            OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return request;
    }

    public async Task<IReadOnlyList<CommercialRefundRequest>> PendingAsync(CancellationToken ct) =>
        await db.Set<CommercialRefundRequest>().AsNoTracking()
            .Where(x => x.Status == "Pending").OrderBy(x => x.RequestedAt).ToListAsync(ct);

    /// <summary>Every refund request this owner has ever filed (any status) - lets a page show "already
    /// requested" instead of a second "Request refund" button on the same invoice.</summary>
    public async Task<IReadOnlyList<CommercialRefundRequest>> HistoryForOwnerAsync(string ownerKind, Guid ownerId, CancellationToken ct) =>
        await (from request in db.Set<CommercialRefundRequest>().AsNoTracking()
               join invoice in db.Set<CommercialInvoice>().AsNoTracking() on request.InvoiceId equals invoice.Id
               where invoice.OwnerKind == ownerKind && invoice.OwnerId == ownerId
               orderby request.RequestedAt descending
               select request).ToListAsync(ct);
}
