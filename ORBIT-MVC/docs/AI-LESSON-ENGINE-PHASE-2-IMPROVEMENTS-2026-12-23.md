# AI lesson engine: improvements after Phase 2

**Date**: 2026-12-23. **Status**: approved by the owner on 2026-12-23 at engineering level, with conditions. Not committed. No hosted request, browser test or main database change was made. Phase 3 has not started.

## 1. Summary

| Part | Before | Now |
|---|---|---|
| Time limits | 180 s in the code | 240 s for typed lessons, corrections and the text fallback, from the settings |
| Questions | Any confirmed question covered its objective | A question covers an objective only when its own content shows the required skill |
| Activities | One matching column per role was enough | Every changed and measured variable has an id and its own column; units and steps are compared |
| False refusals | Correct lines and keys were refused for seven general reasons | All seven fixed. One wrong acceptance was found on the way and closed |
| Integration failures | Two known failures | Both explained in section 7. Neither is a fault of the lesson engine, and nothing was changed to hide them |

**The recorded hosted lesson, replayed with the new code** (same model answers, no network):

| | Hosted run | Replay now |
|---|---|---|
| Verified parts | 21 | 24 |
| Parts that need review | 4 | 1 |
| Parts without a doubt but not proven | 0 | 1: the worked example, where one step names no source |
| Parts left out | 1 | 0 |
| Results table | No column for the load | Column added, empty |
| Calculation objective | Counted as covered by "Which relation expresses Hooke's law?" | Not covered by it. Closed by a calculation question |

The calculation question in the replay was **written by hand** and is not among the 24, because the model was never asked for one. The replay shows how ORBIT handles the answers. It does not show that the model will write such a question.

**Where the content comes from**. These are never counted together:

| Content | Origin |
|---|---|
| Lesson, corrections, doubts and three questions in the replay | Written by Nemotron in the hosted run of 2026-12-23, replayed unchanged |
| The calculation question (8 N, 0.02 m) and the replies to it | **Written by hand** |
| Examples from biology, chemistry, history and other subjects in the tests | **Written by hand** |
| Columns and units that ORBIT adds to a table | Calculated by ORBIT, no model |

The replay marks this in its files: `origin` in the replies it adapts or adds, `Origin` in `questions.json`, and `HandWrittenItems` and `HandWrittenQuestions` in `summary.json`. Of the 25 verified items it reports, 1 is written by hand.

## 2. How the parts work together

```text
model reply (typed parts)
  -> GeneratedLessonReader           shape, ids, sources
  -> LessonTeachingRules.Complete    ActivityMeasurements adds empty columns and units
  -> LessonTeachingRules.Check       missing columns, wrong units, unmeasured variables
  -> SourceSupport / ContentFinding  every statement against the source
  -> second review by the model      a doubt is dropped only when the source prints the line
  -> at most 2 correction rounds     only the refused parts, at most 8 in each
  -> GeneratedLessonMapper           canonical lesson, doubts keep the id of their part
  -> WriteQuestionsAsync             QuestionSkill.Of, then the proof of the key
  -> PreparationFromLesson           an objective is covered only by a question that measures it
```

## 3. Time limits

**Concept**: the options pattern. A typed settings class is bound once, checked at start-up and injected. **Classes**: `LessonGenerationOptions`, `AiOptionsValidator`, `RagService`, `HostedChatProvider`.

`Orbit.Ai/src/Orbit.Ai/Abstractions/AiOptions.cs`, line 17:

```csharp
public sealed class LessonGenerationOptions
{
    /// <summary>A lesson as typed parts, and a correction of such parts.</summary>
    public TimeSpan GenerationTimeout { get; set; } = TimeSpan.FromSeconds(240);
    /// <summary>A lesson, or some of its sections, written as text: the fallback when the typed answer cannot be used.</summary>
    public TimeSpan TextTimeout { get; set; } = TimeSpan.FromSeconds(240);
}
```

```json
"Orbit": { "Ai": { "Lessons": { "GenerationTimeout": "00:04:00", "TextTimeout": "00:04:00" } } }
```

**Data flow**: settings, then `AiOptions.Lessons`, then `ChatRequest.Timeout`, then one deadline for the whole call in the provider. The deadline is linked to the caller's cancellation token, so a cancelled job stops at once:

`Orbit.Ai/src/Orbit.Ai/Providers/Hosted/HostedChatProvider.cs`, line 55:

```csharp
var timeout = request.Timeout ?? Options.Timeout;
var watch = Stopwatch.StartNew();
using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
deadline.CancelAfter(timeout);
```

**Choices**

- The limit covers one call with its waits and retries. The number of retries did not change.
- Values under 30 seconds or over 10 minutes stop the application at start-up with a clear message.
- The whole job keeps its own limit of 15 minutes (`AiJobContracts.MaxDuration`).
- The local model keeps `Ollama:ChatTimeout`, and short requests keep the provider's short limit.

**Tests**: `The_time_limits_of_a_lesson_come_from_the_settings_and_are_240_seconds_by_default`, `The_local_model_keeps_its_own_time_limit`, and a start-up check in `AiCoreStep5Checks`. The existing provider tests for cancellation and retries still pass.

## 4. Objectives and questions

**Concept**: a value object with a small rule (`MetBy`), and pure functions that read content. **Classes**: `LearningSkill`, `SkillRequirement`, `QuestionSkill` in `Orbit.Ai/Lessons/LearningSkill.cs`; `TeacherQuestion.Measures`; `PreparationFromLesson`.

The levels follow Bloom's taxonomy, with two additions. `Calculate` is separate from `Apply`, because asking about a relation is not calculating with it. `Perform` is work with the hands.

`Orbit.Ai/src/Orbit.Ai/Lessons/LearningSkill.cs`, line 22:

```csharp
public bool MetBy(LearningSkill shown) => Skill switch
{
    LearningSkill.Unknown or LearningSkill.Remember => true,
    LearningSkill.Understand => shown >= LearningSkill.Understand,
    LearningSkill.Apply => shown is LearningSkill.Apply or LearningSkill.Calculate or LearningSkill.Analyze or LearningSkill.Evaluate,
    LearningSkill.Calculate => shown == LearningSkill.Calculate,
    LearningSkill.Analyze => shown is LearningSkill.Analyze or LearningSkill.Evaluate,
    LearningSkill.Evaluate => shown == LearningSkill.Evaluate,
    _ => false
};
```

**The requirement** comes from the verb of the objective, in Arabic or English. A joined verb («ويحسب») or a purpose («لحساب») counts too, and the most demanding one decides. "Explain that ..." and "explain what is meant by ..." are recall.

**What a question shows** comes from its own values, wording, answer and source. ORBIT asks the model for no label and reads none:

`Orbit.Ai/src/Orbit.Ai/Lessons/LearningSkill.cs`, line 137:

```csharp
public static LearningSkill Of(string prompt, string answer, IReadOnlyList<string> passages)
{
    var plain = ArabicText.Normalize(prompt);
    var given = SchoolQuantities.Read(prompt).Where(x => !IsLabel(prompt, x)).ToList();
    var sentences = passages.SelectMany(x => SentenceEnd().Split(x)).ToList();
    if (given.Count > 0 && IsNumber(answer) is { } result && !given.Any(x => SchoolQuantities.Same(x, result)))
    {
        // The source already prints this result for these values: the student only has to find it.
        var printed = sentences.Select((_, i) => string.Join(' ', sentences.Skip(Math.Max(0, i - 3)).Take(4))).Any(near => Holds(near, result) && given.All(x => Holds(near, x)));
        if (printed) return LearningSkill.Remember;
        return given.Count >= 2 || given[0].Unit.Length > 0 || given[0].Number.Contains('.') ? LearningSkill.Calculate : LearningSkill.Apply;
    }
    if (AsksName().IsMatch(plain)) return LearningSkill.Remember;
    if (AsksJudgement().IsMatch(plain)) return LearningSkill.Evaluate;
    if (AsksRelation().IsMatch(plain)) return LearningSkill.Analyze;
    if (AsksMeaning().IsMatch(plain)) return LearningSkill.Remember;
    if (IsNewCase(prompt, given, passages)) return LearningSkill.Apply;
    // "How many", "when did": a number or a date to know, not a reason.
    return AsksReason().IsMatch(plain) && !AsksAmount().IsMatch(plain) && IsNumber(answer) is null ? LearningSkill.Understand : LearningSkill.Remember;
}
```

A calculation whose values and result the source already prints is recall, because the student only has to find it.

**Coverage** uses both:

`Orbit.Web/Ai/TeacherStudio/TeacherAssessment.cs`, line 23:

```csharp
public bool Measures(string objective) =>
    Check == QuestionCheck.Teacher || !Enum.TryParse<Orbit.Ai.Lessons.LearningSkill>(Shows, out var shown) || Orbit.Ai.Lessons.SkillRequirement.Of(objective).MetBy(shown);
```

`Orbit.Web/Ai/TeacherStudio/Planning/PreparationFromLesson.cs`, line 80:

```csharp
public static IReadOnlyList<int> WithoutQuestion(IReadOnlyList<string> objectives, TeacherAssessment assessment) =>
    Enumerable.Range(1, objectives.Count).Where(x => !IsMeasured(objectives, x, assessment.Usable)).ToList();

public static bool IsMeasured(IReadOnlyList<string> objectives, int number, IEnumerable<TeacherQuestion> usable) => usable.Any(q => q.Objective == number && q.Measures(objectives[number - 1]));

/// <summary>
/// The open objectives a new question can still help: one that a question can measure, or one without any question. "Design an experiment" keeps its first
/// supporting question and then waits for the teacher, because asking the model again could never close it.
/// </summary>
public static IReadOnlyList<int> ToAskFor(IReadOnlyList<string> objectives, IReadOnlyList<TeacherQuestion> usable) =>
    Enumerable.Range(1, objectives.Count).Where(x => !IsMeasured(objectives, x, usable) && (Orbit.Ai.Lessons.SkillRequirement.Of(objectives[x - 1]).Assessable || usable.All(q => q.Objective != x))).ToList();
```

**Examples**

| Objective | Question | Shows | Covers it |
|---|---|---|---|
| Calculate the density | Which relation is used to calculate density? | Remember | No |
| Calculate the area of a rectangle | 4 m long and 3 m wide, what is its area? | Calculate | Yes |
| Compare plant and animal cells | What is the difference between them? | Analyze | Yes |
| Explain how plants make food | What is the unit of force? | Remember | No |
| Design a poster | any written question | | No, it waits for the teacher |

**Choices and edge cases**

- A confirmed question that is too simple is kept as support, at most one for each objective. The objective stays open and ORBIT asks for a better question, within the same three rounds and twelve requests as before.
- Create and Perform cannot be shown by a question with a fixed answer, so ORBIT does not ask again and again. The teacher decides.
- A question the teacher wrote or accepted counts. That is the teacher's judgement and is still not called verified.
- Questions saved before today have no recorded skill (`Shows` is absent) and count as they did.
- An objective whose verb is unknown accepts any question, as before.
- Objective ids and their links did not change. The proof of the answer key did not change and still runs for every question.

**Data for the page**: `ObjectiveAlignment` has two new fields, `skill` and `assessed`. No page was changed.

## 5. Practical activities

**Concept**: one analyzer that both paths share, used in two steps: complete what is certain, report the rest. **Classes**: `ActivityMeasurements`, `ActivityQuantity`, `MeasurementColumn`, `LessonTeachingRules`, `LessonTeachingText.Align`, `PracticalActivity.Measurements`.

`Orbit.Web/Ai/TeacherStudio/Planning/ActivityMeasurements.cs`, line 12:

```csharp
public sealed record ActivityQuantity(string Id, string Name, string? Unit)
{
    public const string Independent = "IV", Dependent = "DV", Controlled = "CV";
    public bool IsRecorded => !Id.StartsWith(Controlled, StringComparison.Ordinal);
}
```

**Data flow**: ORBIT gives the ids from role and place (`IV1`, `DV1`, `CV1`). It then finds the column of each variable by the words that only this variable has. «النابض» stands in both «الثقل المعلق بالنابض» and «استطالة النابض», so it decides nothing. Words after "after", "before" or "at" say when something was measured, not what.

`Orbit.Web/Ai/TeacherStudio/Planning/ActivityMeasurements.cs`, line 72:

```csharp
public IReadOnlyList<MeasurementColumn> Completed(int most)
{
    var missing = WithoutColumn.Where(x => LessonTeachingText.IsColumn(x.Name)).ToList();
    IEnumerable<MeasurementColumn> New(string role) => missing.Where(x => x.Id.StartsWith(role, StringComparison.Ordinal)).Select(x => new MeasurementColumn(x.Name, x.Unit, x.Id));
    var columns = Columns.Select(x => x.Unit is null && Quantities.FirstOrDefault(y => y.Id == x.QuantityId)?.Unit is { } unit ? x with { Unit = unit } : x).ToList();
    return columns.Count + missing.Count > most ? columns : [.. New(ActivityQuantity.Independent), .. columns, .. New(ActivityQuantity.Dependent)];
}
```

What cannot be completed safely goes to the bounded correction, and then to the teacher:

`Orbit.Web/Ai/TeacherStudio/Planning/LessonTeachingRules.cs`, line 94:

```csharp
var table = Table(x);
foreach (var missing in table.WithoutColumn)
    yield return new(x.Id, LessonRule.NoResultsTable, $"variable {missing.Id} '{missing.Name}' has no column in 'resultsColumns'; add an empty one for it, or name only variables that are recorded (at most 6 columns)", Blocks: false, Text: missing.Name);
foreach (var measured in table.MeasuredWithoutColumn(x.Steps))
    yield return new(x.Id, LessonRule.NoResultsTable, $"a step measures '{measured}' and no column of 'resultsColumns' is for it", Blocks: false, Text: measured);
foreach (var (column, quantity) in table.WrongUnits)
    yield return new(x.Id, LessonRule.ActivityMismatch, $"the column '{column.Name}' is in {column.Unit}, but variable {quantity.Id} '{quantity.Name}' is in {quantity.Unit}", Blocks: false, Text: column.Name);
```

**Choices and edge cases**

- Only names and units are written, never a value. A column that already holds a reading is still removed.
- Units are compared by dimension, so mm fits cm and kg does not. An unknown unit is never called wrong.
- With more than six columns nothing is added and the gap is reported.
- An activity without variables or measurements (reading a letter, marking verbs) gets no table and no complaint.
- The links are found again each time and are not stored, so a teacher's edit cannot leave an old link behind.

**Tests**: biology, chemistry, physics, earth science, history and Arabic language activities, and both recorded activities. Each of the two recorded tables lacked the column for what the students change.

## 6. Correct content that was refused

Causes found in the recorded answers. Each fix is a general rule with counter-examples that must still be refused.

| # | Cause | Fix |
|---|---|---|
| 1 | The source was compared in windows of 30 words. A "not" of the next sentence seemed to belong to a correct line | A line that one whole source sentence says is compared with that sentence |
| 2 | The review doubted lines the source prints, such as a calculated result or an Arabic sentence without a verb | `ContentFinding.SaidBySource` reads these forms, and the review prompt explains them |
| 3 | "What is X?" had "two answers" when a wrong choice reused words of the definition | A sentence that says "X is" and then the key, word for word, decides, unless the source also gives X another meaning |
| 4 | An aim such as "Name the unit of force." was judged as a statement | An aim that states nothing is not a claim |
| 5 | Refused parts after the first eight were never sent for correction | They get their turn in the second round. Still two rounds |
| 6 | A doubt was found by its text, so it also marked a verified part with the same words | A doubt keeps the id of its part |
| 7 | The letter `x` was read as a multiplication sign, so no calculation with a symbol x could be proven | It is "times" only between two terms |

Cause 7 came to light in the replay, when a correct calculation was refused. It matters more now, because only a proven calculation covers a calculation objective:

`Orbit.Ai/src/Orbit.Ai/Rag/DerivedCalculation.cs`, line 17:

```csharp
// "2 x 3" is a product. In "k = F / x" and "F = k x" the letter is a quantity: it stands beside a sign or at the end.
[GeneratedRegex(@"(?<=[\p{L}\p{N})²³])\s[xX]\s(?=[\p{L}\p{N}(])")] private static partial Regex TimesLetter();
```

**A wrong acceptance was also found.** The windows accepted "The plant cell has no wall that supports it" when a sentence nearby had a "not" of its own. In lessons this is now refused:

`Orbit.Ai/src/Orbit.Ai/Rag/SourceSupport.cs`, line 102:

```csharp
private static string? AddedWord(string statement, IReadOnlyList<string> passages)
{
    var words = statement.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    foreach (var (name, meaning) in MeaningClasses)
        if (words.Where(x => !Words(x).Any(meaning.Contains)).ToList() is var rest && rest.Count < words.Length && ContentFinding.SaidBySource(string.Join(' ', rest), passages)) return name;
    return null;
}
```

