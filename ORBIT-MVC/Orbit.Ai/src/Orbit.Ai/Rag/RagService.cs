using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// Source-grounded generation. Order of operations: authorise → retrieve (permission-filtered) → sufficiency gate →
/// generate → validate citations → map citations from retrieval metadata (never from model-written text).
/// </summary>
public sealed partial class RagService
{
    private readonly HybridRetriever _retriever;
    private readonly IChatModelProvider _chat;
    private readonly AiOptions _opt;
    private readonly ILogger<RagService> _log;

    public RagService(HybridRetriever retriever, IChatModelProvider chat, IOptions<AiOptions> options, ILogger<RagService> log)
    { _retriever = retriever; _chat = chat; _opt = options.Value; _log = log; }

    // accepts [S1], [S1, S2], [S1,S2] and Arabic comma; grouped markers are rewritten to [S1][S2]
    [GeneratedRegex(@"\[(S\d+(?:\s*[,\u060C;]\s*S?\d+)*)\]")] private static partial Regex MarkerRx();
    [GeneratedRegex(@"\d+")] private static partial Regex Digits();

    public async Task<AiAnswer> AskAsync(AiRequest request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var lang = request.ResponseLanguage is "ar" or "en" ? request.ResponseLanguage : (ArabicText.ArabicRatio(request.Input) >= 0.4 ? "ar" : "en");
        AiAnswer Fail(AnswerStatus s, string text, string mode = "n/a", double cov = 0, params string[] warn) => new(s, text, Array.Empty<Citation>(), lang, null, sw.Elapsed, mode, cov, warn);

        if (request.Principal.Role == AiRole.Anonymous) return Fail(AnswerStatus.Rejected, "Sign-in required.");
        if (string.IsNullOrWhiteSpace(request.Input) || request.Input.Length > 2000 || request.RetrievalQuery?.Length > 500) return Fail(AnswerStatus.Rejected, lang == "ar" ? "السؤال فارغ أو طويل جدًا." : "The request is empty or too long.");
        if (request.Task == EducationalTask.TeacherLessonPlan && request.Principal.Role is not (AiRole.Teacher or AiRole.SchoolAdmin or AiRole.PlatformAdmin))
            return Fail(AnswerStatus.Rejected, lang == "ar" ? "هذه الميزة متاحة للمعلمين فقط." : "This feature is available to teachers only.");

        try
        {
            var filter = new RetrievalFilter(request.Principal, request.Subject, request.GradeLevel, request.SourceIds,
                request.CurriculumEditionId, request.GlobalOnly);
            var retrievalQuery = await MaybeTranslateQueryAsync(request with { Input = RetrievalText(request) }, lang, filter, ct);
            var found = await _retriever.RetrieveAsync(retrievalQuery, filter, _opt.Rag.TopK, ct, request.Pages);
            // Chat: never mix two editions of the same material in one answer.
            if (request.SingleEdition) found = found with { Chunks = KeepOneEdition(found.Chunks) };
            if (!found.Sufficient)
                return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, null, sw.Elapsed, found.Mode, found.TermCoverage, Array.Empty<string>());

            // Data-residency boundary: private (non-curriculum) text may only reach a local provider.
            if (!_chat.IsLocal && found.Chunks.Any(c => c.Source.Scope != SourceScope.Curriculum))
                return Fail(AnswerStatus.Rejected, "Private school material cannot be sent to an external AI provider.", found.Mode, found.TermCoverage);

            var messages = PromptBuilder.Build(request, lang, found.Chunks, _opt.Rag.MaxContextChars);
            var reply = await _chat.ChatAsync(new ChatRequest(messages, request.Model, Temperature: request.Task == EducationalTask.PracticeQuestions ? 0.5 : 0.15, MaxOutputTokens: request.MaxOutputTokens), ct);

            if (DeclinedByModel(reply.Text))
                return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage, new[] { "The model judged the retrieved sources insufficient." });

