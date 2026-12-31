using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

/// <summary>
/// Builds a Draft order with every price read server-side, right now, from the current admin-configured tables -
/// never from anything the client sent. If an owner already has an open (Draft/PendingPayment) order, that same
/// order is returned instead of creating a second one, so repeatedly opening the checkout page can never produce
/// duplicate orders.
/// </summary>
public sealed class CommercialOrderService(OrbitIdentityContext db)
{
    public sealed record LineSpec(string Kind, string ReferenceId, string Description, int Quantity, int UnitPriceCents, string BillingInterval);

    public async Task<CommercialOrder?> OpenOrderAsync(string ownerKind, Guid ownerId, CancellationToken ct) =>
        await db.Set<CommercialOrder>().AsNoTracking()
            .Where(x => x.OwnerKind == ownerKind && x.OwnerId == ownerId &&
                        (x.Status == "Draft" || x.Status == "PendingPayment"))
            .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<CommercialOrderLine>> LinesAsync(Guid orderId, CancellationToken ct) =>
        await db.Set<CommercialOrderLine>().AsNoTracking().Where(x => x.OrderId == orderId).ToListAsync(ct);

    public async Task<CommercialOrder> CreatePlanUpgradeOrderAsync(string ownerKind, Guid ownerId, Guid actorUserId,
        string planId, string billingInterval, DateTimeOffset now, CancellationToken ct)
    {
        if (ownerKind is not ("Teacher" or "School") || billingInterval is not ("Monthly" or "Annual"))
            throw new InvalidOperationException("The selected plan or billing period is unavailable.");
        var expectedPlanId = ownerKind == "Teacher" ? SubscriptionCatalog.TeacherProId : SubscriptionCatalog.SchoolProId;
        if (planId != expectedPlanId)
            throw new InvalidOperationException("The selected plan is unavailable.");
        var price = await db.Set<CommercialPlanPrice>().AsNoTracking().SingleOrDefaultAsync(x => x.PlanId == planId, ct);
        if (price is null || !CommercialAdminConfigService.IsValidPlanPrice(price))
            throw new InvalidOperationException("The selected plan has no valid price.");
        var unit = billingInterval == "Annual" ? price.AnnualPriceCents : price.MonthlyPriceCents;
        var plan = SubscriptionCatalog.Get(planId);
        return await CreateDraftAsync(ownerKind, ownerId, actorUserId,
        [
            new LineSpec("PlanUpgrade", planId, plan.Name, 1, unit, billingInterval)
        ], now, ct);
    }

    public async Task<CommercialOrder> CreateExtensionOrderAsync(string ownerKind, Guid ownerId, Guid actorUserId,
        Guid packageDefId, int quantity, string billingInterval, DateTimeOffset now, CancellationToken ct)
    {
        if (quantity <= 0 || billingInterval is not ("Monthly" or "Annual"))
            throw new ArgumentOutOfRangeException(nameof(quantity));
        var def = await db.Set<CommercialExtensionPackageDef>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == packageDefId && x.IsActive, ct)
            ?? throw new InvalidOperationException("This extension package is not available.");
        if (!CommercialExtensionPolicy.IsPurchasable(def))
            throw new InvalidOperationException("This extension package is no longer purchasable.");
        if (def.AppliesToOwnerKind != "Any" && def.AppliesToOwnerKind != ownerKind)
            throw new InvalidOperationException("This extension package does not apply to this owner kind.");
        if (quantity > def.MaxPerOwner) throw new InvalidOperationException("Requested quantity exceeds the maximum allowed.");
        var unit = CommercialExtensionService.PriceCents(def, 1, billingInterval);
        return await CreateDraftAsync(ownerKind, ownerId, actorUserId,
        [
            new LineSpec("ExtensionPackage", def.Id.ToString(), $"+{def.Quantity} {def.Kind}", quantity, unit, billingInterval)
        ], now, ct);
    }

    public async Task<CommercialOrder> CreateAiCreditOrderAsync(string ownerKind, Guid ownerId, Guid actorUserId,
        Guid creditPackageId, DateTimeOffset now, CancellationToken ct)
    {
        if (!CommercialAiCreditPurchasePolicy.Enabled)
            throw new InvalidOperationException("AI credit purchasing is not available.");
        var package = await db.Set<AiCreditPackage>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == creditPackageId && x.IsActive, ct)
            ?? throw new InvalidOperationException("This AI credit package is not available.");
        return await CreateDraftAsync(ownerKind, ownerId, actorUserId,
        [
            new LineSpec("AiCreditPackage", package.Id.ToString(), $"{package.Credits} AI credits", 1, package.PriceCents, "OneTime")
        ], now, ct);
    }

    private async Task<CommercialOrder> CreateDraftAsync(string ownerKind, Guid ownerId, Guid actorUserId,
        IReadOnlyList<LineSpec> lines, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await OpenOrderAsync(ownerKind, ownerId, ct);
        if (existing is not null)
        {
            var existingLines = await LinesAsync(existing.Id, ct);
            // The same request again returns the same order. An untouched draft for something else, or at an old price,
            // is closed below, so a buyer never pays for a different item than the one just chosen.
            var sameRequest = existing.Status == "PendingPayment" || existingLines.Count == lines.Count && lines.All(line =>
                existingLines.Any(x => x.Kind == line.Kind && x.ReferenceId == line.ReferenceId && x.Quantity == line.Quantity &&
                    x.UnitPriceCents == line.UnitPriceCents && x.BillingInterval == line.BillingInterval));
            if (sameRequest && !CommercialAiCreditPurchasePolicy.HasUnavailableCredit(existingLines) &&
                !await CommercialExtensionPolicy.HasUnavailableExtensionAsync(db, existingLines, ct)) return existing;
            // Keep a replaced draft as history, but do not let it trap a new storage or plan order.
            // A pending payment needs explicit resolution and must never be silently replaced.
            if (existing.Status != "Draft")
                throw new InvalidOperationException("An obsolete extension payment is pending resolution.");
            await CancelOrderAsync(existing.Id, now, ct);
        }

        var order = new CommercialOrder
        {
            Id = Guid.NewGuid(), OwnerKind = ownerKind, OwnerId = ownerId, CreatedByUserId = actorUserId,
            Status = "Draft", Currency = "USD", TotalCents = lines.Sum(x => x.Quantity * x.UnitPriceCents),
            CreatedAt = now, UpdatedAt = now
        };
        db.Add(order);
        foreach (var line in lines)
            db.Add(new CommercialOrderLine
            {
                Id = Guid.NewGuid(), OrderId = order.Id, Kind = line.Kind, ReferenceId = line.ReferenceId,
                Description = line.Description, Quantity = line.Quantity, UnitPriceCents = line.UnitPriceCents,
                LineTotalCents = line.Quantity * line.UnitPriceCents, BillingInterval = line.BillingInterval
            });
        await db.SaveChangesAsync(ct);
        return order;
    }

    public async Task CancelOrderAsync(Guid orderId, DateTimeOffset now, CancellationToken ct)
    {
        var order = await db.Set<CommercialOrder>().SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || order.Status is not ("Draft" or "PendingPayment")) return;
        order.Status = "Cancelled";
        order.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }
}
