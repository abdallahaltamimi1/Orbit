namespace Orbit.Ai.Abstractions;

public enum ChatRole { System, User, Assistant }

public sealed record ChatMessage(ChatRole Role, string Content);

/// <summary>Provider-neutral generation request. Model is optional: the provider falls back to its configured default.</summary>
public sealed record ChatRequest(
    IReadOnlyList<ChatMessage> Messages,
    string? Model = null,
    double Temperature = 0.2,
    int? MaxOutputTokens = null,
    TimeSpan? Timeout = null);

public sealed record ChatResponse(
    string Text,
    string Model,
    string Provider,
    TimeSpan Elapsed,
    int? PromptTokens,
    int? OutputTokens,
    bool Truncated);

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
    Rejected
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
}

public interface IEmbeddingProvider
{
    string Name { get; }
    bool IsLocal { get; }
    string DefaultModel { get; }
    Task<EmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, string? model = null, CancellationToken cancellationToken = default);
}

public sealed record ProviderHealth(bool Reachable, string? Version, IReadOnlyList<string> Models, string? Error);
