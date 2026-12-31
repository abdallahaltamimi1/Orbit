using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

public enum QuizKind { MultipleChoice, TrueFalse, Numerical }

/// <summary>
/// One AI-written quiz question before verification. <paramref name="Key"/>: the 1-based correct option (multiple choice), "true" or
/// "false" (true/false), or the answer quantity with its unit (numerical, e.g. "3 m/s²"). <paramref name="Quote"/>: a passage copied word
/// for word from the source, in the SOURCE's language. <paramref name="Corrected"/>: for a false statement, the true statement it alters.
/// </summary>
public sealed record QuizCandidate(string Id, QuizKind Kind, string Language, string Prompt, IReadOnlyList<string> Options, string Key,
    string Quote, string? Corrected = null, string? Explanation = null);

/// <summary>Where a confirmed question's support is printed: shown to the student after submission.</summary>
public sealed record QuizEvidence(string SourceId, string SourceTitle, int Version, int PageStart, int PageEnd, string Quote, string Passage);

/// <summary>The verdict for one candidate: confirmed with its evidence, or the reason it was left out (for logs and tests, never shown raw).</summary>
/// <param name="ExplanationVerified">The model's explanation is supported by the same passage (checked like the answer); otherwise it is not shown.</param>
public sealed record QuizCheck(string Id, bool Confirmed, string Reason, QuizEvidence? Evidence = null, bool ExplanationVerified = false);

/// <summary>
/// Quiz answer-key verification (design: QUIZ-EVIDENCE-VERIFICATION-DESIGN, 2026-12-21). Every check runs IN THE SOURCE'S LANGUAGE with the
/// same rules as teacher documents (<see cref="SourceSupport"/>); a question in another language is translated for checking only and its
/// translation must link back to the original (cross-language similarity is used to LINK, never to prove). In order:
///   A. anchor: the quote appears word for word in the full text of an authorized passage retrieved for this lesson;
///   B. the correct statement (stem + correct option, a true statement, or the corrected version of a false one) is supported by that passage;
///   C. multiple choice: no wrong option is supported (no second correct answer); true/false "false": the statement is NOT supported and
///      differs from its corrected version by a small, controlled change (a number, a few words, a negation), so "unsupported" is never
///      mistaken for "false";
///   D. an independent model call, given the question in the source's language, chooses the same option number or true/false and quotes its
///      own anchored passage.
/// Numerical questions are not believed but computed: <see cref="CalculationCheck.Verify"/> must evaluate the relation and agree (plus A).
/// Any failure leaves the question out. Nothing is relaxed when a step cannot run (no embeddings, no translation): the question is left out.
/// </summary>
public sealed partial class RagService
{
    private const int MinQuoteTerms = 3;

