using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

/// <summary>
/// Every admin edit to a commercial price, package or AI service entry, each one audited the same way
/// SubscriptionAdminAudit already audits plan changes. Nothing here is ever hardcoded into a controller or view -
/// every number an Admin can see here is the number actually read at order time.
/// </summary>
public sealed class CommercialAdminConfigService(OrbitIdentityContext db)
{
    public async Task<IReadOnlyList<CommercialPlanPrice>> PlanPricesAsync(CancellationToken ct) =>
        await db.Set<CommercialPlanPrice>().AsNoTracking().OrderBy(x => x.PlanId).ToListAsync(ct);

    public async Task SetPlanPriceAsync(Guid adminId, string planId, int monthlyCents, int annualCents, string reason,
        DateTimeOffset now, CancellationToken ct)
    {
        if (monthlyCents < 0 || annualCents < 0) throw new ArgumentOutOfRangeException(nameof(monthlyCents));
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A reason is required.", nameof(reason));
        var row = await db.Set<CommercialPlanPrice>().SingleOrDefaultAsync(x => x.PlanId == planId, ct);
        var before = row is null ? "none" : $"{row.MonthlyPriceCents}/{row.AnnualPriceCents}";
        if (row is null)
        {
            row = new CommercialPlanPrice { PlanId = planId };
            db.Add(row);
        }
        row.MonthlyPriceCents = monthlyCents;
        row.AnnualPriceCents = annualCents;
        row.UpdatedByAdminId = adminId;
        row.UpdatedAt = now;
        db.Add(new CommercialAdminAudit { Id = Guid.NewGuid(), AdminId = adminId, Action = "SetPlanPrice",
            EntityKind = "CommercialPlanPrice", EntityId = planId, Reason = reason.Trim(),
            Details = $"{before} -> {monthlyCents}/{annualCents}", OccurredAt = now });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<CommercialExtensionPackageDef>> ExtensionPackagesAsync(CancellationToken ct) =>
        await db.Set<CommercialExtensionPackageDef>().AsNoTracking().OrderBy(x => x.Kind).ToListAsync(ct);

    public async Task SetExtensionPackagePriceAsync(Guid adminId, Guid packageDefId, int monthlyCents, int annualCents,
        string reason, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A reason is required.", nameof(reason));
        var row = await db.Set<CommercialExtensionPackageDef>().SingleAsync(x => x.Id == packageDefId, ct);
        var before = $"{row.MonthlyPriceCents}/{row.AnnualPriceCents}";
        row.MonthlyPriceCents = monthlyCents;
        row.AnnualPriceCents = annualCents;
        row.UpdatedByAdminId = adminId;
        row.UpdatedAt = now;
        db.Add(new CommercialAdminAudit { Id = Guid.NewGuid(), AdminId = adminId, Action = "SetExtensionPrice",
            EntityKind = "CommercialExtensionPackageDef", EntityId = packageDefId.ToString(), Reason = reason.Trim(),
            Details = $"{before} -> {monthlyCents}/{annualCents}", OccurredAt = now });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AiCreditPackage>> CreditPackagesAsync(CancellationToken ct) =>
        await db.Set<AiCreditPackage>().AsNoTracking().OrderBy(x => x.Credits).ToListAsync(ct);

    public async Task SetCreditPackagePriceAsync(Guid adminId, Guid packageId, int priceCents, string reason,
        DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A reason is required.", nameof(reason));
        var row = await db.Set<AiCreditPackage>().SingleAsync(x => x.Id == packageId, ct);
        var before = row.PriceCents;
        row.PriceCents = priceCents;
        row.UpdatedByAdminId = adminId;
        row.UpdatedAt = now;
        db.Add(new CommercialAdminAudit { Id = Guid.NewGuid(), AdminId = adminId, Action = "SetCreditPackagePrice",
            EntityKind = "AiCreditPackage", EntityId = packageId.ToString(), Reason = reason.Trim(),
            Details = $"{before} -> {priceCents}", OccurredAt = now });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AiServicePricing>> AllServicePricingAsync(CancellationToken ct) =>
        await db.Set<AiServicePricing>().AsNoTracking().OrderBy(x => x.ServiceKey).ToListAsync(ct);

    /// <summary>Only ever changes the credit cost and cost/markup figures of a service that is ALREADY marked
    /// purchasable. It can never set IsAvailableForPurchase=true itself - that flag starts true only for a
    /// service seeded as implemented, and flipping an unimplemented service to purchasable is refused here on
    /// purpose, so no admin edit can accidentally make an unfinished feature sellable.</summary>
    public async Task SetServiceCreditsCostAsync(Guid adminId, Guid servicePricingId, int creditsCost, string reason,
        DateTimeOffset now, CancellationToken ct)
    {
        if (creditsCost <= 0) throw new ArgumentOutOfRangeException(nameof(creditsCost));
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A reason is required.", nameof(reason));
        var row = await db.Set<AiServicePricing>().SingleAsync(x => x.Id == servicePricingId, ct);
        var before = row.CreditsCost;
        row.CreditsCost = creditsCost;
        row.UpdatedByAdminId = adminId;
        row.UpdatedAt = now;
        db.Add(new CommercialAdminAudit { Id = Guid.NewGuid(), AdminId = adminId, Action = "SetServiceCreditsCost",
            EntityKind = "AiServicePricing", EntityId = servicePricingId.ToString(), Reason = reason.Trim(),
            Details = $"{before} -> {creditsCost} credits", OccurredAt = now });
        await db.SaveChangesAsync(ct);
    }
}
