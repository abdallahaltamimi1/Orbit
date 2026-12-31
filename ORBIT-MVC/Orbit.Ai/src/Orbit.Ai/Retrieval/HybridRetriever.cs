using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Ai.Text;

namespace Orbit.Ai.Retrieval;

/// <summary>
/// "Prefer lesson content": used when a lesson is generated. Contents pages and other front matter are ranked down so a lesson title that
/// is printed in the table of contents does not bring the contents page back instead of the lesson. When the lesson's printed page range
/// is known (<see cref="SourceId"/>, <see cref="From"/>, <see cref="To"/>), chunks of that source that overlap the range are ranked up.
/// The range is only a preference: without it, or when no chunk is in range, ranking falls back to meaning and wording alone.
/// <see cref="MinCoverage"/> is for a lesson whose title the teacher typed: the retrieved text must contain at least that share of the title's
/// distinctive words, so a title no book covers is refused instead of being answered from whatever the nearest pages are about.
/// Authorization is never affected: the store has already removed every chunk the reader may not see.
/// </summary>
public sealed record PageHint(string? SourceId = null, int From = 0, int To = 0, double? MinCoverage = null)
{
    public bool HasRange => SourceId is not null && From >= 1 && To >= From;

    /// <summary>The official lesson's own title in both languages, as the curriculum stores it. Null for a typed title.</summary>
    public string? TitleAr { get; init; }
    public string? TitleEn { get; init; }

    /// <summary>
    /// The same official title in another language, or null when the query is not this lesson's title. A title is too short for a meaning search
    /// to find it in a text of another language, and it shares no words with that text.
    /// </summary>
    public string? TitleIn(string language, string query)
    {
        bool Is(string? title) => string.Equals(title?.Trim(), query.Trim(), StringComparison.OrdinalIgnoreCase);
        if (!Is(TitleAr) && !Is(TitleEn)) return null;
        var title = language switch { "ar" => TitleAr, "en" => TitleEn, _ => null };
        return string.IsNullOrWhiteSpace(title) ? null : title.Trim();
    }
}

