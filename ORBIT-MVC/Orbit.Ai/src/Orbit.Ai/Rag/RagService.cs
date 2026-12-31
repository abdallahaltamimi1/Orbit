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

    // Optional: the same engine with the local model only, for the tasks that are configured to stay local while others are routed to a hosted model. It is
    // never a second try: a request that belongs to the hosted model and may not be sent, or fails there, is refused with its reason.
    private readonly RagService? _localEngine;

    // Optional: asks the host whether a school allows its learning material to leave ORBIT. Without it that material is never sent.
    private readonly ISchoolMaterialConsent? _consent;

    public RagService(HybridRetriever retriever, IChatModelProvider chat, IOptions<AiOptions> options, ILogger<RagService> log,
        IEmbeddingProvider? embeddings = null, RagService? localEngine = null, ISchoolMaterialConsent? consent = null)
    { _retriever = retriever; _chat = chat; _opt = options.Value; _log = log; _embeddings = embeddings; _localEngine = localEngine; _consent = consent; }

    // accepts [S1], [S1, S2], [S1,S2] and Arabic comma; grouped markers are rewritten to [S1][S2]
    [GeneratedRegex(@"\[(S\d+(?:\s*[,\u060C;]\s*S?\d+)*)\]")] private static partial Regex MarkerRx();
    [GeneratedRegex(@"\d+")] private static partial Regex Digits();

    // A teacher lesson request also carries ORBIT's own phase list; every other request is text typed by a user.
    private static int MaxInput(EducationalTask task) => task == EducationalTask.TeacherLessonPlan ? 8000 : 2000;

    public async Task<AiAnswer> AskAsync(AiRequest request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var lang = request.ResponseLanguage is "ar" or "en" ? request.ResponseLanguage : (ArabicText.ArabicRatio(request.Input) >= 0.4 ? "ar" : "en");
        AiAnswer Fail(AnswerStatus s, string text, string mode = "n/a", double cov = 0, params string[] warn) => new(s, text, Array.Empty<Citation>(), lang, null, sw.Elapsed, mode, cov, warn);

        if (request.Principal.Role == AiRole.Anonymous) return Fail(AnswerStatus.Rejected, "Sign-in required.");
        if (string.IsNullOrWhiteSpace(request.Input) || request.Input.Length > MaxInput(request.Task) || request.RetrievalQuery?.Length > 500) return Fail(AnswerStatus.Rejected, lang == "ar" ? "السؤال فارغ أو طويل جدًا." : "The request is empty or too long.");
        if (request.Task == EducationalTask.TeacherLessonPlan && request.Principal.Role is not (AiRole.Teacher or AiRole.SchoolAdmin or AiRole.PlatformAdmin))
            return Fail(AnswerStatus.Rejected, lang == "ar" ? "هذه الميزة متاحة للمعلمين فقط." : "This feature is available to teachers only.");

        // Before anything else, because even the search below may ask a model to translate the question.
        if (StaysLocal(request)) return await _localEngine!.AskAsync(request, ct);
        if (WhyNotSent(request) is { } notSent)
        {
            _log.LogInformation("AI request not sent to the hosted provider: {Problem} task={Task}", notSent, request.Task);
            return Fail(AnswerStatus.Rejected, "This request may not be sent to an external AI provider.") with { Problem = notSent };
        }

        try
        {
            var filter = FilterOf(request);
            var retrievalQuery = await MaybeTranslateQueryAsync(request with { Input = RetrievalText(request) }, lang, filter, ct);
            var retrievalStarted = sw.Elapsed;
            var found = await _retriever.RetrieveAsync(retrievalQuery, filter, _opt.Rag.TopK, ct, request.Pages);
            // Chat: never mix two editions of the same material in one answer.
            if (request.SingleEdition) found = found with { Chunks = KeepOneEdition(found.Chunks) };
            _log.LogInformation("AI retrieval task={Task} mode={Mode} sufficient={Sufficient} coverage={Coverage:F2} elapsedMs={ElapsedMs} chunks={Chunks}",
                request.Task, found.Mode, found.Sufficient, found.TermCoverage,
                (sw.Elapsed - retrievalStarted).TotalMilliseconds,
                string.Join(",", found.Chunks.Select(c => $"{c.Chunk.Id}@{c.Chunk.PageStart}-{c.Chunk.PageEnd}:{c.Score:F2}")));
            var ruleSolvers = request is { Task: EducationalTask.AnswerQuestion, KeyCheckedByCaller: false };
            if (ruleSolvers &&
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
            if (ruleSolvers &&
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
            if (ruleSolvers && SourceWorkPowerSolver.IsQuestion(request.Input))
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
            if (ruleSolvers && SourceSpeedSolver.IsQuestion(request.Input) &&
                !SourceConversionSolver.TryFindRelation("min", "s", speedSources, out _, out _))
            {
                var relationFound = await _retriever.RetrieveAsync("1 min = 60 s", filter, _opt.Rag.TopK, ct);
                speedSources = speedSources.Concat(relationFound.Chunks)
                    .DistinctBy(chunk => chunk.Chunk.Id).ToList();
            }
            if (ruleSolvers &&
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
            if (ruleSolvers &&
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
                // Everything that decided it: what was searched, in which languages, and which limit was missed. Never the query itself.
                var searched = await _retriever.SourceLanguagesAsync(filter, ct);
                _log.LogInformation("AI rejected at retrieval task={Task} reason={Reason} subject={Subject} grade={Grade} edition={Edition} queryLanguage={QueryLanguage} sourceLanguages={SourceLanguages} officialTitleInSourceLanguage={TitleUsed} queryWords={Words} bestSources={Sources}",
                    request.Task, found.Rejection ?? "not sufficient", request.Subject, request.GradeLevel, request.CurriculumEditionId, LanguageOf(retrievalQuery),
                    string.Join("+", searched), retrievalQuery != RetrievalText(request), found.QueryTerms.Count, string.Join("+", found.Chunks.Select(c => c.Source.Id).Distinct()));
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
            // The one exception is learning material of a school that opted in; the host is asked again for every request.
            if (!local && !await MaterialMayLeaveAsync(request.Principal, found.Chunks.Select(c => c.Source), ct))
                return Fail(AnswerStatus.Rejected, "Private school material cannot be sent to an external AI provider.", found.Mode, found.TermCoverage) with { Problem = AnswerProblem.SchoolMaterialPrivate };
            // Step 5: textbook (curriculum) passages go to a hosted provider only after that has been explicitly approved.
            if (!local && !TextbookMayBeSent(found.Chunks))
                return Fail(AnswerStatus.Rejected, "Textbook passages may not be sent to an external AI provider until this has been approved.", found.Mode, found.TermCoverage) with { Problem = AnswerProblem.TextbookNotApproved };

            // Phase 2: a lesson as typed parts, from a provider that can write them. See RagService.StructuredLesson.cs.
            if (request is { Task: EducationalTask.TeacherLessonPlan, Design: { } design } && _chat.CapabilitiesFor(purpose) is { NestedJson: true, StructuredOutput: StructuredOutputSupport.JsonSchema })
                return await StructuredLessonAsync(request, design, lang, purpose, found, sw, ct);

            var messages = PromptBuilder.Build(request, lang, found.Chunks, _opt.Rag.MaxContextChars);
            var generationStarted = sw.Elapsed;
            // Step 5: structured output for keyed documents, only when switched on and only from a provider that enforces schemas.
            var structuredFields = _opt.Providers.StructuredOutput && request.StructuredFields is { Count: > 0 } fields &&
                                   _chat.CapabilitiesFor(purpose).StructuredOutput == StructuredOutputSupport.JsonSchema ? fields : null;
            // The instruction describes the text format; a structured request says once, at the end of its own last user message (no extra
            // turn), that the JSON schema's format wins.
            if (structuredFields is not null) messages = WithFormatNote(messages, KeyedDocument.FormatNote(lang));
            var reply = await _chat.ChatAsync(new ChatRequest(messages, request.Model, Temperature: request.Task == EducationalTask.PracticeQuestions ? 0.5 : 0.15,
                MaxOutputTokens: request.MaxOutputTokens, Timeout: request.Task == EducationalTask.TeacherLessonPlan && !local ? _opt.Lessons.TextTimeout : null, Schema: structuredFields is null ? null : KeyedDocument.Schema(structuredFields), Purpose: purpose), ct);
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

            // The tutor's PLAN line only names the ideas that follow, so it is kept apart from the text whose claims are checked.
            var planLine = request.Task == EducationalTask.Tutor ? EducationalContentCheck.TutorPlan().Match(reply.Text).Value.Trim() : "";
            if (planLine.Length > 0) reply = reply with { Text = EducationalContentCheck.TutorPlan().Replace(reply.Text, "").Trim() };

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
            List<ContentFinding> findings = [];
            if (request.Task is EducationalTask.TeacherLessonPlan or EducationalTask.Tutor)
            {
                // The model often keeps the section names of its instruction, so an Arabic lesson gets their Arabic names here.
                if (lang == "ar" && request.Task == EducationalTask.TeacherLessonPlan) text = EducationalContentCheck.WithArabicHeadings(text);
                var passages = lang == "ar" && request.Task == EducationalTask.TeacherLessonPlan ? string.Join('\n', found.Chunks.Select(c => c.Chunk.Text)) : null;
                if (passages is not null) text = LessonContentCheck.CorrectTerms(text, passages);
                // A student is waiting for a tutor step, so it gets one correction round, not two.
                var corrections = request.Task == EducationalTask.Tutor ? 1 : LineCorrections;
                var create = IsCreateLesson(request);
                // Lines that no correction could save are not in the lesson; the teacher is told which ones.
                var leftOut = new List<ContentFinding>();
                // A line loses its marker the first time it is checked, so what was found then is kept.
                var unsupported = new List<string>();
                async Task<LessonVerdict> CheckAsync(string lessonText)
                {
                    var verdict = await CheckLessonClaimsAsync(lessonText, request, lang, found.Chunks, ct);
                    LogRefusedLines("source check", lessonText, verdict.Refused, found.Chunks);
                    unsupported.AddRange(verdict.Unsupported);
                    return verdict;
                }
                var checkedFirst = await CheckAsync(text);
                var lesson = lang == "ar" && (request.Task == EducationalTask.Tutor || create) ? WithEnglishWords(checkedFirst, text, request.Task) : checkedFirst;
                // A few refused lines are rewritten by the model and the WHOLE lesson is then verified again by the same rules.
                for (var round = 1; round <= corrections && !lesson.Supported; round++)
                {
                    if (await CorrectRefusedLinesAsync(messages, text, lesson.Refused, request, lang, purpose, ct) is not { } corrected) break;
                    // The model repeated the refused lines: asking again would give the same.
                    if (corrected == text) break;
                    text = ValidateCitations(corrected, found.Chunks.Count).Text;
                    if (passages is not null) text = LessonContentCheck.CorrectTerms(text, passages);
                    lesson = await CheckAsync(text);
                    if (create && lang == "ar") lesson = WithEnglishWords(lesson, text, request.Task);
                }
                // Lines that are still wrong after the corrections are left out, and the shorter lesson must pass every check again.
                for (var round = 1; round <= LineCorrections && create && !lesson.Supported && lesson.Refused.Count is > 0 and <= MaxCorrectedLines; round++)
                {
                    _log.LogInformation("AI lesson lines left out task={Task} lines={Lines} reasons={Reasons}", request.Task, lesson.Refused.Count,
                        string.Join("; ", lesson.Refused.Select(r => r.Reason).Distinct()));
                    leftOut.AddRange(lesson.Refused.Select(r => new ContentFinding(ContentFinding.LeftOut, PlainLine(text, r), r.Reason)));
                    text = WithoutRefusedLines(text, lesson.Refused);
                    lesson = await CheckAsync(text);
                }
                // Only the language was wrong and the rewrite did not pass: the verified first draft stays, and the tutor leaves out its mixed lines.
                if (!lesson.Supported && checkedFirst.Supported) lesson = checkedFirst;
                if (!lesson.Supported)
                {
                    LogRefusedLines("final rejection", text, lesson.Refused, found.Chunks);
                    _log.LogInformation("AI rejected at lesson claim check task={Task} reason={Reason} refused={Refused} correctable={Correctable} reasons={Reasons}", request.Task, lesson.Reason,
                        lesson.Refused.Count, MaxCorrectedLines, string.Join("; ", lesson.Refused.GroupBy(r => r.Reason).Select(g => $"{g.Key} ({g.Count()})")));
                    return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, reply.Model,
                        sw.Elapsed, found.Mode, found.TermCoverage, new[] { $"The generated lesson was discarded: {lesson.Reason}." });
                }
                if (create)
                {
                    async Task<LessonVerdict> CheckAgainAsync(string lessonText)
                    {
                        lessonText = ValidateCitations(lessonText, found.Chunks.Count).Text;
                        if (passages is not null) lessonText = LessonContentCheck.CorrectTerms(lessonText, passages);
                        var verdict = await CheckAsync(lessonText);
                        return lang == "ar" ? WithEnglishWords(verdict, lessonText, request.Task) : verdict;
                    }
                    // The first draft with an English word is only used when nothing was left out of it.
                    if (ReferenceEquals(lesson, checkedFirst)) leftOut.Clear();
                    (lesson, findings) = await ReviewAsAdviceAsync(lesson, messages, CheckAgainAsync, request, lang, purpose, found.Chunks, ct);
                    findings.AddRange(StillUnsupported(unsupported, lesson.Text, findings));
                    findings.AddRange(leftOut);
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
            var claimsSupported = request.Task != EducationalTask.AnswerQuestion || request.KeyCheckedByCaller ||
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
            // Teacher question sets: one question with an unexpected character does not cost the others. Every question is still confirmed on its own.
            if (request is { DropUnreadableLines: true, Task: EducationalTask.PracticeQuestions } && EducationalContentCheck.HasForeignScript(text))
            {
                var lines = text.Split('\n');
                var kept = lines.Where(line => !EducationalContentCheck.HasForeignScript(line)).ToList();
                _log.LogInformation("AI question lines left out reason={Reason} lines={Lines}", EducationalContentCheck.ForeignScript, lines.Length - kept.Count);
                if (kept.Any(line => line.Any(char.IsLetter))) (text, cited) = ValidateCitations(string.Join('\n', kept), found.Chunks.Count);
            }
            // Explanations, summaries, hints and answers for a student: a sentence that denies what its source says is left out.
            if (IsStudentText(request))
            {
                var kept = WithoutOpposites(text, lang, found.Chunks);
                if (kept is null)
                {
                    _log.LogInformation("AI rejected at polarity check task={Task}", request.Task);
                    return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, reply.Model, sw.Elapsed,
                        found.Mode, found.TermCoverage, new[] { "The generated answer was discarded because it contradicts its sources." });
                }
                if (kept != text) (text, cited) = ValidateCitations(kept, found.Chunks.Count);
            }
            // Wrong units and unexpected scripts: teacher and tutor text was checked line by line above, an answer in ClaimsSupportedAsync.
            // Practice options may pair units wrongly on purpose, so only their script is checked.
            var contentProblem = request.Task switch
            {
                EducationalTask.AnswerQuestion when request.KeyCheckedByCaller => EducationalContentCheck.FirstProblem(text),
                EducationalTask.TeacherLessonPlan or EducationalTask.Tutor or EducationalTask.AnswerQuestion => null,
                EducationalTask.PracticeQuestions => EducationalContentCheck.HasForeignScript(text) ? EducationalContentCheck.ForeignScript : null,
                _ => EducationalContentCheck.FirstProblem(text)
            };
            if (contentProblem is not null)
            {
                _log.LogInformation("AI rejected at content check task={Task} reason={Reason}", request.Task, contentProblem);
                return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, reply.Model, sw.Elapsed,
                    found.Mode, found.TermCoverage, new[] { $"The generated answer was discarded: {contentProblem}." });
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
            var citations = found.Chunks.Select((c, i) => new Citation($"S{i + 1}", c.Source.Id, c.Source.Title, c.Chunk.Version, c.Chunk.PageStart, c.Chunk.PageEnd, c.Chunk.Heading, Excerpt(c.Chunk.Text), cited.Contains(i + 1), c.Chunk.RegionMetadata) { Passage = c.Chunk.Text })
                .Where(c => cited.Count == 0 || c.Cited).ToList();
            if (grounding is { } g2 && g2 < 0.55) warnings.Add($"Weak grounding ({g2:0.00}): verify against the cited pages.");
            _log.LogInformation("AI accepted task={Task} citations={Citations} grounding={Grounding} totalMs={ElapsedMs}",
                request.Task, cited.Count, grounding, sw.Elapsed.TotalMilliseconds);
            if (planLine.Length > 0) text += "\n" + planLine;
            return new AiAnswer(AnswerStatus.Grounded, text, citations, lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage, warnings, grounding)
                { Evidence = lessonEvidence, Findings = findings, Passages = found.Chunks.Select(c => c.Chunk.Text).ToList() };
        }
        catch (AiProviderException ex)
        {
            _log.LogWarning("AI request failed: {Kind} ({Provider})", ex.Kind, ex.Provider);
            var failed = ex.Kind switch
            {
                AiErrorKind.Unavailable => Fail(AnswerStatus.ProviderUnavailable, PromptBuilder.UnavailableMessage(lang)),
                AiErrorKind.Timeout => Fail(AnswerStatus.Timeout, PromptBuilder.TimeoutMessage(lang)),
                AiErrorKind.Cancelled => Fail(AnswerStatus.Cancelled, ""),
                AiErrorKind.ModelNotFound => Fail(AnswerStatus.ModelMissing, PromptBuilder.UnavailableMessage(lang), warn: ex.Message),
                AiErrorKind.Rejected => Fail(AnswerStatus.Rejected, ex.Message),
                AiErrorKind.RateLimited => Fail(AnswerStatus.ProviderUnavailable, PromptBuilder.UnavailableMessage(lang), warn: "The AI provider is limiting requests."),
                _ => Fail(AnswerStatus.Error, PromptBuilder.UnavailableMessage(lang), warn: ex.Message)
            };
            return failed with { Problem = ProblemOf(ex) };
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

    /// <summary>
    /// Whether the local engine is the one that is meant to answer: the task is routed to the local model, or it is a smaller task (questions, answers) that
    /// this role does not have at the hosted model. A teacher lesson or a tutor step that is routed to a hosted model never changes to the local one.
    /// </summary>
    private bool StaysLocal(AiRequest request) => _localEngine is not null && (request.KeepLocal || _chat.IsLocalFor(request.Task.ToString()) ||
        request.Task is not (EducationalTask.TeacherLessonPlan or EducationalTask.Tutor) && !MayUseHosted(request.Principal, request.Task));

    /// <summary>
    /// Why what a person typed may not reach the providers this request can use (the task's own, the one that answers and translates checks and the default),
    /// or null when it may. The role comes from the server's own record of the account, never from the request.
    /// </summary>
    private string? WhyNotSent(AiRequest request, params string?[] alsoSent)
    {
        if (_chat.IsLocalFor(request.Task.ToString()) && _chat.IsLocalFor(nameof(EducationalTask.AnswerQuestion)) && _chat.IsLocalFor(null)) return null;
        if (request.KeepLocal) return AnswerProblem.SchoolMaterialPrivate;
        if (!MayUseHosted(request.Principal, request.Task)) return AnswerProblem.ExternalNotAllowed;
        if (request.Task == EducationalTask.Tutor && !request.HostedSessionApproved) return AnswerProblem.ConsentNeeded;
        IEnumerable<string?> typed = [request.Input, request.RetrievalQuery, request.Design?.Topic, request.Design?.Unit, request.Design?.Wish, request.Design?.AvailableResources,
            .. request.History?.Select(x => x.Content) ?? [], .. alsoSent];
        return typed.Any(PersonalDetails.Found) ? AnswerProblem.PersonalDetails : null;
    }

    /// <summary>What may be searched. Chosen sources without an id mean "nothing", never "everything".</summary>
    private static RetrievalFilter FilterOf(AiRequest request) => request.ChosenSources
        ? new(request.Principal, SourceIds: request.SourceIds ?? [], GlobalOnly: request.GlobalOnly)
        : new(request.Principal, request.Subject, request.GradeLevel, request.SourceIds, request.CurriculumEditionId, request.GlobalOnly);

    /// <summary>Whether this account may use a hosted model for a task: by its role (HostedAccess), as a listed test account, or because everybody may.</summary>
    private bool MayUseHosted(AiPrincipal who, EducationalTask task) => _opt.Providers.HostedUserTextApproved ||
        (!string.IsNullOrEmpty(who.UserId) && _opt.Providers.HostedTestUserIds.Contains(who.UserId, StringComparer.OrdinalIgnoreCase)) ||
        (_opt.Providers.HostedAccess.TryGetValue(who.Role.ToString(), out var tasks) && tasks.Contains(task.ToString(), StringComparer.OrdinalIgnoreCase));

    /// <summary>Whether this account's tutor sessions go to a hosted model, so the student has to agree to that first.</summary>
    public bool ExperimentalTutorAvailable(AiPrincipal who) => !_chat.IsLocalFor(nameof(EducationalTask.Tutor)) && MayUseHosted(who, EducationalTask.Tutor);

    private static string? ProblemOf(AiProviderException error) => error.Kind switch
    {
        AiErrorKind.RateLimited => AnswerProblem.ProviderBusy,
        AiErrorKind.Unauthorized => AnswerProblem.ProviderKey,
        AiErrorKind.Rejected when error.Provider != AiProviderOptions.OllamaName => AnswerProblem.ProviderKey,      // the provider asks for payment
        _ => null
    };

    /// <summary>The name people see for the model that wrote a text.</summary>
    public string ModelName(string model) =>
        _opt.Providers.Hosted.FirstOrDefault(x => x.Value.Model.Equals(model, StringComparison.OrdinalIgnoreCase)) is { Value: { } hosted } entry
            ? hosted.DisplayName.Length > 0 ? hosted.DisplayName : $"{entry.Key} ({model})" : $"Ollama ({model})";

    /// <summary>The name of the model that answers this role's requests for a task. No other model answers them.</summary>
    public string ModelNameFor(AiRole role, EducationalTask task)
    {
        var hosted = !StaysLocal(new AiRequest(new AiPrincipal("", role), task, "")) && _opt.Providers.Routes.TryGetValue(task.ToString(), out var route)
            ? _opt.Providers.Hosted.GetValueOrDefault(route) : null;
        return ModelName(hosted?.Model ?? _opt.Ollama.ChatModel);
    }

    /// <summary>
    /// Whether the curriculum passages among these may reach a hosted model: only when textbook passages were approved in general
    /// (HostedTextbookTransmissionApproved) or every one comes from a source approved by name (HostedApprovedSourceIds).
    /// Passages that are not curriculum are judged by <see cref="MaterialMayLeaveAsync"/>; both checks must pass.
    /// </summary>
    private bool TextbookMayBeSent(IReadOnlyList<RetrievedChunk> chunks) => _opt.Providers.HostedTextbookTransmissionApproved ||
        chunks.Where(c => c.Source.Scope == SourceScope.Curriculum).All(c => _opt.Providers.HostedApprovedSourceIds.Contains(c.Source.Id, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Whether everything among these sources that is not national curriculum may reach a hosted model. That is so only for learning material of the caller's
    /// own school, and only while the school allows it. Policies, instructions, teacher-only and private documents never may.
    /// </summary>
    private async Task<bool> MaterialMayLeaveAsync(AiPrincipal who, IEnumerable<KnowledgeSource> sources, CancellationToken ct)
    {
        var own = sources.Where(s => s.Scope != SourceScope.Curriculum).DistinctBy(s => s.Id).ToList();
        if (own.Count == 0) return true;
        return _consent is not null && who.SchoolId is { } school &&
            own.All(s => s is { Scope: SourceScope.School, Place: not null } && s.OwnerSchoolId == school) &&
            await _consent.MayLeaveAsync(school, own.Select(s => s.Id).ToList(), ct);
    }

    private async Task<bool> ClaimsSupportedAsync(string answer, string question, string responseLanguage,
        IReadOnlyList<RetrievedChunk> chunks, string? model, CancellationToken ct)
    {
        if (EducationalContentCheck.FirstProblem(answer) is not null) return false;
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
    private static string LanguageOf(string text) => ArabicText.ArabicRatio(text) >= 0.4 ? "ar" : "en";

    private async Task<string> MaybeTranslateQueryAsync(AiRequest r, string lang, RetrievalFilter filter, CancellationToken ct)
    {
        // An official lesson has its title in both languages. When no readable source is in the title's language, the title in the sources' language
        // is searched instead. The lesson is still written in the language the teacher chose, and every limit stays the same.
        if (r.Pages is { TitleAr: not null } or { TitleEn: not null })
        {
            var languages = await _retriever.SourceLanguagesAsync(filter, ct);
            if (languages.Count > 0 && !languages.Contains(LanguageOf(r.Input)) &&
                languages.Select(x => r.Pages.TitleIn(x, r.Input)).FirstOrDefault(x => x is not null) is { } title) return title;
        }
        // A multilingual embedding model bridges languages itself (measured: English questions hit the Arabic textbook 11/11), so skip the extra model call.
        if (!string.IsNullOrWhiteSpace(_embeddings?.DefaultModel)) return r.Input;
        var inputLang = LanguageOf(r.Input);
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
