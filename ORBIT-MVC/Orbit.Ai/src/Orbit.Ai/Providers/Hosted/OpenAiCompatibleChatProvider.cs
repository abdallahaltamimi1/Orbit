using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Abstractions;

namespace Orbit.Ai.Providers.Hosted;

/// <summary>
/// OpenAI-compatible /chat/completions APIs (Step 6): Groq (https://api.groq.com/openai/v1), OpenRouter (https://openrouter.ai/api/v1) and
/// NVIDIA NIM (https://integrate.api.nvidia.com/v1).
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
            ["messages"] = new JsonArray(request.Messages.Select(Message).ToArray()),
            ["temperature"] = request.Temperature,
            ["stream"] = false,   // NVIDIA streams unless told otherwise; ORBIT reads one complete answer
        };
        if (ExtraBody(Options.ExtraBodyJson) is { } extra)
            foreach (var (field, value) in extra)
                if (!ReservedFields.Contains(field)) body[field] = value?.DeepClone();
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
        if (request.Tools is { Count: > 0 } tools && Capabilities.ToolCalling)
        {
            body["tools"] = new JsonArray(tools.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = JsonNode.Parse(t.ParametersJson) }
            }).ToArray());
            body["tool_choice"] = request.ToolChoice switch { ToolChoice.Required => "required", ToolChoice.None => "none", _ => "auto" };
            body["parallel_tool_calls"] = false;   // one step at a time, so each result can be checked before the next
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

    /// <summary>A message without tools has only a role and a content, exactly as before tools existed.</summary>
    private static JsonNode Message(ChatMessage m)
    {
        var node = new JsonObject
        {
            ["role"] = m.Role switch { ChatRole.System => "system", ChatRole.Assistant => "assistant", ChatRole.Tool => "tool", _ => "user" },
            ["content"] = m.Content
        };
        if (m.ToolCalls is { Count: > 0 } calls)
            node["tool_calls"] = new JsonArray(calls.Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.ArgumentsJson }
            }).ToArray());
        if (m.ToolCallId is not null) node["tool_call_id"] = m.ToolCallId;
        return node;
    }

    /// <summary>The tool calls of an answer. A call without a name is skipped; the arguments stay text, because the caller must check them.</summary>
    private static List<ToolCall> ReadToolCalls(JsonElement message)
    {
        var calls = new List<ToolCall>();
        if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("tool_calls", out var list) || list.ValueKind != JsonValueKind.Array) return calls;
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("function", out var function) || function.ValueKind != JsonValueKind.Object ||
                !function.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String) continue;
            var arguments = !function.TryGetProperty("arguments", out var a) ? "{}" : a.ValueKind == JsonValueKind.String ? a.GetString()! : a.GetRawText();
            var id = item.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString()! : $"call_{calls.Count + 1}";
            calls.Add(new ToolCall(id, name.GetString()!, arguments));
        }
        return calls;
    }

    /// <summary>Fields that only ORBIT sets. <see cref="HostedProviderOptions.ExtraBodyJson"/> cannot replace them.</summary>
    public static readonly IReadOnlySet<string> ReservedFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "model", "messages", "temperature", "stream", "max_tokens", "max_completion_tokens", "response_format", "reasoning_effort", "include_reasoning", "provider",
          "tools", "tool_choice", "parallel_tool_calls" };

    /// <summary>The extra fields, or null when the setting is empty or is not a JSON object (start-up reports the latter).</summary>
    public static JsonObject? ExtraBody(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Splits an answer from reasoning written inside it. Some models put "&lt;think&gt;...&lt;/think&gt;" in the content instead of the
    /// separate field. Reasoning that never ends means the budget ran out before an answer: the answer is then empty, never the reasoning.
    /// </summary>
    internal static (string Answer, int ReasoningChars) SplitReasoning(string content)
    {
        const string open = "<think>", close = "</think>";
        var end = content.LastIndexOf(close, StringComparison.OrdinalIgnoreCase);
        if (end >= 0) return (content[(end + close.Length)..].Trim(), end);
        return content.TrimStart().StartsWith(open, StringComparison.OrdinalIgnoreCase) ? ("", content.Length) : (content.Trim(), 0);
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
        (text, var reasoningChars) = SplitReasoning(text);
        // The separate reasoning field is measured and dropped.
        foreach (var field in new[] { "reasoning_content", "reasoning" })
            if (message.ValueKind == JsonValueKind.Object && message.TryGetProperty(field, out var reasoning) && reasoning.ValueKind == JsonValueKind.String)
            { reasoningChars += reasoning.GetString()!.Length; break; }
        var reason = choice.TryGetProperty("finish_reason", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
        var finish = reason switch { "stop" => FinishReason.Stop, "length" => FinishReason.Length, "content_filter" => FinishReason.ContentFilter, "tool_calls" => FinishReason.ToolCalls, _ => FinishReason.Unknown };
        // The model is the one that answered (OpenRouter may report the routed endpoint's model id).
        var answered = root.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() ?? model : model;
        return new ChatResponse(text, answered, Name, elapsed, Usage("prompt_tokens"), Usage("completion_tokens"), finish == FinishReason.Length)
            { Finish = finish, Structured = request.Schema is not null && Options.StructuredOutput, ReasoningChars = reasoningChars,
              ToolCalls = request.Tools is { Count: > 0 } && Capabilities.ToolCalling ? ReadToolCalls(message) : [] };
    }

    protected override string? ErrorCode(JsonElement root) =>
        root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
            ? (error.TryGetProperty("code", out var code) ? code.ToString() : error.TryGetProperty("type", out var type) ? type.GetString() : null)
            // NVIDIA reports problems as {"type":"urn:...:unprocessable-entity","title":...,"detail":...}: only the last part of the type is a code.
            : root.TryGetProperty("type", out var problem) && problem.ValueKind == JsonValueKind.String ? problem.GetString()!.Split(':')[^1]
            : null;
}
