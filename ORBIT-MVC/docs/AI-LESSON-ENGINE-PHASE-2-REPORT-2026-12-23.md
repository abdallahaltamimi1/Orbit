# Lesson engine, Phase 2: technical report

**Date**: 2026-12-23. **Status**: built, covered by offline tests, not committed, waiting for approval. Phase 3 has not started.
**Not tested**: the finished flow with the real model. One hosted request was made, before the checking and correction code existed. Its stored answer was then used offline.

The code excerpts below were copied from the source files by a script.

## 1. The one hosted request

| | |
|---|---|
| Sent | 2026-12-23 20:07, one request, no retry |
| Content | Three invented Arabic source texts about density, one made-up form code. No textbook, school or personal data |
| Model configured / reported | `nvidia/nemotron-3.5-super-vl-120b-a12b` / `private/nvidia/nemotron-3.5-super-120b-a12b` |
| Tokens reported by the provider | 1,713 in, 2,852 out, 0 reasoning |
| Response time | 70.6 seconds |
| End of answer | Normal stop, not cut off, 8,538 characters |
| Structure | Valid JSON, all 15 lists present, 36 parts, 0 structural problems |
| Schema evidence | The field `formCode` existed only in the schema, not in the prompt. It came back with the right value, so the schema reached the output |

**What this proves**: this model returned one nested lesson in the requested schema, once.
**What it does not prove**: that it always does. One request is not a success rate.

ORBIT's own checks then judged that stored answer offline, without embeddings, with a scripted review and a scripted empty correction:

- Most statements were verified, each with one exact source sentence.
- Left out: objective 1, the definition of volume, and summary line 3. The definition is not in the source. Summary line 3 is a correct paraphrase, so that refusal was too strict.
- The definition of mass quoted a real sentence that does not define mass. It is open for the teacher, not verified.
- The question about objective 1 was dropped together with it.

### Provider support

| Source | What it says |
|---|---|
| NVIDIA hosted API reference, Nemotron 3 Super | No `response_format`, JSON schema or guided JSON. The listed fields are closed |
| NVIDIA NIM documentation, self-hosted | `response_format` with `json_schema` is the recommended way |
| vLLM documentation | `json_schema` is supported. The older `guided_json` was removed in 0.12.0 |
| The model we use (3.5 Super VL) | No reference page was found |

So the hosted service accepted a feature that its reference does not list. It can change without notice. That is why the text path stays as a fallback.

## 2. The data flow

```
TeacherStudioService.GenerateAsync        plan, LessonDesign, quota
  RagService.AskAsync                     search the approved sources, privacy boundary
    StructuredLessonAsync
      1 generate   LessonSchema + LessonPrompt  -> provider -> JSON
      2 read       GeneratedLessonReader        -> GeneratedLesson (typed, no status)
      3 judge      JudgeAsync                   -> ItemProblem per part
      4 correct    CorrectPartsAsync            -> failed parts only, at most twice
      5 decide     Verdict                      -> CheckedLesson
  GeneratedLessonMapper.Map               -> EducationalLesson + sections
  LessonRevision.Adopt                    -> stable ids, final status
  database, credit, questions
```

If the provider cannot write nested JSON, `StructuredLessonAsync` is never entered and the text path runs as before.

## 3. Decision 1: typed transfer objects without a status field

**1. Concept.** Data transfer object (DTO), and "make invalid states impossible": what a model may not decide has no place in the type.

**2. Code.** `GeneratedLesson`, `GeneratedItem` and its 11 record types in `Orbit.Ai/Lessons/GeneratedLesson.cs`.

`Orbit.Ai/src/Orbit.Ai/Lessons/GeneratedLesson.cs`, line 56:

```csharp
/// <summary>One part of a generated lesson. It is checked and, when it fails, corrected on its own.</summary>
public abstract record GeneratedItem
{
    /// <summary>Given by ORBIT, never by the model. A corrected part keeps it.</summary>
    public string Id { get; init; } = "";

    /// <summary>
    /// The same part with every line passed through <paramref name="visit"/>, always in the same order. Writing the lines for a check, and putting the
    /// checked lines back, are both this one walk, so they can never disagree about which line belongs where.
    /// </summary>
    public abstract GeneratedItem Map(LineVisitor visit);

    /// <summary>The part without one of its lines, or null when it means nothing without it.</summary>
    public virtual GeneratedItem? Without(string label, string text) => null;
```

`Orbit.Ai/src/Orbit.Ai/Lessons/GeneratedLesson.cs`, line 158:

```csharp
/// The practical activity. The four variable and column lists are empty when nothing is measured. There is no field for results on purpose: the
/// activity was not done yet, so a model has nowhere to write invented measurements.
/// </summary>
public sealed record GeneratedActivity(string Question, string Prediction, IReadOnlyList<string> Materials, IReadOnlyList<string> Steps, bool Measures,
    IReadOnlyList<string> Independent, IReadOnlyList<string> Dependent, IReadOnlyList<string> Controlled, IReadOnlyList<GeneratedColumn> ResultsColumns,
    IReadOnlyList<string> Analysis, string Conclusion, string Outcome, SourceQuote Source) : GeneratedItem
```

**3. Why.** The canonical `EducationalLesson` has ids and checks. If a model could fill that type, it could claim "verified". A separate type closes that door. The activity has no field for results, so invented measurements have nowhere to go.

**4. Data flow.** JSON becomes `GeneratedLesson`. Only ORBIT adds `Id`. The verdict travels beside the lesson, in `CheckedLesson`, never inside it.

**5. Errors.** An extra field such as `"verified": true` is ignored.

**6. Tests.** `A_status_the_model_writes_has_no_effect`, `A_task_or_an_objective_is_never_called_verified`.

## 4. Decision 2: one strict schema, and a reader that does not trust it

**1. Concept.** Defence in depth. The schema guides the model. The reader is the real gate. The switch between providers is a capability check.

**2. Code.** `LessonSchema.Lesson`, `GeneratedLessonReader.Read`, `ProviderCapabilities.NestedJson`, `HostedProviderOptions.StructuredLessons`.

`Orbit.Ai/src/Orbit.Ai/Lessons/LessonSchema.cs`, line 20:

```csharp
private static JsonObject Object(params (string Name, JsonObject Type)[] properties) => new()
{
    ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JsonArray([.. properties.Select(x => (JsonNode)x.Name)]),
    ["properties"] = new JsonObject(properties.Select(x => KeyValuePair.Create(x.Name, (JsonNode?)x.Type)))
};
```

`Orbit.Ai/src/Orbit.Ai/Lessons/GeneratedLessonReader.cs`, line 95:

```csharp
var id = $"{list.Prefix}-{++number}";
// What a lesson cannot hold is not used, and the caller is told.
if (number > list.Max) { problems.Add(new(id, LessonRule.TooLong, $"more than {list.Max} parts in {list.Name}")); continue; }
if (One(list, json) is { } item) items.Add(item with { Id = id });
else problems.Add(new(id, LessonRule.Malformed, $"a part of {list.Name} has a missing field or a wrong type"));
```

**3. Why.** A hosted feature that is not documented cannot be a guarantee. Counts and lengths are checked in C#, because providers often drop those schema keywords.

**4. Data flow.** Text goes to `JsonDocument`, then each list to its record, then `Structure` checks references, keys and lengths.

**5. Errors.**

| Answer | Result |
|---|---|
| Not JSON, cut off, wrong shape, no objective or explanation | No lesson. Never repaired. The lesson is asked for once more, in text. Nothing saved or charged for the failed answer |
| One part is wrong | Only that part gets an `ItemProblem` |
| The provider refuses the schema | Same as a broken answer |
| Sources about something else | Refused as "no relevant sources" |

