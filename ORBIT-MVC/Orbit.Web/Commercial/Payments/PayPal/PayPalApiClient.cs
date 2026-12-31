using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Orbit.Web.Commercial.Payments.PayPal;

/// <summary>The short-lived PayPal access token, kept in memory only and shared between requests.</summary>
public sealed class PayPalTokenCache
{
    private sealed record Entry(string Token, DateTimeOffset ExpiresAt);
    private volatile Entry? _entry;

    public string? Current(DateTimeOffset now) => _entry is { } entry && now < entry.ExpiresAt ? entry.Token : null;
    public void Set(string token, DateTimeOffset expiresAt) => _entry = new Entry(token, expiresAt);
    public void Clear() => _entry = null;
}

public sealed record PayPalReply(HttpStatusCode Status, JsonElement Body, string? Issue)
{
    public bool Ok => (int)Status is >= 200 and < 300;
}

/// <summary>PayPal REST calls (Orders v2 and capture refunds). Logs the status, PayPal's issue name and its debug id, never a
/// token, a credential or a response body.</summary>
public sealed class PayPalApiClient(HttpClient http, IOptions<PayPalOptions> options, PayPalTokenCache tokens, ILogger<PayPalApiClient> logger)
{
    public Task<PayPalReply> GetAsync(string path, CancellationToken ct) => SendAsync(HttpMethod.Get, path, null, null, ct);

    public Task<PayPalReply> PostAsync(string path, object body, string requestId, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, path, body, requestId, ct);

    private async Task<PayPalReply> SendAsync(HttpMethod method, string path, object? body, string? requestId, CancellationToken ct)
    {
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                using var message = new HttpRequestMessage(method, path);
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
                if (requestId is not null) message.Headers.Add("PayPal-Request-Id", requestId);
                if (method == HttpMethod.Post) message.Headers.Add("Prefer", "return=representation");
                if (body is not null) message.Content = JsonContent.Create(body);
                using var response = await http.SendAsync(message, ct);
                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) { tokens.Clear(); continue; }

                var reply = await ReadAsync(response, ct);
                if (!reply.Ok)
                    logger.LogWarning("PayPal {Method} answered {Status}, issue {Issue}, debug id {DebugId}", method, (int)reply.Status, reply.Issue, Text(reply.Body, "debug_id"));
                if ((int)reply.Status >= 500 || reply.Status is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests)
                    throw new PaymentProviderUnreachableException($"PayPal answered HTTP {(int)reply.Status}.");
                return reply;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new PaymentProviderUnreachableException("PayPal could not be reached.", ex);
        }
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (tokens.Current(now) is { } cached) return cached;
        using var message = new HttpRequestMessage(HttpMethod.Post, "/v1/oauth2/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials" })
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes($"{options.Value.ClientId}:{options.Value.Secret}")));
        using var response = await http.SendAsync(message, ct);
        var reply = await ReadAsync(response, ct);
        if (!reply.Ok || Text(reply.Body, "access_token") is not { Length: > 0 } token)
        {
            logger.LogError("PayPal Sandbox refused the configured credentials (HTTP {Status})", (int)reply.Status);
            throw new PaymentProviderUnreachableException("PayPal did not accept ORBIT's credentials.");
        }
        var seconds = reply.Body.TryGetProperty("expires_in", out var life) && life.TryGetInt32(out var value) ? value : 300;
        tokens.Set(token, now.AddSeconds(Math.Max(0, seconds - 60)));
        return token;
    }

    private static async Task<PayPalReply> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var raw = await response.Content.ReadAsStringAsync(ct);
        JsonElement body;
        // An error page that is not JSON still has to be reported by its status code.
        try { body = JsonSerializer.Deserialize<JsonElement>(string.IsNullOrWhiteSpace(raw) ? "{}" : raw); }
        catch (JsonException) when (!response.IsSuccessStatusCode) { body = JsonSerializer.Deserialize<JsonElement>("{}"); }
        string? issue = null;
        if (!response.IsSuccessStatusCode)
            issue = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("details", out var details) &&
                    details.ValueKind == JsonValueKind.Array && details.GetArrayLength() > 0
                ? Text(details[0], "issue") : Text(body, "name");
        return new PayPalReply(response.StatusCode, body, issue);
    }

    internal static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
}
