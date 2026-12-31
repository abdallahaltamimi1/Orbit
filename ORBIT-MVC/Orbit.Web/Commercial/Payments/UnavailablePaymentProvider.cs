namespace Orbit.Web.Commercial.Payments;

/// <summary>
/// The payment provider used when no real gateway is configured outside development (see
/// <see cref="PaymentProviderSelection"/>). It never charges and never approves anything.
///
/// CommercialCheckoutService refuses to start a payment while this provider is registered, before any database
/// row is written, so ChargeAsync is normally never reached. It still throws instead of returning a result, as a
/// second safety net: no code path can turn "payments are switched off" into a recorded payment.
/// Null Object pattern: callers keep depending on IPaymentProvider and need no special "no provider" branch to
/// stay safe.
/// </summary>
public sealed class UnavailablePaymentProvider : IPaymentProvider
{
    public string ProviderName => PaymentProviderSelection.Unavailable;

    public Task<PaymentChargeResult> ChargeAsync(Guid orderId, int amountCents, string currency, CancellationToken ct) =>
        throw new InvalidOperationException(CommercialCheckoutService.OnlinePaymentUnavailableMessage);

    public Task<PaymentRefundResult> RefundAsync(Guid orderId, string originalProviderReference, int amountCents,
        string currency, CancellationToken ct) =>
        Task.FromResult(new PaymentRefundResult(false, "",
            "No payment provider is configured, so no refund can be executed automatically."));
}
