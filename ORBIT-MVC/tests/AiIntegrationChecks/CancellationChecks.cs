using System.Data.Common;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Cancellation, shutdown, database timeouts and real database failures, each at an exact moment: a command is held on the real (isolated) SQL
/// Server with WAITFOR, the check waits until the server reports it as waiting, and only then cancels. Nothing depends on a guessed delay.
/// </summary>
internal static class CancellationChecks
{
    /// <summary>Changes one chosen command: holds it on the server, lets it fail there, or gives it a short time limit.</summary>
    private sealed class SqlFault : DbCommandInterceptor
    {
        private readonly object _gate = new();
        private string[]? _match;
        private string _before = "";
        private int? _timeout;
        public Action? OnFailed;
        public int Hits;

        public void Arm(string before, int? timeout, params string[] match)
        {
            lock (_gate) (_match, _before, _timeout, Hits, OnFailed) = (match, before, timeout, 0, null);
        }
        public void Hold(params string[] match) => Arm("WAITFOR DELAY '00:00:30';", null, match);
        /// <summary>The command itself runs after the wait: for steps that must be finished even though somebody cancels.</summary>
        public void Slow(params string[] match) => Arm("WAITFOR DELAY '00:00:01.500';", null, match);
        public void TimeOut(params string[] match) => Arm("WAITFOR DELAY '00:00:30';", 1, match);
        public void Fail(params string[] match) => Arm("THROW 50001, 'A real database failure.', 1;", null, match);

