# AI lesson engine: security changes and Phase 3 (documents from one lesson)

**Date**: 2026-12-23. **Status**: finished at engineering level, waiting for the owner's review. Not committed. No hosted AI request, browser test or main database change was made. The visual design and the Ministry Word template were not touched.

## 1. Summary

| Part | Before | Now |
|---|---|---|
| AI services per controller | A name check that three controllers and one namespace slipped past | An exact list for each of 21 controllers. One service more or less fails the check |
| Rate limits | None for report data, analysis and lesson files | Three limits, by cost |
| Small groups | A rate could come from one student | No learning result for fewer than five students, also not by subtraction |
| Slides, Word preparation, worksheet | Each read the lesson's text by itself | All read one view of `EducationalLesson` |
| Results table | Columns after the fifth were cut off | All columns, over two slides when needed, always empty |
| Expected result of an activity | Could stand on the first slides and in the shared text | Teacher's notes first, students after the results |

**Last run on the final code**

| Checks | Passed | Failed | Skipped |
|---|---|---|---|
| Integration suite, five parts, isolated test databases | 1152 | 0 | 0 |
| AI engine tests | 776 | 0 | **1: RB-1** |
| Lesson, slides and template checks | 603 | 0 | 0 |
| Preparation contract and Ministry template | 89 | 0 | 0 |
| Citation checks | 6 | 0 | 0 |

`StudentLearningChecks` passed in that run; later repetition showed that it often fails for a reason of its own (see [AI-CANCELLATION-RELIABILITY-2026-12-23.md](AI-CANCELLATION-RELIABILITY-2026-12-23.md), section 10). `LocalizedTemplateChecks` was built only.

**Not every run was green.** Under heavy load, three earlier runs had failures in the job and student learning tests. Section 13 explains the cause, a fault that is older than this work and was fixed afterwards as a task of its own.

**RB-1 is still open and still blocks release.** The student tutor can pass on a sentence with an added "not". It was not changed here, see [AI-RELEASE-BLOCKERS.md](AI-RELEASE-BLOCKERS.md).

# Part A. Security

## 2. Exact AI services per controller

**Concept**: an allowlist (deny by default) checked with **reflection**: the test reads the real constructors and actions, so it cannot fall behind the code. **Classes**: `AdminSecurityChecks`, `ControllerBoundaryChecks`.

`tests/AiIntegrationChecks/AdminSecurityChecks.cs`, line 151:

```csharp
internal static IReadOnlyList<Type> AiServicesOf(Type controller)
{
    static IEnumerable<Type> Parts(Type type) => type.IsGenericType ? type.GetGenericArguments().SelectMany(Parts).Append(type) : [type];
    return controller.GetConstructors().SelectMany(c => c.GetParameters())
        .Concat(controller.GetMethods(BindingFlags.Public | BindingFlags.Instance).SelectMany(m => m.GetParameters()).Where(p => p.GetCustomAttributes<FromServicesAttribute>().Any()))
        .SelectMany(p => Parts(p.ParameterType)).Where(IsAi).Distinct().ToList();
}
```

`tests/AiIntegrationChecks/AdminSecurityChecks.cs`, line 159:

```csharp
private static void CheckAiDependencies(List<Type> controllers)
{
    var wrong = new List<string>();
    foreach (var controller in controllers)
    {
        var (given, allowed) = (AiServicesOf(controller), AllowedAiServices.GetValueOrDefault(controller, []));
        wrong.AddRange(given.Except(allowed).Select(x => $"{controller.Name} receives {x.Name} without a review"));
        wrong.AddRange(allowed.Except(given).Select(x => $"{controller.Name} no longer needs {x.Name}"));
```

- **Why**: a rule per name says "this controller may use AI". A rule per service says what it may use. Both directions are checked, so an unused permission fails too.
- **Found on the way**: `LessonPlansController` and `PublicController` receive a service through `[FromServices]` in an action. The old check did not look there. Both are harmless (a Word template and a switch) and are now listed.
- **One dependency removed instead of allowed**: reports needed an AI class only to turn Word into PDF. They now need an interface outside the AI namespace. This is **dependency inversion**:

`Orbit.Web/Documents/IPdfConverter.cs`, line 7:

```csharp
public interface IPdfConverter
{
    /// <summary>Null when no converter is set up on the server or the conversion failed.</summary>
    Task<byte[]?> ConvertToPdfAsync(byte[] docx, CancellationToken cancellationToken = default);
}
```

