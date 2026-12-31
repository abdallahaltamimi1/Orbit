using System.Collections.Concurrent;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// How strongly a source passage supports one statement, measured two independent ways:
///   - LEXICAL: the share of the statement's content words (stemmed with the Arabic-aware stemmer, teaching words removed) that occur
///     in the passage. Arabic word forms are matched tolerantly: "المؤكدة" and "مؤكدا" share the stem "مؤكد".
///   - SEMANTIC: the cosine similarity between the statement and the most similar window of the passage, using the multilingual bge-m3
///     embedding model ORBIT already uses for retrieval. Windows (about 30 words) are embedded once per passage version and cached.
/// Neither number proves a scientific claim. Numbers, units and formulas are checked separately and strictly (LessonClaimSupport), and
/// the decision rule (<see cref="Supported"/>) never accepts on semantic similarity alone within one language.
/// </summary>
public sealed class SourceSupport(IEmbeddingProvider? embeddings, string? embeddingModel)
{
    /// <summary>
    /// Thresholds, calibrated on the Grade 9 Physics textbook with real bge-m3 scores (see the Phase 1 report, "Calibration"):
    /// <see cref="LexicalStrong"/> alone is enough; otherwise <see cref="SemanticSameLanguage"/> plus at least
    /// <see cref="LexicalAnchor"/> of the words. <see cref="SemanticCrossLanguage"/> is only used to link a statement to text that was
    /// itself verified (evidence), never to accept a new fact.
    /// </summary>
    /// Calibration (2026-12-16, 28 Arabic/English statements against real passages): true Arabic paraphrases scored lexical 0.56-1.00 /
    /// semantic 0.73-0.84; a substituted-detail error scored 0.78 / 0.716; wrong citations, off-topic and classroom sentences stayed
    /// at or below lexical 0.29 / semantic 0.53; English statements against Arabic passages: true 0.66-0.81, false at most 0.58.
    public sealed record Thresholds(double LexicalStrong = 0.80, double LexicalAnchor = 0.35, double SemanticSameLanguage = 0.72,
        double SemanticCrossLanguage = 0.65, int MinContentTerms = 3);

    /// <summary>The score of one statement against a set of passages.</summary>
    /// <param name="PolarityMismatch">The statement contains a negation or absolute word (not, never, always, only, لا, أبدا, دائما, فقط ...)
    /// that its passage does not contain: "zeros are ALWAYS significant" is then not supported by "a zero may or may not be significant",
    /// however similar the two look.</param>
    /// <param name="Conflict">A deterministic disagreement with the aligned passage window (see <see cref="Conflicts"/>), or null.</param>
    public sealed record Score(int Terms, double Lexical, double? Semantic, string BestWindow, int BestPassage, bool PolarityMismatch = false,
        string? Conflict = null);

    // Meaning-changing word classes (already normalized by ArabicText: دائما -> دايما, أبدا -> ابدا, إلا -> الا).
    private static readonly (string Name, HashSet<string> Words)[] MeaningClasses =
    [
        ("negation", new(["not", "no", "none", "cannot", "لا", "ليس", "ليست", "لن", "لم", "غير"], StringComparer.Ordinal)),
        // "never" is an absolute claim (always-not): a passage that only says "not" does not support it.
        ("absolute", new(["always", "never", "only", "دايما", "ابدا", "فقط"], StringComparer.Ordinal)),
        ("condition", new(["without", "except", "unless", "دون", "بدون", "الا", "عدا"], StringComparer.Ordinal))
    ];

    /// <summary>Windows that share at least this share of a statement's words are all compared, not only the most similar one.</summary>
    private const double AlignedCoverage = 0.6;

    private static string[] Words(string text) =>
        System.Text.RegularExpressions.Regex.Matches(ArabicText.Normalize(text), @"[\p{L}\p{N}]+").Select(m => m.Value).ToArray();

    /// <summary>
    /// Semantic similarity only CHOOSES the passage window a statement is compared with; it never proves the statement. This is the
    /// deterministic comparison with that aligned window, for meaning-changing words in both directions:
    ///   - the statement uses a negation / absolute / condition word that the window does not use at all
    ///     ("zeros are ALWAYS significant" against "a zero may or may not be significant");
    ///   - the clause of the window that best matches the statement contains such a word, and the statement drops it
    ///     ("zeros at the end … are not significant" against "zeros at the end of a whole number WITHOUT a decimal point are not significant").
    /// Returns the conflicting class, or null. Only comparable within one language.
    /// </summary>
    public static string? Conflicts(string statement, IReadOnlyList<string> terms, string window)
    {
        var statementWords = Words(statement);
        var windowWords = Words(window);
        // The clause of the window that shares the most words with the statement (clauses end at . ، ؛ , ; : ؟ ! and line breaks):
        // a negation or condition in ANOTHER clause belongs to another statement and must not count.
        var clause = System.Text.RegularExpressions.Regex.Split(window, @"[.،؛,;:؟!?\n]+")
            .Select(Words)
            .OrderByDescending(words => words.Count(w => ArabicText.Tokenize(w, dropStopWords: false).FirstOrDefault() is { } stem &&
                                                         terms.Any(term => StemsMatch(term, stem))))
            .FirstOrDefault() ?? [];
        foreach (var (name, words) in MeaningClasses)
        {
            var inStatement = statementWords.Any(words.Contains);
            if (inStatement && !windowWords.Any(words.Contains)) return name;
            if (!inStatement && clause.Any(words.Contains)) return name;
        }
        return null;
    }

