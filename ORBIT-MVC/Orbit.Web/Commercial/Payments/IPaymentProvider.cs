namespace Orbit.Web.Commercial.Payments;

public enum PaymentOutcome { Succeeded, Pending, Failed, Cancelled }

/// <summary>ChargedAmount/ChargedCurrency/ExchangeRateApplied are only set by a provider that charges in a
/// currency different from the order's own (e.g. JoPACC, which only accepts JOD while ORBIT prices in USD) -
/// they record exactly what was actually sent to the provider, so a later refund or audit never has to recompute
/// a conversion that might drift from what really happened. A same-currency provider (Simulated) leaves all
/// three null.</summary>
public sealed record PaymentChargeResult(PaymentOutcome Outcome, string ProviderReference, string? FailureReason,
    decimal? ChargedAmount = null, string? ChargedCurrency = null, decimal? ExchangeRateApplied = null);

public sealed record PaymentRefundResult(bool Succeeded, string ProviderReference, string? FailureReason);

/// <summary>
/// The one provider-neutral payment contract <see cref="CommercialCheckoutService"/> and
/// <see cref="CommercialRefundService"/> ever talk to. A real gateway (Stripe, PayTabs, etc.) is added later by
/// writing one new class that implements this interface and registering it in place of
/// <see cref="Simulation.SimulatedPaymentProvider"/> - nothing in the checkout, refund or invoice flow changes,
/// because none of them reference the simulated type directly.
///
/// ChargeAsync and RefundAsync must both be idempotent per <paramref name="orderId"/>/reference on the
/// provider's own side (most real gateways support an idempotency-key parameter for exactly this) - the
/// serializable-transaction row lock in CommercialCheckoutService only prevents two LOCAL requests from racing;
/// it cannot stop the provider itself from receiving the same call twice (a network retry, a duplicated
/// webhook). A provider that charges or refunds twice for one idempotency key is not safe to plug in here.
///
/// Asynchronous confirmation (a payment that settles later, e.g. a bank transfer or a redirect-based method)
/// is modelled by returning <see cref="PaymentOutcome.Pending"/> from ChargeAsync; the provider is expected to
/// confirm it later by calling into a provider-specific webhook endpoint that itself calls
/// <see cref="CommercialCheckoutService.ConfirmPendingAsync"/> or a future FailPendingAsync - see
/// <see cref="IPaymentWebhookHandler"/> for the verified-webhook extension point this requires.
/// </summary>
public interface IPaymentProvider
{
    string ProviderName { get; }

    Task<PaymentChargeResult> ChargeAsync(Guid orderId, int amountCents, string currency, CancellationToken ct);

    /// <summary>Executes a refund against a previously succeeded charge. <paramref name="originalProviderReference"/>
    /// is the ProviderReference recorded on the original CommercialPayment, never a client-supplied value.</summary>
    Task<PaymentRefundResult> RefundAsync(Guid orderId, string originalProviderReference, int amountCents,
        string currency, CancellationToken ct);
}

/// <summary>
/// Optional capability a real gateway implements to accept verified asynchronous callbacks (a webhook). Not
/// implemented by the simulated provider on purpose: there is no real gateway to call back from, so
/// CommercialWebhookController refuses every request while <see cref="Simulation.SimulatedPaymentProvider"/> is
/// the registered <see cref="IPaymentProvider"/>, rather than exposing a route that would do nothing real or,
/// worse, something fake that looks real. A real implementation must verify the request's signature/secret
/// itself (provider-specific) before this method is trusted to mutate anything, and must treat a replayed event
/// id as a no-op (idempotent webhook handling) rather than re-applying its effect.
/// </summary>
public interface IPaymentWebhookHandler
{
    /// <summary>Returns false if the request does not verify (wrong/missing signature) - the caller must then
    /// respond without applying any effect. <paramref name="eventId"/> is the provider's own event identifier,
    /// used by the caller to de-duplicate a replayed webhook delivery.</summary>
    bool TryVerifyAndParse(IReadOnlyDictionary<string, string> headers, string rawBody,
        out Guid orderId, out PaymentOutcome outcome, out string eventId);
}
