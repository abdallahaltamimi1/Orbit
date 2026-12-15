using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// The one place that actually mutates a Teacher/School's Subscriptions row to grant, extend or revert Pro.
/// Extracted from AdminSubscriptionActionsController (which still does the HTTP-level validation, owner locking
/// and its own SubscriptionAdminAudit write) so the new self-service checkout flow can activate a plan the exact
/// same way an Admin does, instead of a second, divergent copy of this logic.
///
/// Callers MUST already be inside a Serializable transaction with the owner row locked (UPDLOCK,HOLDLOCK) before
/// calling either method here - this class does not lock anything itself, by design, so both call sites keep
/// full control over exactly when the lock is taken.
/// </summary>
public sealed class SubscriptionActivationService(OrbitIdentityContext db)
{
    public sealed record ActivationResult(OrbitSubscription Row, string Action, string PreviousPlanId, DateTimeOffset? PreviousExpiry);

    public async Task<ActivationResult> ActivateOrExtendAsync(string ownerKind, Guid ownerId,
        ProDuration duration, DateTimeOffset now, CancellationToken ct)
    {
        if (ownerKind is not ("Teacher" or "School")) throw new ArgumentOutOfRangeException(nameof(ownerKind));
        var row = await db.Set<OrbitSubscription>().SingleOrDefaultAsync(x =>
            ownerKind == "Teacher" ? x.TeacherUserId == ownerId : x.SchoolId == ownerId, ct);
        var previousPlan = row?.PlanId ?? SubscriptionCatalog.FreeId(ownerKind);
        var previousExpiry = row?.ProExpiresAt;
        var wasActivePro = row is not null && SubscriptionCatalog.Effective(row, ownerKind, now).Id ==
            (ownerKind == "Teacher" ? SubscriptionCatalog.TeacherProId : SubscriptionCatalog.SchoolProId);
        var action = wasActivePro ? "Extend" : previousPlan == SubscriptionCatalog.FreeId(ownerKind) ? "Activate" : "Reactivate";
        var start = wasActivePro && previousExpiry > now ? previousExpiry!.Value : now;
        var newExpiry = SubscriptionCatalog.ProExpiration(start, duration);
        if (row is null)
        {
            row = new OrbitSubscription
            {
                Id = Guid.NewGuid(), OwnerKind = ownerKind,
                TeacherUserId = ownerKind == "Teacher" ? ownerId : null,
                SchoolId = ownerKind == "School" ? ownerId : null, CreatedAt = now
            };
            db.Add(row);
        }
        row.PlanId = ownerKind == "Teacher" ? SubscriptionCatalog.TeacherProId : SubscriptionCatalog.SchoolProId;
        row.ProActivatedAt = wasActivePro ? row.ProActivatedAt : now;
        row.ProExpiresAt = newExpiry;
        row.UpdatedAt = now;
        return new ActivationResult(row, action, previousPlan, previousExpiry);
    }

    public async Task<ActivationResult?> DowngradeAsync(string ownerKind, Guid ownerId, DateTimeOffset now, CancellationToken ct)
    {
        if (ownerKind is not ("Teacher" or "School")) throw new ArgumentOutOfRangeException(nameof(ownerKind));
        var row = await db.Set<OrbitSubscription>().SingleOrDefaultAsync(x =>
            ownerKind == "Teacher" ? x.TeacherUserId == ownerId : x.SchoolId == ownerId, ct);
        if (row is null || row.PlanId is not (SubscriptionCatalog.TeacherProId or SubscriptionCatalog.SchoolProId))
            return null;
        var previousPlan = row.PlanId;
        var previousExpiry = row.ProExpiresAt;
        row.PlanId = SubscriptionCatalog.FreeId(ownerKind);
        row.ProActivatedAt = null;
        row.ProExpiresAt = null;
        row.UpdatedAt = now;
        return new ActivationResult(row, "Downgrade", previousPlan, previousExpiry);
    }
}
