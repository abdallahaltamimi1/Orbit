using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;

namespace Orbit.Ai.Providers.Ollama;

/// <summary>
/// Ollama implementation of both provider contracts. Talks only to the configured (local) base URL.
/// All failures are translated to <see cref="AiProviderException"/>; callers never see HttpClient exceptions.
/// </summary>
public sealed class OllamaProvider : IChatModelProvider, IEmbeddingProvider
{
    public const string ProviderName = "ollama";
    private readonly HttpClient _http;
    private readonly OllamaOptions _options;
    private readonly ILogger<OllamaProvider> _log;

    public OllamaProvider(HttpClient http, IOptions<AiOptions> options, ILogger<OllamaProvider> log)
    {
        _http = http; _options = options.Value.Ollama; _log = log;
        _http.BaseAddress ??= new Uri(_options.BaseUrl.TrimEnd('/') + "/");
        _http.Timeout = Timeout.InfiniteTimeSpan; // per-call timeouts are enforced below
    }

    public string Name => ProviderName;
    // Decided from the configured address, never assumed: loopback, or a host explicitly trusted over https (ProviderLocality). An
    // untrusted Ollama is treated like a hosted provider: every privacy guard applies to it.
    public bool IsLocal => Security.ProviderLocality.IsTrustedLocal(_options.BaseUrl, _options.TrustedLocalHosts);
    public string DefaultModel => _options.EmbeddingModel;
    /// <summary>Ollama enforces a JSON schema through its "format" field (Ollama 0.5 and later), streams, and reports tokens and the stop reason.</summary>
    public ProviderCapabilities Capabilities => new(IsLocal, StructuredOutputSupport.JsonSchema, Streaming: true, ReportsTokenUsage: true, ReportsTruncation: true);

