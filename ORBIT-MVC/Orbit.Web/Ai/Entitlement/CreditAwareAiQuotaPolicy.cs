using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Commercial;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Entitlement;

/// <summary>
/// Entitlement policy: a DECORATOR, not a replacement, of whatever <see cref="IAiQuotaPolicy"/> would otherwise
/// be registered (<c>ClosedAiQuotaPolicy</c> in production, <c>DevelopmentAiAccess</c>, <c>VerificationQuotaPolicy</c>
/// or <c>BoundedVerificationQuotaPolicy</c> for real-model verification). <paramref name="inner"/> is always
/// consulted FIRST and must say yes before credits are even considered - this is what guarantees an unmapped
/// task (no <see cref="EducationalTaskServiceKeys"/> entry, so credits never apply to it at all) still cannot
/// bypass whatever abuse/rate/environment control <paramref name="inner"/> enforces: it gets exactly the same
/// answer <paramref name="inner"/> would have given on its own, never more permissive. On top of that, for a
/// task that DOES map to a priced AI service, the caller must also belong to a billable owner (Student/Teacher/
/// School - never a platform Admin, who is never a payer per the approved commercial model) with enough
/// included-or-purchased credit balance.
///
/// Registered only via <see cref="CreditAwareAiSetup"/>, which restricts it to the isolated
/// <c>AreaMigrationTest</c> environment, the same safety rule <see cref="VerificationAiSetup"/> already uses.
/// It is a singleton (matching every other <see cref="IAiQuotaPolicy"/> registration) that opens its own DI
/// scope per call to reach the scoped <see cref="AiCreditLedgerService"/>/<see cref="OrbitIdentityContext"/>.
///
/// <see cref="TryConsumeAsync"/> only CHECKS - it never debits. A real debit happens only in
/// <see cref="ConfirmSuccessfulUseAsync"/>, called by the AI service after it has independently verified the
/// model produced a real, grounded, cited answer. This split exists because the engine must be asked before it
/// runs (cost/abuse control, "resource limits from day one"), while a credit must never be spent on a failed,
/// ungrounded, timed-out or cancelled attempt (see docs/AI-COMMERCIAL-INTEGRATION-PLAN-2026-12-15.md and
/// docs/FUNCTIONAL-BACKEND-AUDIT.md F04's acceptance criteria: "failures do not charge").
/// </summary>
public sealed class CreditAwareAiQuotaPolicy(IAiQuotaPolicy inner, IServiceScopeFactory scopes, AiFeatureGate feature)
    : IAiQuotaPolicy, IAiUsageConfirmation
{
    public async Task<bool> TryConsumeAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
    {
        // Delegate FIRST: whatever abuse/rate/environment control the wrapped policy enforces still applies to
        // every task, mapped or not - credits can only ever narrow access further, never widen it.
        if (!await inner.TryConsumeAsync(principal, task, ct)) return false;
        if (!feature.IsEnabled) return false; // defensive duplicate of what Closed/every other inner policy already enforces
        if (!Guid.TryParse(principal.UserId, out _)) return false;
        if (principal.Role is AiRole.Anonymous) return false;

        var serviceKey = EducationalTaskServiceKeys.ServiceKeyFor(task);
        if (serviceKey is null) return true; // not a priced service - unaffected by credits, same as before this policy existed
        if (!TryOwner(principal, out var ownerKind, out var ownerId)) return true; // Admin: never billed, never blocked by credits

        await using var scope = scopes.CreateAsyncScope();
        var credits = scope.ServiceProvider.GetRequiredService<AiCreditLedgerService>();
        var pricing = await credits.ServicePricingAsync(serviceKey, ct);
        if (pricing is not { IsAvailableForPurchase: true }) return true; // priced service not yet sellable - same as unmapped
        var (includedRemaining, purchasedRemaining, _) = await credits.BalanceAsync(ownerKind, ownerId, DateTimeOffset.UtcNow, ct);
        return includedRemaining + purchasedRemaining >= pricing.CreditsCost;
    }

    public async Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
    {
        var serviceKey = EducationalTaskServiceKeys.ServiceKeyFor(task);
        if (serviceKey is null) return;
        if (!TryOwner(principal, out var ownerKind, out var ownerId)) return;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var credits = scope.ServiceProvider.GetRequiredService<AiCreditLedgerService>();
        // A short, model-free transaction: the (possibly slow) model call already finished before this runs.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // TryConsumeAsync can legitimately return false here (a balance that was sufficient at the pre-check
        // may have been spent by a concurrent request since) - that is a real race, not a bug: the AI answer
        // already happened and is still returned to the user, but this one use goes unbilled rather than ever
        // pushing a balance negative or retroactively failing an answer the person already received.
        await credits.TryConsumeAsync(ownerKind, ownerId, serviceKey, DateTimeOffset.UtcNow, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Maps an AI role to the commercial ledger's owner model. Mirrors the one already-approved
    /// convention (<c>AiCreditLedgerService.IncludedPerPeriodForCurrentPlanAsync</c>, <c>CommercialOrderService.
    /// CreateAiCreditOrderAsync</c>): a Student or Teacher has their own personal ledger; a School manager draws
    /// from the school's shared pool; a platform Admin is never a billed owner.</summary>
    private static bool TryOwner(AiPrincipal principal, out string ownerKind, out Guid ownerId)
    {
        ownerId = default;
        switch (principal.Role)
        {
            case AiRole.Student when Guid.TryParse(principal.UserId, out ownerId):
                ownerKind = "Student"; return true;
            case AiRole.Teacher when Guid.TryParse(principal.UserId, out ownerId):
                ownerKind = "Teacher"; return true;
            case AiRole.SchoolAdmin when Guid.TryParse(principal.SchoolId, out ownerId):
                ownerKind = "School"; return true;
            default:
                ownerKind = "";
                return false;
        }
    }
}