    /// <summary>
    /// "condition" when the rest of the quotation's own sentence holds a condition the quotation leaves out: a condition word
    /// (without, except, unless, دون, بدون, إلا, عدا) or «ما لم» ("as long as ... not", i.e. unless). Quoting "a moving body keeps moving
    /// at a constant speed" from "... unless a net force acts on it" changes the law, so it is refused.
    /// </summary>
    public static string? DroppedCondition(string statement, string before, string after)
    {
        var statementWords = Words(statement);
        var condition = MeaningClasses.First(c => c.Name == "condition").Words;
        static bool Unless(string[] words) => words.Zip(words.Skip(1)).Any(pair => pair.First == "ما" && pair.Second == "لم");
        var rest = Words(before).Concat(Words(after)).ToArray();
        var dropped = (rest.Any(condition.Contains) && !statementWords.Any(condition.Contains)) || (Unless(rest) && !Unless(statementWords));
        return dropped ? "condition" : null;
    }

    /// <summary>
    /// The class of a word that only the statement has: without it, one source sentence says the same words in the same order. The windows miss this when
    /// another sentence nearby has a "not" or an "always" of its own.
    /// </summary>
    private static string? AddedWord(string statement, IReadOnlyList<string> passages)
    {
        var words = statement.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        foreach (var (name, meaning) in MeaningClasses)
            if (words.Where(x => !Words(x).Any(meaning.Contains)).ToList() is var rest && rest.Count < words.Length &&
                // The source sentence may have the word itself ("we add only -d, so ...").
                passages.SelectMany(LessonClaimSupport.Sentences).Where(x => ContentFinding.SaidBySource(string.Join(' ', rest), [x])).ToList() is { Count: > 0 } saying &&
                !saying.Any(x => Words(x).Any(meaning.Contains))) return name;
        return null;
    }

    private const int WindowWords = 30, WindowStride = 15;
    private static readonly ConcurrentDictionary<string, (string[] Windows, float[][] Vectors)> WindowCache = new();

    public Thresholds Limits { get; init; } = new();

    /// <summary>
    /// Teacher lessons only: a statement that one whole source sentence says (<see cref="ContentFinding.SaidBySource"/>) is compared with that sentence and
    /// not with 30-word windows. A window can end inside the next sentence, whose "not" then seemed to belong to this statement. Off by default, so the
    /// answers for students are compared as before.
    /// </summary>
    public bool WholeSentences { get; init; }

    /// <summary>How many texts were embedded by this instance (diagnostics for the performance report).</summary>
    public int EmbeddedTexts { get; private set; }

    /// <summary>Whether semantic scores are available (an embedding model is configured and answering).</summary>
    public bool SemanticAvailable => embeddings is not null && !string.IsNullOrWhiteSpace(embeddingModel);

    /// <summary>The content stems of a statement: stop words and teaching words removed, at least 3 letters (or a number).</summary>
    public static IReadOnlyList<string> ContentTerms(string text) =>
        ArabicText.Tokenize(text).Where(t => (t.Length >= 3 || char.IsDigit(t[0])) && !LessonClaimSupport.IsFramingTerm(t)).Distinct().ToList();

