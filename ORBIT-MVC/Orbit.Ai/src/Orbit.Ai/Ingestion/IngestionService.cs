using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;

namespace Orbit.Ai.Ingestion;

public sealed record IngestionResult(KnowledgeSource Source, SourceVersion Version, int ChunkCount, int EmbeddedCount, bool Unchanged, IReadOnlyList<string> Warnings);

/// <summary>extract → chunk → (optionally) embed → store as a new active version. Permission is checked before any work.</summary>
public sealed class IngestionService
{
    private readonly IEnumerable<IDocumentTextExtractor> _extractors;
    private readonly IKnowledgeStore _store;
    private readonly IEmbeddingProvider? _embeddings;
    private readonly RagOptions _rag;
    private readonly AiOptions _all;
    private readonly ILogger<IngestionService> _log;

    public IngestionService(IEnumerable<IDocumentTextExtractor> extractors, IKnowledgeStore store, IOptions<AiOptions> options, ILogger<IngestionService> log, IEmbeddingProvider? embeddings = null)
    { _extractors = extractors; _store = store; _embeddings = embeddings; _rag = options.Value.Rag; _all = options.Value; _log = log; }

    public async Task<IngestionResult> IngestAsync(AiPrincipal actor, KnowledgeSource source, Stream content, string fileName, string? notes = null, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!AccessPolicy.CanManage(actor, source))
            throw new AiProviderException(AiErrorKind.Rejected, "ingestion", "The caller is not allowed to manage this source.");
        var extractor = _extractors.FirstOrDefault(e => e.CanHandle(fileName)) ?? throw new AiProviderException(AiErrorKind.Rejected, "ingestion", $"Unsupported file type: {Path.GetExtension(fileName)}");

        progress?.Report("extracting text");
        var doc = await Task.Run(() => extractor.Extract(content, fileName), ct);
        if (doc.PageCount == 0) throw new AiProviderException(AiErrorKind.Rejected, "ingestion", "No extractable text was found (scanned PDFs need OCR).");

        var embeddingModel = string.IsNullOrWhiteSpace(_all.Ollama.EmbeddingModel) || _embeddings is null ? null : _all.Ollama.EmbeddingModel;
        // Private (non-curriculum) text is never sent to a non-local embedding provider: the version is stored without vectors instead.
        var privacySkipped = embeddingModel is not null && !EmbeddingPrivacy.MayEmbed(_embeddings, [source.Scope]);
        if (privacySkipped) embeddingModel = null;
        var versions = await _store.ListVersionsAsync(source.Id, ct);
        var current = versions.FirstOrDefault(v => v.IsActive);
        if (current is not null && current.ContentHash == doc.ContentHash && current.EmbeddingModel == embeddingModel)
            return new IngestionResult(source, current, 0, 0, true, doc.Warnings);

        progress?.Report("chunking");
        var nextVersion = (versions.Count == 0 ? 0 : versions.Max(v => v.Number)) + 1;
        var chunks = new Chunker(_rag).Chunk(source.Id, nextVersion, doc.Pages);

        var warnings = doc.Warnings.ToList();
        var embedded = 0;
        if (embeddingModel is not null)
        {
            try
            {
                for (var i = 0; i < chunks.Count; i += 16)
                {
                    progress?.Report($"embedding {i}/{chunks.Count}");
                    var batch = chunks.Skip(i).Take(16).ToList();
                    var res = await _embeddings!.EmbedAsync(batch.Select(c => c.Text).ToList(), embeddingModel, ct);
                    for (var k = 0; k < batch.Count; k++) { batch[k].Embedding = res.Vectors[k]; embedded++; }
                }
            }
            catch (AiProviderException ex) when (ex.Kind != AiErrorKind.Cancelled)
            {
                _log.LogWarning("Embedding failed ({Kind}); storing version without vectors.", ex.Kind);
                warnings.Add($"Embeddings unavailable ({ex.Kind}); retrieval for this version is lexical only.");
                foreach (var c in chunks) c.Embedding = null; embedded = 0; embeddingModel = null;
            }
        }
        else warnings.Add(privacySkipped
            ? "Embeddings were not created: this source is private and the embedding provider is not local, so retrieval for this version is lexical only."
            : "No embedding model configured; retrieval for this version is lexical only.");

        var version = new SourceVersion { ContentHash = doc.ContentHash, PageCount = doc.PageCount, EmbeddingModel = embeddingModel, Notes = notes };
        version = await _store.AddVersionAsync(source, version, chunks, ct);
        return new IngestionResult(source, version, chunks.Count, embedded, false, warnings);
    }
}
