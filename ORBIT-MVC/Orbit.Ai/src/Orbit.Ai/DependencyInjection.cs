using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Providers.Ollama;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;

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
        services.AddHttpClient<OllamaProvider>();
        services.AddSingleton<IChatModelProvider>(sp => sp.GetRequiredService<OllamaProvider>());
        services.AddSingleton<IEmbeddingProvider>(sp => sp.GetRequiredService<OllamaProvider>());
        if (storePath is not null) services.AddSingleton<IKnowledgeStore>(_ => new SqliteKnowledgeStore(storePath, requireAuthorizedSources));
        services.AddSingleton<IDocumentTextExtractor, PdfTextExtractor>();
        services.AddSingleton<IDocumentTextExtractor, PlainTextExtractor>();
        services.AddSingleton<IngestionService>();
        services.AddSingleton<HybridRetriever>();
        services.AddSingleton<RagService>();
        return services;
    }

    public static IServiceCollection AddOrbitAi(this IServiceCollection services, IConfiguration configuration, string? storePath = null, bool requireAuthorizedSources = true)
        => services.AddOrbitAi(o => configuration.GetSection(AiOptions.SectionName).Bind(o), storePath, requireAuthorizedSources);
}