    /// <param name="enough">S4: stop asking the independent solver once this many questions are confirmed (the rest are reported as not
    /// checked). Null checks every candidate.</param>
    public async Task<IReadOnlyList<QuizCheck>> CheckQuizAsync(AiRequest request, IReadOnlyList<QuizCandidate> candidates, CancellationToken ct = default,
        int? enough = null)
    {
        IReadOnlyList<QuizCheck> All(string reason) => candidates.Select(c => new QuizCheck(c.Id, false, reason)).ToList();
        if (request.Principal.Role == AiRole.Anonymous || candidates.Count == 0) return All("not allowed");
        if (StaysLocal(request)) return await _localEngine!.CheckQuizAsync(request, candidates, ct, enough);
        if (WhyNotSent(request) is { } notSent) return All("not sent to this provider: " + notSent);
        var lang = request.ResponseLanguage is "ar" or "en" ? request.ResponseLanguage : "ar";
        var filter = FilterOf(request);
        var query = await MaybeTranslateQueryAsync(request with { Input = RetrievalText(request) }, lang, filter, ct);
        var found = await _retriever.RetrieveAsync(query, filter, _opt.Rag.TopK, ct, request.Pages);
        if (!found.Sufficient || found.Chunks.Count == 0) return All("no relevant sources");
        var chunks = PassageMerger.Merge(found.Chunks).Chunks;
        if (chunks.Select(c => c.Source.Language).Distinct().Count() != 1) return All("sources in more than one language");
        var sourceLanguage = chunks[0].Source.Language;
        const string purpose = nameof(EducationalTask.AnswerQuestion);
        var local = _chat.IsLocalFor(purpose);
        if (!local && !(TextbookMayBeSent(chunks) && await MaterialMayLeaveAsync(request.Principal, chunks.Select(c => c.Source), ct))) return All("sources may not be sent to this provider");
        var support = new SourceSupport(EmbeddingPrivacy.MayEmbed(_embeddings, chunks.Select(c => c.Source.Scope)) ? _embeddings : null, _embeddings?.DefaultModel);

        // S2. Questions in another language than the book: all their check lines are translated together (the translator still batches
        // 12 lines per call). If any batch is refused, each question is translated on its own again, so one unreadable line never sinks
        // another question: every question keeps its own verification.
        var translations = new Dictionary<string, IReadOnlyList<string>?>();
        var cross = candidates.Where(c => c.Language != sourceLanguage && c.Kind != QuizKind.Numerical && support.SemanticAvailable)
            .Select(c => (Candidate: c, Lines: CheckLines(c).Lines)).Where(x => x.Lines is not null).ToList();
        if (cross.Count > 0)
        {
            var all = cross.SelectMany(x => x.Lines!).ToList();
            var together = await TranslateLinesAsync(all, sourceLanguage, request.Model, "QuizCheck", ct, numberWords: true);
            var at = 0;
            foreach (var (candidate, lines) in cross)
            {
                translations[candidate.Id] = together?.Skip(at).Take(lines!.Count).ToList()
                    ?? await TranslateLinesAsync(lines!, sourceLanguage, request.Model, "QuizCheck", ct, numberWords: true);
                at += lines!.Count;
            }
        }

        // Phase 1: every deterministic check (and the embedding-assisted ones) for every candidate. Phase 2 (S1): the independent solver
        // for the survivors, back to back, with one identical system prompt and the same passages, so the model reuses its prompt cache.
        var results = new QuizCheck?[candidates.Count];
        var pending = new List<(int Index, PendingSolve Solve)>();
        for (var i = 0; i < candidates.Count; i++)
        {
            try
            {
                var (done, solve) = await CheckOneAsync(candidates[i], chunks, sourceLanguage, support, translations.GetValueOrDefault(candidates[i].Id), ct);
                if (done is not null) results[i] = done; else pending.Add((i, solve!));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Quiz question check failed.");
                results[i] = new QuizCheck(candidates[i].Id, false, "check failed");
            }
        }
        var confirmed = results.Count(r => r?.Confirmed == true);
        foreach (var (index, solve) in pending)
        {
            var q = candidates[index];
            if (enough is { } target && confirmed >= target) { results[index] = new QuizCheck(q.Id, false, "not checked: enough verified questions"); continue; }
            try
            {
                var solved = await SolveAsync(request, q.Kind, solve.Asked, chunks, sourceLanguage, ct);
                results[index] = solved is null ? new QuizCheck(q.Id, false, "independent solve unreadable")
                    : solved.Value.Answer != solve.Correct ? new QuizCheck(q.Id, false, "independent solve disagrees with the key")
                    : Anchor(solved.Value.Quote, chunks) is null ? new QuizCheck(q.Id, false, "independent solve quote not found")
                    : new QuizCheck(q.Id, true, "confirmed", solve.Evidence, solve.ExplanationVerified);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Quiz independent solve failed.");
                results[index] = new QuizCheck(q.Id, false, "check failed");
            }
            if (results[index]!.Confirmed) confirmed++;
        }
        for (var i = 0; i < candidates.Count; i++)
            _log.LogInformation("AI quiz check kind={Kind} language={Language} source={Source} confirmed={Confirmed} reason={Reason}",
                candidates[i].Kind, candidates[i].Language, sourceLanguage, results[i]!.Confirmed, results[i]!.Reason);
        return results.Select(r => r!).ToList();
    }

