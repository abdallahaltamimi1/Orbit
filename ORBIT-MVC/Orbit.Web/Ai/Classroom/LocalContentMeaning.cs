using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Abstractions;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Classroom;

/// <summary><see cref="IContentMeaning"/> with the embedding model the textbook search already uses (BGE-M3). A model outside this computer is refused.</summary>
public sealed class LocalContentMeaning(IEmbeddingProvider embeddings, OrbitIdentityContext db, ILogger<LocalContentMeaning> log) : IContentMeaning
{
    private const int Batch = 16, MaxText = 1500;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    public async Task<IReadOnlyList<double>?> CompareAsync(IReadOnlyList<(string First, string Second)> pairs, CancellationToken ct)
    {
        if (pairs.Count == 0) return [];
        var vectors = await EmbedAsync([.. pairs.SelectMany(pair => new[] { pair.First, pair.Second })], ct);
        return vectors is null ? null : [.. pairs.Select((_, i) => Cosine(vectors[2 * i], vectors[2 * i + 1]))];
    }

    public async Task<IReadOnlyDictionary<Guid, double>?> NearAsync(string text, IReadOnlyList<MeaningItem> items, CancellationToken ct)
    {
        if (items.Count == 0) return new Dictionary<Guid, double>();
        var model = embeddings.DefaultModel;
        var ids = items.Select(item => item.Id).ToList();
        var stored = (await db.Set<ContentEmbedding>().AsNoTracking().Where(row => ids.Contains(row.ContentId)).ToListAsync(ct)).ToDictionary(row => (row.Kind, row.ContentId));
        var known = new Dictionary<Guid, float[]>();
        var missing = new List<MeaningItem>();
        foreach (var item in items)
            if (stored.GetValueOrDefault((item.Kind, item.Id)) is { } row && row.Model == model && row.TextHash == Hash(item.Text)) known[item.Id] = MemoryMarshal.Cast<byte, float>(row.Vector).ToArray();
            else missing.Add(item);

        if (await EmbedAsync([text, .. missing.Select(item => item.Text)], ct) is not { } vectors) return null;
        for (var i = 0; i < missing.Count; i++) known[missing[i].Id] = vectors[i + 1];
        await StoreAsync(missing, known, model, ct);
        return known.ToDictionary(row => row.Key, row => Cosine(vectors[0], row.Value));
    }

    private async Task StoreAsync(IReadOnlyList<MeaningItem> items, IReadOnlyDictionary<Guid, float[]> vectors, string model, CancellationToken ct)
    {
        foreach (var item in items)
        {
            var (hash, vector, now) = (Hash(item.Text), MemoryMarshal.AsBytes(vectors[item.Id].AsSpan()).ToArray(), DateTimeOffset.UtcNow);
            try
            {
                var changed = await db.Set<ContentEmbedding>().Where(row => row.Kind == item.Kind && row.ContentId == item.Id).ExecuteUpdateAsync(set => set
                    .SetProperty(row => row.TextHash, hash).SetProperty(row => row.Model, model).SetProperty(row => row.Vector, vector).SetProperty(row => row.UpdatedAt, now), ct);
                if (changed > 0) continue;
                var added = db.Add(new ContentEmbedding { Kind = item.Kind, ContentId = item.Id, TextHash = hash, Model = model, Vector = vector, UpdatedAt = now });
                try { await db.SaveChangesAsync(ct); }
                finally { added.State = EntityState.Detached; }
            }
            // Another student opened a lesson at the same moment and stored the same value first.
            catch (DbUpdateException) { }
        }
    }

    private async Task<List<float[]>?> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (!embeddings.IsLocal) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            var result = new List<float[]>();
            foreach (var part in texts.Select(text => text.Length <= MaxText ? text : text[..MaxText]).Chunk(Batch))
                result.AddRange((await embeddings.EmbedAsync(part, null, limit.Token)).Vectors);
            return result.Count == texts.Count ? result : null;
        }
        catch (AiProviderException error) { log.LogWarning("The local embedding model did not answer: {Kind}", error.Kind); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { log.LogWarning("The local embedding model was too slow."); }
        ct.ThrowIfCancellationRequested();
        return null;
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length) return 0;
        double dot = 0, first = 0, second = 0;
        for (var i = 0; i < a.Length; i++) { dot += a[i] * b[i]; first += a[i] * a[i]; second += b[i] * b[i]; }
        return first == 0 || second == 0 ? 0 : dot / Math.Sqrt(first * second);
    }
}
