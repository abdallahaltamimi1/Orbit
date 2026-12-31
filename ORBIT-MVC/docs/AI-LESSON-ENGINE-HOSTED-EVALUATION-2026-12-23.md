# Hosted evaluation of one complete lesson, 2026-12-23

**Result.** The integrated pipeline made one complete, unseen Arabic lesson with Nemotron Super in **109 seconds** and **11 of the 20 allowed requests**. No scientific error was found in the saved lesson. All 15 items that were verified before the correction are identical afterwards. The lesson is saved as **NeedsTeacherReview**, not as fully verified: 4 items carry a doubt and one correct definition was wrongly left out. Two weaknesses matter before wider use: the questions only test recall, also for the objective about calculating, and the time limits do not fit the output limits.

No engine or web code was changed for or during this evaluation. No browser test, main database change, commit or merge was made. Phase 3 has not started.

## 1. What was run

| | |
|---|---|
| Entry point | `TeacherStudioService.GenerateAsync`, the method the Create Lesson page uses |
| Provider | `nvidia-super`, `nvidia/nemotron-3.5-super-vl-120b-a12b`. NVIDIA's answers name the serving model `private/nvidia/nemotron-3.5-super-120b-a12b` |
| Lesson | Hooke's law, grade 9, Arabic, 45 minutes, inquiry strategy, Create workflow |
| Source | One Arabic text of about 280 words, written for this test. It is from no book. Invented teacher, isolated LocalDB |
| Privacy | The normal hosted gate was on: only this invented teacher and this source id were approved. The two general switches stayed off |
| Runner | `tests/AiIntegrationChecks/HostedLessonEvaluation.cs` |
| Evidence | `C:\Projects\ORBIT-tools\orbit-dev\nvidia-evaluation\lesson-20261223` (every request and answer without key, the log, the saved items). Outside Git |

The provider settings are those of `appsettings.Development.json`, with the 3 minute provider timeout of the teacher trial. The checksums of `Orbit.Ai.dll` and `Orbit.Web.dll` were the same before the run and after the replays.

Two earlier starts failed before any request, because the PowerShell version used could not see the isolated database instance. They used 0 requests: the run folder and its counter did not exist yet.

**What this does not show.** It is one lesson, one subject and one short, clean source that covers the topic well. It says nothing about English, other subjects, long textbook passages or poor sources. Passage search ran in its word based mode, since the test source has only three passages.

## 2. Requests, time and tokens

| # | Request | Start | Seconds | Input tokens | Output tokens |
|---|---|---|---|---|---|
| 1 | Generation, whole lesson as JSON | 21:03:02 | 49.7 | 1,840 | 3,426 |
| 2 | Review of 18 statements | 21:04:00 | 1.7 | 1,166 | 79 |
| 3 | Correction 1, 8 parts | 21:04:02 | 24.7 | 2,397 | 1,284 |
| 4 | Review of the 1 new statement | 21:04:29 | 0.6 | 707 | 9 |
| 5 | Correction 2, 1 part | 21:04:31 | 5.2 | 1,100 | 75 |
| 6 | Independent answer, question 1 | 21:04:39 | 0.6 | 948 | 16 |
| 7 | Independent answer, question 2 | 21:04:41 | 0.6 | 918 | 9 |
| 8 | Independent answer, question 3 | 21:04:43 | 1.2 | 950 | 20 |
| 9 | New questions for objective 1 | 21:04:45 | 2.6 | 1,387 | 134 |
| 10 | Independent answer | 21:04:48 | 0.7 | 953 | 16 |
| 11 | Independent answer | 21:04:50 | 0.7 | 913 | 21 |
| | **Total** | | **88.3** | **13,279** | **5,089** |

All 11 answers were HTTP 200 and complete. There were 0 provider retries, 0 fallback requests and 0 repeated requests. The other 21 seconds were local: about 11.5 s for comparing statements with the source (local embeddings) and most of the rest for the 2 second spacing between requests. One use was charged, once, after the lesson was saved.

The count is taken below the provider, at HTTP level, so a retry inside the provider would count too. The number is written to disk before a request leaves, and a folder that holds a run refuses a second one:

`tests/AiIntegrationChecks/HostedLessonEvaluation.cs`, line 185:

```csharp
if (Requests.Count >= limit) { RefusedByLimit++; throw new AiProviderException(AiErrorKind.Unavailable, Provider, "The evaluation's request limit is reached."); }
(number, started) = (Requests.Count + 1, DateTime.Now);
await File.AppendAllTextAsync(Path.Combine(folder, "requests.log"), $"{number}\t{started:HH:mm:ss.fff}\t{kind}\n", CancellationToken.None);
await File.WriteAllTextAsync(Path.Combine(folder, $"{number:00}-request.json"), body, CancellationToken.None);   // the body holds no key; the header is not written
repeated = !_seen.Add(Hash(json));
Requests.Add(new(number, kind, started.ToString("HH:mm:ss"), 0, 0, null, null, null, repeated, "no answer"));
```

The limit was rehearsed offline with 2 and with 4 allowed requests. Every further request was blocked, and the lesson was still saved with what was missing named (`AssessmentMissing`, `ContentIncomplete`). A lesson saved without questions in this way is still charged once. That is the existing rule, but you may want to decide on it.

## 3. Verification outcomes

| Final status | Items | What |
|---|---|---|
| Verified | 21 | 18 statements, formulas, the activity and others with a supporting sentence, plus 3 questions confirmed by an independent answer |
| NeedsReview | 4 | 1 worked example, 1 definition, 2 summary lines |
| NotRequired | 14 | Objectives, materials, teaching notes, phases. They state no science |
| Left out | 1 | The definition of the elastic limit |

What happened to the 38 generated parts:

1. The structure check found one problem: the activity had a step and an analysis question that were only a dot.
2. The fixed checks refused 5 lines. The review doubted 6, two of them also refused by the fixed checks.
3. Correction 1 asked for 8 parts and got 8. Six were accepted, the worked example came back worse and kept its original, and the elastic limit definition still failed. (The log line says 7 corrected, because it also counts that definition.) Among the accepted ones was the only claim the source does not contain ("a force changes the shape or the motion of a body"): true in physics, but not in the source, so it was replaced by a sourced statement.
4. Correction 2 asked for the elastic limit definition again. The model returned the same words, they were refused again, and the part was left out.

### Verified items stay unchanged

The recorded answers were replayed offline twice through the same build:

| | Result |
|---|---|
| Full replay | Same items, statuses, evidence and text as the hosted lesson |
| Replay with the corrections removed | 34 items instead of 39 |
| Verified items without corrections | 15 |
| Of these, identical in the hosted lesson (text, status, source, evidence sentence) | **15 of 15** |
| Items not verified, identical | 18 of 19. The other one is the unsupported claim that was replaced |

The corrections added 5 items that would otherwise have been left out: the activity, one explanation, the law and two summary lines.

## 4. Scientific accuracy, read by hand against the source

Every formula, unit, number, definition and statement in the saved lesson was compared with the source.

| Checked | Result |
|---|---|
| F = k x and k = F / x, symbols and units N, N/m, m | Correct |
| Worked example: 6 N ÷ 0.03 m = 200 N/m | Correct |
| Hooke's law with its condition (within the elastic limit) | Correct, the condition is kept everywhere |
| Elasticity, extension, spring constant, elastic limit | Correct |
| Misconception and its correction | Correct |
| Experiment: fair test, same spring, no invented results | Correct, the results table has no made up values |
| Phase times 6 + 9 + 14 + 11 + 5 | 45 minutes |
| Answer keys of the 3 questions | Correct |

Teaching quality has these flaws. None of them is a scientific error:

- **The results table has no column for the force or the load.** It has original length, length with the load, and extension. Students cannot compare extension with force from it. The rule that adds a missing quantity did not notice, most likely because the words for "load" occur in the name of another column.
- The analysis question can be answered with yes or no and nearly gives the conclusion away.
- Two wrong options of the elastic limit question are clumsy Arabic («أقل قوة تمتد النابض», «قوة لا تعود النابض أبدًا»).
- The first item of prior knowledge repeats the first explanation, as a result of the correction.
- The activity does not warn against loading the spring beyond its elastic limit.

## 5. Objective coverage

