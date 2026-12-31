using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Abstractions;

namespace Orbit.Ai.Providers.Hosted;

/// <summary>
/// Shared transport for hosted chat providers (Step 6): one HTTPS call per request, the request timeout covering queueing and retries,
/// bounded retries for 429 / temporary unavailability only, request spacing for free-tier limits, and error mapping to
/// <see cref="AiProviderException"/> without the key, the prompt or the provider's free-text error message (only status and error code).
/// Subclasses only build the vendor request and read the vendor response. Nothing here relaxes ORBIT's validation.
/// </summary>
public abstract class HostedChatProvider : IChatModelProvider
{
    private readonly HttpClient _http;
    private readonly Func<string?> _apiKey;
    private readonly ILogger _log;
    protected HostedProviderOptions Options { get; }

    protected HostedChatProvider(string name, HttpClient http, HostedProviderOptions options, Func<string?> apiKey, ILogger log)
    {
        Name = name; _http = http; Options = options; _apiKey = apiKey; _log = log;
        _http.Timeout = Timeout.InfiniteTimeSpan;   // the per-request timeout below governs
        Pacer = TokenPacer.For(name, options.TokensPerMinute);
        Capabilities = new ProviderCapabilities(IsLocal: false,
            options.StructuredOutput ? StructuredOutputSupport.JsonSchema : StructuredOutputSupport.None,
            Streaming: false, ReportsTokenUsage: true, ReportsTruncation: true,
            NestedJson: options is { StructuredOutput: true, StructuredLessons: true },
            ToolCalling: options is { ToolCalling: true, Kind: HostedProviderOptions.OpenAiCompatibleKind });
    }

    public string Name { get; }
    /// <summary>Hosted: prompts leave ORBIT's infrastructure. The engine's privacy guards key on this.</summary>
    public bool IsLocal => false;
    public ProviderCapabilities Capabilities { get; }

    protected abstract HttpRequestMessage BuildRequest(ChatRequest request, string model, string apiKey);
    /// <summary>G1: the output budget sent to the provider: the request's answer budget plus the reasoning allowance.</summary>
    protected int OutputBudget(ChatRequest request) => (request.MaxOutputTokens ?? 2600) + Math.Max(0, Options.ReasoningTokenAllowance);
    /// <summary>The pacer shared by every instance of this provider name (G2). Replaceable for tests.</summary>
    protected internal TokenPacer Pacer { get; init; } = null!;
    protected abstract ChatResponse ReadResponse(JsonElement root, ChatRequest request, string model, TimeSpan elapsed);
    /// <summary>The provider's error code from an error body ("RESOURCE_EXHAUSTED", "rate_limit_exceeded"), never its free text.</summary>
    protected abstract string? ErrorCode(JsonElement root);

