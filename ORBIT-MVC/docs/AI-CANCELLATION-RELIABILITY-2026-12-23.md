# AI cancellation reliability

2026-12-23. Uncommitted, on branch `orbit-mvp-integration`. No hosted AI request, no browser test, no change to the main database, no migration.

## 1. Result

| Question | Before | Now |
|---|---|---|
| A query is cancelled by a shutdown | Sometimes `Failed/Error` | Back in line (`Queued/Interrupted`) |
| The application stops just after a job was taken | Job stays `Running` for about two minutes | Back in line at once, the attempt is not counted |
| The application stops while a lesson is saved | Lesson could be saved without its charge | Save and charge are finished together |
| The application stops while the questions of a saved lesson are written | Job `Completed`, questions missing | Next start adds only the questions, without a second charge |
| A database timeout or a real failure | `Error` | `DatabaseTimeout` or `DatabaseError`, also when the application stops at that moment |
| A student's explanation that could not be saved | Already charged | Not charged |

Tests: section 9. **RB-1 is still open and still blocks release** (section 10).

## 2. What SQL Server really answers

Measured with real cancelled commands on the isolated test server:

| Situation | Exception | Error number / class |
|---|---|---|
| Cancelled before the command starts, or often while a query runs | `TaskCanceledException` | none |
| Cancelled while the command waits on the server | `SqlException` | 0 / 11, every error in the list |
| Cancelled during `SaveChangesAsync` | `DbUpdateException` around that `SqlException` | 0 / 11 |
| Cancelled during `SaveChangesAsync`, another moment | `DbUpdateException` around `InvalidOperationException` | none |
| Command timeout | `SqlException` | **-2** / 11 |
| Lost connection | `SqlException` | 596 / 21 and 0 / **20** |
| Duplicate key, unknown table, `THROW` | `SqlException` | 2627, 208, 50001 |

So the same cancelled token gives four different answers, depending on the millisecond. The number 0 alone is not enough either: a lost connection has it too, with the class 20.

My first rule for the fourth row used the exception's `Source`. The random-moment test refused it: 12 to 22 of 150 saves were not recognised, because `Source` changes when the runtime optimises the driver's code. The rule now needs the exact type, the driver's exact text, the save around it and a requested cancellation.

## 3. Telling them apart: `DatabaseErrors`

**Concept**: one classifier, used in **exception filters**. A filter (`catch ... when (...)`) is evaluated before the `catch` is entered. If it says no, the exception goes on as if the `catch` were not there, with its original stack.

`Orbit.Web/Data/DatabaseErrors.cs`, line 22:

```csharp
public static bool IsCancellation(Exception exception, CancellationToken ct)
{
    if (!ct.IsCancellationRequested) return false;
    return exception switch
    {
        OperationCanceledException => true,
        SqlException sql => sql.Errors.Count > 0 && sql.Errors.Cast<SqlError>().All(x => x.Number == CancelledNumber && x.Class == CancelledClass),
        // This one has no number, so the exact type and the driver's exact text are needed too. With another text it counts as a failure:
        // a cancellation reported as a failure can be tried again, but a failure reported as a cancellation would be hidden.
        DbUpdateException { InnerException: InvalidOperationException { Message: CancelledText } inner } => inner.GetType() == typeof(InvalidOperationException),
        DbUpdateException { InnerException: { } inner } => IsCancellation(inner, ct),
        _ => false
    };
}
```

- First question: did anybody ask for a cancellation? If not, nothing is a cancellation.
- Then the exact form is needed. A timeout or a real error is never accepted, even if a cancellation was requested in the same moment.
- With an unknown text the error counts as a failure. That is the safe side: a cancellation shown as a failure can be tried again, but a hidden failure cannot be found.

`Orbit.Web/Data/DatabaseErrors.cs`, line 38:

```csharp
public static string? FailureCode(Exception exception)
{
    for (var at = exception; at is not null; at = at.InnerException)
        if (at is SqlException sql) return sql.Errors.Cast<SqlError>().Any(x => x.Number == TimeoutNumber) ? "DatabaseTimeout" : "DatabaseError";
    return exception is DbUpdateException ? "DatabaseError" : null;
}
```

