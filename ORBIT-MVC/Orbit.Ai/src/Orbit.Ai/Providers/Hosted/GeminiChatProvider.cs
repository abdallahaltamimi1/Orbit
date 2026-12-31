using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Abstractions;

namespace Orbit.Ai.Providers.Hosted;

/// <summary>
/// Google Gemini API, REST generateContent (Step 6). Field names from the API reference read 2026-12-19
/// (aistudio.google.com/api-reference/generate-content): systemInstruction, contents[].role ("user"/"model"), generationConfig
/// (maxOutputTokens, responseMimeType, responseJsonSchema, thinkingConfig.thinkingLevel), candidates[].finishReason, usageMetadata.
/// Thought parts ("thought": true) are never part of the answer. The key travels only in the x-goog-api-key header.
/// </summary>
public sealed class GeminiChatProvider(string name, HttpClient http, HostedProviderOptions options, Func<string?> apiKey, ILogger<GeminiChatProvider> log)
    : HostedChatProvider(name, http, options, apiKey, log)
{
    protected override HttpRequestMessage BuildRequest(ChatRequest request, string model, string apiKey)
    {
        var generation = new JsonObject
        {
            ["temperature"] = request.Temperature,   // ignored by newer models (documented); harmless
            ["maxOutputTokens"] = OutputBudget(request)   // G1: thinking tokens share this budget
        };
        if (request.Schema is { } schema && Options.StructuredOutput)
        {
            generation["responseMimeType"] = "application/json";
            generation["responseJsonSchema"] = PortableSchema(schema);
        }
        if (!string.IsNullOrWhiteSpace(Options.ThinkingLevel))
            generation["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = Options.ThinkingLevel.Trim().ToUpperInvariant() };
        var body = new JsonObject
        {
            ["contents"] = new JsonArray(request.Messages.Where(m => m.Role != ChatRole.System).Select(m => (JsonNode)new JsonObject
            {
                ["role"] = m.Role == ChatRole.Assistant ? "model" : "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = m.Content })
            }).ToArray()),
            ["generationConfig"] = generation
        };
        var system = string.Join("\n\n", request.Messages.Where(m => m.Role == ChatRole.System).Select(m => m.Content));
        if (system.Length > 0) body["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) };
        var message = new HttpRequestMessage(HttpMethod.Post, $"{Options.BaseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(model)}:generateContent")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        message.Headers.Add("x-goog-api-key", apiKey);
        return message;
    }

    protected override ChatResponse ReadResponse(JsonElement root, ChatRequest request, string model, TimeSpan elapsed)
    {
        int? Usage(string field) => root.TryGetProperty("usageMetadata", out var usage) && usage.TryGetProperty(field, out var value) && value.TryGetInt32(out var n) ? n : null;
        var structured = request.Schema is not null && Options.StructuredOutput;
        // A prompt blocked before generation has no candidate.
        if (root.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out _) &&
            (!root.TryGetProperty("candidates", out var none) || none.GetArrayLength() == 0))
            return new ChatResponse("", model, Name, elapsed, Usage("promptTokenCount"), 0, false) { Finish = FinishReason.ContentFilter, Structured = structured };
        if (!root.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0)
            throw new AiProviderException(AiErrorKind.BadResponse, Name, "The response had no candidate.");
        var candidate = candidates[0];
        var text = new StringBuilder();
        if (candidate.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts))
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True) continue;
                if (part.TryGetProperty("text", out var piece)) text.Append(piece.GetString());
            }
        var reason = candidate.TryGetProperty("finishReason", out var r) ? r.GetString() : null;
        var finish = reason switch
        {
            "STOP" => FinishReason.Stop,
            "MAX_TOKENS" => FinishReason.Length,
            "SAFETY" or "RECITATION" or "BLOCKLIST" or "PROHIBITED_CONTENT" or "SPII" => FinishReason.ContentFilter,
            _ => FinishReason.Unknown
        };
        return new ChatResponse(text.ToString().Trim(), model, Name, elapsed, Usage("promptTokenCount"), Usage("candidatesTokenCount"), finish == FinishReason.Length)
            { Finish = finish, Structured = structured };
    }

    protected override string? ErrorCode(JsonElement root) =>
        root.TryGetProperty("error", out var error) && error.TryGetProperty("status", out var status) ? status.GetString() : null;
}
