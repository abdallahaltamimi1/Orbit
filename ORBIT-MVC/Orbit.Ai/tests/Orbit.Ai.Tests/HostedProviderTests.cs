using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Providers.Hosted;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// Step 6: the Gemini and OpenAI-compatible (Groq, OpenRouter) adapters, against a FAKE HTTP handler only - no network, no key, no cost.
/// Request shape, key handling, structured output, finish reasons, usage, every error kind, retries, timeouts, cancellation, the zero-cost guards.
/// </summary>
public class HostedProviderTests
{
    private const string Key = "test-key-0123456789";

    private static HostedProviderOptions GeminiOptions(Action<HostedProviderOptions>? c = null)
    {
        var o = new HostedProviderOptions { Kind = "gemini", BaseUrl = "https://generativelanguage.googleapis.com/v1beta", Model = "gemini-test",
            ApiKeySetting = "ORBIT_GEMINI_API_KEY", StructuredOutput = true, ThinkingLevel = "low", MaxRetries = 1, Timeout = TimeSpan.FromSeconds(10) };
        c?.Invoke(o);
        return o;
    }

    private static HostedProviderOptions CompatOptions(string baseUrl, string model, Action<HostedProviderOptions>? c = null)
    {
        var o = new HostedProviderOptions { Kind = "openai-compatible", BaseUrl = baseUrl, Model = model, ApiKeySetting = "ORBIT_TEST_API_KEY",
            StructuredOutput = true, MaxRetries = 1, Timeout = TimeSpan.FromSeconds(10) };
        c?.Invoke(o);
        return o;
    }

    private static GeminiChatProvider Gemini(FakeHandler h, HostedProviderOptions? o = null, string? key = Key) =>
        new("gemini", new HttpClient(h), o ?? GeminiOptions(), () => key, NullLogger<GeminiChatProvider>.Instance);

    private static OpenAiCompatibleChatProvider Compat(FakeHandler h, HostedProviderOptions o, string? key = Key) =>
        new("compat", new HttpClient(h), o, () => key, NullLogger<OpenAiCompatibleChatProvider>.Instance);

    private static ChatRequest Req(bool schema = false, TimeSpan? timeout = null) => new(
        [new ChatMessage(ChatRole.System, "rules"), new ChatMessage(ChatRole.User, "question"), new ChatMessage(ChatRole.Assistant, "earlier"), new ChatMessage(ChatRole.User, "again")],
        MaxOutputTokens: 900, Timeout: timeout, Schema: schema ? KeyedDocument.Schema(["Outcomes"]) : null);

    private static HttpResponseMessage Status(HttpStatusCode code, string body = "{\"error\":{\"status\":\"SOMETHING\",\"message\":\"free text that must not leak\"}}") => FakeHandler.Json(body, code);

    // ---- NVIDIA NIM --------------------------------------------------------------------------------------------------------

    private static HostedProviderOptions NvidiaOptions() => CompatOptions("https://integrate.api.nvidia.com/v1/", "nvidia/test-model", o =>
    { o.StructuredOutput = false; o.ExtraBodyJson = """{"chat_template_kwargs":{"enable_thinking":false},"model":"other"}"""; });