**Why not simply "every exception after a requested cancellation"**, as the Phase 3 report proposed: a real failure at that moment would then be hidden. That proposal was wrong.

## 4. CancellationToken and async/await

A `CancellationToken` stops nothing by itself. It is a signal that every method hands on to the next one. `await` gives the thread back while the database or the model works; when the token is cancelled, the awaited task ends with an exception, and that exception travels up through every waiting method until a `catch` accepts it.

A job has one token with three possible causes:

`Orbit.Web/Ai/Jobs/AiJobProcessor.cs`, line 96:

```csharp
using var attempt = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
attempt.CancelAfter(options.Value.MaxDuration);
var cancelledByOwner = false;
using var heartbeatStop = new CancellationTokenSource();
var heartbeat = HeartbeatAsync(jobId, () => { cancelledByOwner = true; attempt.Cancel(); }, heartbeatStop.Token);
```

1. `stoppingToken`: the application shuts down.
2. `CancelAfter`: the job's time limit is over.
3. `attempt.Cancel()`: the owner pressed cancel, seen by the heartbeat.

`CancellationToken.None` is used on purpose where a step must not stop halfway: taking a job, save plus charge, and writing the final state.

## 5. The knowledge store: a decorator

The AI engine does not know SQL Server, it only understands `OperationCanceledException`. `CancellationAwareKnowledgeStore` has the same interface (`IKnowledgeStore`), calls the real store and translates only this one case:

`Orbit.Web/Data/DatabaseErrors.cs`, line 46:

```csharp
public static async Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct)
{
    try { return await work(); }
    catch (Exception ex) when (ex is not OperationCanceledException && IsCancellation(ex, ct))
    {
        throw new OperationCanceledException("The database work was cancelled.", ex, ct);
    }
}
```

**Why**: the queries and permission rules in `SqlServerKnowledgeStore` stay untouched. **Data flow**: engine → decorator → SQL Server store → database, and exceptions the same way back.

## 6. The background service and the job's states

`AiJobWorker` is a `BackgroundService`: ASP.NET Core starts it with the application and cancels its `stoppingToken` at shutdown. It asks `AiJobProcessor` to run one job after the other.

`Orbit.Web/Ai/Jobs/AiJobProcessor.cs`, line 58:

```csharp
public async Task<bool> RunAsync(Guid jobId, CancellationToken stoppingToken)
{
    if (!gate.IsEnabled || stoppingToken.IsCancellationRequested) return false;
    if (!await ClaimAsync(jobId, clock.GetUtcNow())) return false;
    try
    {
        await RunClaimedAsync(jobId, stoppingToken);
    }
    // Only the reads before the workflow use the stopping token directly. The attempt did no work yet, so it is given back.
    catch (Exception ex) when (DatabaseErrors.IsCancellation(ex, stoppingToken))
    {
        await RequeueAsync(jobId, "Interrupted", giveAttemptBack: true);
    }
    return true;
}
```

Taking the job is one short `UPDATE` without a cancellable token. A cancelled `UPDATE` may still have been done, and then the job would be `Running` with nobody running it.

Inside the workflow the filter decides:

`Orbit.Web/Ai/Jobs/AiJobProcessor.cs`, line 112:

```csharp
catch (Exception ex) when (DatabaseErrors.IsCancellation(ex, attempt.Token))
{
    (status, stage, error) = Stopped(cancelledByOwner, stoppingToken);
}
catch (Exception ex)
{
    // The reason goes to the server log only; the owner sees a short code.
    log.LogError(ex, "AI job {JobId} ({Kind}) failed.", jobId, job.Kind);
    (status, stage, error) = (AiJobStatus.Failed, "Failed", DatabaseErrors.FailureCode(ex) ?? "Error");
```