`Orbit.Web/Ai/AiServiceRegistration.cs`, line 299:

```csharp
services.AddSingleton<Orbit.Web.Documents.IPdfConverter>(s => s.GetRequiredService<LessonPreparationPagination>());
```

- **Development pages**: exactly three are known (`ReportsTestController`, `StudentAiTutorTestController`, `TeacherLessonTestController`). A new one fails the check. They answer 404 in Production and Staging.

## 3. Rate limits by cost

**Concept**: ASP.NET Core rate limiting with a fixed window, **partitioned** by the signed-in person. **Class**: `WorkRateLimits`.

`Orbit.Web/Infrastructure/WorkRateLimits.cs`, line 14:

```csharp
public const string ReportRead = "report-read", ReportAnalysis = "report-analysis", LessonFiles = "lesson-files";
public static readonly IReadOnlyDictionary<string, int> PerMinute = new Dictionary<string, int> { [ReportRead] = 120, [ReportAnalysis] = 20, [LessonFiles] = 30 };

public static void AddWorkLimits(this RateLimiterOptions options)
{
    foreach (var (policy, limit) in PerMinute)
        options.AddPolicy(policy, context => RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1) }));
```

| Limit | Per person and minute | Used by |
|---|---|---|
| `report-read` | 120 | Report list, report data, report test page |
| `report-analysis` | 20 | Analysis and questions |
| `lesson-files` | 30 | Word, PowerPoint and PDF of a lesson |
| `report-export` (existing) | 20 | Excel and PDF of a report |
| `ai-chat` (existing) | 20 | Tutor and assistant |

A manager who changes a filter every second for a minute stays under the limit. Above it the answer is 429. The tests run the real middleware: each limit stops the next request, one limit does not use up another, and one person does not stop another.

## 4. Small groups

**Concept**: small-cell suppression with **complementary suppression**: a value is also hidden when it could be found by subtraction. **Class**: `SmallGroupPrivacy`, one static rule without a database, so every case is easy to test.

`Orbit.Web/Reports/SmallGroupPrivacy.cs`, line 17:

```csharp
public static bool MayShow(IReadOnlyCollection<GroupMember> all, Guid? grade, Guid? section)
{
    if (!LargeEnough(all)) return false;
    if (grade is null && section is null) return true;
    // One small grade hides all grades: the school's total minus the others would be that grade.
    if (!all.GroupBy(x => x.GradeId).All(LargeEnough)) return false;
    var gradeOfSection = section is null ? grade : all.FirstOrDefault(x => x.SectionId == section)?.GradeId;
    if (section is null) return all.Any(x => x.GradeId == grade);
    return gradeOfSection is not null && (grade is null || grade == gradeOfSection) &&
           all.Where(x => x.GradeId == gradeOfSection).GroupBy(x => x.SectionId).All(LargeEnough);
}
```

`Orbit.Web/Reports/SmallGroupPrivacy.cs`, line 30:

```csharp
private static bool LargeEnough(IEnumerable<GroupMember> group)
{
    var students = group.GroupBy(x => x.StudentId).Select(x => x.Any(y => y.Answered)).ToList();
    var answered = students.Count(x => x);
    return students.Count >= MinimumStudents && (answered == 0 || answered >= MinimumStudents);
}
```

**Data flow**: `LearningTopicsReport` asks the rule before it fills a row. The page, Excel, PDF, the analysis and the questions all start from that finished report, so there is one place to protect.

| Way to find a hidden value | Closed by |
|---|---|
| Whole school minus the other grades, or grade minus the other sections | All parts of a lesson are hidden when one part is small |
| Five students opened the lesson, one answered | The five must have answered |
| Two date ranges that differ by one student | The date filter is gone from this report |
| Totals and chart | They hold the shown lessons only |
| Sorting or searching | Hidden lessons stand at the end, by name |

**What is still possible, stated openly**

- A manager who saves the report today and tomorrow can compare them. If only one student worked in between, the change is that student's.
- If all students of a group have 0% or 100%, everybody's result is known. Hiding does not help there.
- The participation report still names students with the **number** of their AI lessons, without results.

# Part B. Phase 3: one lesson, three documents

## 5. Design

```text
saved lesson --> LessonRevision.Of --> EducationalLesson      typed items with ids and checks
   (an older lesson is read from its text here)
                                          |
                                    LessonDocument            selects and cleans, writes no science
                                    /     |      \
             StudentDeckBuilder   PreparationFromLesson   LessonWorksheet
               PowerPoint           Ministry form (Word)    assignment text
```

