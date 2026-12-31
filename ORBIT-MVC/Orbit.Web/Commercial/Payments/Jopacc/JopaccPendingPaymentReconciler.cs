using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial.Payments.Jopacc;

/// <summary>
/// Keeps every JoPACC payment stuck in "Pending" up to date with what JoPACC's status endpoint most recently
/// said, and lets a stuck one expire cleanly - it never, by itself, resolves a payment to Succeeded. JoPACC's
/// real status vocabulary is not documented (docs/JOPACC-PAYMENT-INTEGRATION-PLAN-2026-12-15.md section 2), so
/// guessing which string means "paid" would be exactly the kind of invented settlement logic this phase's
/// approval forbids. Instead, this only records what was observed (CommercialPayment.LastObservedProviderStatus/
/// LastObservedAt) so an Admin can read it directly (Admin &gt; Commercial &gt; Payments) and make the actual
/// Succeeded/Failed decision themselves - that manual decision is the "independently verified settlement" the
/// task requires, in the only honest form available before JoPACC's real status values are confirmed.
/// </summary>
public sealed class JopaccPendingPaymentReconciler(
    OrbitIdentityContext db, JopaccApiClient api, CommercialCheckoutService checkout,
    IOptions<JopaccOptions> options, ILogger<JopaccPendingPaymentReconciler> logger)
{
    public async Task ReconcileOnceAsync(DateTimeOffset now, CancellationToken ct)
    {
        var pending = await db.Set<CommercialPayment>()
            .Where(x => x.Provider == "JopaccSandbox" && x.Status == "Pending")
            .ToListAsync(ct);

        foreach (var payment in pending)
        {
            var expiresAt = payment.CreatedAt.AddMinutes(options.Value.PendingPaymentExpiryMinutes);
            if (now >= expiresAt)
            {
                // A safe, conservative action only: expiring a stuck payment never activates anything - it
                // just lets it fail cleanly instead of sitting Pending forever. The last observed status
                // (recorded below, on an earlier pass) stays on the row for an Admin to review afterwards.
                await checkout.FailPendingAsync(payment.OrderId,
                    $"Expired: no settlement observed from JoPACC within {options.Value.PendingPaymentExpiryMinutes} minutes. " +
                    $"Last observed status: {payment.LastObservedProviderStatus ?? "(none)"}.", now, ct);
                continue;
            }
            try
            {
                var status = await api.GetStatusAsync(payment.ProviderReference, ct);
                payment.LastObservedProviderStatus = status.TotalResult ?? "(JoPACC's response had no totalResult field)";
                payment.LastObservedAt = now;
                await db.SaveChangesAsync(ct);
            }
            catch (JopaccApiException ex)
            {
                // A failed status check does not fail the payment itself - JoPACC might just be briefly
                // unreachable. It will be retried on the next reconciliation pass, until expiry.
                logger.LogWarning(ex, "Could not poll JoPACC status for order {OrderId}", payment.OrderId);
            }
        }
    }
}