| From | What happens | To | Attempt | Charge |
|---|---|---|---|---|
| Queued | A worker takes it | Running | +1 | no |
| Running | Shutdown before the workflow | Queued / Interrupted | given back | no |
| Running | Shutdown during the workflow, nothing saved | Queued / Interrupted | counted | no |
| Running | Shutdown, lesson saved, questions missing | Queued / Interrupted | counted | once, already done |
| Running | Shutdown on the third attempt, lesson saved, questions missing | Completed | counted | once |
| Running | Shutdown on the third attempt, nothing saved | Queued, then Failed / Interrupted by the recovery | counted | no |
| Running | Owner cancels | Cancelled | counted | no |
| Running | Time limit is over | Failed / Timeout | counted | no |
| Running | Database too slow | Failed / DatabaseTimeout | counted | no |
| Running | Database fails | Failed / DatabaseError | counted | no |
| Running | Finished, or stopped after a complete save | Completed | counted | once |
| Running | The process dies, no heartbeat for two minutes | Queued, or Completed when the result is complete | counted | see section 8 |

The page shows its general "try again later" text for the two new codes, as it did for `Error`. No frontend file was changed.

## 7. Saving, charging and partial lessons

**The point of no return**: a cancellation before the save leaves nothing behind. From the save on, both steps are finished.

`Orbit.Web/Ai/TeacherStudio/TeacherStudioService.cs`, line 195:

```csharp
ct.ThrowIfCancellationRequested();
db.Add(draft);
await db.SaveChangesAsync(CancellationToken.None);
// Charged once, only now: the answer was verified, parsed, accepted AND saved. Charging inside AskAsync (before parsing) billed
// an answer the parser could not read, and billed it again on the retry (readiness audit B2).
await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.TeacherLessonPlan, CancellationToken.None);
```

**One lesson**: the job chose the lesson's id when it was submitted. A second run finds that lesson and never makes another.

**A saved lesson without its questions**: the lesson carries `QuestionsPending` in its assessment JSON until its questions were written. No database column was added, and older lessons simply do not have it. The second run does only this:

`Orbit.Web/Ai/TeacherStudio/TeacherStudioService.cs`, line 55:

```csharp
// The lesson was saved and charged by an interrupted run of this job. Only its questions may still be missing.
if (await GetAsync(who, existingId, ct) is { SourcesReadable: true } interrupted && TeacherAssessment.Read(interrupted.Draft.AssessmentJson).QuestionsPending)
    await AddLessonQuestionsAsync(who, existingId, ct);
```

**Student lessons, explanations, examples, questions, hints and summaries** use the same order. Four of them were charged before they were saved, so a failed save cost a credit, and asking again cost another one:

`Orbit.Web/Ai/StudentLearning/StudentAiLearningService.cs`, line 375:

```csharp
private async Task<LearningResult> SaveAndChargeAsync(AiPrincipal who, LearningPage page, EducationalTask task, CancellationToken ct)
{
    ct.ThrowIfCancellationRequested();
    var saved = await SaveAsync(page, CancellationToken.None);
    if (saved.Status == "Ok") await confirmation.ConfirmSuccessfulUseAsync(who, task, CancellationToken.None);
    return saved;
}
```

This touches student files, but only the order of saving and charging. No prompt, check or score was changed, and the tutor was not touched.

## 8. Limits that remain

- If the process is killed (not shut down) between save and charge, the lesson is saved and not charged. The credit ledger has no key per lesson, so repeating the charge could charge twice. ORBIT therefore never repeats it.
- The tutor and two help functions of the student lesson save first and charge with a cancellable token. A cancellation between the two leaves an answer that was not charged. It never charges twice.
- Curriculum import, the chat page and the quiz checks inside the engine keep their own error handling. A cancelled query can still appear there as a failure in the log or as a general error. Nothing is charged for it.
- If the application stops while the Word or PowerPoint file of a finished lesson is made, the job is `Completed` and the teacher makes the file again, as before.
- The driver's text for one of the four cases is English. ORBIT runs in English and Arabic, and the driver has no Arabic texts. On a server set to French, for example, that one case would count as a failure.

## 9. Tests

