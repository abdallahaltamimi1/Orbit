using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Orbit.Web.Commercial.Payments.PayPal;

/// <summary>
/// PayPal Sandbox through Orders v2, intent CAPTURE.
///   1. ChargeAsync opens a PayPal order for the exact server-side total and returns Pending. No money moves.
///   2. The buyer approves on PayPal's own page; ORBIT never sees a card or a PayPal password.
///   3. CaptureAsync takes the money, then the order is read again from PayPal, and only that second answer is used.
/// The comparison with ORBIT's order (amount, currency, order id) is made in CommercialCheckoutService.
/// </summary>
public sealed class PayPalSandboxPaymentProvider(PayPalApiClient api, IOptions<PayPalOptions> options) : IRedirectPaymentProvider
{
    public string ProviderName => PaymentProviderSelection.PayPalSandbox;

    public async Task<PaymentChargeResult> ChargeAsync(Guid orderId, int amountCents, string currency, CancellationToken ct)
    {
        var site = options.Value.PublicBaseUrl.TrimEnd('/');
        var reply = await api.PostAsync("/v2/checkout/orders", new
        {
            intent = "CAPTURE",
            purchase_units = new[]
            {
                new { custom_id = orderId.ToString("D"), description = "ORBIT subscription", amount = Amount(amountCents, currency) }
            },
            payment_source = new
            {
                paypal = new
                {
                    experience_context = new
                    {
                        brand_name = "ORBIT", shipping_preference = "NO_SHIPPING", user_action = "PAY_NOW",
                        return_url = $"{site}/commercial/checkout/{orderId:D}/paypal-return",
                        cancel_url = $"{site}/commercial/checkout/{orderId:D}/result"
                    }
                }
            }
        }, $"c-{orderId:N}", ct); // the same ORBIT order always reaches PayPal with the same key
        if (!reply.Ok || PayPalApiClient.Text(reply.Body, "id") is not { Length: > 0 and <= 64 } id)
            throw new PaymentProviderUnreachableException($"PayPal did not open the payment ({reply.Issue ?? "no order id"}).");
        return new PaymentChargeResult(PaymentOutcome.Pending, id, null);
    }

    public async Task<RedirectPaymentState> GetStateAsync(string providerReference, CancellationToken ct)
    {
        var reply = await api.GetAsync($"/v2/checkout/orders/{Uri.EscapeDataString(providerReference)}", ct);
        if (reply.Status == HttpStatusCode.NotFound) return new RedirectPaymentState(RedirectPaymentStage.Expired, "NOT_FOUND");
        if (!reply.Ok) throw new PaymentProviderUnreachableException($"PayPal did not report the payment ({reply.Issue}).");
        return Read(reply.Body);
    }

    public async Task<RedirectPaymentState> CaptureAsync(string providerReference, CancellationToken ct)
    {
        // A CAPTURE order can only be captured once on PayPal's side, so a repeated call can never charge twice.
        await api.PostAsync($"/v2/checkout/orders/{Uri.EscapeDataString(providerReference)}/capture", new { }, Guid.NewGuid().ToString("D"), ct);
        // Whatever that call answered (done, already captured, declined), the order read back from PayPal is what counts.
        var state = await GetStateAsync(providerReference, ct);
        // Still not captured right after a capture attempt: the buyer has to choose another way to pay on PayPal's page.
        return state.Stage == RedirectPaymentStage.Approved ? state with { Stage = RedirectPaymentStage.AwaitingApproval } : state;
    }

    public async Task<PaymentRefundResult> RefundAsync(Guid orderId, string originalProviderReference, int amountCents, string currency, CancellationToken ct)
    {
        try
        {
            var reply = await api.PostAsync($"/v2/payments/captures/{Uri.EscapeDataString(originalProviderReference)}/refund",
                new { amount = Amount(amountCents, currency) }, $"r-{orderId:N}", ct);
            var status = PayPalApiClient.Text(reply.Body, "status");
            return reply.Ok && status is "COMPLETED" or "PENDING" && PayPalApiClient.Text(reply.Body, "id") is { Length: > 0 } id
                ? new PaymentRefundResult(true, id, null)
                : new PaymentRefundResult(false, "", reply.Issue ?? status ?? "PayPal did not confirm the refund.");
        }
        catch (PaymentProviderUnreachableException ex) { return new PaymentRefundResult(false, "", ex.Message); }
    }

    private static object Amount(int cents, string currency) =>
        new { currency_code = currency, value = (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture) };

    private RedirectPaymentState Read(JsonElement order)
    {
        var status = PayPalApiClient.Text(order, "status") ?? "UNKNOWN";
        var unit = First(order, "purchase_units");
        var capture = unit is { } u && u.TryGetProperty("payments", out var payments) ? First(payments, "captures") : null;
        if (capture is { } taken)
        {
            var captureStatus = PayPalApiClient.Text(taken, "status") ?? "UNKNOWN";
            var amount = taken.TryGetProperty("amount", out var a) ? a : default;
            var stage = captureStatus switch
            {
                "COMPLETED" when status == "COMPLETED" => RedirectPaymentStage.Captured,
                "DECLINED" or "FAILED" => RedirectPaymentStage.Declined,
                _ => RedirectPaymentStage.CapturePending
            };
            return new RedirectPaymentState(stage, $"{status}/{captureStatus}", null, PayPalApiClient.Text(taken, "id"),
                decimal.TryParse(PayPalApiClient.Text(amount, "value"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null,
                PayPalApiClient.Text(amount, "currency_code"), PayPalApiClient.Text(unit!.Value, "custom_id"));
        }
        return status switch
        {
            "APPROVED" => new RedirectPaymentState(RedirectPaymentStage.Approved, status, ApprovalUrl(order)),
            "VOIDED" => new RedirectPaymentState(RedirectPaymentStage.Expired, status),
            "COMPLETED" => new RedirectPaymentState(RedirectPaymentStage.CapturePending, status),
            _ => new RedirectPaymentState(RedirectPaymentStage.AwaitingApproval, status, ApprovalUrl(order))
        };
    }

    /// <summary>PayPal's own approval page. An address on any other host is dropped, so this can never become an open redirect.</summary>
    private string? ApprovalUrl(JsonElement order)
    {
        if (!order.TryGetProperty("links", out var links) || links.ValueKind != JsonValueKind.Array) return null;
        foreach (var link in links.EnumerateArray())
            if (PayPalApiClient.Text(link, "rel") is "payer-action" or "approve" &&
                Uri.TryCreate(PayPalApiClient.Text(link, "href"), UriKind.Absolute, out var url) &&
                (url.Scheme == Uri.UriSchemeHttps && url.Host == "www.sandbox.paypal.com" ||
                 !string.IsNullOrWhiteSpace(options.Value.TestApiBaseUrl) && url.Authority == options.Value.ApiBase.Authority))
                return url.AbsoluteUri;
        return null;
    }

    private static JsonElement? First(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var list) &&
        list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0 ? list[0] : null;
}