            var (text, cited) = ValidateCitations(reply.Text, found.Chunks.Count);
            // Lexical grounding check: every sentence must be mostly made of words found in the chunks it cites (or in all retrieved chunks if it cites none).
            // Catches answers written from the model's own knowledge with decorative citations (observed with gemma3:4b on a question outside the book).
            // Formative question wording includes directions and choices, so word-overlap scoring would reject
            // sound questions. Retrieval, source authorization and citation validation still apply.
            var grounding = request.Task == EducationalTask.PracticeQuestions ? null : GroundingScore(text, found.Chunks, lang);
            if (grounding is { } g && g < (request.MinGroundingScore ?? _opt.Rag.MinGroundingScore))
                return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage,
                    new[] { $"The generated answer was discarded: only {g:0.00} of its content is supported by the retrieved sources." }, g);
            var warnings = new List<string>();
            if (reply.Truncated) warnings.Add("The answer reached the length limit and may be cut off.");
            if (cited.Count == 0) warnings.Add("The model did not cite any source; sources are listed as related reading only.");
            var citations = found.Chunks.Select((c, i) => new Citation($"S{i + 1}", c.Source.Id, c.Source.Title, c.Chunk.Version, c.Chunk.PageStart, c.Chunk.PageEnd, c.Chunk.Heading, Excerpt(c.Chunk.Text), cited.Contains(i + 1)))
                .Where(c => cited.Count == 0 || c.Cited).ToList();
            if (grounding is { } g2 && g2 < 0.55) warnings.Add($"Weak grounding ({g2:0.00}): verify against the cited pages.");
            return new AiAnswer(AnswerStatus.Grounded, text, citations, lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage, warnings, grounding);
        }
        catch (AiProviderException ex)
        {
            _log.LogWarning("AI request failed: {Kind} ({Provider})", ex.Kind, ex.Provider);
            return ex.Kind switch
            {
                AiErrorKind.Unavailable => Fail(AnswerStatus.ProviderUnavailable, PromptBuilder.UnavailableMessage(lang)),
                AiErrorKind.Timeout => Fail(AnswerStatus.Timeout, PromptBuilder.TimeoutMessage(lang)),
                AiErrorKind.Cancelled => Fail(AnswerStatus.Cancelled, ""),
                AiErrorKind.ModelNotFound => Fail(AnswerStatus.ModelMissing, PromptBuilder.UnavailableMessage(lang), warn: ex.Message),
                AiErrorKind.Rejected => Fail(AnswerStatus.Rejected, ex.Message),
                _ => Fail(AnswerStatus.Error, PromptBuilder.UnavailableMessage(lang), warn: ex.Message)
            };
        }
    }

    /// <summary>
    /// What retrieval searches for. A follow-up such as "and the second one?" has no topic of its own, so the previous user
    /// question is searched together with it. Only a short, bounded piece of history is used.
    /// </summary>
    internal static string RetrievalText(AiRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.RetrievalQuery)) return request.RetrievalQuery;
        var previous = request.History?.LastOrDefault(m => m.Role == ChatRole.User)?.Content;
        if (string.IsNullOrWhiteSpace(previous)) return request.Input;
        return (previous.Length > 300 ? previous[..300] : previous) + " " + request.Input;
    }

    /// <summary>
    /// Keeps only chunks of one curriculum edition: the edition of the best-ranked chunk that has one. Chunks without an
    /// edition (for example school policies) are not edition-bound and stay.
    /// </summary>
    internal static IReadOnlyList<RetrievedChunk> KeepOneEdition(IReadOnlyList<RetrievedChunk> ranked)
    {
        var edition = ranked.Select(c => c.Source.CurriculumEditionId).FirstOrDefault(e => e is not null);
        return edition is null ? ranked : ranked.Where(c => c.Source.CurriculumEditionId is null || c.Source.CurriculumEditionId == edition).ToList();
    }

    [GeneratedRegex(@"(?<=[\.\!\?؟\n])\s+")] private static partial Regex SentenceRx();
    [GeneratedRegex(@"\[S\d+\]")] private static partial Regex CleanMarkerRx();

    /// <summary>
    /// Average share of each sentence's content words (stemmed, ≥3 chars) that occur in the chunks it cites. Null when it cannot be judged
    /// (answer language differs from the source language, or no sentence has enough words). A heuristic: it detects unsupported content, it cannot prove correctness.
    /// </summary>
    internal static double? GroundingScore(string text, IReadOnlyList<RetrievedChunk> chunks, string lang)
    {
        if (chunks.Count == 0 || chunks.Any(c => c.Source.Language != lang)) return null;
        var tokens = chunks.Select(c => new HashSet<string>(ArabicText.Tokenize(c.Chunk.Text, dropStopWords: false))).ToList();
        var all = new HashSet<string>(tokens.SelectMany(t => t));
        var scores = new List<double>();
        foreach (var sentence in SentenceRx().Split(text))
        {
            var markers = MarkerRx().Matches(sentence).SelectMany(m => Digits().Matches(m.Groups[1].Value)).Select(d => int.Parse(d.Value)).Where(n => n >= 1 && n <= chunks.Count).Distinct().ToList();
            var pool = markers.Count > 0 ? new HashSet<string>(markers.SelectMany(n => tokens[n - 1])) : all;
            var toks = ArabicText.Tokenize(CleanMarkerRx().Replace(sentence, " ")).Where(t => t.Length >= 3).ToList();
            if (toks.Count < 3) continue;
            scores.Add(toks.Count(t => pool.Contains(t)) / (double)toks.Count);
        }
        return scores.Count == 0 ? null : scores.Average();
    }

    /// <summary>Keeps only markers that map to real retrieved sources; invented markers are removed from the text.</summary>
    internal static (string Text, HashSet<int> Cited) ValidateCitations(string text, int sourceCount)
    {
        var cited = new HashSet<int>();
        var clean = MarkerRx().Replace(text, m =>
        {
            var valid = Digits().Matches(m.Groups[1].Value).Select(d => int.Parse(d.Value)).Where(n => n >= 1 && n <= sourceCount).Distinct().ToList();
            foreach (var n in valid) cited.Add(n);
            return string.Concat(valid.Select(n => $"[S{n}]"));
        });
        return (clean, cited);
    }

    private static readonly string[] RefusalPhrases = { "لم أجد", "لم اجد", "لا توجد معلومات", "لا تحتوي المصادر", "لا تتضمن المصادر", "I could not find", "do not contain", "does not contain", "no information" };

    /// <summary>The sentinel is authoritative; a short answer made only of a refusal phrase is accepted too (small models paraphrase the instruction).</summary>
    internal static bool DeclinedByModel(string text)
    {
        if (text.Contains(PromptBuilder.NoAnswerToken, StringComparison.OrdinalIgnoreCase)) return true;
        var t = text.Trim();
        return t.Length < 200 && !MarkerRx().IsMatch(t) && RefusalPhrases.Any(p => t.Contains(p, StringComparison.OrdinalIgnoreCase));
    }

    private static string Excerpt(string t) => t.Length <= 220 ? t : t[..220].TrimEnd() + "…";

    /// <summary>
    /// Cross-lingual retrieval without a multilingual embedding model: when the question language differs from the language of
    /// the readable sources, ask the model to translate the question for retrieval only. Falls back to the original text on failure.
    /// </summary>
    private async Task<string> MaybeTranslateQueryAsync(AiRequest r, string lang, RetrievalFilter filter, CancellationToken ct)
    {
        // A multilingual embedding model bridges languages itself (measured: English questions hit the Arabic textbook 11/11), so skip the extra model call.
        if (!string.IsNullOrWhiteSpace(_opt.Ollama.EmbeddingModel)) return r.Input;
        var inputLang = ArabicText.ArabicRatio(r.Input) >= 0.4 ? "ar" : "en";
        var sources = await _retriever.SourceLanguagesAsync(filter, ct);
        if (sources.Count == 0 || sources.Contains(inputLang)) return r.Input;
        var target = sources.First();
        try
        {
            var prompt = new[]
            {
                new ChatMessage(ChatRole.System, $"Translate the user's text into {(target == "ar" ? "Arabic" : "English")}. Output ONLY the translation, nothing else."),
                new ChatMessage(ChatRole.User, r.Input)
            };
            var t = await _chat.ChatAsync(new ChatRequest(prompt, r.Model, 0, 80, TimeSpan.FromSeconds(60)), ct);
            return string.IsNullOrWhiteSpace(t.Text) ? r.Input : t.Text;
        }
        catch (AiProviderException ex) when (ex.Kind != AiErrorKind.Cancelled) { return r.Input; }
    }
}
