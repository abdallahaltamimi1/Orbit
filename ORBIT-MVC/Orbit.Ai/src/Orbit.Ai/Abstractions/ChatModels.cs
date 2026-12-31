namespace Orbit.Ai.Abstractions;

/// <summary>Tool is the result of a tool the model asked for (see <see cref="ToolCall"/>).</summary>
public enum ChatRole { System, User, Assistant, Tool }

public sealed record ChatMessage(ChatRole Role, string Content)
{
    /// <summary>On an assistant message: the tools the model asked for.</summary>
    public IReadOnlyList<ToolCall>? ToolCalls { get; init; }
    /// <summary>On a tool message: which call this is the result of.</summary>
    public string? ToolCallId { get; init; }
}

/// <summary>A tool the model may ask for. It only describes the tool: the application decides whether and how a call is carried out.</summary>
/// <param name="ParametersJson">A JSON Schema object for the arguments.</param>
public sealed record ToolDefinition(string Name, string Description, string ParametersJson);

/// <summary>What the model asked for. The arguments are text written by a model: they must be parsed and checked like any other untrusted input.</summary>
public sealed record ToolCall(string Id, string Name, string ArgumentsJson);

public enum ToolChoice { Auto, Required, None }

/// <summary>
/// Provider-neutral generation request. Model is optional: the provider falls back to its configured default.
/// <paramref name="Schema"/> (Step 5) asks for JSON that matches a schema; a provider without schema support ignores it and answers in text,
/// so callers must always handle both. <paramref name="Purpose"/> names the educational task (for example "TeacherLessonPlan"); it is used
/// only to route the request to the configured provider, never to change what is validated.
/// </summary>
public sealed record ChatRequest(
    IReadOnlyList<ChatMessage> Messages,
    string? Model = null,
    double Temperature = 0.2,
    int? MaxOutputTokens = null,
    TimeSpan? Timeout = null,
    ResponseSchema? Schema = null,
    string? Purpose = null)
{
    /// <summary>Sent only to a provider with <see cref="ProviderCapabilities.ToolCalling"/>; any other provider ignores it.</summary>
    public IReadOnlyList<ToolDefinition>? Tools { get; init; }
    public ToolChoice ToolChoice { get; init; }
}

/// <summary>A JSON schema for structured output. <see cref="Json"/> is a JSON Schema object (draft 2020-12 subset: object, array, string, integer).</summary>
public sealed record ResponseSchema(string Name, string Json);

/// <summary>Why generation stopped, normalized across providers.</summary>
public enum FinishReason
{
    /// <summary>The provider did not say.</summary>
    Unknown,
    /// <summary>The model finished on its own.</summary>
    Stop,
    /// <summary>The output limit was reached: the text may be cut off.</summary>
    Length,
    /// <summary>The provider's safety system stopped or refused the answer.</summary>
    ContentFilter,
    /// <summary>The model stopped to ask for a tool.</summary>
    ToolCalls
}

public sealed record ChatResponse(
    string Text,
    string Model,
    string Provider,
    TimeSpan Elapsed,
    int? PromptTokens,
    int? OutputTokens,
    bool Truncated)
{
    /// <summary>Normalized stop reason. <see cref="ChatResponse.Truncated"/> stays the single flag every caller checks (Length implies it).</summary>
    public FinishReason Finish { get => finish ?? (Truncated ? FinishReason.Length : FinishReason.Unknown); init => finish = value; }
    private readonly FinishReason? finish;
    /// <summary>True when the provider enforced the request's schema (the text is then JSON). False for text answers.</summary>
    public bool Structured { get; init; }
    /// <summary>Length of the reasoning the provider returned apart from the answer. The reasoning itself is dropped: it is not verified, stored or shown.</summary>
    public int ReasoningChars { get; init; }
    /// <summary>The tools the model asked for. Empty for an ordinary answer.</summary>
    public IReadOnlyList<ToolCall> ToolCalls { get; init; } = [];
}

/// <summary>How a provider can constrain its output format.</summary>
public enum StructuredOutputSupport
{
    /// <summary>Text only. A schema in the request is ignored.</summary>
    None,
    /// <summary>The provider enforces a JSON schema.</summary>
    JsonSchema
}

/// <summary>
/// What a chat provider can do (Step 5). Declared by the provider, used by the engine to decide whether to ask for structured output.
/// Capabilities never relax validation: every answer goes through the same verifier whatever the provider claims.
/// </summary>
public sealed record ProviderCapabilities(
    bool IsLocal,
    StructuredOutputSupport StructuredOutput = StructuredOutputSupport.None,
    bool Streaming = false,
    bool ReportsTokenUsage = false,
    bool ReportsTruncation = false,
    /// <summary>The provider can return verbatim cited spans of supplied documents (not used yet; see the Step 5 report).</summary>
    bool DocumentCitations = false,
    /// <summary>The provider was seen to follow a large nested schema (a whole lesson), not only a small one. Set per model, after a test.</summary>
    bool NestedJson = false,
    /// <summary>The provider accepts tool definitions and returns tool calls.</summary>
    bool ToolCalling = false)
{
    public static ProviderCapabilities TextOnly(bool isLocal) => new(isLocal);
}

public sealed record EmbeddingResult(IReadOnlyList<float[]> Vectors, string Model, string Provider, TimeSpan Elapsed);

public enum AiErrorKind
{
    /// <summary>The provider could not be reached (service down, refused connection, DNS).</summary>
    Unavailable,
    /// <summary>The call exceeded the configured timeout.</summary>
    Timeout,
    /// <summary>The configured model is not installed or not known to the provider.</summary>
    ModelNotFound,
    /// <summary>The provider answered with an error status or malformed payload.</summary>
    BadResponse,
    /// <summary>The caller cancelled the operation.</summary>
    Cancelled,
    /// <summary>The request was refused locally (policy, data-residency or validation).</summary>
    Rejected,
    /// <summary>The provider is throttling requests (HTTP 429). Retryable after a delay.</summary>
    RateLimited,
    /// <summary>The provider refused the credentials (HTTP 401/403). Never retried; the key is never echoed in the message.</summary>
    Unauthorized
}

/// <summary>The only exception type provider implementations surface to callers, so UI layers can map failures without knowing the provider.</summary>
public sealed class AiProviderException : Exception
{
    public AiErrorKind Kind { get; }
    public string Provider { get; }
    public AiProviderException(AiErrorKind kind, string provider, string message, Exception? inner = null) : base(message, inner)
    { Kind = kind; Provider = provider; }
}

public interface IChatModelProvider
{
    string Name { get; }
    /// <summary>True when prompts never leave the organisation's own infrastructure. Policy uses this to refuse private data for external providers.</summary>
    bool IsLocal { get; }
    Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default);
    IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default);
    Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default);
    /// <summary>What this provider supports. Default: text only.</summary>
    ProviderCapabilities Capabilities => ProviderCapabilities.TextOnly(IsLocal);
    /// <summary>Whether a request with this purpose stays on the organisation's own infrastructure (a routing provider answers per purpose).</summary>
    bool IsLocalFor(string? purpose) => IsLocal;
    /// <summary>The capabilities of the provider that would answer a request with this purpose.</summary>
    ProviderCapabilities CapabilitiesFor(string? purpose) => Capabilities;
}

public interface IEmbeddingProvider
{
    string Name { get; }
    bool IsLocal { get; }
    string DefaultModel { get; }
    Task<EmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, string? model = null, CancellationToken cancellationToken = default);
}

public sealed record ProviderHealth(bool Reachable, string? Version, IReadOnlyList<string> Models, string? Error);
