using Microsoft.Extensions.Options;

namespace Orbit.Web.Commercial.Payments.Jopacc;

/// <summary>
/// The JoPACC Sandbox IPaymentProvider. Only ever wired in when configuration sets
/// Orbit:Commercial:PaymentProvider = "JopaccSandbox" (never the default - see CommercialServiceRegistration),
/// and that registration itself refuses to run in Production. Every design choice below follows directly from
/// what Phase 1's audit of C:\Projects\Jopacc actually confirmed, not from guessing what a real gateway
/// "usually" does - see docs/JOPACC-PAYMENT-INTEGRATION-PLAN-2026-12-15.md for the full reasoning:
///
///  - ChargeAsync ALWAYS returns Pending, never Succeeded. A CliQ push payment needs the customer to approve a
///    notification in their own banking app after initiation - acceptance by JoPACC only means the request was
///    received, not that money moved (the reference project's own response explicitly flags this with
///    settlementVerified:false). Only JopaccPendingPaymentReconciler plus an Admin's own manual decision can
///    ever move a JoPACC payment on to Succeeded - see that class's doc comment for why it is the Admin, not
///    automatic logic, that decides.
///  - RefundAsync always fails cleanly with an explicit reason. Nothing in the reference project calls, or even
///    exercises, any refund/reversal endpoint, so JoPACC's refund capability (if any) is unconfirmed - inventing
///    one would break the approval this phase was built under.
///  - IPaymentWebhookHandler is NOT implemented. JoPACC's webhook contract (if any) is unconfirmed, and
///    CommercialWebhookController's own doc comment already warns against exposing "something fake that looks
///    real" - so that route keeps returning 404 for this provider, exactly as it already does for Simulated.
///  - The idempotency key sent to JoPACC is deterministic (derived from orderId), not a fresh GUID per call like
///    the reference project's own usage - so a network-level retry of the same logical charge reaches JoPACC
///    with the same key every time, which IPaymentProvider's own interface doc requires of any real provider.
/// </summary>
public sealed class JopaccSandboxPaymentProvider(
    JopaccApiClient api, CommercialCurrencyRateService rates, ILogger<JopaccSandboxPaymentProvider> logger) : IPaymentProvider
{
    public string ProviderName => "JopaccSandbox";

    public async Task<PaymentChargeResult> ChargeAsync(Guid orderId, int amountCents, string currency, CancellationToken ct)
    {
        var idempotencyKey = DeterministicKey(orderId);
        var rate = await rates.GetRateAsync(currency, "JOD", ct);
        if (!CommercialAdminConfigService.IsValidCurrencyRate(rate) || rate is null)
            throw new InvalidOperationException(
                $"No admin-configured exchange rate from {currency} to JOD exists yet. An Admin must set one " +
                "(Admin > Commercial > Payments) before a JoPACC charge can be attempted.");
        var jodAmount = CommercialCurrencyRateService.ConvertAndRound(amountCents, rate.Rate);

        var request = new JopaccInitiationRequest
        {
            GroupHeader = new JopaccGroupHeader
            {
                TotalTrxAmount = new JopaccAmount { Amount = jodAmount, Currency = "JOD" }
            },
            InstructionsInfo =
            [
                new JopaccInstructionInfo
                {
                    TrxAmount = new JopaccAmount { Amount = jodAmount, Currency = "JOD" },
                    Identifications = new JopaccIdentifications { EndToEnd = $"ORBIT-{idempotencyKey}" },
                    RemittanceInformation = new JopaccRemittanceInformation { Unstructured = [$"ORBIT order {orderId}"] }
                }
            ]
        };

        try
        {
            var response = await api.InitiateAsync(request, idempotencyKey, ct);
            if (string.IsNullOrEmpty(response.MessageId))
                throw new JopaccApiException("JoPACC did not return a messageId.", "");
            // Always Pending - see the class doc comment above. messageId becomes ProviderReference, the
            // correlation key the reconciliation job (and any later refund attempt) will use to ask JoPACC
            // about this exact payment again.
            return new PaymentChargeResult(PaymentOutcome.Pending, response.MessageId, null,
                jodAmount, "JOD", rate.Rate);
        }
        catch (JopaccApiException ex)
        {
            // Full provider detail is already logged server-side inside JopaccApiClient. Only this generic,
            // safe message is ever returned - it eventually reaches CommercialPayment.FailureReason, which is
            // only ever shown to the order's own owner, never to an unrelated party, but still should not carry
            // raw provider internals (the reference project's own code leaks exactly this - not copied here).
            logger.LogError(ex, "JoPACC initiation failed for order {OrderId}", orderId);
            return new PaymentChargeResult(PaymentOutcome.Failed, "", "The payment provider could not be reached. Please try again.");
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            // No answer at all: record nothing, so the order stays open. A retry reaches JoPACC with the same idempotency key.
            throw new PaymentProviderUnreachableException("JoPACC could not be reached.", ex);
        }
    }

    public Task<PaymentRefundResult> RefundAsync(Guid orderId, string originalProviderReference, int amountCents,
        string currency, CancellationToken ct) =>
        Task.FromResult(new PaymentRefundResult(false, "",
            "JoPACC's refund/reversal capability is not yet documented or confirmed. This refund must be " +
            "processed manually outside ORBIT until JoPACC's real refund API is confirmed."));

    /// <summary>orderId itself, as lowercase hex with no dashes - stable across retries of the SAME order,
    /// unlike the reference project's fresh-GUID-per-call header, so a network retry reaches JoPACC with the
    /// same key every time.</summary>
    internal static string DeterministicKey(Guid orderId) => orderId.ToString("N");
}