    /// <summary>Two stems match when equal, or when one extends the other by at most two letters (Arabic endings such as ا / ه / ي).</summary>
    public static bool StemsMatch(string a, string b) =>
        a == b || (Math.Min(a.Length, b.Length) >= 3 && Math.Abs(a.Length - b.Length) <= 2 &&
                   (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)));

    /// <summary>The share of <paramref name="terms"/> found (tolerantly) in <paramref name="passage"/>.</summary>
    public static double LexicalCoverage(IReadOnlyList<string> terms, string passage)
    {
        if (terms.Count == 0) return 0;
        var passageTerms = ArabicText.Tokenize(passage, dropStopWords: false).Distinct().ToList();
        return terms.Count(term => passageTerms.Any(p => StemsMatch(term, p))) / (double)terms.Count;
    }

    /// <summary>
    /// Scores every statement against its own candidate passages (a list of texts). Lexical coverage uses the whole passage; semantic
    /// similarity uses the best window. All missing windows and the statements are embedded in ONE batch call.
    /// </summary>
    public async Task<IReadOnlyList<Score>> ScoreAsync(IReadOnlyList<(string Statement, IReadOnlyList<Passage> Passages)> items, CancellationToken ct)
    {
        var windows = new Dictionary<string, (string[] Windows, float[][]? Vectors)>();
        foreach (var passage in items.SelectMany(i => i.Passages).DistinctBy(p => p.Key))
            windows[passage.Key] = WindowCache.TryGetValue(passage.Key, out var cached) ? (cached.Windows, cached.Vectors) : (Windows(passage.Text), null);

        float[][]? statementVectors = null;
        if (SemanticAvailable)
        {
            var missing = windows.Where(w => w.Value.Vectors is null).ToList();
            var texts = missing.SelectMany(w => w.Value.Windows).Concat(items.Select(i => i.Statement)).ToList();
            var result = await embeddings!.EmbedAsync(texts, embeddingModel, ct);
            EmbeddedTexts += texts.Count;
            var position = 0;
            foreach (var (key, value) in missing)
            {
                var vectors = result.Vectors.Skip(position).Take(value.Windows.Length).ToArray();
                position += value.Windows.Length;
                windows[key] = (value.Windows, vectors);
                if (WindowCache.Count > 5000) WindowCache.Clear();   // bounded: a passage version never changes, so a miss only costs time
                WindowCache[key] = (value.Windows, vectors);
            }
            statementVectors = result.Vectors.Skip(position).ToArray();
        }

        var scores = new List<Score>();
        for (var i = 0; i < items.Count; i++)
        {
            var (statement, passages) = items[i];
            var terms = ContentTerms(statement);
            double lexical = 0, semanticBest = -1;
            var bestWindow = "";
            var bestPassage = -1;
            for (var p = 0; p < passages.Count; p++)
            {
                var coverage = LexicalCoverage(terms, passages[p].Text);
                var (texts, vectors) = windows[passages[p].Key];
                for (var w = 0; w < texts.Length; w++)
                {
                    // Without embeddings the best window is the one with the most matching words.
                    var similarity = statementVectors is null || vectors is null ? LexicalCoverage(terms, texts[w]) : Cosine(statementVectors[i], vectors[w]);
                    if (similarity > semanticBest) { semanticBest = similarity; bestWindow = texts[w]; bestPassage = p; }
                }
                lexical = Math.Max(lexical, coverage);
            }
            // The best window, and every other window of the passages that shares most of the statement's words, must agree.
            var aligned = passages.SelectMany(passage => windows[passage.Key].Windows).Where(w => LexicalCoverage(terms, w) >= AlignedCoverage).Prepend(bestWindow);
            // An exact quotation is compared with its own whole source sentence instead: a fixed 30-word window can cut that sentence before
            // its own negation or condition (Groq 2026-12-19: Newton's first law quoted word for word, «... ما لم تؤثر فيه قوة محصلة», was
            // refused because one window ended before «ما لم»). The sentence is also checked for a condition the quotation leaves out.
            var quoted = passages.Select(passage => QuoteResolver.QuotedSentence(statement, passage.Text)).FirstOrDefault(q => q is not null);
            var conflict = bestPassage < 0 ? null
                : quoted is { } q ? Conflicts(statement, terms, q.Sentence) ?? DroppedCondition(statement, q.Before, q.After)
                : WholeSentences && ContentFinding.SaidBySource(statement, passages.Select(x => x.Text)) ? null
                : WholeSentences && AddedWord(statement, passages.Select(x => x.Text).ToList()) is { } added ? added
                : aligned.Select(w => Conflicts(statement, terms, w)).FirstOrDefault(c => c is not null);
            scores.Add(new Score(terms.Count, lexical, statementVectors is null ? null : semanticBest, bestWindow, bestPassage, conflict is not null, conflict));
        }
        return scores;
    }

    /// <summary>
    /// The decision rule. Too few content words is never "supported" (no short-statement bypass). Same language: strong word coverage,
    /// or high semantic similarity together with a word anchor. Different languages: high semantic similarity to text that is itself
    /// verified (the caller only offers verified evidence or the cited passage for linking, never as proof of a new fact).
    /// </summary>
    public bool Supported(Score score, bool sameLanguage)
    {
        if (score.Terms < Limits.MinContentTerms) return false;
        // Negation words can only be compared within one language ("not" never appears in an Arabic passage).
        if (!sameLanguage) return score.Semantic >= Limits.SemanticCrossLanguage;
        // A deterministic conflict with the aligned window always refuses, however similar the texts are.
        if (score.Conflict is not null) return false;
        return score.Lexical >= Limits.LexicalStrong ||
               (score.Semantic >= Limits.SemanticSameLanguage && score.Lexical >= Limits.LexicalAnchor);
    }

    /// <summary>A passage to compare with: a stable cache key (chunk id and version) and its text.</summary>
    public sealed record Passage(string Key, string Text)
    {
        public static Passage From(RetrievedChunk chunk) => new($"{chunk.Chunk.Id}:{chunk.Chunk.Version}", chunk.Chunk.Text);
        public static Passage FromText(string text) => new("text:" + text, text);
    }

    private static string[] Windows(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= WindowWords) return [string.Join(' ', words)];
        var windows = new List<string>();
        for (var start = 0; start < words.Length; start += WindowStride)
        {
            windows.Add(string.Join(' ', words.Skip(start).Take(WindowWords)));
            if (start + WindowWords >= words.Length) break;
        }
        return windows.ToArray();
    }

    private static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length) return 0;
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return na == 0 || nb == 0 ? 0 : dot / Math.Sqrt(na * nb);
    }
}