    /// <summary>What the independent solver must confirm for a question that passed every other check.</summary>
    private sealed record PendingSolve(IReadOnlyList<string> Asked, int Correct, QuizEvidence Evidence, bool ExplanationVerified);

    /// <summary>The lines a question is checked on (stem, options, correction, explanation), or the reason it cannot be checked.</summary>
    private static (List<string>? Lines, int Correct, int ExplanationIndex, string? Invalid) CheckLines(QuizCandidate q)
    {
        int correct;
        var lines = new List<string> { q.Prompt };
        if (q.Kind == QuizKind.MultipleChoice)
        {
            if (q.Options.Count is < 2 or > 4 || !int.TryParse(q.Key, out correct) || correct < 1 || correct > q.Options.Count ||
                q.Options.Select(Compact).Distinct().Count() != q.Options.Count) return (null, 0, -1, "invalid multiple-choice question");
            lines.AddRange(q.Options);
        }
        else
        {
            if (q.Key is not ("true" or "false")) return (null, 0, -1, "invalid true/false key");
            correct = q.Key == "true" ? 1 : 0;
            if (q.Key == "false")
            {
                if (string.IsNullOrWhiteSpace(q.Corrected) || Compact(q.Corrected) == Compact(q.Prompt)) return (null, 0, -1, "false statement without its correction");
                lines.Add(q.Corrected!);
            }
        }
        var explanationIndex = -1;
        if (!string.IsNullOrWhiteSpace(q.Explanation)) { explanationIndex = lines.Count; lines.Add(q.Explanation!); }
        return (lines, correct, explanationIndex, null);
    }

