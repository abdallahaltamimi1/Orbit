using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Orbit.Web.Commercial.Payments.Jopacc;

/// <summary>
/// Talks to JoPACC's Payment Initiation Services (PIS) sandbox - only the two operations the reference project
/// (C:\Projects\Jopacc\WebApplication1) actually exercises: initiate a CliQ push payment, and poll its status
/// by messageId. Deliberately does NOT call JoPACC's "confirmation" endpoint, a webhook, or any refund endpoint -
/// none of those have a confirmed contract; see docs/JOPACC-PAYMENT-INTEGRATION-PLAN-2026-12-15.md section 2.
/// Sends only the two headers the reference project actually used. JoPACC's real authentication requirement is
/// unconfirmed, so none is invented here - this is a real, disclosed production blocker, not an oversight.
/// </summary>
public sealed class JopaccApiClient(HttpClient http, IOptions<JopaccOptions> options, ILogger<JopaccApiClient> logger)
{
    public async Task<JopaccInitiationResponse> InitiateAsync(JopaccInitiationRequest request, string idempotencyKey, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, options.Value.InitiationPath)
        {
            Content = JsonContent.Create(request)
        };
        message.Headers.Add("x-interactions-id", idempotencyKey);
        message.Headers.Add("x-idempotency-key", idempotencyKey);
        return await SendAsync<JopaccInitiationResponse>(message, ct);
    }

    public async Task<JopaccStatusResponse> GetStatusAsync(string messageId, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get,
            $"{options.Value.InitiationPath}/{Uri.EscapeDataString(messageId)}");
        // A status check is not a retried mutation, so it gets its own tracing id - there is nothing to make
        // idempotent about reading a status twice.
        message.Headers.Add("x-interactions-id", Guid.NewGuid().ToString("N"));
        return await SendAsync<JopaccStatusResponse>(message, ct);
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage message, CancellationToken ct)
    {
        using var response = await http.SendAsync(message, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            // Full detail stays server-side, in the log, only. The reference project's own CheckoutController
            // relays this same raw body straight back to the browser in an exception message - a real
            // information-disclosure bug this integration must not repeat.
            logger.LogWarning("JoPACC call to {Path} failed with {Status}: {Body}", message.RequestUri, response.StatusCode, body);
            throw new JopaccApiException($"JoPACC returned HTTP {(int)response.StatusCode}.", body);
        }
        logger.LogInformation("JoPACC call to {Path} succeeded: {Body}", message.RequestUri, body);
        try
        {
            return JsonSerializer.Deserialize<T>(body) ?? throw new JopaccApiException("JoPACC returned an empty response body.", body);
        }
        catch (JsonException ex)
        {
            throw new JopaccApiException("JoPACC's response could not be parsed as JSON.", body + " | " + ex.Message);
        }
    }
}