public sealed record RetrievalResult(IReadOnlyList<RetrievedChunk> Chunks, bool Sufficient, double TermCoverage, string Mode, IReadOnlyList<string> QueryTerms)
{
    /// <summary>Why the passages are not sufficient, with the measured values and their limits, for the log. Null when they are sufficient. It never contains the query or a source's text.</summary>
    public string? Rejection { get; init; }
}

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

    // How a hint changes a chunk's score (the fused score is between 0 and 1).
    private const double ContentsPenalty = 0.05, InRangeBonus = 0.35;
    private static readonly System.Text.RegularExpressions.Regex LeaderDots = new(@"\.{6,}", System.Text.RegularExpressions.RegexOptions.Compiled);

    public async Task<RetrievalResult> RetrieveAsync(string query, RetrievalFilter filter, int? topK = null, CancellationToken ct = default, PageHint? hint = null)
    {
        var k = topK ?? _opt.Rag.TopK;
        var readable = await _store.GetReadableChunksAsync(filter, includeEmbeddings: true, ct);
        var terms = ArabicText.Tokenize(query).Where(t => t.Length >= 2).Distinct().ToList();
        if (readable.Count == 0 || terms.Count == 0)
            return new RetrievalResult(Array.Empty<RetrievedChunk>(), false, 0, "empty", terms)
            { Rejection = readable.Count == 0 ? "no readable text for this subject, grade and edition" : "the query has no searchable words" };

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
        // The query is only sent to an embedding provider that may also see the sources being searched (see EmbeddingPrivacy).
        if (_embeddings is not null && !string.IsNullOrWhiteSpace(EmbeddingModel) && readable.Any(r => r.Chunk.Embedding is not null) &&
            EmbeddingPrivacy.MayEmbed(_embeddings, readable.Select(r => r.Source.Scope)))
        {
            try
            {
                var q = (await _embeddings.EmbedAsync(new[] { query }, EmbeddingModel, ct)).Vectors[0];
                for (var i = 0; i < n; i++) if (readable[i].Chunk.Embedding is { } e && e.Length == q.Length) vec[i] = Math.Max(0, Cosine(q, e));
                mode = "hybrid";
            }
            catch (AiProviderException ex) when (ex.Kind != AiErrorKind.Cancelled) { mode = "lexical (embedding failed: " + ex.Kind + ")"; }
        }

        var ranked = Enumerable.Range(0, n)
            .Select(i => (i, score: Adjust(mode == "hybrid" ? 0.45 * lex[i] + 0.55 * vec[i] : lex[i], readable[i], hint)))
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
        var titleNotCovered = hint?.MinCoverage is { } needed && coverage < needed;
        if (titleNotCovered) sufficient = false;
        if (sufficient) return new RetrievalResult(top, true, coverage, mode, terms);
        var bestLex = top.Max(x => x.LexicalScore);
        var why = new List<string>();
        if (titleNotCovered) why.Add(FormattableString.Invariant($"typed title coverage {coverage:F2} is below {hint!.MinCoverage:F2}"));
        if (mode != "hybrid") why.Add("no meaning search");
        else if (bestVec < VectorThreshold()) why.Add(FormattableString.Invariant($"meaning {bestVec:F3} is below {VectorThreshold():F2}"));
        if (bestLex < _opt.Rag.MinRelevance) why.Add(FormattableString.Invariant($"word relevance {bestLex:F3} is below {_opt.Rag.MinRelevance:F2}"));
        if (coverage < _opt.Rag.MinTermCoverage) why.Add(FormattableString.Invariant($"word coverage {coverage:F2} is below {_opt.Rag.MinTermCoverage:F2}"));
        return new RetrievalResult(top, false, coverage, mode, terms) { Rejection = string.Join(", ", why) };
    }

    /// <summary>
    /// Applies a <see cref="PageHint"/> to one chunk's score: a contents page (lines of dots between titles and page numbers) is ranked far
    /// down, and a chunk that overlaps the lesson's page range is ranked up. No hint means no change.
    /// </summary>
    private static double Adjust(double score, (Chunk Chunk, KnowledgeSource Source) item, PageHint? hint)
    {
        if (hint is null) return score;
        if (LeaderDots.IsMatch(item.Chunk.Text)) return score * ContentsPenalty;
        var inRange = hint.HasRange && item.Source.Id == hint.SourceId && item.Chunk.PageEnd >= hint.From && item.Chunk.PageStart <= hint.To;
        return inRange ? score + InRangeBonus : score;
    }

    /// <summary>Distinct languages of the sources this principal can read (used to decide whether a question needs translating for retrieval).</summary>
    public async Task<IReadOnlyList<string>> SourceLanguagesAsync(RetrievalFilter filter, CancellationToken ct = default)
    {
        var readable = await _store.GetReadableSourcesAsync(filter, ct);
        return readable.Select(r => r.Language).Distinct().ToList();
    }

    /// <summary>The sources this principal can read, without their text.</summary>
    public Task<IReadOnlyList<KnowledgeSource>> SourcesAsync(RetrievalFilter filter, CancellationToken ct = default) => _store.GetReadableSourcesAsync(filter, ct);

    /// <summary>The configured embedding model ("" = none: lexical retrieval only). Step 5: read from the provider, not from Ollama options.</summary>
    private string EmbeddingModel => _embeddings?.DefaultModel ?? "";

    private double VectorThreshold()
    {
        var name = EmbeddingModel.Split(':')[0];
        return _opt.Rag.VectorThresholds.TryGetValue(name, out var t) ? t : _opt.Rag.MinVectorSimilarity;
    }

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return na == 0 || nb == 0 ? 0 : dot / Math.Sqrt(na * nb);
    }
}
