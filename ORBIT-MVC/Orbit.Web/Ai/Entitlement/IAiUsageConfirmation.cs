using Orbit.Ai.Rag;
using Orbit.Ai.Security;

namespace Orbit.Web.Ai.Entitlement;

/// <summary>
/// The other half of AI entitlement, deliberately separate from <c>IAiQuotaPolicy.TryConsumeAsync</c> (which
/// runs BEFORE the model is called, to protect against unbounded model invocation - see AGENTS.md "resource
/// limits from day one"). A caller must call this only after it has independently confirmed the AI call
/// produced a real, usable result (grounded, cited) - never on a failed, ungrounded, timed-out or cancelled
/// attempt. This is what actually charges AI credits, exactly once, per successful call - never a pre-charge,
/// because a failed/refused AI call must never be charged (ORBIT-MVC/docs/AI-COMMERCIAL-INTEGRATION-PLAN-2026-12-15.md,
/// ORBIT-MVC/docs/FUNCTIONAL-BACKEND-AUDIT.md F04).
/// </summary>
public interface IAiUsageConfirmation
{
    Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default);
}

/// <summary>The default, always-safe implementation: does nothing. Registered unless credit-aware entitlement
/// is explicitly turned on (see <see cref="CreditAwareAiSetup"/>), so every AI service can depend on
/// <see cref="IAiUsageConfirmation"/> unconditionally without caring whether credits are wired up yet.</summary>
public sealed class NullAiUsageConfirmation : IAiUsageConfirmation
{
    public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) =>
        Task.CompletedTask;
}