**6. Tests.** `An_answer_that_is_not_the_asked_structure_gives_no_lesson` (5 cases), `An_answer_cut_off_at_the_limit...`, `Structure_problems_belong_to_one_part`, `The_schema_leaves_no_field_open...`, and a full run through the service with a broken answer.

## 5. Decision 3: one walk over the lines of a part

**1. Concept.** Visitor. Each record knows how to pass its lines to a function and take them back.

**2. Code.** `GeneratedItem.Map(LineVisitor)`, `Lines()`, and `CheckText` in `RagService.StructuredLesson.cs`.

`Orbit.Ai/src/Orbit.Ai/Rag/RagService.StructuredLesson.cs`, line 40:

```csharp
foreach (var (label, content, source) in item.Lines())
{
    var start = text.Length;
    text.Append(label is "Objective" or "Prior" or "Summary" ? "- " : label + ": ");
    if (source > 0)
        foreach (var sentence in LessonClaimSupport.Sentences(content)) text.Append(sentence).Append(" [S").Append(source).Append("] ");
    else text.Append(content);
    lines.Add(new(item.Id, label, content, source, start, text.Length));
    text.Append('\n');
```

**3. Why.** The existing scientific checks (numbers, symbols, units, meaning, AI review) read text. Rewriting them would have risked weakening them. So the typed parts are written as lines for the checks only, and every line remembers its part.

**4. Data flow.** Part to line to existing verifier to position to part. Nobody reads that text back into a lesson.

**5. Errors.** Every refused position is assigned to a line, also one between two lines, so a refusal is never lost. A refusal without any position refuses the whole lesson.

**6. Tests.** All `StructuredLessonTests` that change one sentence and look for the problem at one part.

## 6. Decision 4: the verdict belongs to ORBIT

**1. Concept.** Separation of claim and decision, checked twice in different layers.

**2. Code.** `Verdict` in the engine, `LessonRevision.Adopt` in the web project.

`Orbit.Ai/src/Orbit.Ai/Rag/RagService.StructuredLesson.cs`, line 199:

```csharp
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
```

`Orbit.Web/Ai/TeacherStudio/Model/LessonRevision.cs`, line 112:

```csharp
var id = names[item.Id] = NewId(prefix, item, arabic, taken);
var check = Check(item, null, arabic, known, findings, LessonChange.Checked);
// The rule of the citations and ORBIT's verdict must both hold.
if (check.Status == ItemStatus.Verified) check = item.Check.Status == ItemStatus.Verified ? item.Check : new(ItemStatus.NotProven);
return (T)((LessonItem)item with { Id = id, Check = check });
```

**3. Why.** A part is verified only when every statement in it names a source, nothing is open, and the citation still exists in the stored lesson.

**4. Data flow.** `ItemVerdict` becomes `ItemCheck` with the status `Verified` or `NotProven`. An open finding makes it `NeedsReview`. Phase 0's sharing rule reads that as before.

**5. Errors.** A verdict for a part without a citation is lowered. A source that was not stored gives no citation, no evidence and no check.

**6. Tests.** "a verdict alone does not verify an item that cites nothing", "a source that is not stored gives no citation, no evidence and no check".

## 7. Decision 5: exact supporting sentences

**1. Concept.** Trust but verify. The model's quotation is a hint. ORBIT must find it in the source.

**2. Code.** `EvidenceLocator.Find`, `IsPrinted`, `Defines`, and `ItemEvidence` in the stored check.

`Orbit.Ai/src/Orbit.Ai/Lessons/EvidenceLocator.cs`, line 23:

```csharp
public static EvidenceSentence? Find(string statement, int source, SourceQuote? quote, IReadOnlyList<RetrievedChunk> passages)
{
    if (source < 1 || source > passages.Count) return null;
    var text = passages[source - 1].Chunk.Text;
    if (quote is { Source: var named } && named == source && QuoteResolver.Resolve(quote.Quote, passages, _ => true, [source]) is { Kind: QuoteResolver.Kind.Resolved } place && place.Passage == source &&
        QuoteResolver.QuotedSentence(quote.Quote, text) is { } whole && Closest(statement, whole.Sentence, Quoted) is { } quoted)
        return Sentence(source, quoted, true);
    return Closest(statement, text, Found) is { } found ? Sentence(source, found, false) : null;
}
```

`Orbit.Ai/src/Orbit.Ai/Lessons/EvidenceLocator.cs`, line 51:

```csharp
public static bool Defines(string term, string meaning, int source, IReadOnlyList<RetrievedChunk> passages)
{
    if (source < 1 || source > passages.Count) return false;
    var (name, terms) = (SourceSupport.ContentTerms(term), SourceSupport.ContentTerms(meaning));
    return LessonClaimSupport.Sentences(passages[source - 1].Chunk.Text)
        .Any(x => SourceSupport.LexicalCoverage(name, x) > 0 && SourceSupport.LexicalCoverage(terms, x) >= Found);
}
```

**3. Why.** A page reference makes the teacher search. One sentence can be read at once. `Defines` exists because the real answer quoted a true sentence that did not define the term.

**4. Data flow.** `SourceQuote` to `EvidenceSentence` to `ItemEvidence("S1", "...")` to `LessonItemView.Evidence`.

**5. Errors.** No close sentence means no sentence is claimed, and the page reference stays. An edit by the teacher ends the check and its sentence. If the lesson is too long to store, the sentences are dropped first.

**6. Tests.** `An_invented_or_changed_quotation_is_no_evidence`, `From_a_quotation_of_several_sentences_the_one_that_says_it_is_named`, `Evidence_works_the_same_in_English`.

## 8. Decision 6: correct only what failed

**1. Concept.** Bounded retry on immutable records. An unchanged part is the same object.

**2. Code.** `CorrectPartsAsync`, `LessonSchema.Correction`, `GeneratedLessonReader.ReadCorrection`.

`Orbit.Ai/src/Orbit.Ai/Rag/RagService.StructuredLesson.cs`, line 102:

```csharp
// A correction is used only when the part is not worse than before.
static int Weight(IEnumerable<ItemProblem> all, string id) => all.Where(x => x.ItemId == id).Sum(x => x.Blocks ? 100 : 1);
var worse = better.Keys.Where(id => Weight(nextProblems, id) > Weight(problems, id)).ToHashSet();
var earlier = lesson.Items().ToDictionary(x => x.Id);
lesson = next.Select(x => worse.Contains(x.Id) ? earlier[x.Id] : x);
problems = [.. nextProblems.Where(x => !worse.Contains(x.ItemId)), .. problems.Where(x => worse.Contains(x.ItemId))];
structure.RemoveAll(x => better.ContainsKey(x.ItemId) && !worse.Contains(x.ItemId));
corrected.UnionWith(better.Keys.Except(worse));
```

`Orbit.Ai/src/Orbit.Ai/Lessons/GeneratedLessonReader.cs`, line 125:

```csharp
if (!asked.Contains(id) || corrected.ContainsKey(id) || !id.StartsWith(list.Prefix + "-", StringComparison.Ordinal) || One(list, json) is not { } item) continue;
item = item with { Id = id };
// An objective keeps its key, and a phase its place: other parts refer to them.
item = (item, lesson.Items().FirstOrDefault(x => x.Id == id)) switch
{
    (GeneratedObjective now, GeneratedObjective before) => now with { Key = before.Key },
    (GeneratedPhase now, GeneratedPhase before) => now with { Phase = before.Phase },
    _ => item
};
if (!Structure(item, sources, lesson).Any()) corrected[id] = item;
```

**3. Why.** Writing the whole lesson again costs a full generation and can damage good parts.

