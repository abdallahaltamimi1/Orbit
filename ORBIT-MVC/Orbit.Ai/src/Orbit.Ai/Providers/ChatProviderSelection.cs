using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Providers.Ollama;

namespace Orbit.Ai.Providers;

/// <summary>
/// Builds the engine's <see cref="IChatModelProvider"/> from <see cref="AiProviderOptions"/> (Step 5). Configuration chooses the provider;
/// nothing in the engine names a vendor. Rules:
///   - "ollama" is built in. Any other name must be registered by the host as a keyed singleton
///     (<c>services.AddKeyedSingleton&lt;IChatModelProvider&gt;("anthropic", ...)</c>); an unknown name stops the application.
///   - A provider that is not local is accepted only when <see cref="AiProviderOptions.HostedAllowed"/> is true.
///   - With no routes and the default "ollama", the result IS the Ollama provider (no wrapper): today's behaviour is unchanged.
/// </summary>
public static class ChatProviderSelection
{
    public static IChatModelProvider Build(IServiceProvider services, AiProviderOptions options)
    {
        IChatModelProvider Resolve(string name) => ChatProviderSelection.Resolve(services, options, name);
        var fallback = Resolve(options.Chat);
        if (options.Routes.Count == 0) return fallback;
        var routes = options.Routes.ToDictionary(route => route.Key, route => Resolve(route.Value), StringComparer.OrdinalIgnoreCase);
        return new RoutingChatProvider(fallback, routes);
    }

    /// <summary>The provider with this name, if the settings allow its use at all.</summary>
    internal static IChatModelProvider Resolve(IServiceProvider services, AiProviderOptions options, string name)
    {
        var provider = string.Equals(name, AiProviderOptions.OllamaName, StringComparison.OrdinalIgnoreCase)
            ? services.GetRequiredService<OllamaProvider>()
            : services.GetKeyedService<IChatModelProvider>(name)
              ?? throw new InvalidOperationException($"Orbit:Ai:Providers names the chat provider '{name}', but no provider with that name is registered.");
        if (!provider.IsLocal && !options.HostedAllowed)
            throw new InvalidOperationException($"The chat provider '{name}' sends prompts outside ORBIT's infrastructure. " +
                                                "Set Orbit:Ai:Providers:HostedAllowed to true only after this has been approved.");
        if (options.Hosted.TryGetValue(name, out var hosted) && hosted.EvaluationOnly)
            throw new InvalidOperationException($"The chat provider '{name}' is for manual evaluation only (EvaluationOnly). ORBIT cannot use it for real tasks.");
        return provider;
    }
}

/// <summary>One provider that could answer a task, with what it can do and where its data goes.</summary>
public sealed record ChatCandidate(IChatModelProvider Provider, bool IsLocal, ProviderCapabilities Capabilities);

/// <summary>
/// The providers of a task in the order to try them: the configured one, then <see cref="AiProviderOptions.Fallbacks"/>. It only lists them. The caller decides
/// for each one whether the data may go there, so a fallback can never quietly turn a local request into an external one.
/// </summary>
public sealed class ChatFallbacks(IServiceProvider services, IChatModelProvider chat, Microsoft.Extensions.Options.IOptions<AiOptions> options)
{
    public IReadOnlyList<ChatCandidate> For(string purpose)
    {
        var others = options.Value.Providers.Fallbacks.GetValueOrDefault(purpose, []).Select(name => ChatProviderSelection.Resolve(services, options.Value.Providers, name));
        return [new ChatCandidate(chat, chat.IsLocalFor(purpose), chat.CapabilitiesFor(purpose)), .. others.Select(p => new ChatCandidate(p, p.IsLocal, p.Capabilities))];
    }
}

/// <summary>
/// Sends each request to the provider configured for its <see cref="ChatRequest.Purpose"/> (the educational task), else to the default.
/// It adds no behaviour of its own: timeouts, retries and errors are the chosen provider's. <see cref="IsLocal"/> is true only when every
/// configured provider is local; <see cref="IsLocalFor"/> answers for one purpose, which is what the privacy guards use.
/// </summary>
public sealed class RoutingChatProvider(IChatModelProvider fallback, IReadOnlyDictionary<string, IChatModelProvider> routes) : IChatModelProvider
{
    private IChatModelProvider For(string? purpose) =>
        purpose is not null && routes.TryGetValue(purpose, out var provider) ? provider : fallback;

    public string Name => "router";
    public bool IsLocal => fallback.IsLocal && routes.Values.All(provider => provider.IsLocal);
    public bool IsLocalFor(string? purpose) => For(purpose).IsLocal;
    public ProviderCapabilities Capabilities => fallback.Capabilities;
    public ProviderCapabilities CapabilitiesFor(string? purpose) => For(purpose).Capabilities;
    public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        For(request.Purpose).ChatAsync(request, cancellationToken);
    public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        For(request.Purpose).StreamAsync(request, cancellationToken);
    public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => fallback.CheckHealthAsync(cancellationToken);
}
