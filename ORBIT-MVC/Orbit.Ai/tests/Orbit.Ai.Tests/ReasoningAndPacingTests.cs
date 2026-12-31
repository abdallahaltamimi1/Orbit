using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Providers.Hosted;

namespace Orbit.Ai.Tests;

/// <summary>G1 (reasoning budget) and G2 (tokens-per-minute pacing) for hosted providers. Fake HTTP and a fake clock only: no network, no key.</summary>
public class ReasoningAndPacingTests
{
    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
    private const string Ok = """{"choices":[{"message":{"content":"answer","reasoning":"hidden thoughts"},"finish_reason":"stop"}],"usage":{"prompt_tokens":2000,"completion_tokens":2500}}""";

    private static HostedProviderOptions Groq(Action<HostedProviderOptions>? c = null)
    {
        var o = new HostedProviderOptions { Kind = "openai-compatible", BaseUrl = "https://api.groq.com/openai/v1", Model = "openai/gpt-oss-120b",
            ApiKeySetting = "GROQ_API_KEY", MaxTokensParameter = "max_completion_tokens", ReasoningEffort = "low", IncludeReasoning = false,
            ReasoningTokenAllowance = 2000, TokensPerMinute = 8000, MaxRetries = 1, Timeout = TimeSpan.FromSeconds(10) };
        c?.Invoke(o);
        return o;
    }

    private static OpenAiCompatibleChatProvider Provider(FakeHandler h, HostedProviderOptions o, TokenPacer? pacer = null) =>
        new("groq-test-" + Guid.NewGuid().ToString("N"), new HttpClient(h), o, () => "k", NullLogger<OpenAiCompatibleChatProvider>.Instance)
            { Pacer = pacer ?? new TokenPacer(o.TokensPerMinute) };

    private static ChatRequest Req(int max = 900) => new([new ChatMessage(ChatRole.System, "rules"), new ChatMessage(ChatRole.User, "question")], MaxOutputTokens: max);

    // ---- G1 -------------------------------------------------------------------------------------------------------------------

    [Fact] public async Task Groq_reasoning_is_low_hidden_and_gets_its_own_token_allowance()
    {
        string? body = null;
        var h = new FakeHandler(async (r, ct) => { body = await r.Content!.ReadAsStringAsync(ct); return FakeHandler.Json(Ok); });
        var response = await Provider(h, Groq()).ChatAsync(Req(900));
        using var json = JsonDocument.Parse(body!);
        var root = json.RootElement;
        Assert.Equal(2900, root.GetProperty("max_completion_tokens").GetInt32());   // 900 for the answer + 2000 for reasoning
        Assert.False(root.TryGetProperty("max_tokens", out _));                       // deprecated on Groq
        Assert.Equal("low", root.GetProperty("reasoning_effort").GetString());
        Assert.False(root.GetProperty("include_reasoning").GetBoolean());
        Assert.Equal("answer", response.Text);                                          // reasoning text is never the answer
    }

