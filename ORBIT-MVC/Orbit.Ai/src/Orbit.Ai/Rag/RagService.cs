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

    [GeneratedRegex(@"\[S(\d+)\]")] private static partial Regex MarkerRx();

    public async Task<AiAnswer> AskAsync(AiRequest request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var lang = request.ResponseLanguage is "ar" or "en" ? request.ResponseLanguage : (ArabicText.ArabicRatio(request.Input) >= 0.4 ? "ar" : "en");
        AiAnswer Fail(AnswerStatus s, string text, string mode = "n/a", double cov = 0, params string[] warn) => new(s, text, Array.Empty<Citation>(), lang, null, sw.Elapsed, mode, cov, warn);

        if (request.Principal.Role == AiRole.Anonymous) return Fail(AnswerStatus.Rejected, "Sign-in required.");
        if (string.IsNullOrWhiteSpace(request.Input) || request.Input.Length > 2000) return Fail(AnswerStatus.Rejected, lang == "ar" ? "السؤال فارغ أو طويل جدًا." : "The request is empty or too long.");
        if (request.Task == EducationalTask.TeacherLessonPlan && request.Principal.Role is not (AiRole.Teacher or AiRole.SchoolAdmin or AiRole.PlatformAdmin))
            return Fail(AnswerStatus.Rejected, lang == "ar" ? "هذه الميزة متاحة للمعلمين فقط." : "This feature is available to teachers only.");

        try
        {
            var filter = new RetrievalFilter(request.Principal, request.Subject, request.GradeLevel, request.SourceIds);
            var retrievalQuery = await MaybeTranslateQueryAsync(request, lang, filter, ct);
            var found = await _retriever.RetrieveAsync(retrievalQuery, filter, _opt.Rag.TopK, ct);
            if (!found.Sufficient)
                return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, null, sw.Elapsed, found.Mode, found.TermCoverage, Array.Empty<string>());

            // Data-residency boundary: private (non-curriculum) text may only reach a local provider.
            if (!_chat.IsLocal && found.Chunks.Any(c => c.Source.Scope != SourceScope.Curriculum))
                return Fail(AnswerStatus.Rejected, "Private school material cannot be sent to an external AI provider.", found.Mode, found.TermCoverage);

            var messages = PromptBuilder.Build(request, lang, found.Chunks, _opt.Rag.MaxContextChars);
            var reply = await _chat.ChatAsync(new ChatRequest(messages, request.Model, Temperature: request.Task == EducationalTask.PracticeQuestions ? 0.5 : 0.15), ct);

            if (DeclinedByModel(reply.Text))
                return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage, new[] { "The model judged the retrieved sources insufficient." });

            var (text, cited) = ValidateCitations(reply.Text, found.Chunks.Count);
            var warnings = new List<string>();
            if (reply.Truncated) warnings.Add("The answer reached the length limit and may be cut off.");
            if (cited.Count == 0) warnings.Add("The model did not cite any source; sources are listed as related reading only.");
            var citations = found.Chunks.Select((c, i) => new Citation($"S{i + 1}", c.Source.Id, c.Source.Title, c.Chunk.Version, c.Chunk.PageStart, c.Chunk.PageEnd, c.Chunk.Heading, Excerpt(c.Chunk.Text), cited.Contains(i + 1)))
                .Where(c => cited.Count == 0 || c.Cited).ToList();
            return new AiAnswer(AnswerStatus.Grounded, text, citations, lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage, warnings);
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

    /// <summary>Keeps only markers that map to real retrieved sources; invented markers are removed from the text.</summary>
    internal static (string Text, HashSet<int> Cited) ValidateCitations(string text, int sourceCount)
    {
        var cited = new HashSet<int>();
        var clean = MarkerRx().Replace(text, m =>
        {
            var n = int.Parse(m.Groups[1].Value);
            if (n >= 1 && n <= sourceCount) { cited.Add(n); return m.Value; }
            return "";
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