    private async Task<(QuizCheck? Done, PendingSolve? Solve)> CheckOneAsync(QuizCandidate q, IReadOnlyList<RetrievedChunk> chunks, string sourceLanguage,
        SourceSupport support, IReadOnlyList<string>? pretranslated, CancellationToken ct)
    {
        (QuizCheck?, PendingSolve?) No(string reason) => (new QuizCheck(q.Id, false, reason), null);

        if (q.Kind == QuizKind.Numerical) return (NumericalCheck(q, chunks), null);

        // A. The anchor quote, word for word in the full text of one authorized passage, in the source's language. F5: a quote under three
        // content words is reported as too short (the minimum stays), not as "not found".
        if (SourceSupport.ContentTerms(q.Quote).Count < MinQuoteTerms) return No("quote too short (fewer than three content words)");
        if (Anchor(q.Quote, chunks) is not { } anchor) return No("quote not found in the sources");
        var evidence = Evidence(anchor, q.Quote);

        // The explanation, when given, is checked like the answer (translated in the same batch); it is shown only if supported.
        var (checkLines, correct, explanationIndex, invalid) = CheckLines(q);
        if (invalid is not null) return No(invalid);
        var lines = checkLines!;

        // In the source's language: translated for checking only, each line linked back to its original.
        var inSource = lines;
        if (q.Language != sourceLanguage)
        {
            if (!support.SemanticAvailable) return No("translation cannot be linked without embeddings");
            if (pretranslated is not { } translated || translated.Count != lines.Count) return No("translation failed");
            var links = await support.ScoreAsync(lines.Select((line, i) => (line,
                (IReadOnlyList<SourceSupport.Passage>)[SourceSupport.Passage.FromText(translated[i])])).ToList(), ct);
            if (links.Where((_, i) => i != explanationIndex).Any(l => l.Semantic is not { } s || s < support.Limits.SemanticCrossLanguage))
                return No("translation does not match the original");
            if (explanationIndex >= 0 && (links[explanationIndex].Semantic is not { } e || e < support.Limits.SemanticCrossLanguage)) explanationIndex = -2;
            inSource = translated.ToList();
        }

        // Proof is sentence-level: word overlap with a whole passage accepts swapped statements ("mass is measured in newtons" when the
        // passage has both words in different sentences). A key is proven by the QUOTE (verbatim source sentences); "is a wrong option
        // also right?" asks every single sentence of the anchor passage.
        async Task<bool> SupportedBy(string statement, string text) =>
            support.Supported((await support.ScoreAsync([(statement,
                (IReadOnlyList<SourceSupport.Passage>)[SourceSupport.Passage.FromText(text)])], ct))[0], sameLanguage: true);
        // F1. Question and framing words ask, they do not claim: they are left out before any comparison. The quote's neighbouring
        // sentences ("window") may hold the question's context; the ANSWER itself must stand in the quote.
        var window = QuizKeyRules.Window(anchor.Chunk.Text, q.Quote);
        // The calibrated rule (at least three content words, conflict checks) on the statement as written or without its framing words.
        async Task<bool> Calibrated(string statement) =>
            await SupportedBy(QuizKeyRules.Prepare(statement), QuizKeyRules.Prepare(window)) ||
            await SupportedBy(QuizKeyRules.WithoutFramingText(statement), QuizKeyRules.Prepare(window));
        // A true statement / correction: restated by the quote (QuizKeyRules.StatementProblem) AND supported under the calibrated rule.
        async Task<string?> StatementCheck(string statement)
        {
            if (QuizKeyRules.StatementProblem(statement, q.Quote, window) is { } problem) return problem;
            // The quote itself must have the same "not", "always" or "unless"; one in a neighbouring sentence proves nothing.
            if (SourcePolarity.Conflict(statement, [q.Quote], cited: true) is { } polarity) return $"the quote does not say this ({polarity})";
            if (await Calibrated(statement)) return null;
            // A two-word claim («الكيلوغرام … الكتلة») is below the calibrated rule's three-word minimum. It is accepted only when both words
            // stand together in ONE short clause of the quote (at most four content words: «والكيلو غرام (kg) للكتلة») and the quote raises no
            // negation / absolute / condition conflict with it. Longer claims never take this path.
            var terms = QuizKeyRules.KeyTerms(statement);
            if (terms.Count == 2 && QuizKeyRules.TightClause(terms, q.Quote))
            {
                var score = (await support.ScoreAsync([(QuizKeyRules.Prepare(statement),
                    (IReadOnlyList<SourceSupport.Passage>)[SourceSupport.Passage.FromText(QuizKeyRules.Prepare(q.Quote))])], ct))[0];
                if (score.Conflict is null && !score.PolarityMismatch) return null;
            }
            return "statement not supported by the quote's passage";
        }
        // F2. Is a statement printed by the book? Any sentence of ANY retrieved passage that holds all its claim words (exact stems, unit
        // spellings unified, framing words left out). Exact matching keeps a different word from passing for a printed one («وحدوي» is not
        // «الوحدات»); searching every passage, not only the quote's, finds a second correct answer wherever the book prints it.
        var bookSentences = chunks.SelectMany(c => QuizKeyRules.Sentences(c.Chunk.Text)).ToList();
        // A true/false statement is one claim: it is "printed" when one CLAUSE holds all its words, the same unit as QuizKeyRules.StatementProblem
        // (a list «الكيلوغرام للكتلة، والثانية للزمن» does not print «الكيلوغرام للزمن»).
        var bookClauses = bookSentences.SelectMany(QuizKeyRules.Clauses).ToList();
        bool AnySentence(string statement)
        {
            var terms = QuizKeyRules.KeyTerms(statement);
            return terms.Count >= 2 && bookClauses.Any(clause => terms.All(t => QuizKeyRules.Covered(t, clause)));
        }

        if (q.Kind == QuizKind.MultipleChoice)
        {
            // B. The stem with the correct option is supported AND the option's own words (or numbers) are printed in the passage;
            // C. no wrong option is: a wrong option counts only when its own words are printed there too (the stem alone proves nothing).
            if (!QuizKeyRules.AnswerInQuote(inSource[correct], q.Quote)) return No("correct option not printed in the quote");
            // Every claim word of the stem must stand in the quote or its neighbouring sentences: meaning alone (embeddings) never vouches
            // for a word the book does not print ("the SI unit ... in the mks system" against a passage about mks only).
            if (QuizKeyRules.KeyTerms(inSource[0]).FirstOrDefault(t => !QuizKeyRules.Covered(t, window)) is { } missing)
                return No("question word not in the quote's passage");
            if (!await Calibrated(inSource[0] + " " + inSource[correct])) return No("question with its answer not supported by the quote's passage");
            if (SourcePolarity.Conflict(QuizKeyRules.Prepare(inSource[0] + " " + inSource[correct]), [q.Quote], cited: true) is { } polarity)
                return No($"the quote does not say this ({polarity})");
            // C. No wrong option is printed together with the stem's book words (the stem words the quote prints) in one sentence.
            var stemBookTerms = QuizKeyRules.KeyTerms(inSource[0]).Where(t => QuizKeyRules.Covered(t, q.Quote)).ToList();
            for (var i = 1; i <= q.Options.Count; i++)
                if (i != correct && bookSentences.Any(sentence => QuizKeyRules.Restates(inSource[i], stemBookTerms, sentence)))
                    return No("a wrong option is also printed with the question's words");
        }
        else if (q.Key == "true")
        {
            if (await StatementCheck(inSource[0]) is { } problem) return No("true statement: " + problem);
        }
        else
        {
            if (await StatementCheck(inSource[1]) is { } problem) return No("corrected statement: " + problem);
            if (!ControlledChange(inSource[0], inSource[1])) return No("false statement is not a small change of the corrected one");
            // The false statement must contradict the passage, not merely be unproven: either it is not supported at all (a negation or
            // absolute word the passage lacks makes it unsupported), or the words / numbers that make it false are absent from the passage.
            if (AnySentence(inSource[0]) && !FalsePartAbsent(inSource[0], inSource[1], anchor.Chunk.Text)) return No("false statement is supported");
        }

        // D (phase 2). The independent solver, in the source's language, by option number or true/false, with its own anchored quote.
        // Only the stem and the options (never the explanation or the corrected statement, which would give the answer away).
        var asked = inSource.Take(q.Kind == QuizKind.MultipleChoice ? 1 + q.Options.Count : 1).ToList();
        var explained = explanationIndex >= 0 && await StatementCheck(inSource[explanationIndex]) is null;
        return (null, new PendingSolve(asked, correct, evidence, explained));
    }