    [Fact] public async Task Without_reasoning_settings_the_request_is_unchanged()
    {
        string? body = null;
        var h = new FakeHandler(async (r, ct) => { body = await r.Content!.ReadAsStringAsync(ct); return FakeHandler.Json(Ok); });
        var plain = new HostedProviderOptions { Kind = "openai-compatible", BaseUrl = "https://openrouter.ai/api/v1", Model = "x/y:free", ApiKeySetting = "OPENROUTER_API_KEY" };
        await Provider(h, plain).ChatAsync(Req(900));
        using var json = JsonDocument.Parse(body!);
        Assert.Equal(900, json.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.False(json.RootElement.TryGetProperty("reasoning_effort", out _));
        Assert.False(json.RootElement.TryGetProperty("include_reasoning", out _));
    }

    [Fact] public async Task Gemini_thinking_shares_the_budget_so_the_allowance_is_added_there_too()
    {
        string? body = null;
        var h = new FakeHandler(async (r, ct) => { body = await r.Content!.ReadAsStringAsync(ct); return FakeHandler.Json("""{"candidates":[{"content":{"parts":[{"text":"t"}]},"finishReason":"STOP"}]}"""); });
        var o = new HostedProviderOptions { Kind = "gemini", BaseUrl = "https://generativelanguage.googleapis.com/v1beta", Model = "m", ApiKeySetting = "GEMINI_API_KEY", ReasoningTokenAllowance = 1000 };
        await new GeminiChatProvider("gemini-g1", new HttpClient(h), o, () => "k", NullLogger<GeminiChatProvider>.Instance) { Pacer = new TokenPacer(0) }.ChatAsync(Req(900));
        Assert.Equal(1900, JsonDocument.Parse(body!).RootElement.GetProperty("generationConfig").GetProperty("maxOutputTokens").GetInt32());
    }

    // ---- G2: pacer ------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("7.66s", 7660)]
    [InlineData("2m59.56s", 179560)]
    [InlineData("120ms", 120)]
    [InlineData("1h2m3s", 3723000)]
    public void Groq_reset_durations_are_read(string value, double ms) => Assert.Equal(ms, TokenPacer.ParseDuration(value)!.Value.TotalMilliseconds, 3);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    public void Unreadable_reset_values_are_ignored(string? value) => Assert.Null(TokenPacer.ParseDuration(value));

    [Fact] public void The_token_budget_window_delays_a_call_that_would_exceed_the_minute()
    {
        var clock = new Clock(T0);
        var pacer = new TokenPacer(8000, clock);
        Assert.Equal(TimeSpan.Zero, pacer.WaitFor(4500));
        pacer.Record(4500, null, null);
        clock.Now = T0.AddSeconds(10);
        Assert.Equal(TimeSpan.FromSeconds(50), pacer.WaitFor(4500));   // 4500 + 4500 > 8000: wait until the first call leaves the window
        Assert.Equal(TimeSpan.Zero, pacer.WaitFor(3000));               // 4500 + 3000 fits
        clock.Now = T0.AddSeconds(61);
        Assert.Equal(TimeSpan.Zero, pacer.WaitFor(4500));
    }

    [Fact] public void A_call_larger_than_the_whole_budget_waits_for_an_empty_window_instead_of_waiting_forever()
    {
        var clock = new Clock(T0);
        var pacer = new TokenPacer(8000, clock);
        pacer.Record(3000, null, null);
        clock.Now = T0.AddSeconds(20);
        Assert.Equal(TimeSpan.FromSeconds(40), pacer.WaitFor(9000));
    }

    [Fact] public void The_providers_own_remaining_tokens_header_is_honoured()
    {
        var clock = new Clock(T0);
        var pacer = new TokenPacer(0, clock);                             // no configured budget: headers only
        pacer.Record(4000, remainingTokens: "300", resetTokens: "7.66s");
        Assert.Equal(TimeSpan.FromMilliseconds(7660), pacer.WaitFor(500));
        Assert.Equal(TimeSpan.Zero, pacer.WaitFor(200));                // fits in what is left
        clock.Now = T0.AddSeconds(8);
        Assert.Equal(TimeSpan.Zero, pacer.WaitFor(500));                // after the reset
    }

    // ---- G2: through the adapter --------------------------------------------------------------------------------------------

    [Fact] public async Task A_pacing_wait_longer_than_the_request_allows_fails_fast_without_calling()
    {
        var clock = new Clock(T0);
        var pacer = new TokenPacer(8000, clock);
        pacer.Record(7000, null, null);
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json(Ok)));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Provider(h, Groq(o => o.Timeout = TimeSpan.FromSeconds(5)), pacer).ChatAsync(Req(900)));
        Assert.Equal(AiErrorKind.RateLimited, ex.Kind);
        Assert.Equal(0, h.Calls);
    }

    [Fact] public async Task Usage_and_headers_of_each_answer_feed_the_pacer()
    {
        var clock = new Clock(T0);
        var pacer = new TokenPacer(8000, clock);
        var h = new FakeHandler((_, _) =>
        {
            var response = FakeHandler.Json(Ok);
            response.Headers.Add("x-ratelimit-remaining-tokens", "3500");
            response.Headers.Add("x-ratelimit-reset-tokens", "30s");
            return Task.FromResult(response);
        });
        await Provider(h, Groq(), pacer).ChatAsync(Req(900));
        // 2000 + 2500 tokens recorded; 3500 left for 30 s: a similar call (3000 prompt characters + 2900 budget, about 3900 tokens) must wait.
        Assert.True(pacer.WaitFor(TokenPacer.Estimate(3000, 2900)) >= TimeSpan.FromSeconds(29));
        Assert.Equal(TimeSpan.Zero, pacer.WaitFor(TokenPacer.Estimate(300, 500)));   // a small call still fits
    }

    [Fact] public async Task A_429_without_retry_after_waits_for_the_reported_token_reset_then_succeeds()
    {
        var attempt = 0;
        var h = new FakeHandler((_, _) =>
        {
            if (Interlocked.Increment(ref attempt) == 1)
            {
                var limited = FakeHandler.Json("""{"error":{"code":"rate_limit_exceeded"}}""", HttpStatusCode.TooManyRequests);
                limited.Headers.Add("x-ratelimit-reset-tokens", "200ms");
                return Task.FromResult(limited);
            }
            return Task.FromResult(FakeHandler.Json(Ok));
        });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var response = await Provider(h, Groq(o => o.TokensPerMinute = 0), new TokenPacer(0)).ChatAsync(Req(900));
        Assert.Equal("answer", response.Text);
        Assert.Equal(2, h.Calls);
        Assert.True(watch.ElapsedMilliseconds >= 180, $"{watch.ElapsedMilliseconds} ms");
    }
}