| Objective | Taught by | Question | Judgement |
|---|---|---|---|
| 1. Identify the extension | Explanation, definition, activity | What is the extension? | Covered |
| 2. **Use** F = k x **to calculate** force, constant or extension | Explanation, law, 2 formulas, worked example | Which relation expresses Hooke's law? | **Taught, but not assessed at its level** |
| 3. Identify the elastic limit | Explanation, summary, misconception | What is the elastic limit? | Covered. Its definition line was left out |

ORBIT reports 3 of 3 objectives with a question, which is true but too kind: the check compares the topic of a question, not what the student has to do. The alignment view also links every phase to every objective, so it says little.

## 6. Unresolved findings

1. **A correct definition was refused.** "Elastic limit: the greatest force after whose removal the spring returns to its original length" is in the source almost word for word. The reason was `negation`. From the code, the likely cause is that a neighbouring sentence with nearly the same words says the spring does **not** return, and the check compared the definition with that sentence. It is a false refusal on the safe side, but it cost two correction attempts.
2. **A correct question was refused twice** as `TwoAnswers`. From the code, the likely cause is that a wrong option ("the length with the load") also occurs in the source sentence on how to calculate the extension. It cost 3 extra requests.
3. **The advisory review raised false doubts.** It called "the constant equals 200 N/m" an added fact although the source prints it, and called Arabic nominal sentences incomplete. The teacher sees 3 findings that all turn out to be fine.
4. **One doubt marks two items.** The doubt about the summary line on elasticity also marks the elasticity definition, which contains almost the same words.
5. **More failed parts than one correction takes.** Ten parts had a problem and one correction takes 8. The two that waited were only doubts, and doubts get one round, so they stayed open.
6. The recall-only questions and the missing table column from sections 4 and 5.

I did not loosen or change any rule for these.

## 7. Timeout investigation

| Setting | Value | Used by |
|---|---|---|
| `LessonTimeout` in the engine | 3 min | Typed generation and typed corrections |
| Provider `Timeout`, `appsettings.Development.json` | **1 min** | Everything else: review, translation, questions, answers, **and the text fallback lesson** |
| Provider `Timeout`, teacher trial script | 3 min | The same requests in the trial |
| `AiJobOptions.MaxDuration` | 15 min | One whole job |

A request's own timeout wins over the provider's, and it covers waiting and retries as well:

`Orbit.Ai/src/Orbit.Ai/Providers/Hosted/HostedChatProvider.cs`, line 55:

```csharp
var timeout = request.Timeout ?? Options.Timeout;
var watch = Stopwatch.StartNew();
using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
deadline.CancelAfter(timeout);
```

So the earlier 70.6 seconds did not break a limit: the typed lesson has 3 minutes. The time follows the output length and the speed of the hosted service, which varied:

| Run | Output tokens | Seconds | Tokens per second |
|---|---|---|---|
| Earlier single request | 2,852 | 70.6 | 40 |
| This run | 3,426 | 49.7 | 69 |

Two limits do not fit the slower speed:

| Request | Largest answer allowed | At 40 tokens/s | At 69 tokens/s | Limit |
|---|---|---|---|---|
| Typed lesson | 8,000 | **200 s** | 116 s | 180 s |
| Text fallback lesson, Development settings | 4,000 | **100 s** | 58 s | 60 s |

When a request does time out, it is not repeated. The lesson is neither saved nor charged and the teacher gets the timeout message.

**Recommendation, not applied:** give the text lesson the same explicit timeout as the typed one, and raise that shared value from 3 to 4 minutes. Keep 1 minute for the short requests, which took at most 2.6 seconds here. Two measurements are few, so the speed should be watched during the trial.

## 8. The fallback cannot skip verification

The fallback did not run in the hosted lesson, because the first answer could be read. It is proven by code and by offline tests through the real service.

**Pattern:** one shared checker behind two input formats. When the typed answer cannot be read, the service drops the design, and the same loop asks for text:

`Orbit.Web/Ai/TeacherStudio/TeacherStudioService.cs`, line 115:

```csharp
if (status == UnreadableParts)
{
    if (attempt == MaxAttempts) return new("InvalidModelOutput");
    design = null;
    continue;
}
```

The text path then calls the same method, `CheckLessonClaimsAsync`, that the typed path uses:

`Orbit.Ai/src/Orbit.Ai/Rag/RagService.cs`, line 262:

```csharp
async Task<LessonVerdict> CheckAsync(string lessonText)
{
    var verdict = await CheckLessonClaimsAsync(lessonText, request, lang, found.Chunks, ct);
    LogRefusedLines("source check", lessonText, verdict.Refused, found.Chunks);
    unsupported.AddRange(verdict.Unsupported);
    return verdict;
}
```

A text lesson that still fails after its corrections is refused before anything is saved or charged:

`Orbit.Ai/src/Orbit.Ai/Rag/RagService.cs`, line 295:

```csharp
LogRefusedLines("final rejection", text, lesson.Refused, found.Chunks);
_log.LogInformation("AI rejected at lesson claim check task={Task} reason={Reason} refused={Refused} correctable={Correctable} reasons={Reasons}", request.Task, lesson.Reason,
    lesson.Refused.Count, MaxCorrectedLines, string.Join("; ", lesson.Refused.GroupBy(r => r.Reason).Select(g => $"{g.Key} ({g.Count()})")));
return new AiAnswer(AnswerStatus.NoRelevantSources, PromptBuilder.NotFoundMessage(lang), Array.Empty<Citation>(), lang, reply.Model,
    sw.Elapsed, found.Mode, found.TermCoverage, new[] { $"The generated lesson was discarded: {lesson.Reason}." });
```

Two new tests in `StructuredLessonChecks` start from a broken JSON answer:

`tests/AiIntegrationChecks/StructuredLessonChecks.cs`, line 136:

```csharp
var oneWrong = await Generate(Lesson[..400], fallback: x => x.Insert(x.IndexOf("[S1]", StringComparison.Ordinal) + 4, $". {wrongLaw} [S1]"));
Verify.That(oneWrong.Model.Texts > 0 && (oneWrong.Page is null ? oneWrong.Charged == 0 : oneWrong.Page.Sections.All(x => !x.Body.Contains("divided by"))),
    $"a wrong law in the fallback text is not in the lesson (status {oneWrong.Result.Status}, {oneWrong.Charged} charged)");
var before = await Drafts();
var allWrong = await Generate(Lesson[..400], fallback: x => System.Text.RegularExpressions.Regex.Replace(x, @"[^\n.:]+\[S1\]", $" {wrongLaw} [S1]"));
Verify.That(allWrong.Model.Texts > 0 && allWrong.Result.Status != "Ok" && allWrong.Charged == 0 && await Drafts() == before,
    $"a fallback text that is wrong throughout is neither saved nor charged (status {allWrong.Result.Status}, {allWrong.Model.Texts} text requests)");
```

| Fallback text | Result |
|---|---|
| One wrong law added | Lesson saved without the wrong law |
| Every cited statement wrong | `Rejected`, nothing saved, nothing charged |

## 9. How the code works

### DTOs

**Pattern:** data transfer objects as immutable records. They hold what a model may decide, and have no field for a status. An answer with `"verified": true` has nowhere to put it.

`Orbit.Ai/src/Orbit.Ai/Lessons/GeneratedLesson.cs`, line 57:

```csharp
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

### JSON Schema

**Pattern:** a small builder, so the schema and the DTOs share one list of fields. Every property is required and no others are allowed. A correction schema only contains the failed lists, and the allowed ids are an enum:

`Orbit.Ai/src/Orbit.Ai/Lessons/LessonSchema.cs`, line 20:

```csharp
private static JsonObject Object(params (string Name, JsonObject Type)[] properties) => new()
{
    ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JsonArray([.. properties.Select(x => (JsonNode)x.Name)]),
    ["properties"] = new JsonObject(properties.Select(x => KeyValuePair.Create(x.Name, (JsonNode?)x.Type)))
};
```

`Orbit.Ai/src/Orbit.Ai/Lessons/LessonSchema.cs`, line 58:

```csharp
public static ResponseSchema Correction(LessonDesign design, IReadOnlyDictionary<string, IReadOnlyList<string>> failed) =>
    new("orbit_lesson_correction", Object([.. Lists(design).Where(x => failed.ContainsKey(x.Name))
        .Select(x => (x.Name, List(Object([(IdProperty, OneOf(failed[x.Name])), .. x.Fields]))))]).ToJsonString());