**4. Data flow.** Failed ids go into the schema as the only allowed values. The answer is read, checked by the same rules, and replaces the part under the same id.

**5. Errors.** At most 2 rounds and 8 parts per round. A worse correction is undone. A part that stays wrong is left out and the teacher is told. More than 6 such parts refuse the lesson. If a correction request fails, the lesson continues without it.

**6. Tests.** `Only_the_failed_part_is_corrected_and_every_other_part_stays_the_same`, `A_correction_cannot_touch_a_part_that_was_not_asked_for`, `A_correction_that_makes_a_doubted_part_worse_is_not_used`, `A_lesson_with_too_many_wrong_parts_is_refused_as_a_whole`.

## 9. Decision 7: teaching rules behind an interface

**1. Concept.** Strategy pattern and dependency inversion. The engine knows sources. The web project knows teaching.

**2. Code.** `ILessonRules`, implemented by `LessonTeachingRules`, and `AnswerLeak`.

`Orbit.Ai/src/Orbit.Ai/Lessons/LessonDesign.cs`, line 46:

```csharp
public interface ILessonRules
{
    /// <summary>The lesson with what can be put right without a model and without a new fact, for example an empty column for a variable the activity names.</summary>
    GeneratedLesson Complete(GeneratedLesson lesson, bool arabic);
    IReadOnlyList<ItemProblem> Check(GeneratedLesson lesson, bool arabic);
}
```

`Orbit.Web/Ai/TeacherStudio/Planning/LessonTeachingRules.cs`, line 93:

```csharp
if (Measures(x) && (x.Independent.Count == 0 || x.Dependent.Count == 0 || x.ResultsColumns.Count < 2))
    yield return new(x.Id, LessonRule.NoResultsTable, "the students measure, so 'measures' is true and 'independent', 'dependent' and at least two empty 'resultsColumns' are needed", Blocks: false, Text: x.Question);
```

`Orbit.Ai/src/Orbit.Ai/Lessons/AnswerLeak.cs`, line 17:

```csharp
public static bool InSituation(string given, string question, IReadOnlyList<string> steps, string answer)
{
    // The case of a unit counts (N, n), so only the digits are made the same.
    (given, question, answer) = (Digits(given), Digits(question), Digits(answer));
    // A calculated result that already stands in the situation and was not one of the values the calculation started from.
    var known = SchoolQuantities.Read(given).Where(x => x.Unit.Length > 0).Select(x => (x.Value, x.Unit)).ToHashSet();
    foreach (var line in steps.Select(Digits).Append(answer))
        if (Calculation().Match(line) is { Success: true } sum && SchoolQuantities.Read(sum.Groups["result"].Value).FirstOrDefault() is { Unit.Length: > 0 } result &&
            known.Contains((result.Value, result.Unit)) && SchoolQuantities.Read(sum.Groups["left"].Value).All(x => x.Value != result.Value)) return true;
    // A count ("three", "3") that the question asks for. A quantity with a unit is no count: two equal forces may be given and asked for.
    var asked = Counts(question);
    var found = Counts(answer).Except(asked).ToList();
    return found.Count > 0 && found.All(Counts(given).Contains) && SharesNoun(given, answer);
```

**3. Why.** The rules use the plan and typed fields, not a subject, a title or line labels.

| Rule | What it finds | If it cannot be corrected |
|---|---|---|
| `AnswerLeak` | The answer in the example's situation, the conclusion in the activity's question or prediction, the rule told before an inquiry | The part, or only that line, is left out |
| `NoResultsTable` | Students measure, but variables or columns are missing, also when the model says nothing is measured | Kept, open for the teacher |
| `UnsupportedConclusion` | A conclusion no source states | Only the conclusion is removed |
| `UnclearExample` | An example that cannot be worked out | Left out |
| `ActivityMismatch` | Question, steps and variables are about different things | Kept, open for the teacher |

**4. Data flow.** `Complete` first adds what needs no new fact, for example an empty column for a named variable. `Check` then reports problems to the same correction loop.