    /// <summary>
    /// F3. A numerical question is computed, not believed, and anchored to the RELATION the book prints (not to a sentence of words):
    ///   1. ORBIT evaluates the calculation: exactly one quantity of each dimension of one known relation, the stated answer included, with
    ///      units converted to SI and a 2% tolerance (CalculationCheck.Verify); "nothing checked" is never accepted;
    ///   2. the answer is one quantity with its unit;
    ///   3. the condition under which the relation holds is stated in the question (net force for F = m a; average or constant speed for
    ///      v = d / t);
    ///   4. one of the lesson's retrieved passages prints the relation (formula or words). A unit conversion needs the model's quote instead.
    /// </summary>
    private static QuizCheck NumericalCheck(QuizCandidate q, IReadOnlyList<RetrievedChunk> chunks)
    {
        QuizCheck No(string reason) => new(q.Id, false, reason);
        var (verdict, relation) = CalculationCheck.Verify(q.Prompt + " " + q.Key);
        if (verdict == CalculationCheck.Verdict.Inconsistent) return No("calculation disagrees with the key");
        if (verdict != CalculationCheck.Verdict.Consistent || relation is null) return No("no calculation ORBIT can check");
        if (!CalculationCheck.SameQuantity(q.Key, q.Key)) return No("the answer is not one quantity with its unit");
        if (relation == "conversion")
            return Anchor(q.Quote, chunks) is { } quoted ? new QuizCheck(q.Id, true, "calculation conversion", Evidence(quoted, q.Quote)) : No("quote not found in the sources");
        if (QuizKeyRules.MissingCondition(relation, q.Prompt) is { } condition) return No(condition);
        foreach (var chunk in chunks)
            if (QuizKeyRules.RelationPrinted(relation, chunk.Chunk.Text) is { } printed)
                return new QuizCheck(q.Id, true, "calculation " + relation, Evidence(chunk, printed));
        return No("the relation is not printed in the lesson's passages");
    }

