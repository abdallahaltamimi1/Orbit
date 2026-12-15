using Microsoft.AspNetCore.Mvc;
using Orbit.Web.Commercial;
using Orbit.Web.Commercial.Payments;

namespace Orbit.Web.Controllers;

/// <summary>
/// The verified-webhook extension point a future real payment gateway calls back into. Deliberately anonymous
/// (a real gateway cannot carry an ORBIT login cookie) and deliberately NOT authenticated by anything ORBIT-side
/// - all the security here is the provider's own signature verification inside TryVerifyAndParse, which this
/// action refuses to proceed without. While the registered IPaymentProvider is SimulatedPaymentProvider (today,
/// always), this route always returns 404: there is no real gateway to receive a callback from, and simulating
/// one here would be exactly the kind of fake-looking-real control the task asks never to expose.
/// </summary>
[ApiController]
[Route("commercial/webhooks/{provider}")]
public sealed class CommercialWebhookController(IPaymentProvider paymentProvider, CommercialCheckoutService checkout) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive(string provider, CancellationToken ct)
    {
        if (paymentProvider is not IPaymentWebhookHandler handler || paymentProvider.ProviderName != provider)
            return NotFound();

        using var reader = new StreamReader(Request.Body);
        var rawBody = await reader.ReadToEndAsync(ct);
        var headers = Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString());

        if (!handler.TryVerifyAndParse(headers, rawBody, out var orderId, out var outcome, out _))
            return Unauthorized();

        switch (outcome)
        {
            case PaymentOutcome.Succeeded:
                await checkout.ConfirmPendingAsync(orderId, DateTimeOffset.UtcNow, ct);
                break;
            case PaymentOutcome.Failed or PaymentOutcome.Cancelled:
                await checkout.FailPendingAsync(orderId, $"Webhook reported {outcome}.", DateTimeOffset.UtcNow, ct);
                break;
        }
        return Ok();
    }
}