**5. Errors.** Columns that already hold a value are removed, because that would be an invented result.

**6. Tests.** `An_answer_in_the_situation_is_found_by_its_value` (6 cases, both languages), 14 rule checks in `GeneratedLessonChecks`, and the real recorded answer.

## 10. Decision 8: map to the canonical lesson, write the text from it

**1. Concept.** Adapter with one source of truth.

**2. Code.** `GeneratedLessonMapper.Map`, `LessonRevision.Adopt`, `TeacherStudioService.RecordLesson`.

`Orbit.Web/Ai/TeacherStudio/Model/GeneratedLessonMapper.cs`, line 28:

```csharp
var verdict = from.Verdicts[part.Id];
var evidence = verdict.Evidence is { } x && numbers.TryGetValue(x.Source, out var number) ? new ItemEvidence($"S{number}", x.Sentence) : null;
return (T)((LessonItem)item with
{
    Id = part.Id, Check = verdict.Verified ? new(ItemStatus.Verified, ItemCheck.BySource) { Evidence = evidence } : new(ItemStatus.NotProven),
    Serves = objectives is { Count: > 0 } ? objectives.Select(key => keys[key]).ToList() : null
});
```

`Orbit.Web/Ai/TeacherStudio/Model/LessonRevision.cs`, line 103:

```csharp
var arabic = draft.Language == "ar";
var now = Fill(generated, sources, draft, plan);
if (!LessonTextAdapter.Write(now).Select(x => (x.Key, x.Heading, x.Body)).SequenceEqual(sections.Select(x => (x.Key, x.Heading, LessonTextAdapter.Body(x.Body))))) return null;
```

**3. Why.** Before, a lesson was text that ORBIT parsed. Now the lesson is typed and the text is only its printed form. The Word and PowerPoint exporters read the same sections as before, so they needed no change.

**4. Data flow.** Typed parts to items, items to sections, sections to exporters. Temporary ids become stable ones, and `Serves` links a statement to its objectives.

**5. Errors.** If the written text and the parts ever differ, `Adopt` returns null and Phase 1's reader takes over. Formulas, examples, diagrams and experiments may all be empty.

**6. Tests.** An Arabic physics lesson and an English history lesson without formula or experiment, edits, storage, and 6 stored lessons from the trial database (read only).

## 11. Decision 9: proposed questions are only proposals

**1. Concept.** Reuse of the existing key check. The one that writes a key never confirms it.

**2. Code.** `QuestionProposals` and `ToQuestion` in `TeacherStudioService.Assessment.cs`.

`Orbit.Web/Ai/TeacherStudio/TeacherStudioService.Assessment.cs`, line 192:

```csharp
private static LearningQuestion ToQuestion((int Objective, Orbit.Ai.Lessons.GeneratedQuestion Question) x, int number) =>
    new(number, x.Question.Kind, $"({x.Objective}) {x.Question.Prompt}", x.Question.Options.ToList(),
        x.Question.Kind == Orbit.Ai.Lessons.GeneratedQuestion.Choice ? (x.Question.Options.ToList().FindIndex(y => string.Equals(y.Trim(), x.Question.Answer.Trim(), StringComparison.OrdinalIgnoreCase)) + 1).ToString() : x.Question.Answer, x.Question.Hint, "");
```

**3. Why.** The questions arrive with the lesson, so the first round saves one request.

**4. Data flow.** Proposal to `LearningQuestion` to calculation or independent answer to confirmed question.

**5. Errors.** A refused proposal leaves its objective open, and the next round asks for a new question as before.

**6. Tests.** The run through the service confirms both proposals without a question request. This test found a real mistake: the key of a multiple choice question was passed as words and not as the option number, so all of them would have been refused. It is fixed.

## 12. Test results

All offline, with recorded or scripted answers.

