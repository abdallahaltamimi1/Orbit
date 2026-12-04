using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Providers.Ollama;

namespace Orbit.Ai.Tests;

public class OllamaProviderTests
{
    private static OllamaProvider Make(FakeHandler h, Action<AiOptions>? c = null)
    {
        var http = new HttpClient(h) { BaseAddress = new Uri("http://localhost:11434/") };
        return new OllamaProvider(http, T.Opts(c), NullLogger<OllamaProvider>.Instance);
    }
    private static ChatRequest Req(TimeSpan? timeout = null) => new(new[] { new ChatMessage(ChatRole.User, "hi") }, Timeout: timeout);

    [Fact] public async Task Chat_parses_text_tokens_and_sends_cpu_and_model_options()
    {
        string? body = null;
        var h = new FakeHandler(async (req, ct) => { body = await req.Content!.ReadAsStringAsync(ct); return FakeHandler.Json("{\"message\":{\"role\":\"assistant\",\"content\":\" مرحبا \"},\"done\":true,\"done_reason\":\"stop\",\"prompt_eval_count\":12,\"eval_count\":3}"); });
        var res = await Make(h, o => { o.Ollama.NumGpu = 0; o.Ollama.ChatModel = "gemma3:4b"; }).ChatAsync(Req());
        Assert.Equal("مرحبا", res.Text); Assert.Equal(12, res.PromptTokens); Assert.Equal(3, res.OutputTokens); Assert.False(res.Truncated);
        Assert.Contains("\"model\":\"gemma3:4b\"", body); Assert.Contains("\"num_gpu\":0", body); Assert.Contains("\"stream\":false", body);
    }

    [Fact] public async Task Connection_refused_is_unavailable_and_retried_once()
    {
        var h = new FakeHandler((_, _) => throw new HttpRequestException("refused"));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Make(h).ChatAsync(Req()));
        Assert.Equal(AiErrorKind.Unavailable, ex.Kind); Assert.Equal(2, h.Calls);
    }

    [Fact] public async Task Missing_model_is_reported_as_model_not_found()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("{\"error\":\"model 'x' not found\"}", HttpStatusCode.NotFound)));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Make(h).ChatAsync(Req()));
        Assert.Equal(AiErrorKind.ModelNotFound, ex.Kind); Assert.Equal(1, h.Calls);
    }

    [Fact] public async Task Server_error_is_bad_response_without_retry()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("{\"error\":\"CUDA error\"}", HttpStatusCode.InternalServerError)));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Make(h).ChatAsync(Req()));
        Assert.Equal(AiErrorKind.BadResponse, ex.Kind); Assert.Equal(1, h.Calls); Assert.Contains("500", ex.Message);
    }

    [Fact] public async Task Slow_model_times_out_without_retry()
    {
        var h = new FakeHandler(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return null!; });
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Make(h).ChatAsync(Req(TimeSpan.FromMilliseconds(80))));
        Assert.Equal(AiErrorKind.Timeout, ex.Kind); Assert.Equal(1, h.Calls);
    }

    [Fact] public async Task Caller_cancellation_is_reported_as_cancelled_not_timeout()
    {
        var h = new FakeHandler(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return null!; });
        using var cts = new CancellationTokenSource(); cts.CancelAfter(60);
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Make(h).ChatAsync(Req(TimeSpan.FromSeconds(30)), cts.Token));
        Assert.Equal(AiErrorKind.Cancelled, ex.Kind);
    }

    [Fact] public async Task Malformed_json_is_bad_response()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("not json")));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Make(h).ChatAsync(Req()));
        Assert.Equal(AiErrorKind.BadResponse, ex.Kind);
    }

    [Fact] public async Task Truncation_is_surfaced()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("{\"message\":{\"content\":\"abc\"},\"done\":true,\"done_reason\":\"length\"}")));
        Assert.True((await Make(h).ChatAsync(Req())).Truncated);
    }

    [Fact] public async Task Embeddings_require_a_configured_model_and_match_input_count()
    {
        var none = Make(new FakeHandler((_, _) => throw new InvalidOperationException("must not call")));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => none.EmbedAsync(new[] { "a" }));
        Assert.Equal(AiErrorKind.Rejected, ex.Kind);

        var ok = Make(new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("{\"embeddings\":[[0.1,0.2],[0.3,0.4]]}"))), o => o.Ollama.EmbeddingModel = "m");
        var r = await ok.EmbedAsync(new[] { "a", "b" });
        Assert.Equal(2, r.Vectors.Count); Assert.Equal(0.4f, r.Vectors[1][1]);

        var bad = Make(new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("{\"embeddings\":[[0.1]]}"))), o => o.Ollama.EmbeddingModel = "m");
        var ex2 = await Assert.ThrowsAsync<AiProviderException>(() => bad.EmbedAsync(new[] { "a", "b" }));
        Assert.Equal(AiErrorKind.BadResponse, ex2.Kind);
    }

    [Fact] public async Task Health_reports_unreachable_without_throwing_and_lists_models_when_up()
    {
        var down = await Make(new FakeHandler((_, _) => throw new HttpRequestException("refused"))).CheckHealthAsync();
        Assert.False(down.Reachable); Assert.NotNull(down.Error);
        var up = await Make(new FakeHandler((req, _) => Task.FromResult(FakeHandler.Json(req.RequestUri!.AbsolutePath.EndsWith("version") ? "{\"version\":\"0.1\"}" : "{\"models\":[{\"name\":\"gemma3:4b\"}]}")))).CheckHealthAsync();
        Assert.True(up.Reachable); Assert.Equal("0.1", up.Version); Assert.Equal(new[] { "gemma3:4b" }, up.Models);
    }

    [Fact] public async Task Streaming_yields_pieces_in_order()
    {
        var ndjson = "{\"message\":{\"content\":\"مر\"},\"done\":false}\n{\"message\":{\"content\":\"حبا\"},\"done\":false}\n{\"done\":true}\n";
        var h = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ndjson) }));
        var parts = new List<string>();
        await foreach (var p in Make(h).StreamAsync(Req())) parts.Add(p);
        Assert.Equal("مرحبا", string.Concat(parts));
    }
}

public class OllamaConcurrencyTests
{
    [Fact] public async Task Second_request_waits_for_a_slot_and_times_out_in_the_queue_when_the_first_is_slow()
    {
        var release = new TaskCompletionSource();
        var h = new FakeHandler(async (_, ct) => { await release.Task.WaitAsync(ct); return FakeHandler.Json("{\"message\":{\"content\":\"ok\"},\"done\":true}"); });
        var http = new HttpClient(h) { BaseAddress = new Uri("http://queue-test:11434/") };
        var opts = T.Opts(o => { o.Ollama.BaseUrl = "http://queue-test:11434"; o.Ollama.MaxConcurrentRequests = 1; });
        var p = new OllamaProvider(http, opts, NullLogger<OllamaProvider>.Instance);
        var req = new ChatRequest(new[] { new ChatMessage(ChatRole.User, "hi") });
        var first = p.ChatAsync(req with { Timeout = TimeSpan.FromSeconds(10) });
        await Task.Delay(100);
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => p.ChatAsync(req with { Timeout = TimeSpan.FromMilliseconds(150) }));
        Assert.Equal(AiErrorKind.Timeout, ex.Kind); Assert.Contains("queue", ex.Message);
        Assert.Equal(1, h.Calls);                       // the queued request never reached Ollama
        release.SetResult();
        Assert.Equal("ok", (await first).Text);
        // slot is free again
        Assert.Equal("ok", (await p.ChatAsync(req)).Text);
    }
}