        private void Change(DbCommand command)
        {
            lock (_gate)
            {
                if (_match is null || !_match.All(x => command.CommandText.Contains(x, StringComparison.Ordinal))) return;
                _match = null;   // once
                Hits++;
                command.CommandText = _before + "\n" + command.CommandText;
                if (_timeout is { } seconds) command.CommandTimeout = seconds;
            }
        }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData data,
            InterceptionResult<DbDataReader> result, CancellationToken ct = default) { Change(command); return new(result); }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData data,
            InterceptionResult<int> result, CancellationToken ct = default) { Change(command); return new(result); }
        public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData data, CancellationToken ct = default)
        {
            OnFailed?.Invoke();
            return Task.CompletedTask;
        }
    }

    /// <summary>The scripted model, which can also wait at a chosen request until it is cancelled, as a slow model does.</summary>
    private sealed class HeldModel : IChatModelProvider
    {
        private readonly ScriptedChatProvider _inner = new();
        public Func<ChatRequest, bool>? HoldWhen;
        public Action? Reached;
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Asked = [];
        public string Name => _inner.Name;
        public bool IsLocal => true;
        public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            var asked = request.Messages[^1].Content;
            Asked.Enqueue(asked);
            if (HoldWhen?.Invoke(request) == true)
            {
                HoldWhen = null;
                Reached?.Invoke();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            var reply = await _inner.ChatAsync(request, cancellationToken);
            return asked.StartsWith("Choose the only correct option", StringComparison.Ordinal) ? reply with { Text = "newtons [S1]" }
                : asked.StartsWith("Answer this question from the approved sources only", StringComparison.Ordinal) ? reply with { Text = "mass times acceleration [S1]" } : reply;
        }
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) => _inner.StreamAsync(request, cancellationToken);
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => _inner.CheckHealthAsync(cancellationToken);
    }

    /// <summary>Counts charges. It takes a moment and obeys its token, as the real ledger does, so a cancelled charge would be missing here.</summary>
    private sealed class Charges : IAiUsageConfirmation
    {
        public int Count;
        public Action? Started;
        public async Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
        {
            Started?.Invoke();
            Started = null;
            await Task.Delay(50, ct);
            Interlocked.Increment(ref Count);
        }
    }

    private const string Chunks = "[ai].[KnowledgeChunks]", InsertDraft = "INSERT INTO [ai].[TeacherStudioDrafts]", UpdateSession = "UPDATE [ai].[LearningSessions]";

    public static async Task RunAsync(TestWorld world)
    {
        await ErrorsAsync();
        await world.ResetAiTablesAsync();
        Verify.Section("Cancellation reliability: shutdown, owner cancel, time limits and real failures at exact moments (scripted model, real SQL Server)");
        var (lesson, _, _) = await SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        var (sql, model, charges) = (new SqlFault(), new HeldModel(), new Charges());
        using var services = Build(sql, model, charges);
        await StoreAsync(world, services, sql);
        await TeacherJobsAsync(world, services, sql, model, charges, lesson);
        await StudentAsync(world, services, sql, charges);
    }

    /// <summary>Waits until SQL Server itself reports that a command of this database is held.</summary>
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

    private static async Task<Exception?> CaughtAsync(Func<Task> work)
    {
        try { await work(); return null; }
        catch (Exception ex) { return ex; }
    }

    // ---- What an error means ---------------------------------------------------------------------------------------------------

    private static async Task ErrorsAsync()
    {
        Verify.Section("What a database error means: cancelled, too slow, or a real failure (real SQL Server errors)");
        async Task<Exception?> Sql(string text, CancellationToken ct = default, int timeout = 30, Func<SqlConnection, Task>? meanwhile = null)
        {
            await using var connection = new SqlConnection(TestWorld.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            (command.CommandText, command.CommandTimeout) = (text, timeout);
            return await CaughtAsync(async () =>
            {
                var running = command.ExecuteNonQueryAsync(ct);
                if (meanwhile is not null) await meanwhile(connection);
                await running;
            });
        }
        using var asked = new CancellationTokenSource();
        var cancelled = await Sql("WAITFOR DELAY '00:00:30'", asked.Token, meanwhile: async _ => { await HeldOnServerAsync(); asked.Cancel(); });
        Verify.That(cancelled is SqlException && DatabaseErrors.IsCancellation(cancelled, asked.Token),
            $"SQL Server reports a cancelled command as {cancelled?.GetType().Name}, and it is recognised as a cancellation");
        Verify.That(!DatabaseErrors.IsCancellation(cancelled!, default) && DatabaseErrors.FailureCode(cancelled!) == "DatabaseError",
            "the same error is a failure when nobody asked for a cancellation");

        using var requested = new CancellationTokenSource();
        requested.Cancel();   // from here on somebody HAS cancelled: no real error may hide behind that
        var timeout = await Sql("WAITFOR DELAY '00:00:30'", timeout: 1);
        Verify.That(timeout is SqlException { Number: -2 } && !DatabaseErrors.IsCancellation(timeout, requested.Token) && DatabaseErrors.FailureCode(timeout) == "DatabaseTimeout",
            "a command timeout stays a timeout, also while a cancellation is requested");
        var thrown = await Sql("THROW 50001, 'Operation cancelled by user.', 1");
        Verify.That(thrown is SqlException { Number: 50001 } && !DatabaseErrors.IsCancellation(thrown, requested.Token) && DatabaseErrors.FailureCode(thrown) == "DatabaseError",
            "the text of an error decides nothing: a real error with the words of a cancellation stays a failure");
        var lost = await Sql("WAITFOR DELAY '00:00:30'", meanwhile: async held =>
        {
            await HeldOnServerAsync();
            await using var killer = new SqlConnection(TestWorld.ConnectionString);
            await killer.OpenAsync();
            await using var kill = killer.CreateCommand();
            kill.CommandText = $"KILL {held.ServerProcessId}";
            await kill.ExecuteNonQueryAsync();
        });
        Verify.That(lost is SqlException && !DatabaseErrors.IsCancellation(lost, requested.Token) && DatabaseErrors.FailureCode(lost) == "DatabaseError",
            "a lost connection stays a failure, also while a cancellation is requested");
        Verify.That(!DatabaseErrors.IsCancellation(new InvalidOperationException("Operation cancelled by user."), requested.Token) &&
            !DatabaseErrors.IsCancellation(new DbUpdateException("x", new InvalidOperationException("The connection is closed.")), requested.Token) &&
            !DatabaseErrors.IsCancellation(new DbUpdateException("x", new InvalidOperationException("Operation cancelled by user.")), default) &&
            DatabaseErrors.IsCancellation(new OperationCanceledException(), requested.Token) && !DatabaseErrors.IsCancellation(new OperationCanceledException(), default) &&
            DatabaseErrors.FailureCode(new InvalidOperationException()) is null && DatabaseErrors.FailureCode(new DbUpdateException("x", timeout)) == "DatabaseTimeout",
            "other errors of the same types are not cancellations, an unrequested one is not either, and a wrapped timeout is still found");

        // Saves cancelled at many different moments: whatever the driver answers, it is recognised, and a save is all or nothing.
        await using (var setup = new SqlConnection(TestWorld.ConnectionString))
        {
            await setup.OpenAsync();
            await using var create = setup.CreateCommand();
            create.CommandText = "IF OBJECT_ID('dbo.CancelProbe') IS NOT NULL DROP TABLE dbo.CancelProbe; CREATE TABLE dbo.CancelProbe(Id int NOT NULL PRIMARY KEY, Text nvarchar(max) NOT NULL)";
            await create.ExecuteNonQueryAsync();
        }
        try
        {
            var (stopped, unknown, partial, kinds) = (0, 0, 0, new HashSet<string>());
            for (var i = 0; i < 150; i++)
            {
                using var stop = new CancellationTokenSource();
                var first = i * 100;
                await using (var db = new ProbeContext())
                {
                    for (var row = 0; row < 20; row++) db.Add(new ProbeRow { Id = first + row, Text = new string('x', 20_000) });
                    stop.CancelAfter(TimeSpan.FromMilliseconds(i % 15));
                    if (await CaughtAsync(() => db.SaveChangesAsync(stop.Token)) is { } error)
                    {
                        stopped++;
                        kinds.Add(error.GetType().Name + (error.InnerException is { } inner ? "/" + inner.GetType().Name : ""));
                        if (!DatabaseErrors.IsCancellation(error, stop.Token))
                        {
                            unknown++;
                            kinds.Add("NOT RECOGNISED: " + Describe(error));
                        }
                    }
                }
                await using var check = new ProbeContext();
                if (await check.Rows.CountAsync(x => x.Id >= first && x.Id < first + 20) is not (0 or 20)) partial++;
            }
            Verify.That(stopped > 0 && unknown == 0 && partial == 0,
                $"150 saves cancelled at different moments: every interrupted one is recognised and none is half saved ({stopped} interrupted, as {string.Join(", ", kinds.Order())}, {unknown} not recognised, {partial} partial)");
        }
        finally
        {
            await using var drop = new ProbeContext();
            await drop.Database.ExecuteSqlRawAsync("DROP TABLE dbo.CancelProbe");
        }
    }

    private static string Describe(Exception error)
    {
        var inner = error.InnerException ?? error;
        return $"{inner.GetType().Name} from {inner.Source}: {inner.Message}" +
            (inner is SqlException sql ? " " + string.Join(", ", sql.Errors.Cast<SqlError>().Select(x => $"{x.Number}/{x.Class}/{x.Message}")) : "");
    }

    private sealed class ProbeRow { public int Id { get; set; } public string Text { get; set; } = ""; }
    private sealed class ProbeContext() : DbContext(new DbContextOptionsBuilder<ProbeContext>().UseSqlServer(TestWorld.ConnectionString).Options)
    {
        public DbSet<ProbeRow> Rows => Set<ProbeRow>();
        protected override void OnModelCreating(ModelBuilder model) => model.Entity<ProbeRow>().ToTable("CancelProbe").Property(x => x.Id).ValueGeneratedNever();
    }

    // ---- The knowledge store ---------------------------------------------------------------------------------------------------

    private static async Task StoreAsync(TestWorld world, ServiceProvider services, SqlFault sql)
    {
        var store = services.GetRequiredService<IKnowledgeStore>();
        var filter = new RetrievalFilter(world.Teacher);
        using var stop = new CancellationTokenSource();
        sql.Hold(Chunks);
        var reading = CaughtAsync(() => store.GetReadableChunksAsync(filter, false, stop.Token));
        await HeldOnServerAsync();
        stop.Cancel();
        var error = await reading;
        Verify.That(error is OperationCanceledException && sql.Hits == 1, $"a cancelled read of the sources ends as OperationCanceledException ({error?.GetType().Name})");
        sql.TimeOut(Chunks);
        var slow = await CaughtAsync(() => store.GetReadableChunksAsync(filter, false, default));
        sql.Fail(Chunks);
        using var late = new CancellationTokenSource();
        sql.OnFailed = late.Cancel;
        var failed = await CaughtAsync(() => store.GetReadableChunksAsync(filter, false, late.Token));
        Verify.That(slow is SqlException { Number: -2 } && failed is SqlException { Number: 50001 } && late.IsCancellationRequested,
            "a timeout and a real failure of the same read pass through unchanged, even when a cancellation follows at once");
        Verify.That((await store.GetReadableChunksAsync(filter, false, default)).Count > 0, "the store works normally afterwards");
    }

    // ---- Teacher lesson jobs ---------------------------------------------------------------------------------------------------

    private static async Task TeacherJobsAsync(TestWorld world, ServiceProvider services, SqlFault sql, HeldModel model, Charges charges, Guid lesson)
    {
        var processor = services.GetRequiredService<AiJobProcessor>();
        var teacher = TestWorld.SignedIn(world.TeacherA, "Teacher");
        var number = 0;
        Task<AiJob> Row(Guid id) => Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().AsNoTracking().SingleAsync(x => x.Id == id));
        Task<TeacherAiDraft?> Draft(AiJob job) => Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == job.ResultId));
        Task<int> Drafts() => Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().CountAsync());
        async Task<AiJob> NewJob(bool planned = false)
        {
            var input = JsonSerializer.SerializeToElement(new { nodeId = lesson, topic = "force mass acceleration", language = "en", workflow = planned ? "Create" : "Prepare", strategy = "coop", format = planned ? "pptx" : "docx", planned });
            var sent = await Run(services, s => s.GetRequiredService<AiJobService>().SubmitAsync(teacher, TeacherLessonJobHandler.KindName, $"cancel-key-{++number:0000}", input, default));
            return await Row(sent.Job!.Id);
        }
        // Runs a job, and stops the application at the moment the armed command is held on the server.
        async Task<AiJob> ShutdownWhileHeld(AiJob job)
        {
            using var stopping = new CancellationTokenSource();
            var running = processor.RunAsync(job.Id, stopping.Token);
            await HeldOnServerAsync();
            stopping.Cancel();
            await running;
            return await Row(job.Id);
        }
        // The next start of the application: the job must end with one lesson and one charge in all.
        async Task FinishesOnce(string name, AiJob job, int chargesBefore, int draftsBefore)
        {
            await processor.RunAsync(job.Id, default);
            var row = await Row(job.Id);
            Verify.That(row.Status == "Completed" && charges.Count == chargesBefore + 1 && await Drafts() == draftsBefore + 1 && await Draft(job) is not null,
                $"{name}: the next start completes the job with one lesson and one charge ({row.Status}/{row.ErrorCode}, attempt {row.Attempt}, charges +{charges.Count - chargesBefore}, lessons +{await Drafts() - draftsBefore})");
        }

        // Reads. Before the workflow nothing was done, so the attempt is given back; inside it, the attempt counts.
        foreach (var (name, attempts, match) in new (string, int, string[])[]
        {
            ("taking the job (the UPDATE itself)", 0, ["UPDATE", "[AiJobs]"]),
            ("reading the taken job", 0, ["SELECT", "FROM [ai].[AiJobs]"]),
            ("checking the owner", 0, ["EXISTS", "[AspNetUsers]"]),
            ("reading the lesson's sources", 1, [Chunks])
        })
        {
            var job = await NewJob();
            var (chargesBefore, draftsBefore) = (charges.Count, await Drafts());
            if (match[0] == "UPDATE") sql.Slow(match); else sql.Hold(match);
            var row = await ShutdownWhileHeld(job);
            Verify.That(row is { Status: "Queued", ErrorCode: "Interrupted" } && row.Attempt == attempts && charges.Count == chargesBefore && await Drafts() == draftsBefore,
                $"shutdown while {name}: the job is back in line, nothing saved or charged ({row.Status}/{row.ErrorCode}, attempt {row.Attempt})");
            await FinishesOnce($"after a shutdown while {name}", job, chargesBefore, draftsBefore);
        }

        // The same held read, stopped for other reasons, and the same read failing for real.
        {
            var (chargesBefore, draftsBefore) = (charges.Count, await Drafts());
            var owned = await NewJob();
            sql.Hold(Chunks);
            var running = processor.RunAsync(owned.Id, default);
            await HeldOnServerAsync();
            await Run(services, s => s.GetRequiredService<AiJobService>().CancelAsync(teacher, owned.Id, default));
            await running;
            owned = await Row(owned.Id);

            var limited = await NewJob();
            using (var shortLimit = Build(sql, model, charges, "00:00:03"))
            {
                sql.Hold(Chunks);
                await shortLimit.GetRequiredService<AiJobProcessor>().RunAsync(limited.Id, default);
            }
            limited = await Row(limited.Id);

            var slow = await NewJob();
            sql.TimeOut(Chunks);
            await processor.RunAsync(slow.Id, default);
            slow = await Row(slow.Id);

            var broken = await NewJob();
            using var stopping = new CancellationTokenSource();
            sql.Fail(Chunks);
            sql.OnFailed = stopping.Cancel;   // the application stops right after the failure: it must not hide it
            await processor.RunAsync(broken.Id, stopping.Token);
            broken = await Row(broken.Id);
            Verify.That(owned is { Status: "Cancelled", ErrorCode: "Cancelled" }, $"the owner cancels during a database read: Cancelled ({owned.Status}/{owned.ErrorCode})");
            Verify.That(limited is { Status: "Failed", ErrorCode: "Timeout" }, $"the job's own time limit ends during a database read: Failed/Timeout ({limited.Status}/{limited.ErrorCode})");
            Verify.That(slow is { Status: "Failed", ErrorCode: "DatabaseTimeout" }, $"a database timeout is reported as one ({slow.Status}/{slow.ErrorCode})");
            Verify.That(broken is { Status: "Failed", ErrorCode: "DatabaseError" }, $"a real database failure is reported as one, even when the application stops at that moment ({broken.Status}/{broken.ErrorCode})");
            Verify.That(charges.Count == chargesBefore && await Drafts() == draftsBefore, "none of the four saved or charged anything");
        }

        // Generation, saving and charging.
        {
            var job = await NewJob();
            var (chargesBefore, draftsBefore) = (charges.Count, await Drafts());
            using var stopping = new CancellationTokenSource();
            (model.HoldWhen, model.Reached) = (_ => true, stopping.Cancel);
            await processor.RunAsync(job.Id, stopping.Token);
            var row = await Row(job.Id);
            Verify.That(row is { Status: "Queued", ErrorCode: "Interrupted", Attempt: 1 } && charges.Count == chargesBefore && await Drafts() == draftsBefore,
                $"shutdown while the model writes: the job is back in line, nothing saved or charged ({row.Status}/{row.ErrorCode})");
            await FinishesOnce("after a shutdown while the model writes", job, chargesBefore, draftsBefore);
        }
        {
            var job = await NewJob();
            var (chargesBefore, draftsBefore) = (charges.Count, await Drafts());
            sql.Slow(InsertDraft);
            var row = await ShutdownWhileHeld(job);
            Verify.That(sql.Hits == 1 && row is { Status: "Completed", Attempt: 1 } && charges.Count == chargesBefore + 1 && await Drafts() == draftsBefore + 1,
                $"shutdown during the save: the save and its charge are finished together ({row.Status}, charges +{charges.Count - chargesBefore})");
        }
        {
            var job = await NewJob();
            var (chargesBefore, draftsBefore) = (charges.Count, await Drafts());
            using var stopping = new CancellationTokenSource();
            charges.Started = stopping.Cancel;
            await processor.RunAsync(job.Id, stopping.Token);
            Verify.That((await Row(job.Id)).Status == "Completed" && charges.Count == chargesBefore + 1 && await Drafts() == draftsBefore + 1,
                $"shutdown during the charge: the saved lesson is charged once (charges +{charges.Count - chargesBefore})");
        }
        {
            var job = await NewJob();
            var (chargesBefore, draftsBefore) = (charges.Count, await Drafts());
            sql.Fail(InsertDraft);
            await processor.RunAsync(job.Id, default);
            var row = await Row(job.Id);
            Verify.That(sql.Hits == 1 && row is { Status: "Failed", ErrorCode: "DatabaseError" } && charges.Count == chargesBefore && await Drafts() == draftsBefore,
                $"a save that really fails is a failure and is not charged ({row.Status}/{row.ErrorCode})");
        }

        // A planned lesson is saved before its questions. The next start adds only the questions.
        {
            var job = await NewJob(planned: true);
            var (chargesBefore, draftsBefore) = (charges.Count, await Drafts());
            model.Asked.Clear();
            using var stopping = new CancellationTokenSource();
            var saved = false;
            charges.Started = () => saved = true;
            (model.HoldWhen, model.Reached) = (_ => saved, stopping.Cancel);
            await processor.RunAsync(job.Id, stopping.Token);
            var row = await Row(job.Id);
            var first = TeacherAssessment.Read((await Draft(job))?.AssessmentJson);
            Verify.That(row is { Status: "Queued", ErrorCode: "Interrupted" } && charges.Count == chargesBefore + 1 && first.QuestionsPending && first.Questions.Count == 0,
                $"shutdown while the questions of a saved lesson are written: the lesson is kept and charged once, the job waits for the rest ({row.Status}/{row.ErrorCode}, pending {first.QuestionsPending})");
            var lessonRequest = model.Asked.First();
            model.Asked.Clear();
            await processor.RunAsync(job.Id, default);
            row = await Row(job.Id);
            var second = TeacherAssessment.Read((await Draft(job))?.AssessmentJson);
            Verify.That(row is { Status: "Completed", Attempt: 2 } && charges.Count == chargesBefore + 1 && await Drafts() == draftsBefore + 1 &&
                second is { QuestionsPending: false, Questions.Count: > 0 } && !model.Asked.Contains(lessonRequest),
                $"the next start adds only the questions: the lesson is not written again and not charged again ({row.Status}, {second.Questions.Count} questions, charges +{charges.Count - chargesBefore})");
        }
        {
            // The last allowed attempt is interrupted: the saved lesson counts, and the teacher can ask for the questions.
            var job = await NewJob(planned: true);
            await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().Where(x => x.Id == job.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Attempt, x => x.MaxAttempts - 1)));
            using var stopping = new CancellationTokenSource();
            var saved = false;
            charges.Started = () => saved = true;
            (model.HoldWhen, model.Reached) = (_ => saved, stopping.Cancel);
            await processor.RunAsync(job.Id, stopping.Token);
            Verify.That((await Row(job.Id)).Status == "Completed" && await Draft(job) is not null, "after the last attempt a saved lesson without its questions is still delivered, never lost");
        }

        // The real background service, stopped during a database read.
        {
            var job = await NewJob();
            var (chargesBefore, draftsBefore) = (charges.Count, await Drafts());
            AiJobWorker Worker() => new(processor, services.GetRequiredService<AiJobSignal>(), services.GetRequiredService<AiFeatureGate>(),
                services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiJobOptions>>(), Microsoft.Extensions.Logging.Abstractions.NullLogger<AiJobWorker>.Instance);
            sql.Hold(Chunks);
            var host = Worker();
            await host.StartAsync(default);
            await HeldOnServerAsync();
            await host.StopAsync(default);
            var row = await Row(job.Id);
            Verify.That(row is { Status: "Queued", ErrorCode: "Interrupted" } && charges.Count == chargesBefore, $"the background service stops during a database read and leaves the job in line ({row.Status}/{row.ErrorCode})");
            host = Worker();
            await host.StartAsync(default);
            for (var i = 0; i < 300 && !AiJobStatus.IsFinished((await Row(job.Id)).Status); i++) await Task.Delay(100);
            await host.StopAsync(default);
            Verify.That((await Row(job.Id)).Status == "Completed" && charges.Count == chargesBefore + 1 && await Drafts() == draftsBefore + 1, "the next start of the background service finishes it once");
        }
    }

    // ---- Student lessons -------------------------------------------------------------------------------------------------------

    private static async Task StudentAsync(TestWorld world, ServiceProvider services, SqlFault sql, Charges charges)
    {
        await world.ResetAiTablesAsync();
        var (_, subject, _, _, _) = await StudentAiLearningChecks.SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.StudentLearning, true, default));
        Task<T> Learning<T>(Func<StudentAiLearningService, Task<T>> work) => Run(services, s => work(s.GetRequiredService<StudentAiLearningService>()));
        async Task<Guid> Session(string topic = "force mass acceleration") => (await Learning(s => s.CreateAsync(world.Independent, subject, topic, "Smart", "en", default))).SessionId!.Value;
        async Task<LearningPage> Page(Guid id) => (await Learning(s => s.GetAsync(world.Independent, id, default)))!;
        async Task<Exception?> CancelWhileHeld(Func<StudentAiLearningService, CancellationToken, Task<LearningResult>> work)
        {
            using var stop = new CancellationTokenSource();
            var running = CaughtAsync(() => Learning(s => work(s, stop.Token)));
            await HeldOnServerAsync();
            stop.Cancel();
            return await running;
        }

        var id = await Session();
        var before = charges.Count;
        sql.Hold(Chunks);
        var error = await CancelWhileHeld((s, ct) => s.ExplainAsync(world.Independent, id, ct));
        Verify.That(error is OperationCanceledException && (await Page(id)).Session.Stage == "Discover" && charges.Count == before,
            $"a student request cancelled during a database read changes and charges nothing ({error?.GetType().Name ?? "no error"})");
        sql.Slow(UpdateSession);
        error = await CancelWhileHeld((s, ct) => s.ExplainAsync(world.Independent, id, ct));
        Verify.That(error is null && sql.Hits == 1 && (await Page(id)).State.Explanation is not null && charges.Count == before + 1,
            $"cancelled during its save, an explanation is saved and charged once (charges +{charges.Count - before})");

        id = await Session();
        before = charges.Count;
        sql.Fail(UpdateSession);
        error = await CaughtAsync(() => Learning(s => s.ExplainAsync(world.Independent, id, default)));
        Verify.That(error is DbUpdateException && charges.Count == before && (await Page(id)).Session.Stage == "Discover",
            $"an explanation that could not be saved is reported as a failure and not charged ({error?.GetType().Name}, charges +{charges.Count - before})");

        foreach (var (name, topic) in new[] { ("a personal lesson", "force mass acceleration"), ("the fallback explanation", "force mass acceleration LESSONFAIL") })
        {
            id = await Session(topic);
            before = charges.Count;
            sql.Slow(UpdateSession);
            error = await CancelWhileHeld((s, ct) => s.GenerateLessonAsync(world.Independent, id, "standard", ct));
            Verify.That(error is null && sql.Hits == 1 && (await Page(id)).State.Lesson is not null && charges.Count == before + 1,
                $"{name} cancelled during its save is complete and charged once (error {error?.GetType().Name ?? "none"}, charges +{charges.Count - before})");
        }
    }

    private static ServiceProvider Build(SqlFault sql, HeldModel model, Charges charges, string maxDuration = "00:01:00") =>
        TestWorld.BuildServices(true, new()
        {
            ["Orbit:Ai:Jobs:HeartbeatInterval"] = "00:00:00.200", ["Orbit:Ai:Jobs:StaleAfter"] = "00:00:20",
            ["Orbit:Ai:Jobs:MaxDuration"] = maxDuration, ["Orbit:Ai:Jobs:MaxOpenJobsPerUser"] = "10"
        }, services =>
        {
            Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(services, model);
            Replace<IAiUsageConfirmation>(services, charges);
            services.ConfigureDbContext<OrbitIdentityContext>(options => options.AddInterceptors(sql));
        });
}
