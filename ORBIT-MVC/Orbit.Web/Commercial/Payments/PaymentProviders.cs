namespace Orbit.Web.Commercial.Payments;

/// <summary>
/// Every payment provider this running application offers, in the configured order. The first one is the default.
/// A payment is always continued, confirmed or refunded by the provider recorded on it (see <see cref="Find"/>),
/// never by whichever provider happens to be first today.
/// </summary>
public sealed class PaymentProviders(IEnumerable<IPaymentProvider> registered)
{
    public IReadOnlyList<IPaymentProvider> All { get; } = registered.ToList();

    public IPaymentProvider Default => All[0];

    public IPaymentProvider? Find(string? providerName) => All.FirstOrDefault(x => x.ProviderName == providerName);
}

public enum RedirectPaymentStage
{
    /// <summary>The buyer still has to approve on the provider's own page.</summary>
    AwaitingApproval,
    /// <summary>Approved by the buyer, not captured: no money has moved yet.</summary>
    Approved,
    /// <summary>The provider reports a completed capture. Still has to be verified against the order.</summary>
    Captured,
    /// <summary>Captured, but the provider is holding or reviewing it.</summary>
    CapturePending,
    /// <summary>The capture was refused and no money moved.</summary>
    Declined,
    /// <summary>The provider no longer knows this payment (it expired without being approved).</summary>
    Expired
}

/// <summary>What the provider itself says about one payment right now.</summary>
public sealed record RedirectPaymentState(RedirectPaymentStage Stage, string RawStatus, string? ApprovalUrl = null,
    string? CaptureId = null, decimal? CapturedAmount = null, string? CapturedCurrency = null, string? OrderReference = null);

/// <summary>
/// A provider whose buyer pays on the provider's own page and is then sent back (PayPal). ChargeAsync only opens the
/// payment and returns Pending; the money moves in <see cref="CaptureAsync"/>, which is called by ORBIT's server after
/// the buyer approved. CommercialCheckoutService.SettleRedirectAsync is the only caller that can complete one.
/// </summary>
public interface IRedirectPaymentProvider : IPaymentProvider
{
    Task<RedirectPaymentState> GetStateAsync(string providerReference, CancellationToken ct);

    /// <summary>Captures an approved payment and returns the state read back from the provider afterwards.</summary>
    Task<RedirectPaymentState> CaptureAsync(string providerReference, CancellationToken ct);
}

/// <summary>The provider could not be reached or gave an unusable answer. Nothing may be concluded from it.</summary>
public sealed class PaymentProviderUnreachableException(string message, Exception? inner = null) : Exception(message, inner);