    public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var model = request.Model ?? _options.ChatModel;
        var body = BuildChatBody(request, model, stream: false);
        var timeout = request.Timeout ?? _options.ChatTimeout;
        var sw = Stopwatch.StartNew();
        var remaining = await EnterAsync(timeout, cancellationToken);
        var queueMs = sw.Elapsed.TotalMilliseconds;
        JsonDocument doc;
        try { doc = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, "api/chat") { Content = JsonContent.Create(body) }, remaining, model, cancellationToken, readBody: true); }
        finally { Gate.Release(); }
        using var _ = doc;
        var root = doc.RootElement;
        var text = root.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
        int? pt = root.TryGetProperty("prompt_eval_count", out var p) ? p.GetInt32() : null;
        int? ot = root.TryGetProperty("eval_count", out var o) ? o.GetInt32() : null;
        var reason = root.TryGetProperty("done_reason", out var dr) ? dr.GetString() : null;
        var truncated = reason == "length";
        var finish = reason switch { "length" => FinishReason.Length, "stop" => FinishReason.Stop, _ => FinishReason.Unknown };
        _log.LogInformation("AI provider model={Model} queueMs={QueueMs} totalMs={TotalMs} promptTokens={PromptTokens} outputTokens={OutputTokens} truncated={Truncated}",
            model, queueMs, sw.Elapsed.TotalMilliseconds, pt, ot, truncated);
        return new ChatResponse(text.Trim(), model, Name, sw.Elapsed, pt, ot, truncated) { Finish = finish, Structured = request.Schema is not null };
    }

    public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var model = request.Model ?? _options.ChatModel;
        var body = BuildChatBody(request, model, stream: true);
        var remaining = await EnterAsync(request.Timeout ?? _options.ChatTimeout, cancellationToken);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(remaining);
            HttpResponseMessage response;
            try
            {
                using var msg = new HttpRequestMessage(HttpMethod.Post, "api/chat") { Content = JsonContent.Create(body) };
                response = await _http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            }
            catch (Exception ex) { throw Translate(ex, cancellationToken, cts.Token); }
            using (response)
            {
                await EnsureSuccessAsync(response, model, cts.Token);
                await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (true)
                {
                    string? line;
                    try { line = await reader.ReadLineAsync(cts.Token); }
                    catch (Exception ex) { throw Translate(ex, cancellationToken, cts.Token); }
                    if (line is null) yield break;
                    if (line.Length == 0) continue;
                    using var d = JsonDocument.Parse(line);
                    if (d.RootElement.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c))
                    { var piece = c.GetString(); if (!string.IsNullOrEmpty(piece)) yield return piece; }
                    if (d.RootElement.TryGetProperty("done", out var done) && done.GetBoolean()) yield break;
                }
            }
        }
        finally { Gate.Release(); }
    }

    // One generation at a time per Ollama endpoint by default: on CPU-only hardware parallel requests only slow each other down.
    // The gate is shared by every OllamaProvider instance in the process (typed HttpClient registrations are transient).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Gates = new();
    private SemaphoreSlim Gate => Gates.GetOrAdd($"{_options.BaseUrl}|{Math.Max(1, _options.MaxConcurrentRequests)}", _ => new SemaphoreSlim(Math.Max(1, _options.MaxConcurrentRequests)));

    /// <summary>Waits for a generation slot. Queue time counts against the caller's timeout; returns what is left for the HTTP call.</summary>
    private async Task<TimeSpan> EnterAsync(TimeSpan timeout, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { await Gate.WaitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            throw ct.IsCancellationRequested
                ? new AiProviderException(AiErrorKind.Cancelled, Name, "The request was cancelled while waiting for the model.")
                : new AiProviderException(AiErrorKind.Timeout, Name, "The model is busy; the request timed out in the queue.");
        }
        var left = timeout - sw.Elapsed;
        return left < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : left;
    }

    public async Task<EmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, string? model = null, CancellationToken cancellationToken = default)
    {
        model ??= _options.EmbeddingModel;
        if (string.IsNullOrWhiteSpace(model))
            throw new AiProviderException(AiErrorKind.Rejected, Name, "No embedding model is configured.");
        var sw = Stopwatch.StartNew();
        var body = new Dictionary<string, object?> { ["model"] = model, ["input"] = inputs, ["keep_alive"] = _options.KeepAlive, ["options"] = _options.NumGpu is { } g ? new Dictionary<string, object> { ["num_gpu"] = g } : null };
        using var doc = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, "api/embed") { Content = JsonContent.Create(body) }, _options.EmbedTimeout, model, cancellationToken, readBody: true);
        if (!doc.RootElement.TryGetProperty("embeddings", out var arr) || arr.ValueKind != JsonValueKind.Array)
            throw new AiProviderException(AiErrorKind.BadResponse, Name, "Embedding response had no 'embeddings' array.");
        var vectors = new List<float[]>(inputs.Count);
        foreach (var v in arr.EnumerateArray()) vectors.Add(v.EnumerateArray().Select(x => x.GetSingle()).ToArray());
        if (vectors.Count != inputs.Count)
            throw new AiProviderException(AiErrorKind.BadResponse, Name, $"Expected {inputs.Count} embeddings, received {vectors.Count}.");
        return new EmbeddingResult(vectors, model, Name, sw.Elapsed);
    }

    public async Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(_options.HealthTimeout);
        try
        {
            string? version = null;
            using (var v = await _http.GetAsync("api/version", cts.Token))
                if (v.IsSuccessStatusCode) { using var vd = JsonDocument.Parse(await v.Content.ReadAsStringAsync(cts.Token)); version = vd.RootElement.TryGetProperty("version", out var ve) ? ve.GetString() : null; }
            using var t = await _http.GetAsync("api/tags", cts.Token);
            t.EnsureSuccessStatusCode();
            using var td = JsonDocument.Parse(await t.Content.ReadAsStringAsync(cts.Token));
            var models = td.RootElement.GetProperty("models").EnumerateArray().Select(x => x.GetProperty("name").GetString() ?? "").ToList();
            return new ProviderHealth(true, version, models, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _log.LogWarning("Ollama health check failed: {Message}", ex.Message);
            return new ProviderHealth(false, null, Array.Empty<string>(), ex is OperationCanceledException ? "timed out" : ex.Message);
        }
    }

    private Dictionary<string, object?> BuildChatBody(ChatRequest r, string model, bool stream)
    {
        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["stream"] = stream,
            ["think"] = _options.Think,
            ["keep_alive"] = _options.KeepAlive,
            ["messages"] = r.Messages.Select(m => new { role = m.Role.ToString().ToLowerInvariant(), content = m.Content }),
            ["options"] = ModelOptions(r)
        };
        // Step 5: a schema becomes Ollama's "format" (the schema object itself). A malformed schema is a programming error, not a model failure.
        if (r.Schema is { } schema)
        {
            try { body["format"] = JsonDocument.Parse(schema.Json).RootElement.Clone(); }
            catch (JsonException ex) { throw new AiProviderException(AiErrorKind.Rejected, Name, $"The response schema '{schema.Name}' is not valid JSON.", ex); }
        }
        return body;
    }

    private Dictionary<string, object> ModelOptions(ChatRequest r)
    {
        var o = new Dictionary<string, object> { ["temperature"] = r.Temperature, ["num_ctx"] = _options.ContextTokens, ["num_predict"] = r.MaxOutputTokens ?? _options.MaxOutputTokens };
        if (_options.NumGpu is { } g) o["num_gpu"] = g;
        return o;
    }

    private async Task<JsonDocument> SendAsync(Func<HttpRequestMessage> make, TimeSpan timeout, string model, CancellationToken ct, bool readBody)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try
            {
                using var msg = make();
                using var resp = await _http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                await EnsureSuccessAsync(resp, model, cts.Token);
                return JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            }
            catch (AiProviderException) { throw; }
            catch (JsonException ex) { throw new AiProviderException(AiErrorKind.BadResponse, Name, "Provider returned malformed JSON.", ex); }
            catch (Exception ex)
            {
                var translated = Translate(ex, ct, cts.Token);
                if (translated.Kind == AiErrorKind.Unavailable && attempt < _options.MaxRetries && !ct.IsCancellationRequested)
                { await Task.Delay(TimeSpan.FromMilliseconds(400 * (attempt + 1)), ct); continue; }
                throw translated;
            }
        }
    }

    private async Task EnsureSuccessAsync(HttpResponseMessage resp, string model, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;
        var detail = "";
        try { detail = (await resp.Content.ReadAsStringAsync(ct)); } catch { /* best effort */ }
        if (detail.Length > 300) detail = detail[..300];
        if (resp.StatusCode == HttpStatusCode.NotFound || detail.Contains("not found", StringComparison.OrdinalIgnoreCase))
            throw new AiProviderException(AiErrorKind.ModelNotFound, Name, $"Model '{model}' is not available on the Ollama server.");
        throw new AiProviderException(AiErrorKind.BadResponse, Name, $"Ollama returned HTTP {(int)resp.StatusCode}. {detail}".Trim());
    }

    private AiProviderException Translate(Exception ex, CancellationToken caller, CancellationToken linked)
    {
        if (ex is AiProviderException ape) return ape;
        if (ex is OperationCanceledException)
            return caller.IsCancellationRequested
                ? new AiProviderException(AiErrorKind.Cancelled, Name, "The request was cancelled.", ex)
                : new AiProviderException(AiErrorKind.Timeout, Name, "The model did not respond within the configured timeout.", ex);
        if (ex is HttpRequestException) return new AiProviderException(AiErrorKind.Unavailable, Name, "The Ollama service is not reachable.", ex);
        return new AiProviderException(AiErrorKind.BadResponse, Name, "Unexpected provider failure: " + ex.GetType().Name, ex);
    }
}
