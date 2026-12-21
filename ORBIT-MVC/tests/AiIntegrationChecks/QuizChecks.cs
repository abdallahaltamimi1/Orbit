using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Ai.Rag;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// AI interactive quizzes of a personal lesson (scripted model, isolated database with the LearningQuizAttempts migration): generation
/// through the AI job, key verification leaving out a wrong key, keys hidden before submission, server-side grading with explanations and
/// evidence, attempts stored for later analysis, retakes and new quizzes, ownership, no charge for a failed quiz, cascade on deletion.
/// </summary>
internal static class QuizChecks
{
    private sealed class ChargeLog : IAiUsageConfirmation
    {
        public List<EducationalTask> Tasks { get; } = [];
        public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
        {
            lock (Tasks) Tasks.Add(task);
            return Task.CompletedTask;
        }
    }

    public static async Task RunAsync(TestWorld world)
    {
        Verify.Section("AI quizzes: verified keys, hidden answers, server grading, attempts, retakes, ownership, no charge on failure (scripted model)");
        ParserChecks();
        await world.ResetAiTablesAsync();
        var (_, subject, _, _, _) = await StudentAiLearningChecks.SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.StudentLearning, true, default));
        var charges = new ChargeLog();
        using var services = TestWorld.BuildServices(true, new() { ["Orbit:Ai:Jobs:MaxDuration"] = "00:05:00", [StudentQuizSwitch.Key] = "true" }, s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(s, new ScriptedChatProvider());
            Replace<IAiUsageConfirmation>(s, charges);
        });
        Task<T> L<T>(Func<StudentAiLearningService, Task<T>> work) => Run(services, s => work(s.GetRequiredService<StudentAiLearningService>()));
        Task<T> J<T>(Func<AiJobService, Task<T>> work) => Run(services, s => work(s.GetRequiredService<AiJobService>()));
        Task<AiJob> Row(Guid jobId) => Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().AsNoTracking().SingleAsync(x => x.Id == jobId));
        Task<List<LearningQuizAttempt>> Attempts(Guid session) =>
            Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<LearningQuizAttempt>().AsNoTracking().Where(x => x.SessionId == session).ToListAsync());

        var me = world.Independent;                                   // an independent student (no school)
        var claims = TestWorld.SignedIn(world.IndependentStudent, "Student");
        var lesson = await L(s => s.StartLessonAsync(me, subject, "force mass acceleration", "Smart", "en", "short", default));
        if (lesson.SessionId is not { } id) { Verify.That(false, $"a lesson is created for the quiz checks ({lesson.Status})"); return; }
        var role = await GrantStudentRole(world);
        try
        {
            // ---- Generation through the AI job --------------------------------------------------------------------------------------
            charges.Tasks.Clear();
            var input = JsonSerializer.SerializeToElement(new { sessionId = id });
            var submitted = await J(s => s.SubmitAsync(claims, StudentQuizJobHandler.KindName, "quiz-key-0001", input, default));
            await services.GetRequiredService<AiJobProcessor>().RunAsync(submitted.Job!.Id, default);
            var job = await Row(submitted.Job.Id);
            var view = await L(s => s.GetQuizAsync(me, id, default));
            Verify.That(job is { Status: "Completed", Outcome: "QuizReady" } && view is { Requested: 5, Available: 5, Number: 1 } &&
                        view.QuizId == job.ResultId.ToString("N"),
                $"a quiz is made through the AI job with five verified questions, its id fixed by the job ({job.Status}/{job.Outcome}, {view?.Available} of {view?.Requested})");
            Verify.That(view is not null && view.Questions.Select(q => q.Kind).Distinct().OrderBy(k => k).SequenceEqual(["mcq", "num", "tf"]) &&
                        view.Questions.All(q => !q.Prompt.StartsWith("Acceleration is measured in")),
                "multiple-choice, true/false and numerical questions are kept; the question with a wrong key is left out");
            Verify.That(charges.Tasks.SequenceEqual([EducationalTask.PracticeQuestions]),
                $"the saved quiz is charged exactly once ({string.Join(",", charges.Tasks)})");
            var json = JsonSerializer.Serialize(view);
            Verify.That(!json.Contains("\"Key\"") && !json.Contains("Evidence") && !json.Contains("Explanation") && !json.Contains("3 m/s") &&
                        !json.Contains("The unit of force is the newton"),
                "before submission the quiz has prompts and options only: no keys, explanations or evidence");
            Verify.That((await L(s => s.GenerateQuizAsync(me, id, job.ResultId, default))).Status == "QuizReady" && charges.Tasks.Count == 1 &&
                        (await L(s => s.GetQuizAsync(me, id, default)))!.Number == 1,
                "running the same job again (recovery) does not make or charge a second quiz");

            // ---- Taking the quiz -------------------------------------------------------------------------------------------------------
            var quizId = view!.QuizId;
            string Correct(QuizViewQuestion q) => q.Kind switch
            {
                "mcq" => q.Prompt.StartsWith("Force is measured") ? "1" : "1",
                "tf" => q.Prompt == "Mass is measured in kilograms" ? "true" : "false",
                _ => "3"   // a bare number is read in the key's unit (m/s²)
            };
            Verify.That((await L(s => s.StartQuizAttemptAsync(me, id, quizId, default))).Status == "Ok", "the student starts an attempt");
            var (status1, best) = await L(s => s.SubmitQuizAsync(me, id, quizId, view.Questions.ToDictionary(q => q.Id, q => (string?)Correct(q)), default));
            Verify.That(status1 == "Ok" && best is { Score: 5, Total: 5, AttemptNumber: 1 } &&
                        best.Questions.All(q => q.Correct && q.Evidence.Quote.Length > 0 && q.Evidence.SourceTitle == "Approved physics"),
                $"all-correct answers score 5/5 and each result shows the source passage that confirms it ({status1}, {best?.Score}/{best?.Total})");
            Verify.That(best!.Questions.Single(q => q.Kind == "num") is { CorrectAnswer: "3 m/s²", Relation: "F = m a" } &&
                        best.Questions.Single(q => q.Prompt == "Force is measured in kilograms").Corrected == "Force is measured in newtons",
                "feedback includes the computed relation of a numerical question and the corrected version of a false statement");

            var wrong = view.Questions.ToDictionary(q => q.Id, q => (string?)(q.Kind switch { "mcq" => "2", "tf" => Correct(q) == "true" ? "false" : "true", _ => "3 kg" }));
            wrong[view.Questions.First(q => q.Kind == "mcq").Id] = null;   // one question left unanswered
            var (status2, retake) = await L(s => s.SubmitQuizAsync(me, id, quizId, wrong, default));
            Verify.That(status2 == "Ok" && retake is { Score: 0, Total: 5, AttemptNumber: 2 } && retake.Questions.Any(q => q.Given is null && !q.Correct),
                $"a retake is graded on the server: wrong, unanswered and wrong-unit answers score 0 ({retake?.Score}/{retake?.Total})");
            var stored = await Attempts(id);
            var questions = JsonSerializer.Deserialize<List<QuizAttemptQuestion>>(stored.OrderBy(a => a.AttemptNumber).First().QuestionsJson,
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Verify.That(stored.Count == 2 && stored.All(a => a.StudentUserId == world.IndependentStudent && a.SchoolId == null && a.QuizId == quizId &&
                            a.CurriculumNodeId != Guid.Empty && a.SubjectCode.Length > 0 && a.SubmittedAt >= a.StartedAt && a.Language == "en") &&
                        questions.Count == 5 && questions.All(q => q.Kind is "mcq" or "tf" or "num" && q.Correct),
                "each attempt is stored with student, lesson, curriculum topic, subject, language, score, timestamps and per-question types and results");
            Verify.That((await L(s => s.SubmitQuizAsync(me, id, quizId, new Dictionary<string, string?> { ["not-a-question"] = "1" }, default))).Item1 == "Invalid" &&
                        (await L(s => s.SubmitQuizAsync(me, id, quizId, new Dictionary<string, string?> { [view.Questions[0].Id] = new string('9', 200) }, default))).Item1 == "Invalid",
                "answers to unknown questions or over-long answers are refused");
            var history = await L(s => s.QuizHistoryAsync(me, id, default));
            Verify.That(history is { Count: 2 } && history[0].AttemptNumber == 2, "the student sees their attempt history, newest first");

            // ---- Ownership ----------------------------------------------------------------------------------------------------------
            var schoolStudent = world.Student;
            Verify.That(await L(s => s.GetQuizAsync(schoolStudent, id, default)) is null &&
                        (await L(s => s.SubmitQuizAsync(schoolStudent, id, quizId, new Dictionary<string, string?>(), default))).Item1 == "NotFound" &&
                        await L(s => s.QuizHistoryAsync(schoolStudent, id, default)) is null &&
                        (await J(s => s.SubmitAsync(TestWorld.SignedIn(world.StudentA, "Student"), StudentQuizJobHandler.KindName, "quiz-key-other", input, default))).Job is null,
                "another student can neither see, answer, read the history of, nor request a quiz for this lesson");
            Verify.That((await J(s => s.SubmitAsync(TestWorld.SignedIn(world.TeacherA, "Teacher"), StudentQuizJobHandler.KindName, "quiz-key-teach", input, default))).Job is null,
                "a teacher cannot request a student's quiz");
            using (var off = TestWorld.BuildServices(true))   // the StudentQuizzes switch is not configured: the default
            {
                await using var scope = off.CreateAsyncScope();
                var refused = await scope.ServiceProvider.GetRequiredService<AiJobService>().SubmitAsync(claims, StudentQuizJobHandler.KindName, "quiz-key-off", input, default);
                var controller = ActivatorUtilities.CreateInstance<Orbit.Web.Controllers.StudentAiQuizController>(scope.ServiceProvider);
                controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = claims } };
                Verify.That(refused.Job is null && await controller.Current(id, default) is Microsoft.AspNetCore.Mvc.NotFoundResult,
                    "unfinished quizzes are off by default: without the StudentQuizzes switch the job is refused and the quiz API answers 404");
            }

            // ---- A new quiz ---------------------------------------------------------------------------------------------------------
            var second = await J(s => s.SubmitAsync(claims, StudentQuizJobHandler.KindName, "quiz-key-0002", input, default));
            await services.GetRequiredService<AiJobProcessor>().RunAsync(second.Job!.Id, default);
            var newView = await L(s => s.GetQuizAsync(me, id, default));
            Verify.That(newView is { Number: 2, Attempts: 0 } && newView.QuizId != quizId && (await Attempts(id)).Count == 2,
                "a new quiz replaces the current one (number 2, no attempts yet) and the earlier attempts are kept");

            // ---- Nothing verifiable: nothing saved, nothing charged -------------------------------------------------------------------
            var failing = await L(s => s.StartLessonAsync(me, subject, "force mass acceleration QUIZFAIL", "Smart", "en", "short", default));
            charges.Tasks.Clear();
            var failedJob = await J(s => s.SubmitAsync(claims, StudentQuizJobHandler.KindName, "quiz-key-fail", JsonSerializer.SerializeToElement(new { sessionId = failing.SessionId }), default));
            await services.GetRequiredService<AiJobProcessor>().RunAsync(failedJob.Job!.Id, default);
            var failed = await Row(failedJob.Job.Id);
            Verify.That(failed is { Status: "Failed", ErrorCode: "QuizUnconfirmed" } && await L(s => s.GetQuizAsync(me, failing.SessionId!.Value, default)) is null &&
                        charges.Tasks.Count == 0,
                $"when fewer than three questions can be verified, no quiz is saved and nothing is charged ({failed.Status}/{failed.ErrorCode})");

            // ---- Deleting the lesson deletes its quiz history ----------------------------------------------------------------------------
            Verify.That((await L(s => s.DeleteAsync(me, id, default))).Status == "Deleted" && (await Attempts(id)).Count == 0,
                "deleting a personal lesson deletes its quiz attempts");
        }
        finally { await RevokeStudentRole(world, role); }
        await world.ResetAiTablesAsync();
    }

    /// <summary>F6: exactly the extra-field layouts seen in real output are read; malformed or ambiguous lines are dropped.</summary>
    private static void ParserChecks()
    {
        var longest = new string('x', 200);   // the longest topic a session accepts
        Verify.That(StudentAiLearningService.QuizRequest(longest, "en").Length <= 2000 && StudentAiLearningService.QuizRequest(longest, "ar").Length <= 2000,
            $"the quiz request stays within the engine's 2000-character input limit (en {StudentAiLearningService.QuizRequest(longest, "en").Length}, ar {StudentAiLearningService.QuizRequest(longest, "ar").Length})");
        const string q = "QUOTE: [S1] Force is measured in newtons";
        var accepted = QuizParser.Parse(string.Join("\n",
            $"TF|Force is measured in newtons|true|Force is not measured in kilograms|The newton is the unit of force|{q}",
            $"NUM|A net force of 6 N acts on a 2 kg trolley. What is its acceleration?|3 m/s²|Divide force by mass|F = m a|{q}",
            $"NUM|A net force of 10 N acts on a 2 kg body. What is its acceleration?|5 m/s²|20 m/s²|50 m/s²|1|Divide force by mass|{q}"), "en");
        Verify.That(accepted.Count == 3 && accepted[0] is { Kind: Orbit.Ai.Rag.QuizKind.TrueFalse, Key: "true", Corrected: null, Explanation: "The newton is the unit of force" } &&
                    accepted[1] is { Kind: Orbit.Ai.Rag.QuizKind.Numerical, Key: "3 m/s²", Explanation: "Divide force by mass" } &&
                    accepted[2] is { Kind: Orbit.Ai.Rag.QuizKind.Numerical, Key: "5 m/s²", Options.Count: 0 },
            "the three real extra-field layouts are read: a true statement's extra field is discarded, a second explanation ignored, numerical options resolved by the key");
        var refused = QuizParser.Parse(string.Join("\n",
            $"TF|Force is measured in newtons|maybe|x|y|{q}",                                                  // key neither true nor false
            $"TF|Force is measured in kilograms|false|The newton is the unit of force|{q}",                  // false without its correction
            $"NUM|What is the acceleration?|fast|Divide force by mass|extra|{q}",                              // answer is not a quantity
            $"NUM|What is the acceleration?|5 m/s²|20 m/s²|50 m/s²|4|Divide|{q}",                             // key outside the options
            $"NUM|What is the acceleration?|5 m/s²|twenty|50 m/s²|1|Divide|{q}",                              // an option is not a quantity
            $"MC|Force is measured in|newtons|kilograms|1|{q}",                                                // too few options
            "TF|Force is measured in newtons|true|The newton is the unit of force"), "en");                   // no quote
        var refusedDropped = QuizParser.Dropped;
        var joined = QuizParser.Parse(string.Join("\n",
            "MC|Force is measured in|newtons|kilograms|seconds|1|The unit of force is the newton [S1] QUOTE: [S1] Force is measured in newtons",
            "MC|Force is measured in|newtons|kilograms|seconds|1|See QUOTE: [S1] one QUOTE: [S1] Force is measured in newtons"), "en");
        Verify.That(joined.Count == 1 && joined[0] is { Quote: "Force is measured in newtons", Explanation: "The unit of force is the newton" },
            "a QUOTE written in the explanation's field (no '|' before it) is split off once; two QUOTE tokens are ambiguous and dropped");
        Verify.That(refused.Count == 0 && refusedDropped == 7, $"malformed or ambiguous lines are dropped and counted ({refused.Count} read, {refusedDropped} dropped)");
    }

    private static Task<(Guid RoleId, bool Created)> GrantStudentRole(TestWorld world) => Run(world.Services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        var role = await db.Roles.SingleOrDefaultAsync(r => r.Name == "Student");
        var created = role is null;
        role ??= new Microsoft.AspNetCore.Identity.IdentityRole<Guid>("Student") { Id = Guid.NewGuid(), NormalizedName = "STUDENT", ConcurrencyStamp = Guid.NewGuid().ToString("N") };
        if (created) db.Roles.Add(role);
        db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<Guid> { UserId = world.IndependentStudent, RoleId = role.Id });
        await db.SaveChangesAsync();
        return (role.Id, created);
    });

    private static Task RevokeStudentRole(TestWorld world, (Guid RoleId, bool Created) role) => Run(world.Services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        await db.UserRoles.Where(x => x.UserId == world.IndependentStudent && x.RoleId == role.RoleId).ExecuteDeleteAsync();
        if (role.Created) await db.Roles.Where(x => x.Id == role.RoleId).ExecuteDeleteAsync();
        return 0;
    });
}