    [Fact] public async Task Nvidia_request_is_not_streamed_and_extra_fields_cannot_replace_the_model()
    {
        Uri? url = null; string body = "";
        var h = new FakeHandler(async (r, ct) => { url = r.RequestUri; body = await r.Content!.ReadAsStringAsync(ct);
            return FakeHandler.Json("""{"model":"nvidia/test-model","choices":[{"message":{"content":"ok"},"finish_reason":"stop"}]}"""); });
        await Compat(h, NvidiaOptions()).ChatAsync(Req());
        using var sent = JsonDocument.Parse(body);
        Assert.Equal("https://integrate.api.nvidia.com/v1/chat/completions", url!.ToString());
        Assert.False(sent.RootElement.GetProperty("stream").GetBoolean());
        Assert.False(sent.RootElement.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
        Assert.Equal("nvidia/test-model", sent.RootElement.GetProperty("model").GetString());
        Assert.False(sent.RootElement.TryGetProperty("response_format", out _));
    }

    [Theory]
    [InlineData("""{"content":"answer","reasoning_content":"secret steps"}""", "answer", 12)]
    [InlineData("""{"content":"<think>secret steps</think>\nanswer"}""", "answer", 19)]
    [InlineData("""{"content":"<think>never finished"}""", "", 21)]
    public async Task Reasoning_is_never_part_of_the_answer(string message, string answer, int reasoning)
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("{\"choices\":[{\"message\":" + message + ",\"finish_reason\":\"stop\"}]}")));
        var reply = await Compat(h, NvidiaOptions()).ChatAsync(Req());
        Assert.Equal((answer, reasoning), (reply.Text, reply.ReasoningChars));
    }

    [Fact] public async Task A_queued_request_is_unavailable_and_not_sent_again()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("{}", HttpStatusCode.Accepted)));
        var error = await Assert.ThrowsAsync<AiProviderException>(() => Compat(h, NvidiaOptions()).ChatAsync(Req()));
        Assert.Equal(AiErrorKind.Unavailable, error.Kind);
        Assert.Equal(1, h.Calls);
    }

    // ---- Gemini ---------------------------------------------------------------------------------------------------------

    [Fact] public async Task Gemini_builds_a_generateContent_request_with_the_key_only_in_the_header()
    {
        HttpRequestMessage? sent = null; string? body = null;
        var h = new FakeHandler(async (r, ct) =>
        {
            sent = r; body = await r.Content!.ReadAsStringAsync(ct);
            return FakeHandler.Json("""{"candidates":[{"content":{"parts":[{"text":"thinking...","thought":true},{"text":" {\"Outcomes\":[\"x\"]} "}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":120,"candidatesTokenCount":30,"thoughtsTokenCount":50}}""");
        });
        var response = await Gemini(h).ChatAsync(Req(schema: true));
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-test:generateContent", sent!.RequestUri!.ToString());
        Assert.Equal(Key, sent.Headers.GetValues("x-goog-api-key").Single());
        Assert.DoesNotContain(Key, body);
        using var json = JsonDocument.Parse(body!);
        var root = json.RootElement;
        Assert.Equal("rules", root.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal(["user", "model", "user"], root.GetProperty("contents").EnumerateArray().Select(c => c.GetProperty("role").GetString()!).ToArray());
        var generation = root.GetProperty("generationConfig");
        Assert.Equal(900, generation.GetProperty("maxOutputTokens").GetInt32());
        Assert.Equal("application/json", generation.GetProperty("responseMimeType").GetString());
        Assert.Equal("LOW", generation.GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString());
        Assert.DoesNotContain("minItems", generation.GetProperty("responseJsonSchema").GetRawText());
        Assert.Equal("{\"Outcomes\":[\"x\"]}", response.Text);               // thought parts are never the answer
        Assert.Equal((120, 30), (response.PromptTokens!.Value, response.OutputTokens!.Value));
        Assert.Equal(FinishReason.Stop, response.Finish);
        Assert.True(response.Structured);
        Assert.False(response.Truncated);
    }

    [Fact] public async Task Gemini_without_a_schema_or_with_structured_output_off_sends_plain_text_requests()
    {
        string? body = null;
        var h = new FakeHandler(async (r, ct) => { body = await r.Content!.ReadAsStringAsync(ct); return FakeHandler.Json("""{"candidates":[{"content":{"parts":[{"text":"t"}]},"finishReason":"STOP"}]}"""); });
        var plain = await Gemini(h, GeminiOptions(o => o.StructuredOutput = false)).ChatAsync(Req(schema: true));
        Assert.DoesNotContain("responseJsonSchema", body);
        Assert.False(plain.Structured);
    }

    [Theory]
    [InlineData("MAX_TOKENS", FinishReason.Length, true)]
    [InlineData("SAFETY", FinishReason.ContentFilter, false)]
    [InlineData("RECITATION", FinishReason.ContentFilter, false)]
    [InlineData("OTHER", FinishReason.Unknown, false)]
    public async Task Gemini_finish_reasons_are_normalized(string reason, FinishReason expected, bool truncated)
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json($$"""{"candidates":[{"content":{"parts":[{"text":"t"}]},"finishReason":"{{reason}}"}]}""")));
        var response = await Gemini(h).ChatAsync(Req());
        Assert.Equal(expected, response.Finish);
        Assert.Equal(truncated, response.Truncated);
    }

    [Fact] public async Task A_blocked_prompt_is_a_content_filter_stop_with_no_text()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("""{"promptFeedback":{"blockReason":"SAFETY"},"usageMetadata":{"promptTokenCount":9}}""")));
        var response = await Gemini(h).ChatAsync(Req());
        Assert.Equal(FinishReason.ContentFilter, response.Finish);
        Assert.Equal("", response.Text);
    }

    // ---- Errors, retries, timeouts (shared transport) ---------------------------------------------------------------------

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, AiErrorKind.Unauthorized, 1)]
    [InlineData(HttpStatusCode.Forbidden, AiErrorKind.Unauthorized, 1)]
    [InlineData(HttpStatusCode.NotFound, AiErrorKind.ModelNotFound, 1)]
    [InlineData(HttpStatusCode.BadRequest, AiErrorKind.BadResponse, 1)]
    [InlineData(HttpStatusCode.PaymentRequired, AiErrorKind.Rejected, 1)]
    [InlineData(HttpStatusCode.ServiceUnavailable, AiErrorKind.Unavailable, 2)]
    public async Task Errors_are_mapped_and_only_temporary_ones_are_retried(HttpStatusCode code, AiErrorKind expected, int calls)
    {
        var h = new FakeHandler((_, _) => Task.FromResult(Status(code)));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Gemini(h).ChatAsync(Req()));
        Assert.Equal(expected, ex.Kind);
        Assert.Equal(calls, h.Calls);
        Assert.DoesNotContain("free text", ex.Message);
        Assert.DoesNotContain(Key, ex.Message);
    }

    [Fact] public async Task A_rate_limit_is_retried_after_the_providers_delay_then_succeeds()
    {
        var attempt = 0;
        var handler = new FakeHandler((_, _) =>
        {
            if (Interlocked.Increment(ref attempt) == 1)
            {
                var limited = Status(HttpStatusCode.TooManyRequests, "{\"error\":{\"status\":\"RESOURCE_EXHAUSTED\"}}");
                limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
                return Task.FromResult(limited);
            }
            return Task.FromResult(FakeHandler.Json("""{"candidates":[{"content":{"parts":[{"text":"ok"}]},"finishReason":"STOP"}]}"""));
        });
        var response = await Gemini(handler).ChatAsync(Req());
        Assert.Equal("ok", response.Text);
        Assert.Equal(2, handler.Calls);
        var always = new FakeHandler((_, _) => Task.FromResult(Status(HttpStatusCode.TooManyRequests, "{\"error\":{\"status\":\"RESOURCE_EXHAUSTED\"}}")));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Gemini(always, GeminiOptions(o => o.MaxRetries = 0)).ChatAsync(Req()));
        Assert.Equal(AiErrorKind.RateLimited, ex.Kind);
        Assert.Contains("RESOURCE_EXHAUSTED", ex.Message);
    }

    [Fact] public async Task Malformed_json_timeouts_cancellation_and_a_missing_key()
    {
        var bad = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>") }));
        Assert.Equal(AiErrorKind.BadResponse, (await Assert.ThrowsAsync<AiProviderException>(() => Gemini(bad).ChatAsync(Req()))).Kind);

        var slow = new FakeHandler(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return null!; });
        Assert.Equal(AiErrorKind.Timeout, (await Assert.ThrowsAsync<AiProviderException>(() => Gemini(slow).ChatAsync(Req(timeout: TimeSpan.FromMilliseconds(80))))).Kind);

        using var cts = new CancellationTokenSource(60);
        Assert.Equal(AiErrorKind.Cancelled, (await Assert.ThrowsAsync<AiProviderException>(() => Gemini(slow).ChatAsync(Req(timeout: TimeSpan.FromSeconds(30)), cts.Token))).Kind);

        var never = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("{}")));
        var missing = await Assert.ThrowsAsync<AiProviderException>(() => Gemini(never, key: null).ChatAsync(Req()));
        Assert.Equal(AiErrorKind.Unauthorized, missing.Kind);
        Assert.Contains("ORBIT_GEMINI_API_KEY", missing.Message);
        Assert.Equal(0, never.Calls);
    }

    [Fact] public async Task Calls_to_one_provider_are_spaced_for_free_tier_limits()
    {
        var times = new List<long>();
        var watch = Stopwatch.StartNew();
        var h = new FakeHandler((_, _) => { lock (times) times.Add(watch.ElapsedMilliseconds); return Task.FromResult(FakeHandler.Json("""{"candidates":[{"content":{"parts":[{"text":"t"}]},"finishReason":"STOP"}]}""")); });
        var provider = new GeminiChatProvider("spaced-test", new HttpClient(h), GeminiOptions(o => o.MinRequestIntervalMs = 300), () => Key, NullLogger<GeminiChatProvider>.Instance);
        await provider.ChatAsync(Req());
        await provider.ChatAsync(Req());
        Assert.True(times[1] - times[0] >= 280, $"spacing was {times[1] - times[0]} ms");
    }

    // ---- OpenAI-compatible: Groq and OpenRouter ---------------------------------------------------------------------------

    private const string ChoiceJson = """{"model":"routed/model","choices":[{"message":{"role":"assistant","content":"answer"},"finish_reason":"stop"}],"usage":{"prompt_tokens":100,"completion_tokens":20}}""";

    [Fact] public async Task Groq_request_uses_bearer_auth_and_strict_json_schema()
    {
        HttpRequestMessage? sent = null; string? body = null;
        var h = new FakeHandler(async (r, ct) => { sent = r; body = await r.Content!.ReadAsStringAsync(ct); return FakeHandler.Json(ChoiceJson); });
        var response = await Compat(h, CompatOptions("https://api.groq.com/openai/v1", "openai/gpt-oss-120b")).ChatAsync(Req(schema: true));
        Assert.Equal("https://api.groq.com/openai/v1/chat/completions", sent!.RequestUri!.ToString());
        Assert.Equal("Bearer " + Key, sent.Headers.GetValues("Authorization").Single());
        Assert.DoesNotContain(Key, body);
        using var json = JsonDocument.Parse(body!);
        var root = json.RootElement;
        Assert.Equal(["system", "user", "assistant", "user"], root.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()!).ToArray());
        Assert.Equal(900, root.GetProperty("max_tokens").GetInt32());
        var format = root.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.True(format.GetProperty("json_schema").GetProperty("strict").GetBoolean());
        Assert.DoesNotContain("maxItems", format.GetRawText());
        Assert.False(root.TryGetProperty("provider", out _));       // OpenRouter-only field
        Assert.Equal(("answer", "routed/model", 100, 20, FinishReason.Stop), (response.Text, response.Model, response.PromptTokens!.Value, response.OutputTokens!.Value, response.Finish));
        Assert.True(response.Structured);
    }

    [Fact] public async Task OpenRouter_requires_free_models_and_parameter_support_and_keeps_data_policy_preferences()
    {
        string? body = null; HttpRequestMessage? sent = null;
        var h = new FakeHandler(async (r, ct) => { sent = r; body = await r.Content!.ReadAsStringAsync(ct); return FakeHandler.Json(ChoiceJson); });
        var options = CompatOptions("https://openrouter.ai/api/v1", "z-ai/glm-test:free", o =>
        {
            o.ProviderPreferencesJson = """{"data_collection":"deny"}""";
            o.Headers["X-OpenRouter-Title"] = "ORBIT evaluation";
        });
        await Compat(h, options).ChatAsync(Req(schema: true));
        using var json = JsonDocument.Parse(body!);
        var provider = json.RootElement.GetProperty("provider");
        Assert.True(provider.GetProperty("require_parameters").GetBoolean());
        Assert.Equal("deny", provider.GetProperty("data_collection").GetString());
        Assert.Equal("ORBIT evaluation", sent!.Headers.GetValues("X-OpenRouter-Title").Single());

        var paidModel = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json(ChoiceJson)));
        var refused = await Assert.ThrowsAsync<AiProviderException>(() => Compat(paidModel, CompatOptions("https://openrouter.ai/api/v1", "vendor/paid-model")).ChatAsync(Req()));
        Assert.Equal(AiErrorKind.Rejected, refused.Kind);
        Assert.Equal(0, paidModel.Calls);
    }

    [Fact] public async Task A_reported_cost_above_zero_stops_the_call()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("""{"choices":[{"message":{"content":"a"},"finish_reason":"stop"}],"usage":{"prompt_tokens":1,"completion_tokens":1,"cost":0.0004}}""")));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Compat(h, CompatOptions("https://openrouter.ai/api/v1", "x/y:free")).ChatAsync(Req()));
        Assert.Equal(AiErrorKind.Rejected, ex.Kind);
        var free = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("""{"choices":[{"message":{"content":"a"},"finish_reason":"stop"}],"usage":{"cost":0}}""")));
        Assert.Equal("a", (await Compat(free, CompatOptions("https://openrouter.ai/api/v1", "x/y:free")).ChatAsync(Req())).Text);
    }

    [Theory]
    [InlineData("length", FinishReason.Length, true)]
    [InlineData("content_filter", FinishReason.ContentFilter, false)]
    [InlineData("error", FinishReason.Unknown, false)]
    public async Task OpenAI_compatible_finish_reasons_are_normalized(string reason, FinishReason expected, bool truncated)
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json($$"""{"choices":[{"message":{"content":"t"},"finish_reason":"{{reason}}"}]}""")));
        var response = await Compat(h, CompatOptions("https://api.groq.com/openai/v1", "m")).ChatAsync(Req());
        Assert.Equal((expected, truncated), (response.Finish, response.Truncated));
    }

    // ---- Tool calling ------------------------------------------------------------------------------------------------------

    private static ChatRequest WithTools(ToolChoice choice = ToolChoice.Required) => new(
        [new ChatMessage(ChatRole.System, "rules"), new ChatMessage(ChatRole.User, "question"),
         new ChatMessage(ChatRole.Assistant, "") { ToolCalls = [new ToolCall("c1", "run_report", "{\"report\":\"classes\"}")] }, new ChatMessage(ChatRole.Tool, "E1 | Classes | 3") { ToolCallId = "c1" }])
        { Tools = [new ToolDefinition("run_report", "Runs a report.", "{\"type\":\"object\",\"properties\":{\"report\":{\"type\":\"string\"}}}")], ToolChoice = choice };

    [Fact] public async Task Tools_and_their_results_are_sent_in_the_openai_form_and_a_tool_request_is_read()
    {
        string body = "";
        var h = new FakeHandler(async (r, ct) => { body = await r.Content!.ReadAsStringAsync(ct);
            return FakeHandler.Json("""{"choices":[{"message":{"content":null,"tool_calls":[{"id":"c2","type":"function","function":{"name":"compare","arguments":"{\"report\":\"classes\"}"}}]},"finish_reason":"tool_calls"}]}"""); });
        var provider = Compat(h, CompatOptions("https://integrate.api.nvidia.com/v1", "m", o => o.ToolCalling = true));
        var reply = await provider.ChatAsync(WithTools());
        using var sent = JsonDocument.Parse(body);
        var (root, messages) = (sent.RootElement, sent.RootElement.GetProperty("messages"));
        Assert.True(provider.Capabilities.ToolCalling);
        Assert.Equal("run_report", root.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
        Assert.Equal("object", root.GetProperty("tools")[0].GetProperty("function").GetProperty("parameters").GetProperty("type").GetString());
        Assert.Equal("required", root.GetProperty("tool_choice").GetString());
        Assert.False(root.GetProperty("parallel_tool_calls").GetBoolean());
        Assert.Equal("c1", messages[2].GetProperty("tool_calls")[0].GetProperty("id").GetString());
        Assert.Equal(("tool", "c1"), (messages[3].GetProperty("role").GetString(), messages[3].GetProperty("tool_call_id").GetString()));
        Assert.Equal((FinishReason.ToolCalls, "c2", "compare", "{\"report\":\"classes\"}"), (reply.Finish, reply.ToolCalls[0].Id, reply.ToolCalls[0].Name, reply.ToolCalls[0].ArgumentsJson));
    }

    [Fact] public async Task Without_tools_the_request_has_no_tool_field()
    {
        string body = "";
        var h = new FakeHandler(async (r, ct) => { body = await r.Content!.ReadAsStringAsync(ct); return FakeHandler.Json("""{"choices":[{"message":{"content":"ok"},"finish_reason":"stop"}]}"""); });
        await Compat(h, CompatOptions("https://integrate.api.nvidia.com/v1", "m", o => o.ToolCalling = true)).ChatAsync(Req());
        Assert.DoesNotContain("tool", body);
        Assert.False(Compat(h, CompatOptions("https://integrate.api.nvidia.com/v1", "m")).Capabilities.ToolCalling);
    }

    // ---- Registration ------------------------------------------------------------------------------------------------------

    [Fact] public void Configured_hosted_entries_are_registered_by_name_and_still_need_the_hosted_switch()
    {
        void Configure(AiOptions o)
        {
            o.Providers.Hosted["gemini"] = GeminiOptions();
            o.Providers.Hosted["groq"] = CompatOptions("https://api.groq.com/openai/v1", "openai/gpt-oss-120b");
            o.Providers.Chat = "groq";
        }
        var blocked = new ServiceCollection().AddLogging().AddOrbitAi(Configure).BuildServiceProvider();
        Assert.Throws<InvalidOperationException>(() => blocked.GetRequiredService<IChatModelProvider>());
        Assert.IsType<GeminiChatProvider>(blocked.GetRequiredKeyedService<IChatModelProvider>("gemini"));
        var allowed = new ServiceCollection().AddLogging().AddOrbitAi(o => { Configure(o); o.Providers.HostedAllowed = true; }).BuildServiceProvider();
        var chat = allowed.GetRequiredService<IChatModelProvider>();
        Assert.IsType<OpenAiCompatibleChatProvider>(chat);
        Assert.False(chat.IsLocal);
        Assert.Equal(StructuredOutputSupport.JsonSchema, chat.Capabilities.StructuredOutput);
    }
}