| Pattern | Where | Why |
|---|---|---|
| Single source of truth | `EducationalLesson` | Three readers of text can disagree. Three readers of one object cannot |
| Projection (read model) | `LessonDocument` | The rules for "who may see what" are written once |
| Adapter | `LessonRevision.Of`, `LessonTextAdapter` | Older lessons take the same way, without a migration |
| Factory method, private constructor | `LessonDocument.Of` | A document cannot be made without saying who reads it |
| Immutable records | `TeachingContent`, `LeftOutItem`, `DocumentObjective` | No exporter can change the lesson |

**Dependency injection** stays at the edges. `TeacherStudioService`, `TeacherLessonSharing` and `LessonOutputService` receive the database and the access rules through their constructors. `LessonDocument` and the builders are pure functions of the lesson: they need no service, so adding an interface would only hide that. This also makes the tests run without a database.

## 6. The shared view

`Orbit.Web/Ai/TeacherStudio/Model/LessonDocument.cs`, line 55:

```csharp
private LessonDocument(EducationalLesson lesson, LessonVerification? verification, LessonAudience audience, IReadOnlyCollection<string>? sections)
{
    (Lesson, Audience) = (lesson, audience);
    var items = lesson.Items().ToDictionary(x => x.Id);
    foreach (var part in lesson.Outline.Where(x => sections is null || sections.Contains(x.Key)))
        _sections[part.Key] = part.Items.Where(x => x.Length > 0).Select(x => items[x]).Where(MayShow).ToList();
    Objectives = lesson.Objectives.Select((x, i) => new DocumentObjective(x.Id, i + 1, Clean(x.Text))).Where(x => Items("Objectives").Any(y => y.Id == x.Id)).ToList();
    Pictures = Shown<Diagram>().Select(x => Clean(x.Description)).ToList();
    Teaching = Teach();
    var all = new TeacherAssessment
    {
        Questions = lesson.Assessment.Select(x => x.Question).OfType<TeacherQuestion>().ToList(), Activities = lesson.Worksheet.Select(x => x.Activity).OfType<TeacherActivity>().ToList(),
        Plan = lesson.Plan, Verification = verification
    };
    Assessment = audience == LessonAudience.Students ? all.ForStudents() : all.Confirmed();
}
```

`Orbit.Web/Ai/TeacherStudio/Model/LessonDocument.cs`, line 72:

```csharp
private bool MayShow(LessonItem item)
{
    if (item is TeachingNote { Kind: TeachingNote.OrbitNote }) return false;
    if (Audience == LessonAudience.Teacher || item.Check.Status != ItemStatus.NeedsReview) return true;
    _leftOut.Add(new(item.Id, LeftOutItem.NeedsReview));
    return false;
}
```

- **Teacher**: sees everything; doubted parts are named in the notes, as in Phase 0.
- **Students**: a part with an open doubt never appears. Sharing is refused before that. This is a second lock.
- **Nothing disappears silently**: an example that cannot be used, a repeated line or a doubted part is recorded in `LeftOut` with its reason. The teacher's first slide note gives the number of incomplete parts.

## 7. No answer before the work

`Orbit.Web/Ai/TeacherStudio/Model/LessonDocument.cs`, line 156:

```csharp
private ClassInvestigation Investigation(PracticalActivity work)
{
    List<string> All(IEnumerable<string>? texts) => (texts ?? []).Select(Clean).Where(x => x.Length > 0).ToList();
    // Every variable that is written down gets its column, and every column its unit. Never a value.
    IEnumerable<ResultsColumn> columns = work.Measurements is { } measured && measured.Quantities.Any(x => x.IsRecorded)
        ? measured.Completed(MostColumns).Select(x => new ResultsColumn(x.Name, x.Unit)) : work.Results?.Columns ?? [];
    var (prediction, conclusion) = (Clean(work.Prediction), Clean(work.Conclusion));
    if (prediction.Length > 0 && !IsTask(prediction)) { _teacherOnly.Add(prediction); prediction = ""; }
    // A line without a known label has no place on a slide. The teacher is told; the lesson keeps it.
    if (work.Saved is { } saved && LessonTeachingText.Read(saved).Any(x => x.Key is null && x.Text.Trim().Length > 0)) _leftOut.Add(new(work.Id, LeftOutItem.Incomplete));
    var analysis = new List<string>();
    foreach (var line in All(work.Analysis))
        if (!IsTask(line) && conclusion.Length > 0 && LessonTeachingText.Repeats(line, [conclusion])) _teacherOnly.Add(line); else analysis.Add(line);
    return new(Clean(work.Question), prediction, All(work.Materials), All(work.Steps), All(work.Variables?.Independent), All(work.Variables?.Dependent), All(work.Variables?.Controlled),
        All(columns.Select(x => x.Unit is { Length: > 0 } unit ? $"{x.Name} ({unit})" : x.Name)).Where(LessonTeachingText.IsColumn).ToList(), analysis, conclusion, Clean(work.Outcome),
        LessonTeachingText.IsSuggested(work.Origin, work.Steps));
}
```