    /// <summary>
    /// F4. The translation check for quiz questions: markers identical; every number kept, either as the same digits or (whole numbers up
    /// to 20) as the same value written in words («19th» = «التاسع عشر», "7" = «سبعة»). Any other change of a number refuses the line.
    /// </summary>
    internal static bool SameMarkersAndNumberValues(string original, string translated)
    {
        static string[] Sorted(MatchCollection matches) => matches.Select(m => m.Value).Order(StringComparer.Ordinal).ToArray();
        if (!Sorted(CleanMarkerRx().Matches(original)).SequenceEqual(Sorted(CleanMarkerRx().Matches(translated)))) return false;
        var a = NumberRx().Matches(ArabicText.Normalize(original)).Select(m => m.Value).ToList();
        var b = NumberRx().Matches(ArabicText.Normalize(translated)).Select(m => m.Value).ToList();
        var wordsInA = QuizKeyRules.NumberWords(original);
        var wordsInB = QuizKeyRules.NumberWords(translated);
        bool Kept(string n, List<string> other, HashSet<int> words)
        {
            if (other.Remove(n)) return true;
            return int.TryParse(n, out var v) && v <= 20 && words.Contains(v);
        }
        var bRemaining = b.ToList();
        foreach (var n in a) if (!Kept(n, bRemaining, wordsInB)) return false;
        foreach (var n in bRemaining) if (!(int.TryParse(n, out var v) && v <= 20 && wordsInA.Contains(v))) return false;
        return true;
    }

    [GeneratedRegex(@"(?im)^\s*ANSWER\s*[:：]\s*(?<a>.+?)\s*$")] private static partial Regex SolveAnswerRx();
    [GeneratedRegex(@"(?im)^\s*QUOTE\s*[:：]\s*(?:\[S\d+\]\s*)?(?<q>.+?)\s*$")] private static partial Regex SolveQuoteRx();