`CancellationChecks` (new, 38 checks, `--cancellation`, also part 5 of the suite). A command is held on the real test server with `WAITFOR`; the test waits until SQL Server itself reports it as waiting, and only then cancels. No guessed delays:

`tests/AiIntegrationChecks/CancellationChecks.cs`, line 127:

```csharp
private static async Task HeldOnServerAsync()
{
    await using var connection = new SqlConnection(TestWorld.ConnectionString);
    await connection.OpenAsync();
    await using var command = connection.CreateCommand();
    command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE wait_type = 'WAITFOR' AND database_id = DB_ID()";
    for (var i = 0; i < 1500; i++)
    {
        if ((int)(await command.ExecuteScalarAsync())! > 0) return;
        await Task.Delay(10);
    }
    throw new InvalidOperationException("The command to hold never reached the server.");
}
```

| Area | Checked |
|---|---|
| Database reads | Taking the job, reading it, checking the owner, reading the sources |
| Generation | While the model writes the lesson, and while it writes the questions |
| Saving | During the insert, during the charge, a save that really fails, 150 saves cancelled at different moments (none half saved) |
| Shutdown | All of the above, and the real `AiJobWorker` stopped and started again |
| Not a cancellation | Timeout, `THROW` with the words of a cancellation, killed connection, a failure followed at once by a shutdown |
| Duplicates | After every restart: one lesson and one charge |

**The tests were tested**: with the fix broken in three places (every SQL error counts as a cancellation, the save can be cancelled, the charge can be cancelled), 9 of the 38 checks fail.

Two older checks changed: the student check now cancels when the model is really being asked, not after 100 ms, and the composition check expects the decorator in front of the SQL Server store.

**Results**

| Suite | Passed | Failed | Skipped |
|---|---|---|---|
| Integration, full suite: three rounds in five parallel parts, with the job and cancellation checks repeating beside them | 1190 each | 0 | 0 |
| Beside those rounds: cancellation 8 times, jobs 6 times | 38 and 48 each | 0 | 0 |
| Engine | 776 | 0 | 1 (RB-1) |
| Lesson templates | 603 | 0 | 0 |
| Preparation contracts | 89 | 0 | 0 |
| Lesson citations | 6 | 0 | 0 |

The web project builds without errors.

**`StudentLearningChecks` is not reliable: 27 of 42 runs failed**, always at the same check, see section 10. It is not a cancellation problem, and none of its files were changed here.

**Not every run was green.** The first full run had one failure: the composition check named the exact class of the store, which is now the decorator. While the new checks were written they also failed several times: from wrong table names in the test, and from the `Source` rule of section 2, which was a real gap. Three green rounds make the old intermittent failure unlikely to return, but they do not prove that no other rare one exists.

## 10. Still open

**RB-1, release blocker.** A student answer with an added "not" can pass verification. See [AI-RELEASE-BLOCKERS.md](AI-RELEASE-BLOCKERS.md). It was not changed here, and its test is still skipped with that name.

**Student privacy in the school reports**:

1. Comparing the same report on two days can show what one new student did.
2. When everybody in a group has 0% or 100%, everybody's result is known. Hiding small groups does not help there.
3. The participation report shows the number of AI lessons per named student (no results).

All three were addressed on 2026-12-24 in reporting Stage 1, see [REPORTS-STAGE-1-2026-12-24.md](REPORTS-STAGE-1-2026-12-24.md).

**Found here, not changed: the tutor's comparison example can share its numbers with the next question.** ORBIT writes these examples and questions itself, with random numbers, and the question should use new ones. In about 1 of 25 generated pairs (27 failed runs of 42, each with up to 24 pairs) the example has the same quantities, so a student could read the answer in it. `StudentLearningChecks` finds this, but only when the random numbers happen to meet, so an earlier green run said little. The code is `TutorCalculation.ComparisonQuestion`. The tutor is outside this approval.

Details of the privacy points: [AI-CONTROLLER-SECURITY-REVIEW-2026-12-23.md](AI-CONTROLLER-SECURITY-REVIEW-2026-12-23.md), section 6.