Student answers use the same class with the old comparison, because the tutor was outside this task. **The same gap therefore still exists there** and blocks a release: see RB-1 in [AI-RELEASE-BLOCKERS.md](AI-RELEASE-BLOCKERS.md).

**Verified content** is protected by the id of a doubt:

`Orbit.Web/Ai/TeacherStudio/Model/LessonRevision.cs`, line 183:

```csharp
private static bool IsAbout(LessonFinding finding, string? id, string text) => (finding.ItemId is null || finding.ItemId == id) && LessonVerification.Holds(text, finding.Text);
```

When a doubted line is edited or moved, its text decides again, so a doubt cannot be lost by moving the line. No threshold was lowered and there is no rule for a single lesson.

**Still refused on purpose**: a line that joins two source sentences, and a shortened condition ("the relation holds as long as the limit is not passed"). They go to correction and then to the teacher. The one part left in the replay is of this kind.

## 7. The two integration failures

| Full suite, same build | Passed | Failed |
|---|---|---|
| Test program outside the repository, as in my earlier runs | 1053 | 2 |
| Test program inside the repository | 1095 | 1 |

**Failure 1: "no other controller depends on the AI engine or its services"** (`AdminSecurityChecks.cs`)

- **Cause**: the check keeps a list of controllers that may use AI services. Four newer controllers are not on it: `ReportsController`, `StudentAiTutorController`, `TeacherLessonPlanController` and `TeacherLessonTestController`.
- **Is it a leak?** I read the four controllers and found none. Each is limited to one role. The tutor and lesson controllers also pass the AI access gate, and the lesson test page works only in the development and test environments. `ReportsController` leaves the check that a person manages the school to `ReportService` and `ReportAnalysisService`; I did not review those two services again.
- **Review and proposal**: [AI-CONTROLLER-SECURITY-REVIEW-2026-12-23.md](AI-CONTROLLER-SECURITY-REVIEW-2026-12-23.md). The list waits for the owner's decision.

**Failure 2: a source folder is not found** (`SchoolSecurityChecks.cs`)

- **Cause**: `FindFolder` searches upwards from the folder of the test program. My runs build outside the repository, because the normal output folder belongs to the running application. No folder above it holds the source code.
- **Effect**: the exception ends the whole suite. **The 42 checks after it never ran in my earlier full runs**, and I reported "2 failures" without saying so. They cover the school and chat controllers, the menus and the translations.
- **Proof**: the same build, copied into the ignored `bin` folder of the repository, runs them all, and all 42 pass.
- **Proposal**: also search from the current folder, as `GeneratedLessonChecks` does. Until then, run the full suite from inside the repository.

I changed neither test.

## 8. Tests

All offline: invented examples, scripted models, an isolated test database and recorded answers.

| Suite | Result |
|---|---|
| Engine tests | 776 passed (688 before). Since the review, 1 more is skipped on purpose: RB-1 |
| Lesson template, model and quality checks | 537 passed (484 before) |
| Teacher studio, isolated database | 632 passed (631 before) |
| Teacher workflow, isolated database | 153 passed (149 before) |
| Preparation contract, lesson citations | 89 and 6 passed |
| Builds: web, harness and 8 other check projects | 0 errors |

New files: `LearningSkillTests`, `LessonFalseRejectionTests`, `LessonQualityChecks`, and the fixture `hosted-lesson-20261223.json`.

To repeat the replay from the repository, into an empty folder:

```powershell
dotnet <output>\AiIntegrationChecks.dll --hosted-lesson <empty folder> --replay <recording> --adapted
```

The prompts changed, so exact matching no longer finds the recorded answers. `--adapted` finds them by what they are about: a part by its id, a doubt by the text of its line. It gives back all recorded doubts.

## 9. Limits

- **The effect on the model is not known.** The new prompt sentences can only be judged with a new hosted lesson.
- Skills are read with word lists and patterns. An unusual verb gives "Unknown". An unusual question is taken for the simpler skill, which can cost another question round.
- A calculation is only proven when the source prints its relation in symbols. A relation in words is not enough, as before.
- Columns are linked by words. A column named by a synonym without a unit may get a second, empty column beside it.
- `Start-TeacherDemo.ps1` runs an older build and does not have these changes.