    private async Task<(int Answer, string Quote)?> SolveAsync(AiRequest request, QuizKind kind, IReadOnlyList<string> lines,
        IReadOnlyList<RetrievedChunk> chunks, string language, CancellationToken ct)
    {
        var arabic = language == "ar";
        var passages = string.Join("\n\n", chunks.Select((c, i) => $"[S{i + 1}] {c.Chunk.Text}"));
        if (passages.Length > _opt.Rag.MaxContextChars) passages = passages[.._opt.Rag.MaxContextChars];
        var task = kind == QuizKind.MultipleChoice
            ? lines[0] + "\n" + string.Join("\n", lines.Skip(1).Select((o, i) => $"{i + 1}. {o}"))
            : (arabic ? "العبارة: " : "Statement: ") + lines[0];
        // S1. ONE system prompt for both kinds (per language), and the passages first in the user message: every solver call of a quiz
        // starts with the same tokens, so the local model reuses its prompt cache. The kind-specific instruction comes last, with the task.
        var rules = arabic
            ? "أجب من المقاطع المرفقة فقط. اكتب سطرين فقط: ANSWER: ثم الجواب، ثم QUOTE: جملة منسوخة حرفيًا من المقطع الذي يثبت الجواب. " +
              "إذا كان السؤال بخيارات مرقمة فالجواب رقم الخيار فقط (مثل ANSWER: 2). إذا كان عبارة فالجواب true أو false فقط."
            : "Answer only from the passages. Write exactly two lines: ANSWER: then the answer, then QUOTE: a sentence copied word for word from the passage that proves it. " +
              "For a question with numbered options the answer is the option number only (e.g. ANSWER: 2). For a statement it is true or false only.";
        task += "\n" + (kind == QuizKind.MultipleChoice
            ? (arabic ? "اكتب بعد ANSWER: رقم الخيار الصحيح فقط، لا نصه." : "After ANSWER: write only the number of the correct option, not its text.")
            : (arabic ? "الجواب هو true إذا كانت العبارة صحيحة أو false إذا كانت خاطئة." : "The answer is true if the statement is correct or false if it is wrong."));
        var reply = await _chat.ChatAsync(new ChatRequest(
        [
            new ChatMessage(ChatRole.System, rules),
            new ChatMessage(ChatRole.User, passages + "\n\n" + task)
        ], request.Model, Temperature: 0, MaxOutputTokens: 200, Purpose: nameof(EducationalTask.AnswerQuestion)), ct);
        var answer = SolveAnswerRx().Match(reply.Text);
        var quote = SolveQuoteRx().Match(reply.Text);
        if (!answer.Success || !quote.Success) return null;
        var a = ArabicText.Normalize(answer.Groups["a"].Value).Trim().TrimEnd('.').ToLowerInvariant();
        int value;
        if (kind == QuizKind.MultipleChoice)
        {
            var digits = new string(a.Where(char.IsDigit).Select(d => (char)('0' + (int)char.GetNumericValue(d))).ToArray());
            if (digits.Length != 1 || !int.TryParse(digits, out value)) return null;
        }
        else value = a is "true" or "صح" or "صحيح" or "صحيحه" ? 1 : a is "false" or "خطا" or "خطأ" or "خاطيه" or "خاطئه" ? 0 : -1;
        return value < 0 ? null : (value, quote.Groups["q"].Value);
    }

    /// <summary>Letters and digits only, Arabic letter forms unified: spacing, punctuation and tashkeel do not decide a verbatim quote.</summary>
    private static string Compact(string text) => new(ArabicText.Normalize(text).Where(char.IsLetterOrDigit).ToArray());

    /// <summary>
    /// The passage that holds the quote word for word. The book prints English glosses and symbols in brackets after Arabic terms
    /// («الوحدات الأساسية (Basic Units):», «الكيلو غرام (kg)»); a quote may leave such a bracketed Latin gloss out (it repeats the term),
    /// but it can never add or change one: the quote must still be a substring of the book with or without its glosses.
    /// </summary>
    private static RetrievedChunk? Anchor(string quote, IReadOnlyList<RetrievedChunk> chunks)
    {
        if (SourceSupport.ContentTerms(quote).Count < MinQuoteTerms) return null;
        var needle = Compact(quote);
        return needle.Length == 0 ? null : chunks.FirstOrDefault(c => Compact(c.Chunk.Text).Contains(needle, StringComparison.Ordinal) ||
            Compact(QuizKeyRules.WithoutLatinGlosses(c.Chunk.Text)).Contains(needle, StringComparison.Ordinal));
    }

    private static QuizEvidence Evidence(RetrievedChunk chunk, string quote)
    {
        // The passage shown after submission: the chunk text, bounded, around the quote.
        var text = chunk.Chunk.Text;
        var at = text.IndexOf(quote.Trim(), StringComparison.Ordinal);
        var start = at < 0 ? 0 : Math.Max(0, at - 200);
        var passage = text.Length - start <= 700 ? text[start..] : text.Substring(start, 700).TrimEnd() + "…";
        return new QuizEvidence(chunk.Source.Id, chunk.Source.Title, chunk.Chunk.Version, chunk.Chunk.PageStart, chunk.Chunk.PageEnd, quote.Trim(),
            (start > 0 ? "…" : "") + passage);
    }

