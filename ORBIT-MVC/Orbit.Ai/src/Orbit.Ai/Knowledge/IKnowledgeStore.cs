using Orbit.Ai.Security;

namespace Orbit.Ai.Knowledge;

/// <summary>
/// Persistence + similarity search behind one replaceable seam. The harness uses <see cref="SqliteKnowledgeStore"/>;
/// production can swap in SQL Server (vector type), pgvector or Qdrant without touching ingestion or RAG code.
/// Implementations MUST apply <see cref="RetrievalFilter"/> in the query itself and only consider active versions.
/// </summary>
public interface IKnowledgeStore
{
    Task<KnowledgeSource?> GetSourceAsync(string sourceId, CancellationToken ct = default);
    Task<IReadOnlyList<KnowledgeSource>> ListSourcesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SourceVersion>> ListVersionsAsync(string sourceId, CancellationToken ct = default);

    /// <summary>Stores a new version, then atomically makes it the only active one for the source.</summary>
    Task<SourceVersion> AddVersionAsync(KnowledgeSource source, SourceVersion version, IReadOnlyList<Chunk> chunks, CancellationToken ct = default);

    Task RetireSourceAsync(string sourceId, CancellationToken ct = default);

    /// <summary>Sources the principal may read (metadata only; no chunk text is loaded).</summary>
    Task<IReadOnlyList<KnowledgeSource>> GetReadableSourcesAsync(RetrievalFilter filter, CancellationToken ct = default);

    /// <summary>All active chunks the principal may read. Used for lexical indexing.</summary>
    Task<IReadOnlyList<(Chunk Chunk, KnowledgeSource Source)>> GetReadableChunksAsync(RetrievalFilter filter, bool includeEmbeddings, CancellationToken ct = default);

    /// <summary>Monotonic counter that changes whenever readable content changes (cache invalidation for in-memory indexes).</summary>
    Task<long> GetRevisionAsync(CancellationToken ct = default);
}
