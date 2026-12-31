using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// AI Job service: background generation with idempotency, exactly-once results and charges, cancellation, time limits, recovery after
/// a crash, authorization and school isolation, for teacher lessons and student personal lessons. Every answer comes from the SCRIPTED
/// verification provider; these checks prove the job layer and its use of the existing workflows, not a real model's quality.
/// </summary>
internal static class AiJobChecks
{
    private sealed class ChargeLog : IAiUsageConfirmation
    {
        private int _count;
        public int Count => Volatile.Read(ref _count);
        public List<EducationalTask> Tasks { get; } = [];
        public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
        {
            lock (Tasks) Tasks.Add(task);
            Interlocked.Increment(ref _count);
            return Task.CompletedTask;
        }
    }

    private static readonly Dictionary<string, string?> FastJobs = new()
    {
        ["Orbit:Ai:Jobs:HeartbeatInterval"] = "00:00:00.200", ["Orbit:Ai:Jobs:StaleAfter"] = "00:00:01",
        ["Orbit:Ai:Jobs:MaxDuration"] = "00:01:00", ["Orbit:Ai:Jobs:MaxOpenJobsPerUser"] = "3"
    };

    public static async Task RunAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        Verify.Section("AI Job service: idempotency, exactly-once results and charges, cancel, timeout, recovery, authorization (scripted model)");
        var (lesson, _, _) = await SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        var charges = new ChargeLog();
        using var services = Build(true, charges, FastJobs);
        var processor = services.GetRequiredService<AiJobProcessor>();
        var teacher = TestWorld.SignedIn(world.TeacherA, "Teacher");
        var otherTeacher = TestWorld.SignedIn(world.TeacherA2, "Teacher");
        Task<T> J<T>(IServiceProvider root, Func<AiJobService, Task<T>> work) => Run(root, s => work(s.GetRequiredService<AiJobService>()));
        Task<AiJob> Row(Guid id) => Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().AsNoTracking().SingleAsync(x => x.Id == id));
        Task<int> Drafts() => Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().CountAsync());
        Task<bool> DraftExists(Guid id) => Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().AnyAsync(x => x.Id == id));
        Task Sql(string sql, params object[] args) => Run(world.Services, async s => { await s.GetRequiredService<OrbitIdentityContext>().Database.ExecuteSqlRawAsync(sql, args); return 0; });
        JsonElement Lesson(string trigger = "", string workflow = "Prepare") => JsonSerializer.SerializeToElement(new
        {
            nodeId = lesson, topic = ("force mass acceleration " + trigger).Trim(), language = "en", workflow, strategy = "coop", format = "docx"
        });
        Task<AiJobSubmitResult> Submit(System.Security.Claims.ClaimsPrincipal who, string key, JsonElement input, string kind = TeacherLessonJobHandler.KindName) =>
            J(services, s => s.SubmitAsync(who, kind, key, input, default));

        // ---- Submission and idempotency ----------------------------------------------------------------------------------------
        var first = await Submit(teacher, "lesson-key-0001", Lesson());
        var id1 = first.Job?.Id ?? Guid.Empty;
        Verify.That(first.Status == "Queued" && first.Job is { Status: "Queued", Progress: 0, ResultUrl: null, CanCancel: true },
            $"a teacher lesson job is queued (status {first.Status})");
        var again = await Submit(teacher, "lesson-key-0001", Lesson());
        Verify.That(again.Status == "Existing" && again.Job?.Id == id1, "the same idempotency key and input return the SAME job (double click, resent form)");
        Verify.That((await Submit(teacher, "lesson-key-0001", Lesson("other"))).Status == "KeyReused",
            "the same key with different input is refused instead of returning an unrelated job");
        Verify.That((await Submit(teacher, "x", Lesson())).Status == "InvalidKey" && (await Submit(teacher, "lesson-key-0002", Lesson(), "Video")).Status == "UnknownKind" &&
            (await Submit(teacher, "lesson-key-0003", JsonSerializer.SerializeToElement(new { topic = "x" }))).Status == "Invalid",
            "a missing or malformed key, an unknown kind and invalid input are refused");
        var view = JsonSerializer.Serialize(first.Job);
        Verify.That(!view.Contains("force mass", StringComparison.OrdinalIgnoreCase) && !view.Contains("InputJson") && !view.Contains("IdempotencyKey"),
            "the status view never contains the job's input or key");

        // Eight simultaneous submissions with one new key: the unique index lets exactly one row in, and all eight get that job.
        var burst = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Submit(teacher, "lesson-key-burst", Lesson())));
        var burstRows = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().CountAsync(x => x.IdempotencyKey == "lesson-key-burst"));
        Verify.That(burstRows == 1 && burst.Select(r => r.Job?.Id).Distinct().Count() == 1 && burst.All(r => r.Status is "Queued" or "Existing"),
            $"8 concurrent submissions with one key create exactly one job (rows {burstRows}, statuses {string.Join(",", burst.Select(r => r.Status).Distinct())})");
        var idBurst = burst[0].Job!.Id;

        // ---- Authorization and isolation ---------------------------------------------------------------------------------------
        var student = TestWorld.SignedIn(world.StudentA, "Student");
        Verify.That((await Submit(student, "student-key-001", Lesson())).Status == "NotFound", "a student cannot submit a teacher lesson job");
        Verify.That(await J(services, s => s.GetAsync(otherTeacher, id1, default)) is null &&
                    (await J(services, s => s.CancelAsync(otherTeacher, id1, default))).Status == "NotFound" &&
                    (await J(services, s => s.RetryAsync(otherTeacher, id1, default))).Status == "NotFound" &&
                    (await J(services, s => s.ListAsync(otherTeacher, default))).All(x => x.Id != id1) &&
                    await J(services, s => s.GetAsync(TestWorld.SignedIn(world.TeacherA, "Student"), id1, default)) is null,
            "another teacher (or the owner under another role) cannot see, cancel, retry or list the job: 404");

        // ---- Exactly-once run --------------------------------------------------------------------------------------------------
        var (chargesBefore, draftsBefore) = (charges.Count, await Drafts());
        var claims = await Task.WhenAll(processor.RunAsync(id1, default), processor.RunAsync(id1, default));
        var done = await Row(id1);
        Verify.That(claims.Count(x => x) == 1, "two workers racing for the same job: exactly one claims it");
        Verify.That(done is { Status: "Completed", Progress: 100, Stage: "Done", Attempt: 1, Outcome: "Ok" } && await DraftExists(done.ResultId) &&
                    await Drafts() == draftsBefore + 1 && charges.Count == chargesBefore + 1,
            $"the job completes with ONE draft under its pre-chosen id and ONE charge (status {done.Status}, charges +{charges.Count - chargesBefore})");
        Verify.That(!await processor.RunAsync(id1, default) && charges.Count == chargesBefore + 1 &&
                    (await Submit(teacher, "lesson-key-0001", Lesson())) is { Status: "Existing", Job.Status: "Completed" },
            "running or submitting a finished job again does nothing and charges nothing");
        var doneView = await J(services, s => s.GetAsync(teacher, id1, default));
        Verify.That(doneView?.ResultUrl == $"/teacher/ai-studio/{done.ResultId}" && doneView.CanRetry == false && doneView.CanCancel == false,
            "a completed job links to its draft and can be neither cancelled nor retried");
        await processor.RunAsync(idBurst, default);

        // ---- Recovery after a crash --------------------------------------------------------------------------------------------
        // (a) The process died AFTER the draft was saved and charged, BEFORE the job row was updated.
        var savedCrash = (await Submit(teacher, "lesson-key-crash1", Lesson())).Job!.Id;
        var savedRow = await Row(savedCrash);
        await Studio(services, s => s.GenerateAsync(world.Teacher, JsonSerializer.Deserialize<TeacherStudioInput>(savedRow.InputJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!,
            default, savedRow.ResultId));
        await Sql("UPDATE ai.AiJobs SET Status='Running', Attempt=1, HeartbeatAt=DATEADD(MINUTE,-10,SYSDATETIMEOFFSET()) WHERE Id={0}", savedCrash);
        var (chargesCrash, draftsCrash) = (charges.Count, await Drafts());
        await processor.RecoverAsync(default);
        Verify.That((await Row(savedCrash)).Status == "Completed" && charges.Count == chargesCrash && await Drafts() == draftsCrash,
            "a crash after saving: recovery finds the saved draft and completes the job without running or charging again");
        // (b) The process died before anything was saved: the job is queued again and runs once.
        var lostCrash = (await Submit(teacher, "lesson-key-crash2", Lesson())).Job!.Id;
        await Sql("UPDATE ai.AiJobs SET Status='Running', Attempt=1, HeartbeatAt=DATEADD(MINUTE,-10,SYSDATETIMEOFFSET()) WHERE Id={0}", lostCrash);
        await processor.RecoverAsync(default);
        var requeued = await Row(lostCrash);
        var chargesLost = charges.Count;
        await processor.RunAsync(lostCrash, default);
        var rerun = await Row(lostCrash);
        Verify.That(requeued is { Status: "Queued", ErrorCode: "Interrupted" } && rerun is { Status: "Completed", Attempt: 2 } && charges.Count == chargesLost + 1,
            $"a crash before saving: recovery queues the job again, the next run completes it and charges once ({requeued.Status} -> {rerun.Status}, attempt {rerun.Attempt})");
        // (c) A job with a fresh heartbeat belongs to a live worker and is left alone; one out of attempts fails for good.
        var live = (await Submit(teacher, "lesson-key-live1", Lesson())).Job!.Id;
        await Sql("UPDATE ai.AiJobs SET Status='Running', Attempt=1, HeartbeatAt=SYSDATETIMEOFFSET() WHERE Id={0}", live);
        await processor.RecoverAsync(default);
        var stillRunning = (await Row(live)).Status;
        await Sql("UPDATE ai.AiJobs SET Attempt=MaxAttempts, HeartbeatAt=DATEADD(MINUTE,-10,SYSDATETIMEOFFSET()) WHERE Id={0}", live);
        await processor.RecoverAsync(default);
        var exhausted = await Row(live);
        Verify.That(stillRunning == "Running" && exhausted is { Status: "Failed", ErrorCode: "Interrupted" } &&
                    (await J(services, s => s.GetAsync(teacher, live, default)))?.CanRetry == false,
            "recovery leaves a live job alone; a stale job with no attempts left fails (Interrupted) and cannot be retried");

        // ---- Cancellation ------------------------------------------------------------------------------------------------------
        var queuedCancel = (await Submit(teacher, "lesson-key-cancel1", Lesson())).Job!.Id;
        var cancelled = await J(services, s => s.CancelAsync(teacher, queuedCancel, default));
        Verify.That(cancelled.Job?.Status == "Cancelled" && !await processor.RunAsync(queuedCancel, default),
            "a queued job is cancelled at once and is never run");
        var retried = await J(services, s => s.RetryAsync(teacher, queuedCancel, default));
        Verify.That(retried is { Status: "Queued", Job.Status: "Queued" }, "a cancelled job can be queued again by its owner");
        await J(services, s => s.CancelAsync(teacher, queuedCancel, default));

        var slow = (await Submit(teacher, "lesson-key-slow01", Lesson("SLOWWORD"))).Job!.Id;
        var slowRow = await Row(slow);
        var chargesSlow = charges.Count;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var running = processor.RunAsync(slow, default);
        for (var i = 0; i < 50 && (await Row(slow)).Status != "Running"; i++) await Task.Delay(100);
        await J(services, s => s.CancelAsync(teacher, slow, default));
        await running;
        watch.Stop();
        var stopped = await Row(slow);
        Verify.That(stopped is { Status: "Cancelled", ErrorCode: "Cancelled" } && watch.Elapsed < TimeSpan.FromSeconds(6) &&
                    charges.Count == chargesSlow && !await DraftExists(slowRow.ResultId),
            $"a running job stops at its next heartbeat when cancelled: no draft, no charge ({stopped.Status} after {watch.Elapsed.TotalSeconds:0.0} s)");

        // ---- Time limit --------------------------------------------------------------------------------------------------------
        using (var shortLimit = Build(true, charges, new(FastJobs) { ["Orbit:Ai:Jobs:MaxDuration"] = "00:00:01" }))
        {
            var timed = (await J(shortLimit, s => s.SubmitAsync(teacher, TeacherLessonJobHandler.KindName, "lesson-key-time01", Lesson("SLOWWORD"), default))).Job!.Id;
            var chargesTimed = charges.Count;
            await shortLimit.GetRequiredService<AiJobProcessor>().RunAsync(timed, default);
            var timedOut = await Row(timed);
            var timedView = await J(shortLimit, s => s.GetAsync(teacher, timed, default));
            Verify.That(timedOut is { Status: "Failed", ErrorCode: "Timeout" } && timedView?.CanRetry == true && charges.Count == chargesTimed &&
                        !await DraftExists(timedOut.ResultId),
                $"a job over its time limit stops and fails as Timeout (retryable), uncharged (status {timedOut.Status}/{timedOut.ErrorCode})");
            var again2 = await J(shortLimit, s => s.RetryAsync(teacher, timed, default));
            Verify.That(again2.Status == "Queued", "a timed-out job can be retried (same job, same result id)");
            await J(shortLimit, s => s.CancelAsync(teacher, timed, default));
        }

        // ---- A refused generation and a changed owner --------------------------------------------------------------------------
        var refused = (await Submit(teacher, "lesson-key-refuse", Lesson("UNSUPPORTED"))).Job!.Id;
        var chargesRefused = charges.Count;
        await processor.RunAsync(refused, default);
        var refusedRow = await Row(refused);
        Verify.That(refusedRow is { Status: "Failed", Outcome: "Rejected" } && charges.Count == chargesRefused && !await DraftExists(refusedRow.ResultId),
            $"verification still applies inside a job: an unsupported claim is refused, nothing saved or charged (outcome {refusedRow.Outcome})");

        var otherJob = (await Submit(otherTeacher, "other-key-00001", Lesson())).Job!.Id;
        await Sql("UPDATE dbo.AspNetUsers SET AccountStatus='Suspended' WHERE Id={0}", world.TeacherA2);
        var chargesAccess = charges.Count;
        try { await processor.RunAsync(otherJob, default); }
        finally { await Sql("UPDATE dbo.AspNetUsers SET AccountStatus='Active' WHERE Id={0}", world.TeacherA2); }
        var accessRow = await Row(otherJob);
        Verify.That(accessRow is { Status: "Failed", ErrorCode: "AccessChanged" } && charges.Count == chargesAccess &&
                    (await J(services, s => s.GetAsync(otherTeacher, otherJob, default)))?.CanRetry == false,
            "an owner whose account was suspended after submitting gets nothing: the job fails closed (AccessChanged), not retryable");

        var schoolJob = (await Submit(teacher, "lesson-key-school", Lesson())).Job!.Id;
        await Sql("UPDATE ai.AiJobs SET SchoolId={0} WHERE Id={1}", world.SchoolB, schoolJob);
        await processor.RunAsync(schoolJob, default);
        Verify.That((await Row(schoolJob)) is { Status: "Failed", ErrorCode: "AccessChanged" },
            "school isolation: a job whose owner is no longer in the school it was submitted for fails closed");

        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, false, default));
        var switchedOff = await Submit(teacher, "lesson-key-off001", Lesson());
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        Verify.That(switchedOff.Status == "NotFound", "with the feature switched off, submitting answers as if the endpoint did not exist");

        // Master switch off: nothing is claimed, the job waits and is not lost.
        var waiting = (await Submit(teacher, "lesson-key-wait01", Lesson())).Job!.Id;
        using (var aiOff = Build(false, charges, FastJobs))
        {
            Verify.That(!await aiOff.GetRequiredService<AiJobProcessor>().RunAsync(waiting, default) && (await Row(waiting)).Status == "Queued" &&
                        (await J(aiOff, s => s.SubmitAsync(teacher, TeacherLessonJobHandler.KindName, "lesson-key-off002", Lesson(), default))).Status == "NotFound",
                "with AI switched off nothing is claimed (the job stays Queued) and nothing can be submitted");
        }

        // ---- Per-person limit --------------------------------------------------------------------------------------------------
        var openNow = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>()
            .CountAsync(x => x.OwnerUserId == world.TeacherA && (x.Status == "Queued" || x.Status == "Running")));
        var fill = new List<string>();
        for (var i = openNow; i < 3; i++) fill.Add((await Submit(teacher, $"lesson-key-fill{i}", Lesson())).Status);
        Verify.That(fill.All(s => s == "Queued") && (await Submit(teacher, "lesson-key-over01", Lesson())).Status == "Limit",
            "a person with 3 open jobs must wait for one to finish before submitting another");
        foreach (var job in await J(services, s => s.ListAsync(teacher, default)))
            if (job.Status is "Queued" or "Running") await J(services, s => s.CancelAsync(teacher, job.Id, default));

        // ---- Retention ---------------------------------------------------------------------------------------------------------
        await Sql("UPDATE ai.AiJobs SET FinishedAt=DATEADD(DAY,-40,SYSDATETIMEOFFSET()) WHERE Id={0}", id1);
        await processor.RecoverAsync(default);
        Verify.That(!await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().AnyAsync(x => x.Id == id1)) && await DraftExists(done.ResultId),
            "finished jobs are deleted after the retention period; the draft they created stays");

        // ---- The real background worker across an application restart ----------------------------------------------------------
        AiJobWorker NewWorker() => new(processor, services.GetRequiredService<AiJobSignal>(), services.GetRequiredService<AiFeatureGate>(),
            services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiJobOptions>>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AiJobWorker>.Instance);
        var restartJob = (await Submit(teacher, "lesson-key-restart", Lesson("SLOWWORD"))).Job!.Id;
        var restartRow = await Row(restartJob);
        var chargesRestart = charges.Count;
        var firstHost = NewWorker();
        await firstHost.StartAsync(default);
        for (var i = 0; i < 50 && (await Row(restartJob)).Stage != "Generating"; i++) await Task.Delay(100);   // claimed is not yet mid-generation
        await firstHost.StopAsync(default);          // the application shuts down while the model is still answering
        var afterStop = await Row(restartJob);
        Verify.That(afterStop is { Status: "Queued", ErrorCode: "Interrupted" } && charges.Count == chargesRestart && !await DraftExists(restartRow.ResultId),
            $"shutting down mid-generation puts the job back in line: nothing saved, nothing charged ({afterStop.Status}/{afterStop.ErrorCode})" + (afterStop.Status == "Failed" ? " " + ErrorLog.Last : ""));
        var secondHost = NewWorker();
        await secondHost.StartAsync(default);        // the application starts again
        for (var i = 0; i < 200 && !AiJobStatus.IsFinished((await Row(restartJob)).Status); i++) await Task.Delay(100);
        await secondHost.StopAsync(default);
        var afterRestart = await Row(restartJob);
        Verify.That(afterRestart is { Status: "Completed", Attempt: 2 } && await DraftExists(restartRow.ResultId) && charges.Count == chargesRestart + 1,
            $"after the restart the worker finishes the job once: one draft, one charge ({afterRestart.Status}, attempt {afterRestart.Attempt})");

        // ---- Charges ----------------------------------------------------------------------------------------------------------
        Verify.That(charges.Tasks.All(t => t == EducationalTask.TeacherLessonPlan),
            $"every teacher job charge is one TeacherLessonPlan use ({charges.Count} charges for {charges.Count} saved drafts)");

        await StudentJobsAsync(world);
        ControllerChecks();
        await MigrationChecksAsync();
    }

    /// <summary>
    /// The migration on its own throw-away database in the dedicated test instance: the whole chain applies, AiJobs is purely additive
    /// (rolling it back removes only that table), and applying it again restores it. Never runs against ORBIT_Development.
    /// </summary>
    private static async Task MigrationChecksAsync()
    {
        await using var db = TestWorld.CreateUpgradeContext();
        try
        {
            await db.Database.EnsureDeletedAsync();
            var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(db);
            var all = db.Database.GetMigrations().ToList();
            var jobs = all.Single(name => name.EndsWith("_AiJobs"));
            Task<List<string>> Tables() => db.Database.SqlQueryRaw<string>(
                "SELECT TABLE_SCHEMA + '.' + TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES ORDER BY 1").ToListAsync();
            // Each additive migration on its own: rolling back to the migration before it removes only its table, re-applying restores it.
            async Task Additive(string migration, params string[] tables)
            {
                var previousOfIt = all[all.IndexOf(migration) - 1];
                await migrator.MigrateAsync(migration);
                var with = await Tables();
                await migrator.MigrateAsync(previousOfIt);
                var without = await Tables();
                await migrator.MigrateAsync(migration);
                var again = await Tables();
                Verify.That(with.Except(without).ToHashSet().SetEquals(tables) && !without.Except(with).Any() && again.SequenceEqual(with),
                    $"the {migration[15..]} migration is purely additive: rollback removes only {string.Join(", ", tables)}, re-applying restores it ({with.Count} tables)");
            }
            await Additive(jobs, "ai.AiJobs");
            var quizzes = all.Single(name => name.EndsWith("_LearningQuizAttempts"));
            Verify.That(all.IndexOf(quizzes) == all.IndexOf(jobs) + 1, "LearningQuizAttempts comes right after AiJobs");
            await Additive(quizzes, "ai.LearningQuizAttempts");
            var conversations = all.Single(name => name.EndsWith("_ChatConversations"));
            Verify.That(all.IndexOf(conversations) == all.IndexOf(quizzes) + 1, "ChatConversations comes right after LearningQuizAttempts");
            await Additive(conversations, "ai.ChatConversations");
            var photos = all.Single(name => name.EndsWith("_ProfilePhotoAndTitle"));
            Verify.That(all.IndexOf(photos) == all.IndexOf(conversations) + 1, "ProfilePhotoAndTitle comes right after ChatConversations");
            await Additive(photos, "dbo.UserPhotos");
            var schools = all.Single(name => name.EndsWith("_SchoolApplicationVerification"));
            Verify.That(all.IndexOf(schools) == all.IndexOf(photos) + 1, "SchoolApplicationVerification comes right after ProfilePhotoAndTitle");
            await Additive(schools, "dbo.SchoolApplications", "dbo.SchoolApplicationDocuments", "dbo.SchoolInformationRequests");
            var classrooms = all.Single(name => name.EndsWith("_SmartClassrooms"));
            Verify.That(all.IndexOf(classrooms) == all.IndexOf(schools) + 1, "SmartClassrooms comes right after SchoolApplicationVerification");
            await Additive(classrooms, "dbo.ChannelTopics", "dbo.ChannelPostSettings", "dbo.AssignmentSettings", "dbo.SubmissionAnswerSets", "dbo.EducationalVideos", "dbo.EducationalVideoChannels", "dbo.EducationalVideoFiles",
                "ai.ContentEmbeddings", "ai.ContentSuggestions");
            var laboratory = all.Single(name => name.EndsWith("_LabExperiments"));
            Verify.That(all[^1] == laboratory && all.IndexOf(laboratory) == all.IndexOf(classrooms) + 1, "LabExperiments is the newest migration, right after SmartClassrooms");
            await Additive(laboratory, "dbo.LabExperimentSessions", "dbo.LabMeasurements");
            await migrator.MigrateAsync();
            Verify.That(!(await db.Database.GetPendingMigrationsAsync()).Any(), "the whole chain is applied again afterwards");
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();   // the throw-away database never outlives the check
        }
    }

    /// <summary>Student personal lessons as jobs: owner-only sessions, one open job per session, one charge.</summary>
    private static async Task StudentJobsAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        var (_, subject, _, _, _) = await StudentAiLearningChecks.SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.StudentLearning, true, default));
        var charges = new ChargeLog();
        using var services = Build(true, charges, FastJobs);
        var processor = services.GetRequiredService<AiJobProcessor>();
        var me = TestWorld.SignedIn(world.IndependentStudent, "Student");
        var other = TestWorld.SignedIn(world.StudentA, "Student");
        Task<T> J<T>(Func<AiJobService, Task<T>> work) => Run(services, s => work(s.GetRequiredService<AiJobService>()));
        Task<LearningResult> NewSession() =>
            Run(services, s => s.GetRequiredService<StudentAiLearningService>().CreateAsync(world.Independent, subject, "force mass acceleration", "Smart", "en", default));

        // The test world gives students their role only as a login claim. A job rebuilds the owner from the DATABASE, so a student
        // whose account has no stored Student role is refused when the job runs, whatever the submitting request claimed.
        var unproven = (await NewSession()).SessionId ?? Guid.Empty;
        var refusedJob = (await J(s => s.SubmitAsync(me, StudentLessonJobHandler.KindName, "student-key-noro1",
            JsonSerializer.SerializeToElement(new { sessionId = unproven, length = "standard" }), default))).Job!.Id;
        await processor.RunAsync(refusedJob, default);
        Verify.That((await J(s => s.GetAsync(me, refusedJob, default)))?.ErrorCode == "AccessChanged" && charges.Count == 0,
            "the run-time identity comes from the database: a role only claimed by the request is not enough (fails closed, uncharged)");

        // Store the Student role for this student for the rest of this section only (removed again at the end).
        var (roleId, roleCreated) = await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var role = await db.Roles.SingleOrDefaultAsync(r => r.Name == "Student");
            var created = role is null;
            role ??= new Microsoft.AspNetCore.Identity.IdentityRole<Guid>("Student")
                { Id = Guid.NewGuid(), NormalizedName = "STUDENT", ConcurrencyStamp = Guid.NewGuid().ToString("N") };
            if (created) db.Roles.Add(role);
            db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<Guid> { UserId = world.IndependentStudent, RoleId = role.Id });
            await db.SaveChangesAsync();
            return (role.Id, created);
        });
        try { await StudentLessonJobAsync(world, services, processor, charges, me, other, await NewSession()); }
        finally
        {
            await Run(world.Services, async s =>
            {
                var db = s.GetRequiredService<OrbitIdentityContext>();
                await db.UserRoles.Where(x => x.UserId == world.IndependentStudent && x.RoleId == roleId).ExecuteDeleteAsync();
                if (roleCreated) await db.Roles.Where(x => x.Id == roleId).ExecuteDeleteAsync();
                return 0;
            });
        }
    }

    private static async Task StudentLessonJobAsync(TestWorld world, ServiceProvider services, AiJobProcessor processor, ChargeLog charges,
        System.Security.Claims.ClaimsPrincipal me, System.Security.Claims.ClaimsPrincipal other, LearningResult created)
    {
        Task<T> J<T>(Func<AiJobService, Task<T>> work) => Run(services, s => work(s.GetRequiredService<AiJobService>()));
        var session = created.SessionId ?? Guid.Empty;
        var input = JsonSerializer.SerializeToElement(new { sessionId = session, length = "standard" });

        Verify.That((await J(s => s.SubmitAsync(other, StudentLessonJobHandler.KindName, "student-key-x01", input, default))).Status == "NotFound",
            "another student cannot submit a lesson job for someone else's session");
        var job = await J(s => s.SubmitAsync(me, StudentLessonJobHandler.KindName, "student-key-001", input, default));
        var second = await J(s => s.SubmitAsync(me, StudentLessonJobHandler.KindName, "student-key-002", input, default));
        Verify.That(job.Status == "Queued" && second.Status == "AlreadyRunning" && second.Job?.Id == job.Job?.Id,
            $"one open job per session: a second request (another key) gets the job that is already waiting ({second.Status})");
        await processor.RunAsync(job.Job!.Id, default);
        var view = await J(s => s.GetAsync(me, job.Job.Id, default));
        var page = await Run(services, s => s.GetRequiredService<StudentAiLearningService>().GetAsync(world.Independent, session, default));
        Verify.That(view is { Status: "Completed" } && view.ResultUrl == $"/student/ai-learning/{session}" &&
                    page?.State.Lesson is { IsStructured: true } && charges.Count == 1 && charges.Tasks.Single() == EducationalTask.Explain,
            $"the student lesson job completes: structured lesson saved in the session, charged once as Explain (charges {charges.Count}, " +
            $"job {view?.Status}/{view?.ErrorCode}/{view?.Outcome}, session {created.Status})");
        Verify.That(await J(s => s.GetAsync(other, job.Job.Id, default)) is null, "another student cannot see the job");
        Verify.That((await J(s => s.SubmitAsync(me, StudentLessonJobHandler.KindName, "student-key-003", input, default))).Status == "Invalid",
            "a session that already has its lesson cannot get a second generation job");
    }

    private static void ControllerChecks()
    {
        var controller = typeof(AiJobsController);
        var roles = controller.GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Roles).ToList();
        Verify.That(roles.Contains("Teacher,Student") && controller.GetCustomAttributes<AutoValidateAntiforgeryTokenAttribute>().Any() &&
                    controller.GetCustomAttributes<RouteAttribute>().Any(r => r.Template == "ai/jobs"),
            "the job endpoints are teacher/student only, anti-forgery protected, under ai/jobs");
        Verify.That(new[] { "Submit", "Retry" }.All(name => controller.GetMethod(name)!.GetCustomAttributes<EnableRateLimitingAttribute>().Any(a => a.PolicyName == "ai-chat")) &&
                    controller.GetMethod("Submit")!.GetCustomAttributes<RequestSizeLimitAttribute>().Any(),
            "starting and retrying a job are rate limited per person, and the request size is limited");
    }

    private static ServiceProvider Build(bool aiEnabled, ChargeLog charges, Dictionary<string, string?> settings) =>
        TestWorld.BuildServices(aiEnabled, settings, s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(s, new ScriptedChatProvider());
            Replace<IAiUsageConfirmation>(s, charges);
            s.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(new ErrorLog());
        });

    /// <summary>Keeps the last logged exception, so a job that failed unexpectedly says why in the check's own text.</summary>
    private sealed class ErrorLog : Microsoft.Extensions.Logging.ILoggerProvider, Microsoft.Extensions.Logging.ILogger
    {
        public static Exception? Last;
        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => level >= Microsoft.Extensions.Logging.LogLevel.Error;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Last = level >= Microsoft.Extensions.Logging.LogLevel.Error ? exception ?? Last : Last;
        public void Dispose() { }
    }
}
