using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Lessons;
using Orbit.Ai.Retrieval;

namespace Orbit.Ai.Rag;

/// <summary>
/// A lesson generated as typed parts. The order is: generate, read, check every part, correct only the failed parts, check again, leave out what could
/// not be corrected. The checks are the ones a text lesson gets (<see cref="CheckLessonClaimsAsync"/> and the statement review); what is new is that
/// every result belongs to one part, so a failed part never costs the others.
/// </summary>
public sealed partial class RagService
{
    /// <summary>The words of the web layer's retry decision: the answer was JSON that ORBIT could not use. Nothing of it was kept.</summary>
    public const string UnreadableLesson = "The structured lesson could not be read.";

    private const int LessonTokens = 8000, MaxCorrectedItems = 8;

    /// <summary>One line of the text that the checks read, and the part it belongs to.</summary>
    private sealed record PartLine(string ItemId, string Label, string Text, int Source, int Start, int End);

    /// <summary>
    /// The parts as lines with source markers, for the checks only: nobody reads this text back into a lesson. The marker stands after every sentence,
    /// because every sentence of a cited line is checked against its source.
    /// </summary>
    private static (string Text, List<PartLine> Lines) CheckText(GeneratedLesson lesson)
    {
        var text = new StringBuilder("1. Objectives\n");
        var lines = new List<PartLine>();
        var inObjectives = true;
        foreach (var item in lesson.Items())
        {
            if (inObjectives && item is not GeneratedObjective) { text.Append("2. Lesson\n"); inObjectives = false; }
            foreach (var (label, content, source) in item.Lines())
            {
                var start = text.Length;
                text.Append(label is "Objective" or "Prior" or "Summary" ? "- " : label + ": ");
                if (source > 0)
                    foreach (var sentence in LessonClaimSupport.Sentences(content)) text.Append(sentence).Append(" [S").Append(source).Append("] ");
                else text.Append(content);
                lines.Add(new(item.Id, label, content, source, start, text.Length));
                text.Append('\n');
            }
        }
        return (text.ToString(), lines);
    }