| Content | Teacher's notes | Students |
|---|---|---|
| "The stretch grows with the load" written as the *prediction* | Yes, marked "do not show it before the results" | An empty prompt |
| An analysis line that already states the conclusion | Yes | Left out. Tasks and questions stay |
| Conclusion | Yes | On the summary slide, after the table |
| Answers of the questions | Yes | Never |
| Conclusion in a **shared text** | | At the end of the summary. Not at all when only the activity is shared |

The worksheet has none of them. `LessonWorksheet.Of` accepts only the students' view and throws an exception for any other.

## 8. Complete results tables

`Orbit.Web/Ai/TeacherStudio/PresentationEngine/Adapters/StudentDeckBuilder.cs`, line 268:

```csharp
// A slide holds five of them; more are shared evenly over the next slides, each with the number of the trial.
var parts = work.Columns.Chunk((int)Math.Ceiling(work.Columns.Count / Math.Ceiling(work.Columns.Count / 5.0))).ToList();
string[][] Rows(string[] columns) => Enumerable.Range(1, 4).Select(i => (string[])[i.ToString(), .. columns.Select(_ => "")]).ToArray();
```

Before this, `Take(5)` cut a sixth column without a word. Missing columns come from the same `ActivityMeasurements.Completed` that new lessons use, so an older activity gets them too, up to six columns. Every cell is an empty text: the code has no place where a value could enter. The worksheet prints the same columns with four empty trials.

**Length.** The replayed 45-minute lesson had 13 slides, and 14 in the students' copy, for a maximum of 12. Two slides held one line each. A short second form of a law (`k = F / x`) now stands beside the first, and short sources are the last line of the students' summary. Both copies have 12 slides and lost no content:

`Orbit.Web/Ai/TeacherStudio/PresentationEngine/Adapters/StudentDeckBuilder.cs`, line 404:

```csharp
private bool SourcesNeedSlide => forStudents && SourceLines() is { Count: > 0 } sources &&
    !(_slides.Count > 0 && _slides[^1].Slide.Summary is { Points.Count: <= 4 } && SourceLine(sources).Length <= 150);
```

## 9. The Word preparation

`Orbit.Web/Ai/TeacherStudio/Planning/PreparationFromLesson.cs`, line 22:

```csharp
public static IReadOnlyList<TeacherStudioSection> Build(Model.LessonDocument lesson)
{
    var (plan, arabic, assessment) = (lesson.Lesson.Plan ?? throw new ArgumentException("The official preparation needs a teaching plan.", nameof(lesson)), lesson.Arabic, lesson.Assessment);
    string Point(string ar, string en, string text) => $"- {(arabic ? ar : en)}: {TeacherStudioService.WithoutMarkers(text)}";
```

Only the source of the text changed. The form, its boxes and `LessonPreparationTemplate` are the same files as before.

## 10. The worksheet

`Orbit.Web/Ai/TeacherStudio/LessonWorksheet.cs`, line 19:

```csharp
public static LessonWorksheet? Of(LessonDocument lesson, int maxLength)
{
    if (lesson.Audience != LessonAudience.Students) throw new ArgumentException("A worksheet is made from the students' view of a lesson.", nameof(lesson));
    if (lesson.Assessment.IsEmpty) return null;
    var questions = lesson.Assessment.Questions.Select((x, i) => new WorksheetQuestion(i + 1, x.Id, lesson.Lesson.Assessment.FirstOrDefault(y => y.Id == x.Id)?.ObjectiveId)).ToList();
    var tasks = lesson.Assessment.StudentWorksheet(lesson.Arabic, showObjectives: lesson.Objectives.Count > 0);
    var whole = lesson.Teaching.Investigation is { } work ? tasks + "\n\n" + Activity(work, lesson.Arabic) : tasks;
    return whole.Length <= maxLength ? new(questions, whole) : tasks.Length <= maxLength ? new(questions, tasks) : null;
}
```