| Suite | Result |
|---|---|
| Engine tests | 688 passed, 0 failed (656 before Phase 2) |
| `LessonTemplateChecks`, with 6 stored lessons | 496 passed, 0 failed |
| `AiIntegrationChecks --teacher-workflow` | 147 passed, 0 failed (133 before) |
| `AiIntegrationChecks --teacher-studio` | 631 passed, 0 failed |
| `PrepareContractChecks` | 89 passed, 0 failed (first reported as 90, a counting mistake) |
| `LessonCitationChecks` | 6 passed, 0 failed |
| Web project and 8 other check projects | Compile |

The integration checks use their own LocalDB. No browser test was run.

## 13. Changed files

**New, engine**: `Lessons/` (`GeneratedLesson`, `LessonDesign`, `LessonSchema`, `GeneratedLessonReader`, `LessonPrompt`, `EvidenceLocator`, `AnswerLeak`), `Rag/RagService.StructuredLesson.cs`.
**Changed, engine**: `Abstractions/AiOptions.cs`, `Abstractions/ChatModels.cs`, `Providers/Hosted/HostedChatProvider.cs`, `Rag/RagModels.cs`, `Rag/RagService.cs`, `Rag/RagService.LessonClaims.cs`, `Rag/LessonVerifier.cs`.
**New, web**: `Model/GeneratedLessonMapper.cs`, `Planning/LessonTeachingRules.cs`.
**Changed, web**: `Model/EducationalLesson.cs`, `Model/ItemCheck.cs`, `Model/LessonRevision.cs`, `Planning/LessonTeachingText.cs`, `TeacherStudioService.cs`, `TeacherStudioService.Lesson.cs`, `TeacherStudioService.Assessment.cs`, `appsettings.Development.json` (one line).
**Evaluation tool**: `HostedLessonProbe.cs` (new), `HostedEvaluation.cs`.
**Tests**: `StructuredLessonTests.cs`, `GeneratedLessonChecks.cs`, `StructuredLessonChecks.cs`, one fixture, and the entry points that call them.

No exporter, view, style, translation, migration, student or report file was changed in Phase 2.

`LessonVerifier.cs` is shared with the text path. Two things changed there. A cited relation made only of symbols, such as "ρ = m / V", is no longer sent to translation after its symbols were checked. Every sentence that loses its source is now also reported by position.

## 14. Remaining risks

1. **The correction request was never tried with the real model.** Only the first schema was.
2. **One sample.** How often the model keeps to the schema is unknown.
3. **The hosted feature is not documented** and can disappear. The fallback is the text path.
4. **Time.** Generation alone took 70.6 seconds. Checks, corrections and questions come on top. In the worst case a lesson can reach the job limit of 15 minutes. It then fails without a charge.
5. **Correct text can still be refused.** An objective like "Name the unit of force." is read as an unsupported statement, and one correct paraphrase was refused. I did not loosen the check. The correction loop should repair most of these, which is not proven yet.
6. **The word comparisons have limits.** An answer given away in completely different words, without a shared number, can be missed.
7. **Evidence is the closest sentence**, chosen by shared words. It helps the teacher check. It is not a proof of meaning.
8. **The teacher trial on 5173 is an older build.** It does not contain Phase 2. On 5153 teacher lessons still go to the local model and use the text path.
9. **Slides and Word still read the text sections.** That is Phase 3.

## Sources

- [NVIDIA API reference, Nemotron 3 Super](https://docs.api.nvidia.com/nim/reference/nvidia-nemotron-3-super-120b-a12b-infer)
- [NVIDIA NIM for vision language models, structured generation](https://docs.nvidia.com/nim/vision-language-models/1.7.0/structured-generation.html)
- [NVIDIA NIM for large language models, structured generation](https://docs.nvidia.com/nim/large-language-models/1.15.0/structured-generation.html)
- [vLLM, structured outputs](https://docs.vllm.ai/en/latest/features/structured_outputs.html)
