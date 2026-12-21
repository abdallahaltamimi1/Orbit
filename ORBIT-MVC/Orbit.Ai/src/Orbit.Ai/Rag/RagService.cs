using System.Diagnostics;
using System.Globalization;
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

    // Optional: the same embedding provider retrieval uses. Teacher documents use it to compare paraphrases with their cited passages.
    private readonly IEmbeddingProvider? _embeddings;

    public RagService(HybridRetriever retriever, IChatModelProvider chat, IOptions<AiOptions> options, ILogger<RagService> log,
        IEmbeddingProvider? embeddings = null)
    { _retriever = retriever; _chat = chat; _opt = options.Value; _log = log; _embeddings = embeddings; }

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
            var retrievalStarted = sw.Elapsed;
            var found = await _retriever.RetrieveAsync(retrievalQuery, filter, _opt.Rag.TopK, ct, request.Pages);
            // Chat: never mix two editions of the same material in one answer.
            if (request.SingleEdition) found = found with { Chunks = KeepOneEdition(found.Chunks) };
            _log.LogInformation("AI retrieval task={Task} mode={Mode} sufficient={Sufficient} coverage={Coverage:F2} elapsedMs={ElapsedMs} chunks={Chunks}",
                request.Task, found.Mode, found.Sufficient, found.TermCoverage,
                (sw.Elapsed - retrievalStarted).TotalMilliseconds,
                string.Join(",", found.Chunks.Select(c => $"{c.Chunk.Id}@{c.Chunk.PageStart}-{c.Chunk.PageEnd}:{c.Score:F2}")));
            if (request.Task == EducationalTask.AnswerQuestion &&
                SourceSignificantFiguresSolver.IsQuestion(request.Input) &&
                !SourceSignificantFiguresSolver.TrySolve(request.Input, found.Chunks, out _))
            {
                // A translated question can retrieve the topic but miss the exact rule.
                // Search the same authorized scope for the rule before calculating.
                var sourceLanguage = found.Chunks.FirstOrDefault()?.Source.Language ?? lang;
                var ruleFound = await _retriever.RetrieveAsync(
                    SourceSignificantFiguresSolver.RuleQuery(sourceLanguage), filter, _opt.Rag.TopK, ct);
                if (SourceSignificantFiguresSolver.TrySolve(request.Input, ruleFound.Chunks, out _))
                    found = ruleFound;
            }
            if (request.Task == EducationalTask.AnswerQuestion &&
                SourceSignificantFiguresSolver.TrySolve(request.Input, found.Chunks, out var figures))
            {
                var verifiedFigures = figures!;
                var source = verifiedFigures.Source;
                var citation = new Citation($"S{verifiedFigures.SourceNumber}", source.Source.Id, source.Source.Title,
                    source.Chunk.Version, source.Chunk.PageStart, source.Chunk.PageEnd, source.Chunk.Heading,
                    Excerpt(verifiedFigures.Evidence), true, source.Chunk.RegionMetadata);
                var response = lang == "ar"
                    ? $"عدد الأرقام المعنوية في {verifiedFigures.Measurement} هو {verifiedFigures.Count} [S{verifiedFigures.SourceNumber}]."
                    : $"The measurement {verifiedFigures.Measurement} has {verifiedFigures.Count} significant figures [S{verifiedFigures.SourceNumber}].";
                return new AiAnswer(AnswerStatus.Grounded, response, [citation], lang, null, sw.Elapsed,
                    found.Mode, found.TermCoverage,
                    ["The count was calculated deterministically using the cited leading-zero rule."]);
            }
            if (request.Task == EducationalTask.AnswerQuestion && SourceWorkPowerSolver.IsQuestion(request.Input))
            {
                var formulaFound = await _retriever.RetrieveAsync(
                    "WF = F d P = WF / Δt الشغل يساوي التغير في الطاقة الحركية",
                    filter, _opt.Rag.TopK, ct);
                var proofSources = found.Chunks.Concat(formulaFound.Chunks)
                    .DistinctBy(chunk => chunk.Chunk.Id).ToList();
                if (SourceWorkPowerSolver.TrySolve(request.Input, proofSources, out var workProof))
                {
                    var proof = workProof!;
                    Citation Cite(RetrievedChunk source, int number) => new($"S{number}", source.Source.Id,
                        source.Source.Title, source.Chunk.Version, source.Chunk.PageStart, source.Chunk.PageEnd,
                        source.Chunk.Heading, Excerpt(source.Chunk.Text), true, source.Chunk.RegionMetadata);
                    var workCitations = new[] { Cite(proof.WorkSource, proof.WorkNumber),
                        Cite(proof.PowerSource, proof.PowerNumber), Cite(proof.EnergySource, proof.EnergyNumber) }
                        .DistinctBy(c => c.Marker).ToList();
                    var answer = lang == "ar"
                        ? $"إذا كانت القوة في اتجاه الإزاحة، فالشغل = {proof.Force} N × {proof.Distance} m = {proof.Work} J [S{proof.WorkNumber}]. " +
                          $"القدرة = {proof.Work} J ÷ {proof.Time} s = {proof.Power} W [S{proof.PowerNumber}]. " +
                          $"في الحالة نفسها، التغير في الطاقة الحركية يساوي الشغل: {proof.Work} J [S{proof.EnergyNumber}]."
                        : $"If the force acts along the displacement, work = {proof.Force} N × {proof.Distance} m = {proof.Work} J [S{proof.WorkNumber}]. " +
                          $"Power = {proof.Work} J / {proof.Time} s = {proof.Power} W [S{proof.PowerNumber}]. " +
                          $"Under that condition, the kinetic-energy change equals the work: {proof.Work} J [S{proof.EnergyNumber}].";
                    return new AiAnswer(AnswerStatus.Grounded, answer, workCitations, lang, null, sw.Elapsed,
                        found.Mode, found.TermCoverage,
                        ["The calculation is conditional on force acting along displacement; source formulas and arithmetic were verified."]);
                }
            }
            IReadOnlyList<RetrievedChunk> speedSources = found.Chunks;
            if (request.Task == EducationalTask.AnswerQuestion && SourceSpeedSolver.IsQuestion(request.Input) &&
                !SourceConversionSolver.TryFindRelation("min", "s", speedSources, out _, out _))
            {
                var relationFound = await _retriever.RetrieveAsync("1 min = 60 s", filter, _opt.Rag.TopK, ct);
                speedSources = speedSources.Concat(relationFound.Chunks)
                    .DistinctBy(chunk => chunk.Chunk.Id).ToList();
            }
            if (request.Task == EducationalTask.AnswerQuestion &&
                SourceSpeedSolver.TrySolve(request.Input, speedSources, out var speedProof))
            {
                var proof = speedProof!;
                Citation Cite(RetrievedChunk source, int number) => new($"S{number}", source.Source.Id,
                    source.Source.Title, source.Chunk.Version, source.Chunk.PageStart, source.Chunk.PageEnd,
                    source.Chunk.Heading, Excerpt(source.Chunk.Text), true, source.Chunk.RegionMetadata);
                var speedCitations = new[] { Cite(proof.ProblemSource, proof.ProblemNumber),
                    Cite(proof.FormulaSource, proof.FormulaNumber) }.ToList();
                if (proof.ConversionSource is not null)
                    speedCitations.Add(Cite(proof.ConversionSource, proof.ConversionNumber));
                speedCitations = speedCitations.DistinctBy(c => c.Marker).ToList();
                var result = proof.Speed.ToString("0.############################", CultureInfo.InvariantCulture);
                var conversionCitation = proof.ConversionSource is null ? "" : $" [S{proof.ConversionNumber}]";
                var answer = lang == "ar"
                    ? $"تذكر المسألة مسافة {proof.DistanceMetres} m وزمنًا {proof.TimeInputs} [S{proof.ProblemNumber}]. " +
                      $"أحول الزمن إلى {proof.TimeSeconds} s{conversionCitation}، ثم أطبق علاقة السرعة = المسافة ÷ الزمن [S{proof.FormulaNumber}]: {proof.DistanceMetres} ÷ {proof.TimeSeconds} = {result} m/s [S{proof.ProblemNumber}][S{proof.FormulaNumber}]."
                    : $"The source gives {proof.DistanceMetres} m over {proof.TimeInputs} [S{proof.ProblemNumber}]. " +
                      $"I convert the time to {proof.TimeSeconds} s{conversionCitation} and apply its distance/time speed relation [S{proof.FormulaNumber}]: {proof.DistanceMetres} / {proof.TimeSeconds} = {result} m/s [S{proof.ProblemNumber}][S{proof.FormulaNumber}].";
                return new AiAnswer(AnswerStatus.Grounded, answer, speedCitations, lang, null, sw.Elapsed,
                    found.Mode, found.TermCoverage,
                    ["The speed was calculated deterministically from cited problem data and a cited formula."]);
            }
            if (request.Task == EducationalTask.AnswerQuestion &&
                SourceConversionSolver.TrySolve(request.Input, found.Chunks, out var verified))
            {
                var c = verified!;
                var scientific = request.Input.Contains("الصورة العلمية", StringComparison.Ordinal) ||
                    request.Input.Contains("scientific notation", StringComparison.OrdinalIgnoreCase);
                var resultText = scientific ? ScientificFormat(c.Result.Value) :
                    c.Result.Value.ToString("0.############################", CultureInfo.InvariantCulture);
                var source = c.Source;
                var citation = new Citation($"S{c.SourceNumber}", source.Source.Id, source.Source.Title,
                    source.Chunk.Version, source.Chunk.PageStart, source.Chunk.PageEnd, source.Chunk.Heading,
                    Excerpt(c.Evidence), true, source.Chunk.RegionMetadata);
                var calculatedText = lang == "ar"
                    ? $"باستخدام علاقة التحويل في المصدر، أحسب: {c.Input} {c.From} = {resultText} {c.To} [S{c.SourceNumber}]."
                    : $"Using the source's unit relation, I calculate: {c.Input} {c.From} = {resultText} {c.To} [S{c.SourceNumber}].";
                return new AiAnswer(AnswerStatus.Grounded, calculatedText, [citation], lang, null, sw.Elapsed,
                    found.Mode, found.TermCoverage,
                    ["The numeric result was calculated deterministically from the cited unit relation."]);
            }
            if (!found.Sufficient)
            {
                _log.LogInformation("AI rejected at retrieval task={Task}", request.Task);
                return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, null, sw.Elapsed, found.Mode, found.TermCoverage, Array.Empty<string>());
            }

            // P2: neighbouring pieces of the same textbook text (the chunker repeats an overlap tail) become ONE passage before numbering, so a
            // sentence never appears under two passage numbers. Exact text only; see PassageMerger for the rules.
            found = found with { Chunks = PassageMerger.Merge(found.Chunks).Chunks };
            if (request.MaxPassages is { } maxPassages && maxPassages > 0 && found.Chunks.Count > maxPassages)
                found = found with { Chunks = found.Chunks.Take(maxPassages).ToList() };

            // Data-residency boundary: private (non-curriculum) text may only reach a local provider. Step 5: judged for the provider that
            // will actually answer THIS task (a task can be routed to another provider by configuration).
            var purpose = request.Task.ToString();
            var local = _chat.IsLocalFor(purpose);
            if (!local && found.Chunks.Any(c => c.Source.Scope != SourceScope.Curriculum))
                return Fail(AnswerStatus.Rejected, "Private school material cannot be sent to an external AI provider.", found.Mode, found.TermCoverage);
            // Step 5: textbook (curriculum) passages go to a hosted provider only after that has been explicitly approved.
            if (!local && found.Chunks.Count > 0 && !_opt.Providers.HostedTextbookTransmissionApproved)
                return Fail(AnswerStatus.Rejected, "Textbook passages may not be sent to an external AI provider until this has been approved.", found.Mode, found.TermCoverage);

            var messages = PromptBuilder.Build(request, lang, found.Chunks, _opt.Rag.MaxContextChars);
            var generationStarted = sw.Elapsed;
            // Step 5: structured output for keyed documents, only when switched on and only from a provider that enforces schemas.
            var structuredFields = _opt.Providers.StructuredOutput && request.StructuredFields is { Count: > 0 } fields &&
                                   _chat.CapabilitiesFor(purpose).StructuredOutput == StructuredOutputSupport.JsonSchema ? fields : null;
            // The instruction describes the text format; a structured request says once, at the end of its own last user message (no extra
            // turn), that the JSON schema's format wins.
            if (structuredFields is not null) messages = WithFormatNote(messages, KeyedDocument.FormatNote(lang));
            var reply = await _chat.ChatAsync(new ChatRequest(messages, request.Model, Temperature: request.Task == EducationalTask.PracticeQuestions ? 0.5 : 0.15,
                MaxOutputTokens: request.MaxOutputTokens, Schema: structuredFields is null ? null : KeyedDocument.Schema(structuredFields), Purpose: purpose), ct);
            if (structuredFields is not null && reply.Structured)
            {
                // The JSON becomes the same keyed text a text provider writes; everything below checks it exactly as before. JSON that cannot be
                // read is refused here (never repaired, never passed on raw), before any usage is confirmed by the caller.
                if (KeyedDocument.ToText(reply.Text, structuredFields) is not { } keyed)
                {
                    _log.LogInformation("AI rejected: structured output could not be read task={Task} truncated={Truncated}", request.Task, reply.Truncated);
                    return new AiAnswer(AnswerStatus.Error, PromptBuilder.UnavailableMessage(lang), Array.Empty<Citation>(), lang, reply.Model, sw.Elapsed,
                        found.Mode, found.TermCoverage, new[] { "The structured answer could not be read." });
                }
                reply = reply with { Text = keyed };
            }
            _log.LogInformation("AI generation task={Task} model={Model} elapsedMs={ElapsedMs} promptTokens={PromptTokens} outputTokens={OutputTokens} truncated={Truncated}",
                request.Task, reply.Model, (sw.Elapsed - generationStarted).TotalMilliseconds, reply.PromptTokens, reply.OutputTokens, reply.Truncated);

            if (DeclinedByModel(reply.Text))
            {
                _log.LogInformation("AI rejected by model refusal task={Task}", request.Task);
                return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage, new[] { "The model judged the retrieved sources insufficient." });
            }

            var (text, cited) = ValidateCitations(reply.Text, found.Chunks.Count);
            // Teacher documents are checked claim by claim (RagService.LessonClaims.cs). A failure carries "discarded" in its warning, which
            // the caller reads as "a closer-to-source retry may help", exactly like the word-overlap check below.
            // For a teacher document checked in another language than its sources, the word-overlap screen below cannot compare words
            // (it would return "no score" anyway); its claims were compared one by one instead, after a short translation.
            var wordOverlapScreen = true;
            IReadOnlyList<LessonEvidence>? lessonEvidence = null;
            if (request.Task == EducationalTask.TeacherLessonPlan)
            {
                var lesson = await CheckLessonClaimsAsync(text, request, lang, found.Chunks, ct);
                if (!lesson.Supported)
                {
                    _log.LogInformation("AI rejected at lesson claim check task={Task} reason={Reason}", request.Task, lesson.Reason);
                    return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, reply.Model,
                        sw.Elapsed, found.Mode, found.TermCoverage, new[] { $"The generated lesson was discarded: {lesson.Reason}." });
                }
                // The verifier's text has decorative markers removed (and, for the evidence format, the fields without markers), so the
                // citations are read again from it.
                (text, cited) = ValidateCitations(lesson.Text, found.Chunks.Count);
                lessonEvidence = lesson.Evidence;
                // The evidence format checks every field sentence and every evidence fact one by one, and its fields are deliberately
                // classroom text without markers; an average word overlap over them says nothing, so the coarse screen is kept only
                // for the inline format in the sources' language.
                wordOverlapScreen = !LessonVerifier.HasEvidenceBlock(lesson.Text) && found.Chunks.All(c => c.Source.Language == lang);
            }
            var claimsSupported = request.Task != EducationalTask.AnswerQuestion ||
                await ClaimsSupportedAsync(text, request.Input, lang, found.Chunks, request.Model, ct);
            if (!claimsSupported)
            {
                // One correction attempt can remove unsupported prose or select the right
                // source region. The same independent validator checks the revised answer.
                var correction = lang == "ar"
                    ? "إجابتك السابقة لم تجتز التحقق من المصدر. أعد الإجابة بجملة أو جملتين فقط، مع استشهاد بعد كل جملة. اقتبس القاعدة العامة ذات الصلة من المصدر إن كانت تجيب عن السؤال، ولا تضف تفاصيل عن حالة السؤال لا يذكرها المصدر. استخدم الصيغ والأرقام الموثقة فقط. إذا لم تكف المصادر فأجب NO_ANSWER_IN_SOURCES فقط."
                    : "Your previous answer failed source verification. Revise in one or two cited sentences. If a relevant general rule in the source answers the question, state that rule; omit scenario details absent from the source. Use only sourced formulas and verified numbers. If insufficient, reply only NO_ANSWER_IN_SOURCES.";
                var revisedMessages = messages.Concat([
                    new ChatMessage(ChatRole.Assistant, reply.Text),
                    new ChatMessage(ChatRole.User, correction)
                ]).ToList();
                var revised = await _chat.ChatAsync(new ChatRequest(revisedMessages, request.Model,
                    Temperature: 0, MaxOutputTokens: Math.Min(request.MaxOutputTokens ?? 500, 500), Purpose: purpose), ct);
                if (!DeclinedByModel(revised.Text))
                {
                    var checkedRevision = ValidateCitations(revised.Text, found.Chunks.Count);
                    if (await ClaimsSupportedAsync(checkedRevision.Text, request.Input, lang, found.Chunks, request.Model, ct))
                    {
                        reply = revised;
                        (text, cited) = checkedRevision;
                        claimsSupported = true;
                    }
                }
                if (!claimsSupported)
                {
                    _log.LogInformation("AI rejected at claim support after correction task={Task}", request.Task);
                    return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang),
                        Array.Empty<Citation>(), lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage,
                        new[] { "The generated answer was discarded because its cited passages did not verify every claim." });
                }
            }
            // Lexical grounding check: every sentence must be mostly made of words found in the chunks it cites (or in all retrieved chunks if it cites none).
            // Catches answers written from the model's own knowledge with decorative citations (observed with gemma3:4b on a question outside the book).
            // Formative question wording includes directions and choices, so word-overlap scoring would reject
            // sound questions. Retrieval, source authorization and citation validation still apply.
            var grounding = request.Task == EducationalTask.PracticeQuestions || !wordOverlapScreen ? null : GroundingScore(text, found.Chunks, lang);
            if (grounding is { } g && g < (request.MinGroundingScore ?? _opt.Rag.MinGroundingScore))
            {
                _log.LogInformation("AI rejected at grounding task={Task} score={Score:F2} threshold={Threshold:F2}", request.Task, g, request.MinGroundingScore ?? _opt.Rag.MinGroundingScore);
                return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage,
                    new[] { $"The generated answer was discarded: only {g:0.00} of its content is supported by the retrieved sources." }, g);
            }
            var warnings = new List<string>();
            if (reply.Truncated) warnings.Add("The answer reached the length limit and may be cut off.");
            if (cited.Count == 0) warnings.Add("The model did not cite any source; sources are listed as related reading only.");
            var citations = found.Chunks.Select((c, i) => new Citation($"S{i + 1}", c.Source.Id, c.Source.Title, c.Chunk.Version, c.Chunk.PageStart, c.Chunk.PageEnd, c.Chunk.Heading, Excerpt(c.Chunk.Text), cited.Contains(i + 1), c.Chunk.RegionMetadata))
                .Where(c => cited.Count == 0 || c.Cited).ToList();
            if (grounding is { } g2 && g2 < 0.55) warnings.Add($"Weak grounding ({g2:0.00}): verify against the cited pages.");
            _log.LogInformation("AI accepted task={Task} citations={Citations} grounding={Grounding} totalMs={ElapsedMs}",
                request.Task, cited.Count, grounding, sw.Elapsed.TotalMilliseconds);
            return new AiAnswer(AnswerStatus.Grounded, text, citations, lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage, warnings, grounding)
                { Evidence = lessonEvidence };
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
                AiErrorKind.RateLimited => Fail(AnswerStatus.ProviderUnavailable, PromptBuilder.UnavailableMessage(lang), warn: "The AI provider is limiting requests."),
                _ => Fail(AnswerStatus.Error, PromptBuilder.UnavailableMessage(lang), warn: ex.Message)
            };
        }
    }

    /// <summary>
    /// What retrieval searches for. A follow-up such as "and the second one?" has no topic of its own, so the previous user
    /// question is searched together with it. Only a short, bounded piece of history is used.
    /// </summary>
    /// <summary>The messages with <paramref name="note"/> added to the end of the last user message (a new user message only if there is none).</summary>
    internal static IReadOnlyList<ChatMessage> WithFormatNote(IReadOnlyList<ChatMessage> messages, string note)
    {
        var last = -1;
        for (var i = 0; i < messages.Count; i++) if (messages[i].Role == ChatRole.User) last = i;
        if (last < 0) return [.. messages, new ChatMessage(ChatRole.User, note)];
        return messages.Select((m, i) => i == last ? m with { Content = m.Content.TrimEnd() + "\n\n" + note } : m).ToList();
    }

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

    private async Task<bool> ClaimsSupportedAsync(string answer, string question, string responseLanguage,
        IReadOnlyList<RetrievedChunk> chunks, string? model, CancellationToken ct)
    {
        var languages = chunks.Select(c => c.Source.Language).Distinct().ToList();
        if (languages.Count != 1) return false;
        if (languages[0] == responseLanguage)
            return ClaimSupport.HasSupportedClaims(answer, question, chunks);
        var target = languages[0] == "ar" ? "Arabic" : languages[0] == "en" ? "English" : null;
        if (target is null) return false;
        var translated = await _chat.ChatAsync(new ChatRequest(
        [
            new ChatMessage(ChatRole.System, $"Translate the following answer into {target} for source verification only. Keep every [S#] marker, number, unit and equation exactly unchanged. Output only the translation."),
            new ChatMessage(ChatRole.User, answer)
        ], model, Temperature: 0, MaxOutputTokens: 900, Purpose: nameof(EducationalTask.AnswerQuestion)), ct);
        if (!SameMarkersAndNumbers(answer, translated.Text)) return false;
        return ClaimSupport.HasSupportedClaims(translated.Text, question, chunks);
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}])\d+(?:[.,٫]\d+)?(?:[eE][+-]?\d+)?")]
    private static partial Regex NumberRx();

    private static bool SameMarkersAndNumbers(string original, string translated)
    {
        static string[] Sorted(MatchCollection matches) => matches.Select(m => m.Value).Order(StringComparer.Ordinal).ToArray();
        return Sorted(CleanMarkerRx().Matches(original)).SequenceEqual(Sorted(CleanMarkerRx().Matches(translated))) &&
            Sorted(NumberRx().Matches(ArabicText.Normalize(original))).SequenceEqual(
                Sorted(NumberRx().Matches(ArabicText.Normalize(translated))));
    }

    /// <summary>Keeps only markers that map to real retrieved sources; invented markers are removed from the text.</summary>
    internal static (string Text, HashSet<int> Cited) ValidateCitations(string text, int sourceCount)
    {
        var cited = new HashSet<int>();
        var clean = MarkerRx().Replace(AsciiMarkerDigits(text), m =>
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

    private static string ScientificFormat(decimal value)
    {
        if (value == 0) return "0";
        var mantissa = value;
        var exponent = 0;
        while (Math.Abs(mantissa) >= 10) { mantissa /= 10; exponent++; }
        while (Math.Abs(mantissa) < 1) { mantissa *= 10; exponent--; }
        return mantissa.ToString("0.############################", CultureInfo.InvariantCulture) +
            " × 10^" + exponent.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Cross-lingual retrieval without a multilingual embedding model: when the question language differs from the language of
    /// the readable sources, ask the model to translate the question for retrieval only. Falls back to the original text on failure.
    /// </summary>
    private async Task<string> MaybeTranslateQueryAsync(AiRequest r, string lang, RetrievalFilter filter, CancellationToken ct)
    {
        // A multilingual embedding model bridges languages itself (measured: English questions hit the Arabic textbook 11/11), so skip the extra model call.
        if (!string.IsNullOrWhiteSpace(_embeddings?.DefaultModel)) return r.Input;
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
            var t = await _chat.ChatAsync(new ChatRequest(prompt, r.Model, 0, 80, TimeSpan.FromSeconds(60), Purpose: r.Task.ToString()), ct);
            return string.IsNullOrWhiteSpace(t.Text) ? r.Input : t.Text;
        }
        catch (AiProviderException ex) when (ex.Kind != AiErrorKind.Cancelled) { return r.Input; }
    }
}