```

The provider sends it as `response_format`:

`Orbit.Ai/src/Orbit.Ai/Providers/Hosted/OpenAiCompatibleChatProvider.cs`, line 50:

```csharp
if (request.Schema is { } schema && Options.StructuredOutput)
{
    body["response_format"] = new JsonObject
    {
        ["type"] = "json_schema",
        ["json_schema"] = new JsonObject { ["name"] = schema.Name, ["strict"] = true, ["schema"] = PortableSchema(schema) }
    };
```

### Deserialization

**Pattern:** parse, do not trust. `System.Text.Json` reads each part strictly on its own, so one broken part does not cost the lesson. Broken JSON is never repaired.

`Orbit.Ai/src/Orbit.Ai/Lessons/GeneratedLessonReader.cs`, line 40:

```csharp
private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
{
    // A missing or null field is an error of that part, not an empty value that slips through.
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, NumberHandling = JsonNumberHandling.Strict, Converters = { new CleanText() }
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

In this run the reader found the activity whose step was only a dot. That part was corrected under its own id.

### Dependency injection

**Pattern:** strategy interface with keyed services. Every configured provider is an `IChatModelProvider` under its name, with a named `HttpClient`. The key is read when a request is made.

`Orbit.Ai/src/Orbit.Ai/DependencyInjection.cs`, line 62:

```csharp
var key = name;
services.AddHttpClient("orbit-ai-hosted-" + key).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
services.AddKeyedSingleton<IChatModelProvider>(key, (sp, _) =>
{
    var options = sp.GetRequiredService<IOptions<AiOptions>>().Value.Providers.Hosted[key];
    var configuration = sp.GetService<IConfiguration>();
    Func<string?> apiKey = () => string.IsNullOrWhiteSpace(options.ApiKeySetting) ? null
        : configuration?[options.ApiKeySetting] ?? Environment.GetEnvironmentVariable(options.ApiKeySetting);
    var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient("orbit-ai-hosted-" + key);
```

The evaluation uses the same named client to add its counter, so no engine code had to change:

`tests/AiIntegrationChecks/HostedLessonEvaluation.cs`, line 104:

```csharp
s.AddHttpClient("orbit-ai-hosted-" + Provider).AddHttpMessageHandler(() => new NetworkStep(network));
```

### Asynchronous requests

**Pattern:** `async`/`await` with a linked `CancellationToken`. The thread is free while the model writes. A cancelled job and an expired time limit end the same request, but give different errors:

`Orbit.Ai/src/Orbit.Ai/Providers/Hosted/HostedChatProvider.cs`, line 134:

```csharp
catch (OperationCanceledException ex)
{
    throw cancellationToken.IsCancellationRequested
        ? new AiProviderException(AiErrorKind.Cancelled, Name, "The request was cancelled.", ex)
        : new AiProviderException(AiErrorKind.Timeout, Name, "The provider did not answer within the configured timeout.", ex);
```

### Verification

**Pattern:** a pipeline in which fixed checks decide and the model review only advises. `JudgeAsync` collects the problems of each part. Refusals block, doubts do not:

`Orbit.Ai/src/Orbit.Ai/Rag/RagService.StructuredLesson.cs`, line 173:

```csharp
foreach (var x in verdict.Refused)
    if (At(x.Start) is { } line && !(ComparesWords(x.Reason) && Printed(items[line.ItemId], line, checkedText.Substring(x.Start, x.Length)))) Add(line, LessonRule.NotInSource, x.Reason, true);
```

`Orbit.Ai/src/Orbit.Ai/Rag/RagService.StructuredLesson.cs`, line 186:

```csharp
await ReviewStatementsAsync(review, checkedText, request, purpose, chunks, ct);
foreach (var x in StatementLines(checkedText, chunks))
    if (review.Judged.GetValueOrDefault(x.Line) is { } doubt) Add(At(x.Start), LessonRule.Doubted, "the review found a changed meaning: " + doubt, false);
```

A part is verified only when it has no open problem and every statement in it names a source:

`Orbit.Ai/src/Orbit.Ai/Rag/RagService.StructuredLesson.cs`, line 212:

```csharp
return new(!isOpen && statements.Count > 0 && statements.All(x => x.Source > 0), isOpen ? null : evidence);
```

If the review is not available, the lesson says so (`ReviewIncomplete`). It does not count as passed.

### Targeted correction

**Pattern:** bounded retry on the failed parts only. The reader ignores any id that was not asked for, and only returned parts are exchanged. All others stay the same objects:

`Orbit.Ai/src/Orbit.Ai/Lessons/GeneratedLessonReader.cs`, line 125:

```csharp
if (!asked.Contains(id) || corrected.ContainsKey(id) || !id.StartsWith(list.Prefix + "-", StringComparison.Ordinal) || One(list, json) is not { } item) continue;
```

`Orbit.Ai/src/Orbit.Ai/Rag/RagService.StructuredLesson.cs`, line 96:

```csharp
var better = await CorrectPartsAsync(messages[0], design, lesson, failed, problems, request, arabic, purpose, chunks.Count, ct);
corrections++;
if (better.Count == 0) break;
var next = Ready(lesson.Select(x => better.GetValueOrDefault(x.Id) ?? x));
var (nextRefusal, nextProblems) = await JudgeAsync(next, better.Keys);
if (nextRefusal is not null) break;
// A correction is used only when the part is not worse than before.
static int Weight(IEnumerable<ItemProblem> all, string id) => all.Where(x => x.ItemId == id).Sum(x => x.Blocks ? 100 : 1);
var worse = better.Keys.Where(id => Weight(nextProblems, id) > Weight(problems, id)).ToHashSet();
var earlier = lesson.Items().ToDictionary(x => x.Id);
lesson = next.Select(x => worse.Contains(x.Id) ? earlier[x.Id] : x);
problems = [.. nextProblems.Where(x => !worse.Contains(x.ItemId)), .. problems.Where(x => worse.Contains(x.ItemId))];
structure.RemoveAll(x => better.ContainsKey(x.ItemId) && !worse.Contains(x.ItemId));
corrected.UnionWith(better.Keys.Except(worse));
```

In this run the corrected worked example was rejected as worse and the original stayed. If the provider fails during a correction, the correction is lost and the lesson is not.

### How it is tested

Engine rules are unit tests. The service is tested with scripted answers and the isolated database. The hosted run is recorded and can be replayed without network.

## 10. Offline regressions after the evaluation

| Suite | Result |
|---|---|
| Engine tests | 688 passed |
| LessonTemplateChecks | 484 passed |
| AiIntegrationChecks `--teacher-workflow` | 149 passed (2 new) |
| AiIntegrationChecks `--teacher-studio` | 631 passed |
| PrepareContractChecks | 89 passed |
| LessonCitationChecks | 6 passed |
| Web, harness and 8 other check projects | Build without errors |

- **Correction:** earlier reports say 90 for PrepareContractChecks. The right number is 89. The summary line "ALL 89 CHECKS PASSED" had been counted as a check.
- LessonTemplateChecks was 496 in the last report because it also read 6 stored lessons of your trial. They were not exported again.
- The complete AiIntegrationChecks suite was started once by mistake with the build from before this evaluation: 1,046 passed, 2 failed. One failure is a list of controllers allowed to use the AI engine that does not name four newer ones (`ReportsController`, `StudentAiTutorController`, `TeacherLessonPlanController`, `TeacherLessonTestController`). All four require a role. The other needs the test to run from inside the repository folder. Neither comes from this work, and I left both as they are.

## 11. Files

| File | Change |
|---|---|
| `tests/AiIntegrationChecks/HostedLessonEvaluation.cs` | New: runner, request counter, rehearsal, replay |
| `tests/AiIntegrationChecks/Program.cs` | One line for the `--hosted-lesson` switch |
| `tests/AiIntegrationChecks/StructuredLessonChecks.cs` | Two fallback tests |
| `docs/` | This report and status lines |

## 12. Before or during Phase 3

In order of value, each generic and none started:

1. The two timeout changes of section 7.
2. A question for an objective about calculating or applying must ask for that, and coverage must check it.
3. The results table must have a column for the independent variable.
4. The two false refusals. They need test cases in both languages first, so that no real negation or double answer gets through.

## Appendix: the saved lesson

```text
## Objectives: الأهداف
- يحدد الطالب الاستطالة كزيادة في طول النابض عن طوله الأصلي.
- يستخدم الطالب قانون هوك F = k x لحساب القوة أو ثابت النابض أو الاستطالة.
- يحدد الطالب حد المرونة كأكبر قوة يعود النابض بعد زوالها إلى طوله الأصلي.

## Introduction: التمهيد والتعلم القبلي
- المرونة هي قدرة الجسم على العودة إلى شكله وطوله الأصليين بعد زوال القوة المؤثرة فيه. [S1]
- النابض جسم مرن يزداد طوله عند تعليق ثقل فيه ويعود إلى طوله الأصلي عند إزالة الثقل. [S1]

## Activities: الأنشطة
المرحلة 1: سؤال يثير البحث (6 دقائق)
- دور المعلم: يطلب من الطلاب ملاحظة ما يحدث للنابض عند تعليق ثقل فيه وإزالته.
- دور الطلبة: يصفون تغير طول النابض عند تعليق الثقل وعند إزالته.
المرحلة 2: توقع وتخطيط (9 دقائق)
- دور المعلم: يطلب من الطلاب توقع تغير استطالة النابض عند تغيير الأثقال ووضع خطة لقياسها.
- دور الطلبة: يتوقعون العلاقة بين الثقل والاستطالة ويخططون لقياس الطول الأصلي والطول بعد التعليق.
المرحلة 3: بحث وتسجيل (14 دقيقة)
- دور المعلم: يرشد الطلاب إلى قياس طول النابض الأصلي وطوله بعد كل ثقل وحساب الاستطالة وتسجيلها في جدول.
- دور الطلبة: يقيسون الطول الأصلي والطول بعد كل ثقل، ويحسبون الاستطالة، ويسجلون النتائج في الجدول.
المرحلة 4: استنتاج وتطبيق (11 دقيقة)
- دور المعلم: يطلب من الطلاب استنتاج العلاقة بين القوة والاستطالة وتطبيق قانون هوك على مثال.
- دور الطلبة: يستنتجون أن الاستطالة تزداد بزيادة القوة، ويطبقون العلاقة F = k x على مثال محسوب.
المرحلة 5: غلق وتحقق من الفهم (5 دقائق)
- دور المعلم: يسأل الطلاب عن حد المرونة وتطبيقات قانون هوك في الحياة اليومية.
- دور الطلبة: يذكرون حد المرونة وأمثلة من الحياة اليومية مثل الميزان النابضي والنوابض في السيارات.
- التحقق من الفهم: يسأل المعلم الطلاب عن معنى الاستطالة وشرط تطبيق قانون هوك.

## Investigation: النشاط العملي
- سؤال النشاط: كيف تتغير استطالة النابض عند تعليق أثقال مختلفة عليه؟
- التوقع: ماذا تتوقع أن يحدث لاستطالة النابض كلما ازدادت الأثقال المعلقة به؟
- المواد: نابض; حامل; مسطرة; أثقال مختلفة
- خطوة: نعلق النابض بحامل ونقيس طوله الأصلي بمسطرة.
- خطوة: نعلق بالنابض أثقالًا مختلفة واحدًا بعد الآخر، ونقيس طول النابض بعد تعليق كل ثقل، ثم نحسب الاستطالة.
- خطوة: نستخدم النابض نفسه في جميع المحاولات.
- المتغير المستقل: الثقل المعلق بالنابض
- المتغير التابع: استطالة النابض
- المتغيرات المضبوطة: النابض نفسه
- أعمدة جدول البيانات: الطول الأصلي للنابض (m); طول النابض بعد تعليق الثقل (m); الاستطالة (m)
- سؤال التحليل: هل تزداد استطالة النابض كلما ازدادت القوة المؤثرة فيه؟
- الاستنتاج: تزداد استطالة النابض كلما ازدادت القوة المؤثرة فيه. [S1]
- نتيجة التعلم من النشاط: يستطيع الطالب قياس استطالة النابض وتتبع تغيرها عند تغيير القوة المؤثرة فيه.
- مصدر النشاط: نشاط مقترح من ORBIT مبني على مفاهيم الدرس، وليس من الكتاب المدرسي

## Concepts: المفاهيم
- الفكرة: المرونة هي قدرة الجسم على العودة إلى شكله وطوله الأصليين بعد زوال القوة المؤثرة فيه، والنابض جسم مرن. [S1]
- الفكرة: الاستطالة هي الزيادة في طول النابض عن طوله الأصلي، وتحسب بطرح الطول الأصلي من طول النابض بعد تعليق الثقل، وتقاس بالمتر. [S1]
- الفكرة: ينص قانون هوك على أن استطالة النابض تتناسب طرديًا مع القوة المؤثرة فيه ما لم يتجاوز النابض حد المرونة. يعبر عن قانون هوك بالعلاقة F = k x، حيث F القوة وk ثابت النابض وx الاستطالة. [S1]
- الفكرة: ثابت النابض مقياس لصلابة النابض، وكلما كان ثابت النابض أكبر احتاج النابض إلى قوة أكبر ليستطيل المقدار نفسه. [S1]
- الفكرة: حد المرونة هو أكبر قوة يعود النابض بعد زوالها إلى طوله الأصلي، وإذا تجاوزت القوة حد المرونة بقي النابض مستطيلًا بعد زوال القوة ولا ينطبق عليه قانون هوك. [S1]
- تعريف: المرونة: قدرة الجسم على العودة إلى شكله وطوله الأصليين بعد زوال القوة المؤثرة فيه. [S1]
- تعريف: الاستطالة: الزيادة في طول النابض عن طوله الأصلي. [S1]
- تعريف: ثابت النابض: مقياس لصلابة النابض. [S1]
- القانون: ينص قانون هوك على أن استطالة النابض تتناسب طرديًا مع القوة المؤثرة فيه ما لم يتجاوز النابض حد المرونة. [S1]
- العلاقة الرياضية: F = k x [S1]
- الرموز والوحدات: F القوة (N); k ثابت النابض (N/m); x الاستطالة (m)
- العلاقة الرياضية: k = F / x [S1]
- الرموز والوحدات: k ثابت النابض (N/m); F القوة (N); x الاستطالة (m)
- خطأ شائع: يظن بعض الطلبة أن النابض يعود إلى طوله الأصلي مهما كبرت القوة.
- التصحيح: النابض لا يعود إلى طوله الأصلي إذا تجاوزت القوة حد المرونة. [S1]

## Examples: الأمثلة
- المعطيات: أثرت قوة مقدارها 6 N في نابض فاستطال 0.03 m. [S1]
- المطلوب: ما ثابت النابض؟
- خطوة: نستخدم العلاقة k = F / x لحساب ثابت النابض. [S1]
- خطوة: القوة 6 N والاستطالة 0.03 m.
- خطوة: ثابت النابض يساوي 6 N ÷ 0.03 m = 200 N/m.
- الجواب: ثابت النابض يساوي 200 N/m. [S1]
- من الحياة اليومية: يستخدم الميزان النابضي استطالة النابض لقياس القوة. [S1]
- من الحياة اليومية: تستخدم النوابض في السيارات لتقليل أثر الاهتزازات على الركاب. [S1]

## Resources: المصادر والوسائل المطلوبة
- نابض
- حامل
- مسطرة
- أثقال مختلفة

## Differentiation: مراعاة مستويات الطلبة
- دعم: يساعد المعلم الطالب في طرح الطول الأصلي من الطول بعد التعليق لحساب الاستطالة.
- توسع: يطلب من الطالب المتقدم حساب ثابت النابض لعدة محاولات ومقارنتها.

## Assessment: التقويم
1. ما العلاقة التي يعبر بها عن قانون هوك؟ [الهدف 2]
2. ما حد المرونة؟ [الهدف 3]
   أ) أكبر قوة يعود النابض بعد زوالها إلى طوله الأصلي   ب) أقل قوة تمتد النابض   ج) قوة لا تعود النابض أبدًا
3. ما هي الاستطالة؟ [الهدف 1]

## Summary: الخلاصة
- المرونة قدرة الجسم على العودة إلى شكله وطوله الأصليين بعد زوال القوة. [S1]
- الاستطالة الزيادة في طول النابض عن طوله الأصلي وتقاس بالمتر. [S1]
- ينص قانون هوك على أن استطالة النابض تتناسب طرديًا مع القوة المؤثرة فيه ما لم يتجاوز النابض حد المرونة. [S1]
- حد المرونة هو أكبر قوة يعود النابض بعد زوالها إلى طوله الأصلي. [S1]
```