    /// <summary>
    /// A false statement must be a CONTROLLED change of its corrected version: most content words shared, and a difference in numbers, in
    /// a negation / absolute word, or in a few content words. Two unrelated statements are not "true versus false".
    /// </summary>
    internal static bool ControlledChange(string falseStatement, string corrected)
    {
        var a = SourceSupport.ContentTerms(falseStatement).Select(ArabicText.Normalize).ToHashSet(StringComparer.Ordinal);
        var b = SourceSupport.ContentTerms(corrected).Select(ArabicText.Normalize).ToHashSet(StringComparer.Ordinal);
        if (b.Count < MinQuoteTerms || Compact(falseStatement) == Compact(corrected)) return false;
        var shared = a.Intersect(b).Count();
        var changed = a.Except(b).Count() + b.Except(a).Count();
        var numbers = NumberSet(falseStatement).SetEquals(NumberSet(corrected));
        var words = Words(falseStatement).ToHashSet(StringComparer.Ordinal);
        var meaning = Words(corrected).ToHashSet(StringComparer.Ordinal);
        var negationChanged = !MeaningWords.Where(words.Contains).ToHashSet().SetEquals(MeaningWords.Where(meaning.Contains));
        return shared >= Math.Max(2, (int)Math.Ceiling(0.6 * b.Count)) && changed <= 4 && (changed > 0 || !numbers || negationChanged);
    }

    [GeneratedRegex(@"(?<=[.!?؟؛])\s+|\n+")] private static partial Regex SentenceBreak();
    private static IEnumerable<string> Sentences(string text) =>
        SentenceBreak().Split(text).Select(x => x.Trim()).Where(x => SourceSupport.ContentTerms(x).Count >= MinQuoteTerms);

    /// <summary>An option is "in the passage" when its content words are covered there (80%) and its numbers are printed there.</summary>
    internal static bool OptionInPassage(string option, string passage)
    {
        var terms = SourceSupport.ContentTerms(option);
        var numbers = NumberSet(option);
        if (terms.Count == 0 && numbers.Count == 0) return false;
        return (terms.Count == 0 || SourceSupport.LexicalCoverage(terms, passage) >= 0.8) && numbers.IsSubsetOf(NumberSet(passage));
    }

    /// <summary>The words or numbers only the false statement has are not printed in the passage (so the statement contradicts it).</summary>
    internal static bool FalsePartAbsent(string falseStatement, string corrected, string passage)
    {
        var falseTerms = SourceSupport.ContentTerms(falseStatement).Where(t => !SourceSupport.ContentTerms(corrected).Any(c => SourceSupport.StemsMatch(c, t))).ToList();
        var falseNumbers = NumberSet(falseStatement).Except(NumberSet(corrected)).ToList();
        if (falseTerms.Count == 0 && falseNumbers.Count == 0) return false;
        var passageNumbers = NumberSet(passage);
        return falseTerms.All(t => SourceSupport.LexicalCoverage([t], passage) == 0) && falseNumbers.All(n => !passageNumbers.Contains(n));
    }

    private static readonly string[] MeaningWords = ["not", "no", "never", "always", "only", "لا", "ليس", "ليست", "لم", "لن", "غير", "دايما", "ابدا", "فقط"];
    private static IEnumerable<string> Words(string text) => Regex.Matches(ArabicText.Normalize(text), @"[\p{L}\p{N}]+").Select(m => m.Value.ToLowerInvariant());
    private static HashSet<string> NumberSet(string text) => Regex.Matches(text, @"\d+(?:[.,٫]\d+)?").Select(m => m.Value.Replace(',', '.').Replace('٫', '.')).ToHashSet();
}
