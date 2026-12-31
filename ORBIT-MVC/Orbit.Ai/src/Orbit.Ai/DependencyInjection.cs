using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Providers;
using Orbit.Ai.Providers.Hosted;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orbit.Ai.Providers.Ollama;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;

namespace Orbit.Ai;


public static class OrbitAiServiceCollectionExtensions
{
    /// <summary>
    /// Registers the AI foundation. The host supplies the store (for example a SQL Server implementation later);
    /// the default is the isolated SQLite store at <paramref name="storePath"/>.
    /// </summary>
    public static IServiceCollection AddOrbitAi(this IServiceCollection services, Action<AiOptions>? configure = null, string? storePath = null, bool requireAuthorizedSources = true)
    {
        services.AddOptions<AiOptions>().Configure(o => configure?.Invoke(o));
        // AI endpoints are called directly and never follow redirects: a trusted endpoint must not be able to hand a request (and the
        // protected data in it) on to another address, and a local endpoint is not routed through a system proxy.
        services.AddHttpClient<OllamaProvider>().ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
        // Step 5: the chat provider is chosen by configuration (Orbit:Ai:Providers). The default is the local Ollama provider, unchanged.
        // Retrieval embeddings stay local (Ollama) on purpose: evidence checking must not depend on the generation provider.
        services.AddSingleton<IChatModelProvider>(sp => ChatProviderSelection.Build(sp, sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value.Providers));
        services.AddSingleton<ChatFallbacks>();
        services.AddSingleton<IEmbeddingProvider>(sp => sp.GetRequiredService<OllamaProvider>());
        AddHostedChatProviders(services, configure);
        if (storePath is not null) services.AddSingleton<IKnowledgeStore>(_ => new SqliteKnowledgeStore(storePath, requireAuthorizedSources));
        services.AddSingleton<IDocumentTextExtractor, PdfTextExtractor>();
        services.AddSingleton<IDocumentTextExtractor, PlainTextExtractor>();
        services.AddSingleton<IngestionService>();
        services.AddSingleton<HybridRetriever>();
        services.AddSingleton(sp =>
        {
            var chat = sp.GetRequiredService<IChatModelProvider>();
            RagService Engine(IChatModelProvider provider, RagService? local) => new(sp.GetRequiredService<HybridRetriever>(), provider,
                sp.GetRequiredService<IOptions<AiOptions>>(), sp.GetRequiredService<ILogger<RagService>>(), sp.GetService<IEmbeddingProvider>(), local, sp.GetService<ISchoolMaterialConsent>());
            // The default model is local and some task is routed to a hosted one: the tasks that stay local are answered by this second engine, completely.
            var needsLocal = !chat.IsLocal && chat.IsLocalFor(null);
            return Engine(chat, needsLocal ? Engine(sp.GetRequiredService<OllamaProvider>(), null) : null);
        });
        return services;
    }

    /// <summary>
    /// Step 6: every entry of Orbit:Ai:Providers:Hosted becomes a keyed <see cref="IChatModelProvider"/> under its name. Registering does not
    /// contact anyone and does not select it: selection still needs HostedAllowed (and textbook passages need their own approval). The key is
    /// read at call time from the host's configuration (user secrets, environment variables) under the entry's ApiKeySetting, or from the
    /// environment variable of that name when no configuration is registered.
    /// </summary>
    private static void AddHostedChatProviders(IServiceCollection services, Action<AiOptions>? configure)
    {
        var preview = new AiOptions();
        configure?.Invoke(preview);
        foreach (var name in preview.Providers.Hosted.Keys)
        {
            var key = name;
            services.AddHttpClient("orbit-ai-hosted-" + key).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
            services.AddKeyedSingleton<IChatModelProvider>(key, (sp, _) =>
            {
                var options = sp.GetRequiredService<IOptions<AiOptions>>().Value.Providers.Hosted[key];
                var configuration = sp.GetService<IConfiguration>();
                Func<string?> apiKey = () => string.IsNullOrWhiteSpace(options.ApiKeySetting) ? null
                    : configuration?[options.ApiKeySetting] ?? Environment.GetEnvironmentVariable(options.ApiKeySetting);
                var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient("orbit-ai-hosted-" + key);
                return options.Kind switch
                {
                    HostedProviderOptions.GeminiKind => new GeminiChatProvider(key, http, options, apiKey, sp.GetRequiredService<ILogger<GeminiChatProvider>>()),
                    HostedProviderOptions.OpenAiCompatibleKind => new OpenAiCompatibleChatProvider(key, http, options, apiKey, sp.GetRequiredService<ILogger<OpenAiCompatibleChatProvider>>()),
                    _ => throw new InvalidOperationException($"Orbit:Ai:Providers:Hosted:{key}:Kind must be 'gemini' or 'openai-compatible'.")
                };
            });
        }
    }

    public static IServiceCollection AddOrbitAi(this IServiceCollection services, IConfiguration configuration, string? storePath = null, bool requireAuthorizedSources = true)
        => services.AddOrbitAi(o => configuration.GetSection(AiOptions.SectionName).Bind(o), storePath, requireAuthorizedSources);
}