    public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var model = string.IsNullOrWhiteSpace(request.Model) ? Options.Model : request.Model;
        var key = _apiKey();
        if (string.IsNullOrWhiteSpace(key))
            throw new AiProviderException(AiErrorKind.Unauthorized, Name, $"The API key setting '{Options.ApiKeySetting}' is not set.");
        var timeout = request.Timeout ?? Options.Timeout;
        var watch = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                await SpaceAsync(deadline.Token);
                // G2: tokens-per-minute pacing. A wait that would not fit in the request's remaining time fails fast instead of sleeping.
                var estimate = TokenPacer.Estimate(request.Messages.Sum(m => m.Content.Length), OutputBudget(request));
                var pace = Pacer.WaitFor(estimate);
                if (pace > TimeSpan.Zero)
                {
                    if (watch.Elapsed + pace >= timeout)
                        throw new AiProviderException(AiErrorKind.RateLimited, Name, $"The provider's token-per-minute limit needs a {pace.TotalSeconds:0} s wait, longer than the request allows.");
                    await Task.Delay(pace, deadline.Token);
                }
                using var message = BuildRequest(request, model, key);
                HttpResponseMessage response;
                try { response = await _http.SendAsync(message, HttpCompletionOption.ResponseContentRead, deadline.Token); }
                catch (HttpRequestException ex)
                {
                    if (attempt < Options.MaxRetries) { await Task.Delay(Backoff(attempt, null), deadline.Token); continue; }
                    throw new AiProviderException(AiErrorKind.Unavailable, Name, "The provider is not reachable.", ex);
                }
                using (response)
                {
                    var body = await response.Content.ReadAsStringAsync(deadline.Token);
                    // 202 means "accepted, still working" (NVIDIA under load). There is no answer to read, and asking again would pay twice.
                    if (response.StatusCode == HttpStatusCode.Accepted)
                        throw new AiProviderException(AiErrorKind.Unavailable, Name, "The provider queued the request instead of answering (HTTP 202). Try again later.");
                    if (response.IsSuccessStatusCode)
                    {
                        JsonDocument document;
                        try { document = JsonDocument.Parse(body); }
                        catch (JsonException ex) { throw new AiProviderException(AiErrorKind.BadResponse, Name, "The provider returned malformed JSON.", ex); }
                        using (document)
                        {
                            var result = ReadResponse(document.RootElement, request, model, watch.Elapsed);
                            Pacer.Record(result.PromptTokens is { } pt && result.OutputTokens is { } ot ? pt + ot : estimate,
                                Header(response, "x-ratelimit-remaining-tokens"), Header(response, "x-ratelimit-reset-tokens"));
                            _log.LogInformation("AI provider {Provider} model={Model} totalMs={TotalMs} promptTokens={PromptTokens} outputTokens={OutputTokens} finish={Finish}",
                                Name, model, watch.Elapsed.TotalMilliseconds, result.PromptTokens, result.OutputTokens, result.Finish);
                            return result;
                        }
                    }
                    Pacer.Record(0, Header(response, "x-ratelimit-remaining-tokens"), Header(response, "x-ratelimit-reset-tokens"));
                    var code = ReadErrorCode(body);
                    var status = (int)response.StatusCode;
                    var kind = response.StatusCode switch
                    {
                        HttpStatusCode.TooManyRequests => AiErrorKind.RateLimited,
                        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AiErrorKind.Unauthorized,
                        HttpStatusCode.NotFound => AiErrorKind.ModelNotFound,
                        HttpStatusCode.PaymentRequired => AiErrorKind.Rejected,
                        _ when status >= 500 => AiErrorKind.Unavailable,
                        _ => AiErrorKind.BadResponse
                    };
                    // One generation that failed the provider's own schema check (Groq json_validate_failed, HTTP 400) says nothing about the next:
                    // the same prompts were accepted on other attempts. It is generated again within MaxRetries; nothing invalid is ever accepted.
                    if (status == 400 && code == "json_validate_failed" && request.Schema is not null && attempt < Options.MaxRetries && watch.Elapsed < timeout)
                    {
                        _log.LogWarning("AI provider {Provider} rejected one generation against the schema (json_validate_failed); generating again.", Name);
                        continue;
                    }
                    if (kind is AiErrorKind.RateLimited or AiErrorKind.Unavailable && attempt < Options.MaxRetries)
                    {
                        // Retry-After first; else the token-window reset the provider reported (G2); else a short backoff.
                        var wait = Backoff(attempt, response.Headers.RetryAfter?.Delta ?? TokenPacer.ParseDuration(Header(response, "x-ratelimit-reset-tokens")));
                        if (watch.Elapsed + wait < timeout) { await Task.Delay(wait, deadline.Token); continue; }
                    }
                    _log.LogWarning("AI provider {Provider} failed: HTTP {Status} {Code}", Name, status, code);
                    throw new AiProviderException(kind, Name, kind == AiErrorKind.Rejected
                        ? $"The provider requires payment (HTTP {status}); ORBIT's evaluation budget is zero."
                        : $"The provider returned HTTP {status}{(code is null ? "" : " " + code)}.");
                }
            }
        }
        catch (OperationCanceledException ex)
        {
            throw cancellationToken.IsCancellationRequested
                ? new AiProviderException(AiErrorKind.Cancelled, Name, "The request was cancelled.", ex)
                : new AiProviderException(AiErrorKind.Timeout, Name, "The provider did not answer within the configured timeout.", ex);
        }
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private string? ReadErrorCode(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var code = ErrorCode(document.RootElement);
            return code is null ? null : new string(code.Where(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' or '.').Take(60).ToArray());
        }
        catch (JsonException) { return null; }
    }

    private static TimeSpan Backoff(int attempt, TimeSpan? retryAfter) =>
        retryAfter is { } delta && delta > TimeSpan.Zero ? (delta > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : delta) : TimeSpan.FromSeconds(2 * (attempt + 1));

    // Free tiers allow few requests per minute: calls to one provider are serialized and spaced. Shared by all instances of a provider name.
    private static readonly ConcurrentDictionary<string, (SemaphoreSlim Gate, Stopwatch Since)> Spacing = new();

    private async Task SpaceAsync(CancellationToken ct)
    {
        if (Options.MinRequestIntervalMs <= 0) return;
        var (gate, since) = Spacing.GetOrAdd(Name, _ => (new SemaphoreSlim(1, 1), new Stopwatch()));
        await gate.WaitAsync(ct);
        try
        {
            var wait = TimeSpan.FromMilliseconds(Options.MinRequestIntervalMs) - (since.IsRunning ? since.Elapsed : TimeSpan.MaxValue);
            if (since.IsRunning && wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            since.Restart();
        }
        finally { gate.Release(); }
    }

    /// <summary>JSON-schema keywords some providers' strict modes reject. ORBIT re-checks these limits itself (KeyedDocument.ToText).</summary>
    private static readonly string[] UnsupportedKeywords = ["minItems", "maxItems", "minimum", "maximum"];

    /// <summary>The request schema without the keywords above, as a JSON node to embed in a request body.</summary>
    protected static JsonNode PortableSchema(ResponseSchema schema)
    {
        var node = JsonNode.Parse(schema.Json) ?? throw new JsonException("empty schema");
        void Strip(JsonNode? current)
        {
            if (current is JsonObject obj)
            {
                foreach (var keyword in UnsupportedKeywords) obj.Remove(keyword);
                foreach (var child in obj.ToList()) Strip(child.Value);
            }
            else if (current is JsonArray array) foreach (var item in array) Strip(item);
        }
        Strip(node);
        return node;
    }

    /// <summary>Text-only streaming fallback: the whole answer as one piece (no hosted streaming is used by ORBIT's lesson flows).</summary>
    public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    { yield return (await ChatAsync(request, cancellationToken)).Text; }

    /// <summary>No network call (a health probe would spend free-tier quota): reports whether a key is configured.</summary>
    public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(string.IsNullOrWhiteSpace(_apiKey())
            ? new ProviderHealth(false, null, [], $"API key setting '{Options.ApiKeySetting}' is not set.")
            : new ProviderHealth(true, null, [Options.Model], null));
}
