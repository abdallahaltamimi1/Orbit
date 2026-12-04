using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Ai.Text;

namespace Orbit.Ai.Retrieval;

public sealed record RetrievalResult(IReadOnlyList<RetrievedChunk> Chunks, bool Sufficient, double TermCoverage, string Mode, IReadOnlyList<string> QueryTerms);

/// <summary>
/// Permission-filtered hybrid retrieval: BM25 over Arabic/English-normalised tokens, plus cosine similarity when chunk and query
/// embeddings exist. The filter is applied by the store before any text is loaded.
/// </summary>
public sealed class HybridRetriever
{
    private const double K1 = 1.4, B = 0.75;
    private readonly IKnowledgeStore _store;
    private readonly IEmbeddingProvider? _embeddings;
    private readonly AiOptions _opt;

    public HybridRetriever(IKnowledgeStore store, IOptions<AiOptions> options, IEmbeddingProvider? embeddings = null)
    { _store = store; _embeddings = embeddings; _opt = options.Value; }

    public async Task<RetrievalResult> RetrieveAsync(string query, RetrievalFilter filter, int? topK = null, CancellationToken ct = default)
    {
        var k = topK ?? _opt.Rag.TopK;
        var readable = await _store.GetReadableChunksAsync(filter, includeEmbeddings: true, ct);
        var terms = ArabicText.Tokenize(query).Where(t => t.Length >= 2).Distinct().ToList();
        if (readable.Count == 0 || terms.Count == 0)
            return new RetrievalResult(Array.Empty<RetrievedChunk>(), false, 0, "empty", terms);

        // ---- lexical (BM25) ----
        var docs = readable.Select(r => ArabicText.Tokenize(r.Chunk.Text, dropStopWords: false)).ToList();
        var avgLen = docs.Average(d => (double)d.Count);
        var df = new Dictionary<string, int>();
        foreach (var d in docs) foreach (var t in d.Distinct()) df[t] = df.GetValueOrDefault(t) + 1;
        var n = docs.Count;
        double Idf(string t) => Math.Log(1 + (n - df.GetValueOrDefault(t) + 0.5) / (df.GetValueOrDefault(t) + 0.5));
        var maxScore = terms.Sum(t => Idf(t) * (K1 + 1));
        var lex = new double[n];
        for (var i = 0; i < n; i++)
        {
            var tf = docs[i].GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            foreach (var t in terms)
            {
                if (!tf.TryGetValue(t, out var f)) continue;
                lex[i] += Idf(t) * f * (K1 + 1) / (f + K1 * (1 - B + B * docs[i].Count / avgLen));
            }
            lex[i] = maxScore > 0 ? lex[i] / maxScore : 0;
        }

        // ---- vector ----
        var vec = new double[n]; var mode = "lexical";
        if (_embeddings is not null && !string.IsNullOrWhiteSpace(_opt.Ollama.EmbeddingModel) && readable.Any(r => r.Chunk.Embedding is not null))
        {
            try
            {
                var q = (await _embeddings.EmbedAsync(new[] { query }, _opt.Ollama.EmbeddingModel, ct)).Vectors[0];
                for (var i = 0; i < n; i++) if (readable[i].Chunk.Embedding is { } e && e.Length == q.Length) vec[i] = Math.Max(0, Cosine(q, e));
                mode = "hybrid";
            }
            catch (AiProviderException ex) when (ex.Kind != AiErrorKind.Cancelled) { mode = "lexical (embedding failed: " + ex.Kind + ")"; }
        }

        var ranked = Enumerable.Range(0, n)
            .Select(i => (i, score: mode == "hybrid" ? 0.45 * lex[i] + 0.55 * vec[i] : lex[i]))
            .OrderByDescending(x => x.score).Take(Math.Max(k, 1)).ToList();
        var top = ranked.Select(x => new RetrievedChunk(readable[x.i].Chunk, readable[x.i].Source, x.score, lex[x.i], vec[x.i])).ToList();

        // ---- sufficiency: enough distinctive question terms must actually occur in the retrieved text ----
        var pool = new HashSet<string>(ranked.SelectMany(x => docs[x.i]));
        var distinct = terms.Where(t => t.Length >= 3 || char.IsDigit(t[0])).DefaultIfEmpty().Where(t => t is not null).ToList();
        var coverage = distinct.Count == 0 ? 0 : distinct.Count(t => pool.Contains(t!)) / (double)distinct.Count;
        var bestVec = top.Count == 0 ? 0 : top.Max(c => c.VectorScore);
        var lexicalPass = top.Count > 0 && top.Max(x => x.LexicalScore) >= _opt.Rag.MinRelevance && coverage >= _opt.Rag.MinTermCoverage;
        // With embeddings, semantic similarity is the primary signal (it survives paraphrase and language switches); lexical overlap remains a second route.
        var sufficient = mode == "hybrid" ? bestVec >= VectorThreshold() || lexicalPass : lexicalPass;
        return new RetrievalResult(top, sufficient, coverage, mode, terms);
    }

    /// <summary>Distinct languages of the sources this principal can read (used to decide whether a question needs translating for retrieval).</summary>
    public async Task<IReadOnlyList<string>> SourceLanguagesAsync(RetrievalFilter filter, CancellationToken ct = default)
    {
        var readable = await _store.GetReadableSourcesAsync(filter, ct);
        return readable.Select(r => r.Language).Distinct().ToList();
    }

    private double VectorThreshold()
    {
        var name = _opt.Ollama.EmbeddingModel.Split(':')[0];
        return _opt.Rag.VectorThresholds.TryGetValue(name, out var t) ? t : _opt.Rag.MinVectorSimilarity;
    }

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return na == 0 || nb == 0 ? 0 : dot / Math.Sqrt(na * nb);
    }
}
