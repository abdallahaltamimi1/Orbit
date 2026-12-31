using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

/// <summary>
/// The self-service "cancel automatic renewal" / "resume automatic renewal" control for a Teacher/School Pro
/// plan - backs CommercialAutoRenewPreferences, a table that existed since the original commercial migration but
/// had no service reading or writing it until now. Per the approved policy (§7: "automatic renewal that requires
/// the customer's authorization, and a customer-initiated way to cancel automatic renewal" / "a cancelled
/// subscription keeps full access until the paid period actually ends"), cancelling renewal never cuts access
/// short - SubscriptionCatalog.Effective() already reverts to the free plan only once ProExpiresAt actually
/// passes, independently of this flag. This phase has no automated recurring-billing job (renewal today is the
/// customer's own "Renew now" purchase, same as any other order), so this flag is the customer's recorded
/// decision for when that job is built later - it is read, not yet enforced, which is accurate: there is no
/// renewal attempt anywhere today for it to block.
/// </summary>
public sealed class CommercialSubscriptionLifecycleService(OrbitIdentityContext db)
{
    public async Task<bool> IsAutoRenewEnabledAsync(string ownerKind, Guid ownerId, CancellationToken ct)
    {
        var row = await db.Set<CommercialAutoRenewPreference>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.OwnerKind == ownerKind && x.OwnerId == ownerId, ct);
        return row?.AutoRenew ?? true;
    }

    public async Task SetAutoRenewAsync(string ownerKind, Guid ownerId, bool autoRenew, DateTimeOffset now, CancellationToken ct)
    {
        if (ownerKind is not ("Teacher" or "School")) throw new ArgumentOutOfRangeException(nameof(ownerKind));
        var row = await db.Set<CommercialAutoRenewPreference>()
            .SingleOrDefaultAsync(x => x.OwnerKind == ownerKind && x.OwnerId == ownerId, ct);
        if (row is null)
        {
            row = new CommercialAutoRenewPreference { OwnerKind = ownerKind, OwnerId = ownerId };
            db.Add(row);
        }
        row.AutoRenew = autoRenew;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }
}