    private async Task<AiAnswer> StructuredLessonAsync(AiRequest request, LessonDesign design, string lang, string purpose, RetrievalResult found, Stopwatch sw, CancellationToken ct)
    {
        var (arabic, chunks) = (lang == "ar", found.Chunks);
        var passages = chunks.Select(x => x.Chunk.Text).ToList();
        AiAnswer Refuse(AnswerStatus status, string? model, string warning) => new(status, status == AnswerStatus.Error ? PromptBuilder.UnavailableMessage(lang) : PromptBuilder.NotFoundMessage(lang),
            [], lang, model, sw.Elapsed, found.Mode, found.TermCoverage, [warning]);

        // 1. Generate and read.
        var messages = PromptBuilder.Build(request with { Input = LessonPrompt.Request(design, arabic), RequestOwnsStructure = true }, lang, chunks, _opt.Rag.MaxContextChars);
        ChatResponse reply;
        try { reply = await _chat.ChatAsync(new ChatRequest(messages, request.Model, Temperature: 0.15, MaxOutputTokens: LessonTokens, Timeout: _opt.Lessons.GenerationTimeout, Schema: LessonSchema.Lesson(design), Purpose: purpose), ct); }
        catch (AiProviderException ex) when (ex.Kind == AiErrorKind.BadResponse)
        {
            // The provider refused the request or the schema. The caller can still ask for the lesson in text.
            _log.LogWarning("AI structured lesson was not accepted by the provider: {Kind}", ex.Kind);
            return Refuse(AnswerStatus.Error, null, UnreadableLesson);
        }
        var reading = DeclinedByModel(reply.Text) ? new(null, [], LessonReading.TopicNotCovered) : GeneratedLessonReader.Read(reply.Text, chunks.Count);
        _log.LogInformation("AI structured lesson model={Model} elapsedMs={ElapsedMs} promptTokens={PromptTokens} outputTokens={OutputTokens} truncated={Truncated} parts={Parts} structureProblems={Problems} failure={Failure}",
            reply.Model, reply.Elapsed.TotalMilliseconds, reply.PromptTokens, reply.OutputTokens, reply.Truncated, reading.Lesson?.Items().Count() ?? 0, string.Join(", ", reading.Problems.Select(x => x.Rule)), reading.Failure);
        if (reading.Failure == LessonReading.TopicNotCovered) return Refuse(AnswerStatus.NoRelevantSources, reply.Model, "The model judged the retrieved sources insufficient.");
        if (reply.Truncated || reading.Lesson is null) return Refuse(AnswerStatus.Error, reply.Model, UnreadableLesson);

        // A question is only a proposal, and the caller confirms or rewrites it. One with a wrong structure is not worth a correction.
        var structure = reading.Problems.Where(x => GeneratedLessonReader.ListOf(x.ItemId) != "questions").ToList();
        var lesson = Ready(reading.Lesson.Select(x => x is GeneratedQuestion && reading.Problems.Any(y => y.ItemId == x.Id) ? null : x));
        // What was wrong with a structure stays wrong until the part is replaced: a corrected part is only returned with a sound structure.
        var unread = structure.Where(x => lesson.Items().All(y => y.Id != x.ItemId)).ToList();
        structure = structure.Except(unread).ToList();
        var (corrected, asked) = (new HashSet<string>(), new HashSet<string>());
        var review = new StatementReview();
        var corrections = 0;
        int Requests() => 1 + corrections + review.Requests;

        // 2. Check. 3. Correct the failed parts and check again, at most twice.
        var (refusal, problems) = await JudgeAsync(lesson);
        if (refusal is not null) return Refuse(AnswerStatus.NoRelevantSources, reply.Model, $"The generated lesson was discarded: {refusal}.");
        for (var round = 1; round <= LineCorrections; round++)
        {
            // A doubt gets one correction, like the doubts of a text lesson; what must not stay gets two. A doubt that did not fit in the first round gets
            // its correction in the second.
            var failed = problems.Where(x => x.Blocks || !asked.Contains(x.ItemId)).OrderByDescending(x => x.Blocks).Select(x => x.ItemId).Distinct().Take(MaxCorrectedItems).ToList();
            if (failed.Count == 0) break;
            asked.UnionWith(failed);
            var better = await CorrectPartsAsync(messages[0], design, lesson, failed, problems, request, arabic, purpose, chunks.Count, ct);
            corrections++;
            if (better.Count == 0) break;
            var next = Ready(lesson.Select(x => better.GetValueOrDefault(x.Id) ?? x));
            var (nextRefusal, nextProblems) = await JudgeAsync(next, better.Keys);
            if (nextRefusal is not null) break;
            // A correction is used only when the part is not worse than before and has lost nothing. Otherwise the earlier part stays, with every problem it
            // had: it is not verified, and it goes to the teacher or is left out.
            static int Weight(IEnumerable<ItemProblem> all, string id) => all.Where(x => x.ItemId == id).Sum(x => x.Blocks ? 100 : x.Rule == LessonRule.IncompleteActivity ? 10 : 1);
            var earlier = lesson.Items().ToDictionary(x => x.Id);
            var worse = better.Keys.Where(id => Weight(nextProblems, id) > Weight(problems, id) || next.Items().FirstOrDefault(x => x.Id == id) is { } now && earlier[id].IsLostIn(now)).ToHashSet();
            lesson = next.Select(x => worse.Contains(x.Id) ? earlier[x.Id] : x);
            problems = [.. nextProblems.Where(x => !worse.Contains(x.ItemId)), .. problems.Where(x => worse.Contains(x.ItemId))];
            structure.RemoveAll(x => better.ContainsKey(x.ItemId) && !worse.Contains(x.ItemId));
            corrected.UnionWith(better.Keys.Except(worse));
        }

        // 4. Leave out what is still wrong. The same limit as for a text lesson: a lesson with more wrong parts is not a sound lesson.
        var blocked = problems.Where(x => x.Blocks).GroupBy(x => x.ItemId).ToDictionary(x => x.Key, x => x.ToList());
        if (blocked.Count > MaxCorrectedLines) return Discard("too many parts could not be corrected");
        var findings = blocked.Values.SelectMany(x => x).Select(x => new ContentFinding(ContentFinding.LeftOut, x.Text, x.Detail) { ItemId = x.ItemId }).ToList();
        findings.AddRange(unread.Select(x => new ContentFinding(ContentFinding.LeftOut, "", x.Detail)));
        lesson = Linked(lesson.Select(item => blocked.GetValueOrDefault(item.Id) is { } wrong ? wrong.Aggregate((GeneratedItem?)item, (x, problem) => problem.Line is null ? null : x?.Without(problem.Line, problem.Text)) : item));
        if (lesson.Objectives.Count == 0 || lesson.Explanations.Count == 0) return Discard("no objective or no explanation could be verified");

        // 5. The verdicts, and what the teacher has to look at.
        var open = problems.Where(x => !x.Blocks && !blocked.ContainsKey(x.ItemId)).ToList();
        findings.AddRange(open.DistinctBy(x => (x.ItemId, x.Text)).Select(x => new ContentFinding(x.Rule == LessonRule.ForeignWord ? ContentFinding.ForeignWord : ContentFinding.Statement, x.Text, x.Detail) { ItemId = x.ItemId }));
        if (review.Incomplete is { } why) findings.Add(new(ContentFinding.ReviewIncomplete, "", why));
        var verdicts = lesson.Items().ToDictionary(x => x.Id, x => Verdict(x, open.Any(y => y.ItemId == x.Id)));
        var (text, final) = CheckText(lesson);
        var cited = final.Where(x => x.Source > 0).Select(x => x.Source).Concat(lesson.Questions.Select(x => x.Source.Source)).ToHashSet();
        if (!verdicts.Values.Any(x => x.Verified)) return Discard("no cited statement is supported by its source");
        _log.LogInformation("AI structured lesson accepted parts={Parts} verified={Verified} withSentence={Sentences} corrected={Corrected} leftOut={LeftOut} open={Open} requests={Requests} totalMs={ElapsedMs}",
            verdicts.Count, verdicts.Values.Count(x => x.Verified), verdicts.Values.Count(x => x.Evidence is not null), corrected.Count, blocked.Count, open.Count, Requests(), sw.Elapsed.TotalMilliseconds);
        var citations = chunks.Select((c, i) => new Citation($"S{i + 1}", c.Source.Id, c.Source.Title, c.Chunk.Version, c.Chunk.PageStart, c.Chunk.PageEnd, c.Chunk.Heading, Excerpt(c.Chunk.Text),
            cited.Contains(i + 1), c.Chunk.RegionMetadata) { Passage = c.Chunk.Text }).Where(x => x.Cited).ToList();
        return new AiAnswer(AnswerStatus.Grounded, text, citations, lang, reply.Model, sw.Elapsed, found.Mode, found.TermCoverage, [])
            { Findings = findings, Passages = passages, Lesson = new(lesson, verdicts, [.. corrected.Where(verdicts.ContainsKey)], Requests()) };

        AiAnswer Discard(string reason)
        {
            _log.LogInformation("AI rejected at structured lesson check reason={Reason} rules={Rules} requests={Requests}", reason, string.Join("; ", problems.GroupBy(x => x.Rule).Select(x => $"{x.Key} ({x.Count()})")), Requests());
            return Refuse(AnswerStatus.NoRelevantSources, reply.Model, $"The generated lesson was discarded: {reason}.");
        }

        // What ORBIT can put right by itself: recorded wrong terms, and a source number that does not belong to the quoted sentence.
        GeneratedLesson Ready(GeneratedLesson of)
        {
            var context = string.Join('\n', passages);
            of = of.Select(item =>
            {
                if (item.Evidence is { Quote.Length: > 0 } quote && QuoteResolver.Resolve(quote.Quote, chunks, _ => true, [quote.Source]) is { Kind: QuoteResolver.Kind.Resolved } place && place.Passage != quote.Source)
                    item = item.WithEvidence(quote with { Source = place.Passage });
                return arabic ? item.Map((_, line, _) => LessonContentCheck.CorrectTerms(line, context)) : item;
            });
            var terms = of.Definitions.Select(x => x.Term).ToList();
            of = of.Select(x => x is GeneratedDefinition definition ? definition.Own(terms) : x);
            // An idea that only repeats the rules word for word would be taught twice.
            var rules = of.Rules.SelectMany(x => LessonClaimSupport.Sentences(x.Text)).Select(GeneratedLessonReader.Letters).ToHashSet();
            foreach (var idea in of.Explanations.Where(x => LessonClaimSupport.Sentences(x.Text).All(y => rules.Contains(GeneratedLessonReader.Letters(y)))).ToList())
                if (of.Explanations.Count > 1) of = of.Select(x => x.Id == idea.Id ? null : x);
            // The same for a situation from daily life that is one of the ideas, and for a conclusion that only tells the activity's own steps again.
            var taught = of.Explanations.Concat(of.Rules).Select(x => GeneratedLessonReader.Letters(x.Text)).ToHashSet();
            of = of.Select(x => x switch
            {
                GeneratedStatement { Kind: "Life" } life when taught.Contains(GeneratedLessonReader.Letters(life.Text)) => null,
                GeneratedActivity { Conclusion.Length: > 0 } activity when SourceSupport.LexicalCoverage(SourceSupport.ContentTerms(activity.Conclusion), string.Join('\n', activity.Steps)) >= 1 => activity with { Conclusion = "" },
                _ => x
            });
            return design.Rules?.Complete(of, arabic) ?? of;
        }

        async Task<(string? Refusal, List<ItemProblem> Problems)> JudgeAsync(GeneratedLesson of, IEnumerable<string>? replaced = null)
        {
            var (checkedText, lines) = CheckText(of);
            // Every position belongs to a part: one between two lines to the next, one after the last line to the last. A refusal is never lost.
            PartLine At(int start) => lines.FirstOrDefault(x => start < x.End) ?? lines[^1];
            var verdict = await CheckLessonClaimsAsync(checkedText, request, lang, chunks, ct);
            LogRefusedLines("structured lesson", checkedText, verdict.Refused, chunks);
            // Refused as a whole: there is no line to correct (no cited statement, or sources in two languages).
            if (!verdict.Supported && verdict.Refused.Count == 0) return (verdict.Reason ?? "not verified", []);

            var result = new List<ItemProblem>(structure.Where(x => replaced?.Contains(x.ItemId) != true));
            void Add(PartLine? line, string rule, string detail, bool blocks)
            {
                if (line is null) return;   // an activity without a conclusion
                // The rule an activity is about must be right; a conclusion nobody can prove is worse than none.
                if (line.Label == "Conclusion" && rule != LessonRule.ForeignWord) (rule, blocks) = (LessonRule.UnsupportedConclusion, true);
                result.Add(new(line.ItemId, rule, detail, line.Label, blocks, line.Text));
            }
            var items = of.Items().ToDictionary(x => x.Id);
            // An answer that its own steps prove needs no sentence of a source that says the same.
            var proven = of.Examples.Where(x => Calculated(x) ||
                Validation.WorkedAnswer.IsStated(x.Given.Text + " " + x.Question, x.Answer.Text, passages)).Select(x => x.Id).ToHashSet();
            bool Proven(PartLine line) => line.Label == "Answer" && proven.Contains(line.ItemId);
            foreach (var x in verdict.Refused)
                if (At(x.Start) is { } line && !(ComparesWords(x.Reason) && (Proven(line) || items[line.ItemId] is GeneratedObjective aim && LessonClaimSupport.OnlyNamesAnAim(aim.Text) || Printed(items[line.ItemId], line, checkedText.Substring(x.Start, x.Length))))) Add(line, LessonRule.NotInSource, x.Reason, true);
            foreach (var x in of.Definitions)
                if (x.Source.Source > 0 && !result.Any(y => y.ItemId == x.Id) && !EvidenceLocator.Defines(x.Term, x.Meaning, x.Source.Source, chunks))
                    Add(lines.First(y => y.ItemId == x.Id), LessonRule.WeakSource, "the cited source does not give this meaning of the term", false);
            foreach (var x in verdict.Unproven)
                if (At(x.Start) is { } line && !Proven(line) && !Printed(items[line.ItemId], line, checkedText.Substring(x.Start, x.Length))) Add(line, LessonRule.WeakSource, x.Reason, false);
            foreach (var item in of.Items().Where(x => x.Evidence is { Source: 0 } && x is not GeneratedQuestion && x.Lines().All(y => y.Source == 0)))
                if (item is not GeneratedActivity { Conclusion: "" }) Add(lines.LastOrDefault(x => x.ItemId == item.Id && (item is not GeneratedActivity || x.Label == "Conclusion")), LessonRule.WeakSource, "it names no source that states it", false);
            // A step without a source is only proven by a calculation. Otherwise the teacher has to see it.
            foreach (var example in of.Examples.Where(x => !Calculated(x)))
                foreach (var step in lines.Where(x => x.ItemId == example.Id && x.Label != "Find" && x.Source == 0 && !result.Any(y => y.ItemId == x.ItemId && y.Text == x.Text)))
                    Add(step, LessonRule.WeakSource, "it names no source that states it", false);
            if (arabic)
                foreach (var line in lines)
                    if (EducationalContentCheck.EnglishWord(line.Text) is { } word) Add(line, LessonRule.ForeignWord, $"an English word in Arabic text: {word}", false);

            foreach (var line in lines)
                if (EducationalContentCheck.OtherLanguage(line.Text, arabic) && !Printed(items[line.ItemId], line, line.Text)) Add(line, LessonRule.ForeignWord, $"the whole text must be in {(arabic ? "Arabic" : "English")}", false);

            await ReviewStatementsAsync(review, checkedText, request, purpose, chunks, ct);
            foreach (var x in StatementLines(checkedText, chunks))
                // What a source prints word for word has no changed meaning.
                if (review.Judged.GetValueOrDefault(x.Line) is { } doubt && At(x.Start) is { } line && !Proven(line) && !OnlyForm(line, doubt) &&
                    !LessonClaimSupport.Sentences(line.Text).All(y => Printed(items[line.ItemId], line, y))) Add(line, LessonRule.Doubted, "the review found a changed meaning: " + doubt, false);
            // Every step of a worked equation must keep its solution.
            foreach (var example in of.Examples)
                if (lines.Where(x => x.ItemId == example.Id).ToList() is var steps && Validation.EquationValidator.BrokenStep(steps.Select(x => x.Text).ToList()) is { } broken)
                    Add(steps[broken.Line], LessonRule.NotInSource, broken.Problem, true);

            if (design.Rules is { } rules) result.AddRange(rules.Check(of, arabic));
            return (null, result);
        }

        static bool Calculated(GeneratedExample x) => Validation.WorkedAnswer.Follows([x.Given.Text, x.Question, .. x.Steps.Select(y => y.Text)], x.Answer.Text);
        // A definition and the givens of an example are no sentences by design. A review that says nothing else found no changed meaning.
        static bool OnlyForm(PartLine line, string doubt) => line.Label is "Term" or "Given" && doubt.Contains("complete", StringComparison.OrdinalIgnoreCase) && doubt.Contains("sentence", StringComparison.OrdinalIgnoreCase);
        // Only results of comparing wording. A wrong number, formula or calculation stays wrong, also when it is copied.
        static bool ComparesWords(string reason) => reason.StartsWith("the cited source does not say this", StringComparison.Ordinal) || reason is "unsupported cited scientific statement" or "unsupported scientific statement";
        bool Printed(GeneratedItem item, PartLine line, string sentence) => item is GeneratedDefinition x
            ? EvidenceLocator.IsPrinted(x.Meaning, line.Source, chunks, x.Term)
            : EvidenceLocator.IsPrinted(LessonContentCheck.Label().Replace(LessonClaimSupport.WithoutMarkers(sentence), ""), line.Source, chunks);

        ItemVerdict Verdict(GeneratedItem item, bool isOpen)
        {
            var lines = item.Lines();
            var statements = item switch
            {
                GeneratedObjective or GeneratedDiagram or GeneratedPhase or GeneratedSupport or GeneratedQuestion => [],
                GeneratedActivity => lines.Where(x => x.Label == "Conclusion").ToList(),
                GeneratedExample => lines.Where(x => x.Label != "Find").ToList(),
                GeneratedMisconception => lines.Where(x => x.Label == "Correction").ToList(),
                GeneratedFormula => lines.Where(x => x.Label == "Formula").ToList(),
                _ => lines.ToList()
            };
            var evidence = statements.Where(x => x.Source > 0).Select(x => EvidenceLocator.Find(x.Text, x.Source, item.Evidence, chunks)).FirstOrDefault(x => x is not null);
            return new(!isOpen && statements.Count > 0 && statements.All(x => x.Source > 0), isOpen ? null : evidence);
        }
    }