New for students: the number of the objective after each question, and the activity with its empty table. **Edge case**: an assignment holds 8000 characters. If the whole text is longer, the activity is left out, because it is in the lesson and on the slides.

## 11. Objectives keep their questions

A question stores its objective as a position. When the teacher moved objectives, the slides named the wrong one. The canonical lesson links by id, and the number is found again each time:

`Orbit.Web/Ai/TeacherStudio/Model/LessonRevision.cs`, line 155:

```csharp
private static List<AssessmentItem> Questions(EducationalLesson? before, IReadOnlyList<LearningObjective> objectives, TeacherAssessment assessment) =>
    assessment.Questions.Select(q =>
    {
        var link = before?.Assessment.FirstOrDefault(x => x.Id == q.Id)?.ObjectiveId;
        var objective = link is not null ? objectives.FirstOrDefault(x => x.Id == link)
            : q.Objective is { } number && number >= 1 && number <= objectives.Count ? objectives[number - 1] : null;
        return new AssessmentItem(objective?.Id)
        {
            Id = q.Id, Check = CheckOf(q),
            Question = q with { Objective = objective is null ? null : objectives.ToList().IndexOf(objective) + 1 }
        };
    }).ToList();
```

## 12. Older lessons

| Lesson | Result |
|---|---|
| Without a plan | Exactly the slides it had. `TeacherStudioDeckAdapter` is unchanged |
| With a plan, saved before the model | Read from its text. The same three documents as a new lesson with the same content |
| A preparation with its own questions | The same worksheet as before |

## 13. Tests

New: `LessonDocumentChecks` in `tests/LessonTemplateChecks`, on invented lessons in physics, history and biology, Arabic and English, 30, 45 and 60 minutes. All of them are written by hand. No model and no network.

- The new view is compared with the old text reader, field by field. **One difference is meant**: a board drawing described in Arabic stood on the slides as if it were an explanation. It is now a task in the teacher's notes.
- Bugs of this work that the new tests found before delivery: an empty field came out as "-", and a line without a label would have been lost when an activity was shared. Both are fixed and tested.
- The privacy tests were tested too: with the limit lowered from five to two, six of them fail.

**Replay of the recorded hosted lesson** (Hooke's law, 45 minutes, no network), with the three documents written to files and read:

| | Result |
|---|---|
| Lesson | 25 verified parts (1 written by hand), 1 for review, 1 not proven, as before this work |
| Slides | 12 for the teacher, 12 for students. The students' file has no notes and does not contain the answer of the calculation question |
| Worksheet | 4 questions with their objectives (3 by the model, 1 **written by hand**), the activity and an empty table with all 4 measured columns |
| Preparation | All boxes of the form filled from the lesson, times add up to 45 minutes |

### An existing fault that failed tests now and then (fixed afterwards)

When a request was cancelled while a database query ran, SQL Server's driver could report `SqlException: Operation cancelled by user` instead of a cancellation, and ORBIT treated it as a failure. It showed only on a busy computer: once a query of `StudentAiLearningChecks` stopped that part of the suite, and once the restart check of `AiJobChecks` ended as `Failed/Error`.

It was outside this phase and was fixed as a task of its own: [AI-CANCELLATION-RELIABILITY-2026-12-23.md](AI-CANCELLATION-RELIABILITY-2026-12-23.md).

Two changes in `AiJobChecks` only: it waits for the stage `Generating`, as its name says (before, it could stop the worker earlier), and a failed job now prints its exception.

**The full suite now runs in five parts**, `--part 1` to `--part 5`, each with its own test database. Without `--part` it runs as before.

## 14. Limits

- A dense 30-minute lesson has 10 or 11 slides, not 8. Those are all essential slides, and none was cut to reach the number. All tested 45- and 60-minute lessons stay within 12 and 16, but a lesson with much more essential content can pass the number for the same reason.
- An activity that needs more than six columns keeps the columns it has; none is added.
- An expected result is recognised by its form (it asks nothing) and by shared words with the conclusion. A question that hides the answer inside it is not recognised.
- An activity line without a known label is not on the slides. It stays in the lesson and in the shared text, and the notes say so.
- The teacher's own Word and PDF copy of the whole lesson still prints the lesson's sections. They are written from the same model.
- Valid files were checked by the program. Microsoft Word and PowerPoint were not opened, so their page breaks are not confirmed.
