using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

/// <summary>
/// The AI credit ledger: one balance per (OwnerKind, OwnerId), included-per-period credits reset without
/// rollover, purchased credits never expire, and included credits are always spent before purchased ones.
/// Deliberately independent of IAiQuotaPolicy/ClosedAiQuotaPolicy - production AI access stays fail-closed by
/// that separate, existing mechanism until the owner decides to wire a credit-aware policy on top of this ledger
/// in a later phase. This class only builds the ledger and its one hard guardrail: <see cref="IsPurchasable"/>
/// is the single place that decides whether a service can ever be charged for or sold - a service with no row in
/// ai.ServicePricing, or IsAvailableForPurchase=false, can never consume or sell credits, full stop.
/// </summary>
public sealed class AiCreditLedgerService(OrbitIdentityContext db)
{
    public async Task<bool> IsPurchasableAsync(string serviceKey, CancellationToken ct)
    {
        var pricing = await db.Set<AiServicePricing>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.ServiceKey == serviceKey, ct);
        return pricing is { IsAvailableForPurchase: true };
    }

    public async Task<AiServicePricing?> ServicePricingAsync(string serviceKey, CancellationToken ct) =>
        await db.Set<AiServicePricing>().AsNoTracking().SingleOrDefaultAsync(x => x.ServiceKey == serviceKey, ct);

    public async Task<IReadOnlyList<AiCreditPackage>> ActivePackagesAsync(CancellationToken ct) =>
        await db.Set<AiCreditPackage>().AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Credits).ToListAsync(ct);

    public async Task<IReadOnlyList<AiServicePricing>> PurchasableServicesAsync(CancellationToken ct) =>
        await db.Set<AiServicePricing>().AsNoTracking()
            .Where(x => x.IsAvailableForPurchase).OrderBy(x => x.ServiceKey).ToListAsync(ct);

    public async Task<(int IncludedRemaining, int PurchasedRemaining, int IncludedPerPeriod)> BalanceAsync(
        string ownerKind, Guid ownerId, DateTimeOffset now, CancellationToken ct)
    {
        var ledger = await GetOrCreateForReadAsync(ownerKind, ownerId, now, ct);
        return (ledger.IncludedRemaining, ledger.PurchasedRemaining, ledger.IncludedPerPeriod);
    }

    /// <summary>Attempts to consume credits for one AI service call. Returns false (and charges nothing) if the
    /// service is not purchasable, or the balance is insufficient - a failed/refused AI call must never be
    /// charged; call this only after the operation is known to have produced a real result.</summary>
    public async Task<bool> TryConsumeAsync(string ownerKind, Guid ownerId, string serviceKey, DateTimeOffset now, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("A serializable transaction is required.");
        var pricing = await db.Set<AiServicePricing>().AsNoTracking().SingleOrDefaultAsync(x => x.ServiceKey == serviceKey, ct);
        if (pricing is not { IsAvailableForPurchase: true }) return false;

        var ledger = await LockLedgerForUpdateAsync(ownerKind, ownerId, now, ct);
        var cost = pricing.CreditsCost;
        if (ledger.IncludedRemaining + ledger.PurchasedRemaining < cost) return false;
        var fromIncluded = Math.Min(ledger.IncludedRemaining, cost);
        var fromPurchased = cost - fromIncluded;
        ledger.IncludedRemaining -= fromIncluded;
        ledger.PurchasedRemaining -= fromPurchased;
        ledger.UpdatedAt = now;
        db.Add(new AiCreditTransaction { Id = Guid.NewGuid(), LedgerId = ledger.Id, Kind = "Consume",
            Amount = -cost, ServiceKey = serviceKey, Reason = $"Consumed for {serviceKey}", OccurredAt = now });
        return true;
    }

    /// <summary>Grants purchased credits after a successful (simulated) payment - called by the checkout service,
    /// never directly by a controller, so credits are only ever added behind a confirmed payment.</summary>
    public async Task GrantPurchasedAsync(string ownerKind, Guid ownerId, int credits, Guid orderId, DateTimeOffset now, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("A serializable transaction is required.");
        var ledger = await LockLedgerForUpdateAsync(ownerKind, ownerId, now, ct);
        ledger.PurchasedRemaining += credits;
        ledger.UpdatedAt = now;
        db.Add(new AiCreditTransaction { Id = Guid.NewGuid(), LedgerId = ledger.Id, Kind = "Purchase",
            Amount = credits, OrderId = orderId, Reason = "AI credit package purchased", OccurredAt = now });
    }

    /// <summary>Claws back purchased credits after a refunded AI-credit-package order. Only ever reduces
    /// PurchasedRemaining (never IncludedRemaining, since included credits were never the thing refunded), and
    /// clamps to what is actually left - a customer who already spent the credits before requesting a refund
    /// cannot be pushed into a negative balance by this.</summary>
    public async Task RevokePurchasedAsync(string ownerKind, Guid ownerId, int credits, Guid orderId, DateTimeOffset now, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("A serializable transaction is required.");
        var ledger = await LockLedgerForUpdateAsync(ownerKind, ownerId, now, ct);
        var revoke = Math.Min(ledger.PurchasedRemaining, credits);
        if (revoke <= 0) return;
        ledger.PurchasedRemaining -= revoke;
        ledger.UpdatedAt = now;
        db.Add(new AiCreditTransaction { Id = Guid.NewGuid(), LedgerId = ledger.Id, Kind = "Refund",
            Amount = -revoke, OrderId = orderId, Reason = "AI credit package refunded", OccurredAt = now });
    }

    private async Task<AiCreditLedger> LockLedgerForUpdateAsync(string ownerKind, Guid ownerId, DateTimeOffset now, CancellationToken ct)
    {
        await db.Database.SqlQuery<int>(
            $"SELECT 1 AS [Value] FROM ai.CreditLedgers WITH (UPDLOCK,HOLDLOCK) WHERE OwnerKind={ownerKind} AND OwnerId={ownerId}")
            .ToListAsync(ct);
        return await GetOrCreateForReadAsync(ownerKind, ownerId, now, ct, tracked: true);
    }

    private async Task<AiCreditLedger> GetOrCreateForReadAsync(string ownerKind, Guid ownerId, DateTimeOffset now,
        CancellationToken ct, bool tracked = false)
    {
        var period = SubscriptionCatalog.UtcMonth(now);
        var query = tracked ? db.Set<AiCreditLedger>() : db.Set<AiCreditLedger>().AsNoTracking();
        var ledger = await query.SingleOrDefaultAsync(x => x.OwnerKind == ownerKind && x.OwnerId == ownerId, ct);
        var included = await IncludedPerPeriodForCurrentPlanAsync(ownerKind, ownerId, now, ct);
        if (ledger is null)
        {
            ledger = new AiCreditLedger
            {
                Id = Guid.NewGuid(), OwnerKind = ownerKind, OwnerId = ownerId,
                IncludedPerPeriod = included, IncludedRemaining = included,
                IncludedPeriodStart = period, PurchasedRemaining = 0, UpdatedAt = now
            };
            if (tracked)
            {
                db.Add(ledger);
                db.Add(new AiCreditTransaction { Id = Guid.NewGuid(), LedgerId = ledger.Id, Kind = "IncludedGrant",
                    Amount = included, Reason = "First-period included grant", OccurredAt = now });
            }
            return ledger;
        }
        if (ledger.IncludedPeriodStart != period)
        {
            // Included credits reset without rollover - this never touches purchased credits.
            ledger.IncludedPerPeriod = included;
            ledger.IncludedRemaining = included;
            ledger.IncludedPeriodStart = period;
            ledger.UpdatedAt = now;
            if (tracked)
                db.Add(new AiCreditTransaction { Id = Guid.NewGuid(), LedgerId = ledger.Id, Kind = "PeriodReset",
                    Amount = included, Reason = "Monthly included-credit reset", OccurredAt = now });
        }
        return ledger;
    }

    /// <summary>Monthly included credits depend on the owner's CURRENT effective plan, not a flat per-role number -
    /// a Teacher Pro gets 1,000, a Teacher Free gets 100; a School Premium's 30,000 is a shared school-level pool,
    /// while a School Free school has no shared pool at all (its teachers each get their own personal allowance
    /// instead); every Student gets 50, since students have no plan tiers.</summary>
    private async Task<int> IncludedPerPeriodForCurrentPlanAsync(string ownerKind, Guid ownerId, DateTimeOffset now, CancellationToken ct)
    {
        if (ownerKind == "Student") return 50;
        if (ownerKind is not ("Teacher" or "School")) return 0;
        var row = await db.Set<OrbitSubscription>().AsNoTracking().SingleOrDefaultAsync(x =>
            ownerKind == "Teacher" ? x.TeacherUserId == ownerId : x.SchoolId == ownerId, ct);
        var plan = SubscriptionCatalog.Effective(row, ownerKind, now);
        return plan.Id switch
        {
            SubscriptionCatalog.TeacherFreeId => 100,
            SubscriptionCatalog.TeacherProId => 1000,
            SubscriptionCatalog.SchoolProId => 30000,
            _ => 0 // School Free: no shared school-level pool: individual teachers use their own personal ledger.
        };
    }
}
