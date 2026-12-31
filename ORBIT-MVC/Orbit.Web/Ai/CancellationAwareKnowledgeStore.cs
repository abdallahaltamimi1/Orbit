using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai;

/// <summary>
/// A decorator around the SQL Server store: the same methods, but a cancelled query always ends as an <see cref="OperationCanceledException"/>.
/// The AI engine, which knows nothing about SQL Server, only understands that. The queries and permission rules stay in the inner store.
/// Before the engine reads texts, the list of textbooks that may be sent to the hosted model is brought up to date.
/// </summary>
public sealed class CancellationAwareKnowledgeStore(SqlServerKnowledgeStore inner, HostedTextbooks hosted) : IKnowledgeStore
{
    public Task<KnowledgeSource?> GetSourceAsync(string sourceId, CancellationToken ct = default) =>
        DatabaseErrors.RunAsync(() => inner.GetSourceAsync(sourceId, ct), ct);
    public Task<IReadOnlyList<KnowledgeSource>> ListSourcesAsync(CancellationToken ct = default) =>
        DatabaseErrors.RunAsync(() => inner.ListSourcesAsync(ct), ct);
    public Task<IReadOnlyList<SourceVersion>> ListVersionsAsync(string sourceId, CancellationToken ct = default) =>
        DatabaseErrors.RunAsync(() => inner.ListVersionsAsync(sourceId, ct), ct);
    public Task<SourceVersion> AddVersionAsync(KnowledgeSource source, SourceVersion version, IReadOnlyList<Chunk> chunks, CancellationToken ct = default) =>
        DatabaseErrors.RunAsync(() => inner.AddVersionAsync(source, version, chunks, ct), ct);
    public Task RetireSourceAsync(string sourceId, CancellationToken ct = default) =>
        DatabaseErrors.RunAsync(async () => { await inner.RetireSourceAsync(sourceId, ct); return true; }, ct);
    public Task<IReadOnlyList<KnowledgeSource>> GetReadableSourcesAsync(RetrievalFilter filter, CancellationToken ct = default) =>
        DatabaseErrors.RunAsync(async () => { await hosted.RefreshAsync(ct); return await inner.GetReadableSourcesAsync(filter, ct); }, ct);
    public Task<IReadOnlyList<(Chunk Chunk, KnowledgeSource Source)>> GetReadableChunksAsync(RetrievalFilter filter, bool includeEmbeddings, CancellationToken ct = default) =>
        DatabaseErrors.RunAsync(async () => { await hosted.RefreshAsync(ct); return await inner.GetReadableChunksAsync(filter, includeEmbeddings, ct); }, ct);
    public Task<long> GetRevisionAsync(CancellationToken ct = default) =>
        DatabaseErrors.RunAsync(() => inner.GetRevisionAsync(ct), ct);
}
