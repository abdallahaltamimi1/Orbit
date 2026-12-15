namespace Orbit.Web.Commercial.Payments.Simulation;

/// <summary>
/// Lets a caller that already holds this concrete type (never reachable through the neutral IPaymentProvider
/// abstraction) force the outcome of the very next ChargeAsync call for one order - used only by
/// CommercialSystemChecks and, gated to non-Production environments, the checkout controller's hidden
/// verification control. A real IPaymentProvider implementation has no such method, so there is no code path
/// through which a production request - which only ever resolves IPaymentProvider - could reach this.
/// </summary>
public interface ISimulatedPaymentTestControl
{
    void ForceNextOutcome(Guid orderId, string scenario);
}

/// <summary>
/// The only "payment gateway" this phase builds. It never collects, stores, transmits or even defines a card
/// field - there is nothing resembling card data anywhere in this class. ChargeAsync/RefundAsync are
/// synchronous simulations of what a real provider's API call would return; both are naturally idempotent here
/// because they derive their ProviderReference deterministically from the order id and never consult mutable
/// state, which is the behavior a real provider must also guarantee (via its own idempotency-key support)
/// before it can be swapped in behind <see cref="IPaymentProvider"/>.
/// </summary>
public sealed class SimulatedPaymentProvider : IPaymentProvider, ISimulatedPaymentTestControl
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> _forcedScenarios = new();

    public string ProviderName => "Simulated";

    public void ForceNextOutcome(Guid orderId, string scenario) => _forcedScenarios[orderId] = scenario;

    public Task<PaymentChargeResult> ChargeAsync(Guid orderId, int amountCents, string currency, CancellationToken ct)
    {
        _forcedScenarios.TryRemove(orderId, out var scenario);
        var reference = $"SIM-{orderId:N}".ToUpperInvariant();
        (PaymentOutcome Outcome, string? FailureReason) result = scenario?.ToLowerInvariant() switch
        {
            "pending" => (PaymentOutcome.Pending, null),
            "fail" => (PaymentOutcome.Failed, "Simulated decline for verification."),
            "cancel" => (PaymentOutcome.Cancelled, null),
            _ => (PaymentOutcome.Succeeded, null)
        };
        return Task.FromResult(new PaymentChargeResult(result.Outcome, reference, result.FailureReason));
    }

    public Task<PaymentRefundResult> RefundAsync(Guid orderId, string originalProviderReference, int amountCents,
        string currency, CancellationToken ct)
    {
        var reference = $"SIM-REFUND-{orderId:N}".ToUpperInvariant();
        return Task.FromResult(new PaymentRefundResult(true, reference, null));
    }
}
