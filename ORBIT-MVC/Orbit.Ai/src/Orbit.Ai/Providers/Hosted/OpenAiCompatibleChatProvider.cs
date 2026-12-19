using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Abstractions;

namespace Orbit.Ai.Providers.Hosted;

/// <summary>
/// OpenAI-compatible /chat/completions APIs (Step 6): Groq (https://api.groq.com/openai/v1) and OpenRouter (https://openrouter.ai/api/v1).
/// Request: model, messages, temperature, max_tokens, and - only for a model configured as schema-enforcing - response_format json_schema
/// (strict). Response: choices[0].message.content, finish_reason (stop/length/content_filter), usage.prompt_tokens/completion_tokens, and
/// OpenRouter's optional usage.cost. Zero-cost guard: OpenRouter accepts only ":free" models, and any reported cost above zero is an error.
/// The key travels only in the Authorization header.
/// </summary>
public sealed class OpenAiCompatibleChatProvider : HostedChatProvider
{
    private readonly bool _openRouter;

    public OpenAiCompatibleChatProvider(string name, HttpClient http, HostedProviderOptions options, Func<string?> apiKey, ILogger<OpenAiCompatibleChatProvider> log)
        : base(name, http, options, apiKey, log)
    {
        _openRouter = Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var url) && url.Host.EndsWith("openrouter.ai", StringComparison.OrdinalIgnoreCase);
    }

    protected override HttpRequestMessage BuildRequest(ChatRequest request, string model, string apiKey)
    {
        if (Options.RequireFreeModel && _openRouter && !model.EndsWith(":free", StringComparison.Ordinal))
            throw new AiProviderException(AiErrorKind.Rejected, Name, $"Only free (':free') OpenRouter models are allowed; '{model}' is not one.");
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray(request.Messages.Select(m => (JsonNode)new JsonObject
            {
                ["role"] = m.Role switch { ChatRole.System => "system", ChatRole.Assistant => "assistant", _ => "user" },
                ["content"] = m.Content
            }).ToArray()),
            ["temperature"] = request.Temperature,
        };
        // G1: the answer budget plus the reasoning allowance, under the field the provider expects.
        body[Options.MaxTokensParameter is "max_completion_tokens" ? "max_completion_tokens" : "max_tokens"] = OutputBudget(request);
        if (!string.IsNullOrWhiteSpace(Options.ReasoningEffort)) body["reasoning_effort"] = Options.ReasoningEffort.Trim().ToLowerInvariant();
        if (Options.IncludeReasoning is { } includeReasoning) body["include_reasoning"] = includeReasoning;
        var preferences = string.IsNullOrWhiteSpace(Options.ProviderPreferencesJson) ? null : JsonNode.Parse(Options.ProviderPreferencesJson) as JsonObject;
        if (request.Schema is { } schema && Options.StructuredOutput)
        {
            body["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = schema.Name, ["strict"] = true, ["schema"] = PortableSchema(schema) }
            };
            // OpenRouter: route only to endpoints that support every parameter sent (otherwise a provider may silently ignore the schema).
            if (_openRouter) (preferences ??= new JsonObject())["require_parameters"] = true;
        }
        if (preferences is not null) body["provider"] = preferences;
        var message = new HttpRequestMessage(HttpMethod.Post, $"{Options.BaseUrl.TrimEnd('/')}/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
        foreach (var (header, value) in Options.Headers)
            if (!header.Equals("Authorization", StringComparison.OrdinalIgnoreCase)) message.Headers.TryAddWithoutValidation(header, value);
        return message;
    }

    protected override ChatResponse ReadResponse(JsonElement root, ChatRequest request, string model, TimeSpan elapsed)
    {
        int? Usage(string field) => root.TryGetProperty("usage", out var usage) && usage.TryGetProperty(field, out var value) && value.TryGetInt32(out var n) ? n : null;
        if (Options.RequireFreeModel && root.TryGetProperty("usage", out var u) && u.TryGetProperty("cost", out var cost) &&
            cost.ValueKind == JsonValueKind.Number && cost.GetDouble() > 0)
            throw new AiProviderException(AiErrorKind.Rejected, Name, "The provider reported a non-zero cost; ORBIT's evaluation budget is zero.");
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            throw new AiProviderException(AiErrorKind.BadResponse, Name, "The response had no choice.");
        var choice = choices[0];
        var text = choice.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String
            ? content.GetString() ?? "" : "";
        var reason = choice.TryGetProperty("finish_reason", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
        var finish = reason switch { "stop" => FinishReason.Stop, "length" => FinishReason.Length, "content_filter" => FinishReason.ContentFilter, _ => FinishReason.Unknown };
        // The model is the one that answered (OpenRouter may report the routed endpoint's model id).
        var answered = root.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() ?? model : model;
        return new ChatResponse(text.Trim(), answered, Name, elapsed, Usage("prompt_tokens"), Usage("completion_tokens"), finish == FinishReason.Length)
            { Finish = finish, Structured = request.Schema is not null && Options.StructuredOutput };
    }

    protected override string? ErrorCode(JsonElement root) =>
        root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
            ? (error.TryGetProperty("code", out var code) ? code.ToString() : error.TryGetProperty("type", out var type) ? type.GetString() : null)
            : null;
}