    /// <summary>The lesson without references to objectives that are no longer there. A question about such an objective goes with it.</summary>
    private static GeneratedLesson Linked(GeneratedLesson lesson)
    {
        var keys = lesson.Objectives.Select(x => x.Key).ToHashSet();
        return lesson.Select(item => item switch
        {
            GeneratedStatement x when !x.Objectives.All(keys.Contains) => x with { Objectives = x.Objectives.Where(keys.Contains).ToList() },
            GeneratedExample x when !x.Objectives.All(keys.Contains) => x with { Objectives = x.Objectives.Where(keys.Contains).ToList() },
            GeneratedQuestion x when !keys.Contains(x.Objective) => null,
            _ => item
        });
    }

    /// <summary>
    /// Asks for the failed parts only, and returns those that came back with a sound structure. They are not accepted here: the caller checks them like
    /// everything else. A provider problem costs the correction, never the lesson.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, GeneratedItem>> CorrectPartsAsync(ChatMessage system, LessonDesign design, GeneratedLesson lesson, IReadOnlyList<string> failed,
        IReadOnlyList<ItemProblem> problems, AiRequest request, bool arabic, string purpose, int sources, CancellationToken ct)
    {
        var items = lesson.Items().Where(x => failed.Contains(x.Id)).ToList();
        var schema = LessonSchema.Correction(design, items.GroupBy(x => GeneratedLessonReader.ListOf(x.Id)).ToDictionary(x => x.Key, x => (IReadOnlyList<string>)x.Select(y => y.Id).ToList()));
        try
        {
            var reply = await _chat.ChatAsync(new ChatRequest([system, new ChatMessage(ChatRole.User, LessonPrompt.Correction(design, items, problems, arabic))],
                request.Model, Temperature: 0, MaxOutputTokens: 400 + 700 * items.Count, Timeout: _opt.Lessons.GenerationTimeout, Schema: schema, Purpose: purpose), ct);
            var corrected = reply.Truncated ? new Dictionary<string, GeneratedItem>() : GeneratedLessonReader.ReadCorrection(reply.Text, lesson, failed.ToHashSet(), sources);
            _log.LogInformation("AI lesson parts corrected asked={Asked} returned={Returned} rules={Rules}", items.Count, corrected.Count,
                string.Join("; ", problems.Where(x => failed.Contains(x.ItemId)).Select(x => x.Rule).Distinct()));
            return corrected;
        }
        catch (AiProviderException ex) when (ex.Kind != AiErrorKind.Cancelled)
        {
            _log.LogWarning("AI correction of lesson parts was not available: {Kind}", ex.Kind);
            return new Dictionary<string, GeneratedItem>();
        }
    }
}
