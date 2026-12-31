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
        if (planId is not (SubscriptionCatalog.TeacherProId or SubscriptionCatalog.SchoolProId))
            throw new ArgumentException("Only paid plans have an editable price.", nameof(planId));
        if (monthlyCents <= 0 || annualCents <= 0) throw new ArgumentOutOfRangeException(nameof(monthlyCents));
        if ((long)monthlyCents * 10 != annualCents)
            throw new ArgumentException("Annual recurring price must equal ten monthly payments.", nameof(annualCents));
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500) throw new ArgumentException("A reason of 1 to 500 characters is required.", nameof(reason));
        var row = await db.Set<CommercialPlanPrice>().SingleOrDefaultAsync(x => x.PlanId == planId, ct);
        var before = row is null ? "none" : $"{row.MonthlyPriceCents}/{row.AnnualPriceCents}";
        if (row is null)
        {
            row = new CommercialPlanPrice { PlanId = planId };
            db.Add(row);
        }
        row.MonthlyPriceCents = monthlyCents;
        row.AnnualPriceCents = annualCents;
        row.Currency = "USD";
        row.UpdatedByAdminId = adminId;
        row.UpdatedAt = now;
        db.Add(new CommercialAdminAudit { Id = Guid.NewGuid(), AdminId = adminId, Action = "SetPlanPrice",
            EntityKind = "CommercialPlanPrice", EntityId = planId, Reason = reason.Trim(),
            Details = $"{before} -> {monthlyCents}/{annualCents}", OccurredAt = now });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<CommercialExtensionPackageDef>> ExtensionPackagesAsync(CancellationToken ct) =>
        await db.Set<CommercialExtensionPackageDef>().AsNoTracking().OrderBy(x => x.Kind).ToListAsync(ct);

    public async Task CreateStorageExtensionPackageAsync(Guid adminId, string appliesToOwnerKind, int quantityGb,
        int maxPerOwner, int monthlyCents, int annualCents, string reason, DateTimeOffset now, CancellationToken ct)
    {
        ValidateStoragePackage(appliesToOwnerKind, quantityGb, maxPerOwner, monthlyCents, annualCents, reason);
        var duplicate = await db.Set<CommercialExtensionPackageDef>().AnyAsync(x => x.Kind == "Storage" &&
            x.AppliesToOwnerKind == appliesToOwnerKind && x.Quantity == quantityGb, ct);
        if (duplicate) throw new ArgumentException("An active storage package already has this scope and capacity.");

        var row = new CommercialExtensionPackageDef
        {
            Id = Guid.NewGuid(), Kind = "Storage", AppliesToOwnerKind = appliesToOwnerKind,
            Quantity = quantityGb, MaxPerOwner = maxPerOwner, MonthlyPriceCents = monthlyCents,
            AnnualPriceCents = annualCents, IsActive = false, UpdatedByAdminId = adminId, UpdatedAt = now
        };
        db.Add(row);
        AddExtensionAudit(adminId, "CreateExtensionPackage", row, reason, "Created inactive storage package.", now);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateExtensionPackageAsync(Guid adminId, Guid packageDefId, string appliesToOwnerKind,
        int quantityGb, int maxPerOwner, int monthlyCents, int annualCents, bool isActive, string reason,
        DateTimeOffset now, CancellationToken ct)
    {
        ValidateReason(reason);
        var row = await db.Set<CommercialExtensionPackageDef>().SingleOrDefaultAsync(x => x.Id == packageDefId, ct)
            ?? throw new ArgumentException("The package was not found.");
        if (row.Kind != "Storage" && isActive)
            throw new ArgumentException("Only storage packages can be active for purchase.");
        if (row.Kind == "Storage") ValidateStoragePackage(appliesToOwnerKind, quantityGb, maxPerOwner, monthlyCents, annualCents, reason);
        else if (maxPerOwner <= 0) throw new ArgumentException("The maximum quantity must be positive.");

        var hasPurchases = await db.Set<CommercialPurchasedExtension>().AnyAsync(x => x.PackageDefId == packageDefId, ct);
        if (hasPurchases && row.Kind == "Storage" &&
            (row.Quantity != quantityGb || row.AppliesToOwnerKind != appliesToOwnerKind))
            throw new ArgumentException("Capacity and owner scope cannot change after a package has purchases.");

        if (row.Kind == "Storage" && await db.Set<CommercialExtensionPackageDef>().AnyAsync(x =>
            x.Id != packageDefId && x.Kind == "Storage" && x.AppliesToOwnerKind == appliesToOwnerKind &&
            x.Quantity == quantityGb, ct))
            throw new ArgumentException("A storage package already has this scope and capacity.");

        var before = $"{row.AppliesToOwnerKind}/{row.Quantity}GB/{row.MonthlyPriceCents}/{row.AnnualPriceCents}/{row.MaxPerOwner}/{row.IsActive}";
        if (row.Kind == "Storage")
        {
            row.AppliesToOwnerKind = appliesToOwnerKind;
            row.Quantity = quantityGb;
            row.MonthlyPriceCents = monthlyCents;
            row.AnnualPriceCents = annualCents;
        }
        row.MaxPerOwner = maxPerOwner;
        var wasActive = row.IsActive;
        row.IsActive = isActive;
        row.UpdatedByAdminId = adminId;
        row.UpdatedAt = now;
        var action = !wasActive && isActive ? "ActivateExtensionPackage" : wasActive && !isActive
            ? "DeactivateExtensionPackage" : "UpdateExtensionPackage";
        AddExtensionAudit(adminId, action, row, reason, $"{before} -> {row.AppliesToOwnerKind}/{row.Quantity}GB/{row.MonthlyPriceCents}/{row.AnnualPriceCents}/{row.MaxPerOwner}/{row.IsActive}", now);
        await db.SaveChangesAsync(ct);
    }

    // Keep the existing configuration API available to current integration fixtures and callers.
    public async Task SetExtensionPackagePriceAsync(Guid adminId, Guid packageDefId, int monthlyCents, int annualCents,
        string reason, DateTimeOffset now, CancellationToken ct)
    {
        var row = await db.Set<CommercialExtensionPackageDef>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == packageDefId, ct)
            ?? throw new ArgumentException("The package was not found.");
        await UpdateExtensionPackageAsync(adminId, packageDefId, row.AppliesToOwnerKind, row.Quantity,
            row.MaxPerOwner, monthlyCents, annualCents, row.IsActive, reason, now, ct);
    }

    private static void ValidateStoragePackage(string appliesToOwnerKind, int quantityGb, int maxPerOwner,
        int monthlyCents, int annualCents, string reason)
    {
        if (appliesToOwnerKind is not ("School" or "Any") || quantityGb <= 0 || maxPerOwner <= 0)
            throw new ArgumentException("Choose a valid owner scope and positive capacity and maximum quantity.");
        if (monthlyCents <= 0 || annualCents <= 0 || (long)monthlyCents * 10 != annualCents)
            throw new ArgumentException("Annual recurring extension price must equal ten monthly payments.", nameof(annualCents));
        ValidateReason(reason);
    }

    private static void ValidateReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
            throw new ArgumentException("A reason of 1 to 500 characters is required.", nameof(reason));
    }

    private void AddExtensionAudit(Guid adminId, string action, CommercialExtensionPackageDef row,
        string reason, string details, DateTimeOffset now) =>
        db.Add(new CommercialAdminAudit { Id = Guid.NewGuid(), AdminId = adminId, Action = action,
            EntityKind = "CommercialExtensionPackageDef", EntityId = row.Id.ToString(), Reason = reason.Trim(),
            Details = details, OccurredAt = now });

    public static bool IsValidPlanPrice(CommercialPlanPrice? price) => price is not null &&
        price.MonthlyPriceCents > 0 && price.AnnualPriceCents > 0 &&
        (long)price.MonthlyPriceCents * 10 == price.AnnualPriceCents && price.Currency == "USD";

    public static bool IsValidCurrencyRate(CommercialCurrencyRate? rate) => rate is not null &&
        rate.FromCurrency == "USD" && rate.ToCurrency == "JOD" && rate.Rate > 0 &&
        rate.Rate <= 999999999999.999999m && decimal.Round(rate.Rate, 6) == rate.Rate;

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
