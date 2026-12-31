using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Data;
using Orbit.Web.Models;

internal static class StudentAiLearningChecks
{
    public static async Task RunAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        Verify.Section("Student AI: gated, persistent learning with source and owner boundaries");
        var (firstEdition, firstSubject, secondSubject, sourceId, chemistrySubject) = await SeedAsync(world);

        var charges = new ChargeLog();
        using var enabled = TestWorld.BuildServices(true, customize: services =>
        {
            Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(services, new ScriptedChatProvider());
            Replace<IAiUsageConfirmation>(services, charges);
        });
        Verify.That(!await Run(enabled, s => s.GetRequiredService<AiFeatureService>()
            .IsEnabledAsync(AiFeature.StudentLearning, default)), "student learning begins switched off");
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>()
            .SetAsync(world.PlatformAdmin, AiFeature.StudentLearning, true, default));
        Verify.That(await Run(enabled, s => s.GetRequiredService<AiFeatureService>()
            .IsEnabledAsync(AiFeature.StudentLearning, default)), "the feature becomes available only after its switch is enabled");
        using (var masterOff = TestWorld.BuildServices(false))
            Verify.That(!await Run(masterOff, s => s.GetRequiredService<AiFeatureService>()
                .IsEnabledAsync(AiFeature.StudentLearning, default)), "the master switch still overrides student learning");

        var independent = world.Independent;
        var created = await Learning(enabled, s => s.CreateAsync(independent, firstSubject, "force mass acceleration", "Smart", "en", default));
        Verify.That(created.Status == "Ok" && created.SessionId.HasValue, "an independent student can create a session in the selected curriculum");
        var id = created.SessionId!.Value;
        Verify.That((await Learning(enabled, s => s.GetAsync(independent, id, default)))?.Session.Stage == "Discover", "the new session starts at Discover");
        Verify.That((await Learning(enabled, s => s.GetAsync(world.Student, id, default))) is null &&
            (await Learning(enabled, s => s.GetAsync(world.Teacher, id, default))) is null,
            "another student or a teacher cannot open the session");
        Verify.That((await Learning(enabled, s => s.ExplainAsync(world.Student, id, default))).Status == "NotFound",
            "another student cannot advance it");

        Verify.That((await Learning(world.Services, s => s.ExplainAsync(independent, id, default))).Status == "QuotaClosed",
            "the production quota policy blocks model calls");
        var explanationResult = await Learning(enabled, s => s.ExplainAsync(independent, id, default));
        var diagnostic = await Run(enabled, s => s.GetRequiredService<RagService>().AskAsync(new AiRequest(independent,
            EducationalTask.Explain, "force mass acceleration", "Physics", "9", "en", CurriculumEditionId: firstEdition.ToString()), default));
        Verify.That(explanationResult.Status == "Ok",
            "a grounded explanation advances to Learn (status: " + explanationResult.Status + ", retrieval: " + diagnostic.Status +
            ", coverage: " + diagnostic.TermCoverage + ", warnings: " + string.Join(";", diagnostic.Warnings) + ")");
        var learned = await Learning(enabled, s => s.GetAsync(independent, id, default));
        Verify.That(learned?.Session.Stage == "Learn" && learned.State.ExplanationCitations.Count > 0 &&
            learned.State.Sources.All(x => x.SourceId == sourceId), "the explanation has citations from the chosen approved edition only");
        Verify.That((await Learning(enabled, s => s.FollowUpAsync(independent, id, "Can you explain force?", default))).Status == "Ok",
            "follow-up questions remain in the lesson");
        var chargesBeforePractice = charges.Tasks.Count;
        Verify.That((await Learning(enabled, s => s.PracticeAsync(independent, id, default))).Status == "Ok",
            "the learner can request formative practice");
        // Readiness audit B2: the question set and the internal checks of its keys were each charged; now one accepted set = one charge.
        var practiceCharges = charges.Tasks.Skip(chargesBeforePractice).ToList();
        Verify.That(practiceCharges.Count == 1 && practiceCharges[0] == EducationalTask.PracticeQuestions,
            $"an accepted practice set is charged exactly once, as PracticeQuestions (charges: {string.Join(",", practiceCharges)})");
        var practice = await Learning(enabled, s => s.GetAsync(independent, id, default));
        Verify.That(practice?.State.Questions.Count == 2 && practice.Session.Stage == "Practice", "one MC and one short question persist");
        var browserModel = StudentAiSessionPage.From(practice!, null);
        Verify.That(!browserModel.Questions.Any(q => q.GetType().GetProperty("CorrectAnswer") is not null),
            "the Razor model excludes answer keys");
        Verify.That((await Learning(enabled, s => s.AnswerAsync(independent, id, 1, "2", default))).Status == "Ok" &&
            (await Learning(enabled, s => s.GetAsync(independent, id, default)))?.Session.Stage == "Understand",
            "a wrong answer moves into the feedback stage");
        Verify.That((await Learning(enabled, s => s.SimplerAsync(independent, id, default))).Status == "Ok",
            "a grounded simpler explanation is available after a mistake");
        Verify.That((await Learning(enabled, s => s.AnswerAsync(independent, id, 1, "1", default))).Status == "Ok" &&
            (await Learning(enabled, s => s.AnswerAsync(independent, id, 2, "mass times acceleration", default))).Status == "Ok",
            "retry and short-answer feedback update the progress counts");
        Verify.That((await Learning(enabled, s => s.ExperimentAsync(independent, id, default))).Status == "Ok",
            "the lesson advances to Experiment");
        Verify.That((await Learning(enabled, s => s.GetAsync(independent, id, default)))?.LabHref == "/lab/newton",
            "the experiment suggests an existing lab route");
        Verify.That((await Learning(enabled, s => s.CompleteAsync(independent, id, default))).Status == "Ok",
            "the grounded summary completes Master");
        var completed = await Learning(enabled, s => s.GetAsync(independent, id, default));
        Verify.That(completed?.Session.Stage == "Master" && completed.Session.CompletedAt.HasValue &&
            completed.Session.CorrectCount == 2 && completed.Session.AttemptCount == 3 &&
            completed.State.SummaryCitations.Count > 0, "completion, progress and cited summary survive a fresh request");
        Verify.That((await Learning(enabled, s => s.HistoryAsync(independent, default))).Any(x => x.Id == id),
            "the student can resume the persistent lesson from history");

        var school = await Learning(enabled, s => s.CreateAsync(world.Student, firstSubject, "forces", "Examples", "ar", default));
        Verify.That(school.Status == "Ok" && school.SessionId.HasValue, "a school-affiliated student can create an Arabic session");
        Verify.That((await Learning(enabled, s => s.GetAsync(new AiPrincipal(world.StudentA.ToString(), AiRole.Student), school.SessionId!.Value, default))) is null,
            "a changed or lost school membership cannot read a school-bound session");
        Verify.That(!(await Learning(enabled, s => s.HistoryAsync(new AiPrincipal(world.StudentA.ToString(), AiRole.Student), default)))
            .Any(x => x.Id == school.SessionId!.Value), "school-bound history disappears when school context is lost");
        Verify.That((await Learning(enabled, s => s.CreateAsync(world.Student, secondSubject, "forces", "Smart", "en", default))).Status == "Ok",
            "the same subject in another edition has its own selectable identity");
        var second = (await Learning(enabled, s => s.HistoryAsync(world.Student, default))).First();
        Verify.That(second.CurriculumEditionId != firstEdition, "the saved edition is the one selected by the student");

        // ---- one-click start: source validation, duplicate protection, automatic explanation, readable choices ----
        var beforeSessions = (await Learning(enabled, s => s.HistoryAsync(independent, default))).Count;
        var unapproved = await Learning(enabled, s => s.CreateAsync(independent, chemistrySubject, "atoms", "Smart", "en", default));
        Verify.That(unapproved.Status == "SourcesUnavailable" && unapproved.SessionId is null,
            "a subject whose textbook is uploaded but not approved cannot start a session (status: " + unapproved.Status + ")");
        Verify.That((await Learning(enabled, s => s.HistoryAsync(independent, default))).Count == beforeSessions,
            "a refused start saves no session");
        var firstClick = await Learning(enabled, s => s.CreateAsync(independent, firstSubject, "force dedupe check", "Smart", "en", default));
        var secondClick = await Learning(enabled, s => s.CreateAsync(independent, firstSubject, "force dedupe check", "Smart", "en", default));
        Verify.That(firstClick.Status == "Ok" && secondClick.SessionId == firstClick.SessionId,
            "a double click reuses the same unfinished session instead of creating two");
        var oneClick = await Learning(enabled, s => s.StartAsync(independent, firstSubject, "force mass acceleration again", "Smart", "en", default));
        var oneClickPage = await Learning(enabled, s => s.GetAsync(independent, oneClick.SessionId!.Value, default));
        Verify.That(oneClick.Status == "Ok" && oneClickPage?.Session.Stage == "Learn" && oneClickPage.State.Explanation is not null &&
            oneClickPage.State.ExplanationCitations.Count > 0, "one click creates the session and generates a cited explanation (status: " + oneClick.Status + ")");
        using (var down = FaultContainer(FaultKind.Unavailable))
        {
            var failedStart = await Learning(down, s => s.StartAsync(independent, firstSubject, "force mass acceleration newtons", "Smart", "en", default));
            var failedPage = await Learning(enabled, s => s.GetAsync(independent, failedStart.SessionId!.Value, default));
            Verify.That(failedStart.Status == "ProviderUnavailable" && failedPage?.Session.Stage == "Discover" && failedPage.State.Explanation is null,
                "a provider failure on start keeps the session for a retry and saves no content (status: " + failedStart.Status + ")");
            var retried = await Learning(enabled, s => s.ExplainAsync(independent, failedStart.SessionId!.Value, default));
            Verify.That(retried.Status == "Ok", "the retry button can generate the explanation afterwards");
        }
        // ---- on-demand worked example ----
        var exampleSession = await Learning(enabled, s => s.StartAsync(independent, firstSubject, "force mass acceleration newtons example", "Examples", "en", default));
        var discoverOnly = await Learning(enabled, s => s.CreateAsync(independent, firstSubject, "force mass acceleration worked", "Smart", "en", default));
        Verify.That((await Learning(enabled, s => s.ExampleAsync(independent, discoverOnly.SessionId!.Value, default))).Status == "Invalid",
            "a worked example is only offered after the explanation (Learn stage)");
        var exampleResult = await Learning(enabled, s => s.ExampleAsync(independent, exampleSession.SessionId!.Value, default));
        var withExample = await Learning(enabled, s => s.GetAsync(independent, exampleSession.SessionId!.Value, default));
        Verify.That(exampleResult.Status == "Ok" && withExample?.State.WorkedExample is not null && withExample.State.WorkedExampleCitations.Count > 0 &&
            withExample.Session.Stage == "Learn", "the worked example is saved with citations and the lesson stays at Learn (status: " + exampleResult.Status + ")");
        Verify.That((await Learning(enabled, s => s.ExampleAsync(independent, exampleSession.SessionId!.Value, default))).Status == "Invalid",
            "the worked example can be requested only once");
        Verify.That((await Learning(enabled, s => s.ExampleAsync(world.Student, exampleSession.SessionId!.Value, default))).Status == "NotFound",
            "another student cannot request an example for this session");
        Verify.That(StudentAiSessionPage.From(withExample!, null).WorkedExample is not null, "the page model carries the worked example");

        var tree = await Run(enabled, s => s.GetRequiredService<AiCurriculumService>().ListAsync(default));
        var choices = await Learning(enabled, s => s.WithSourceAvailabilityAsync(independent, StudentCurriculumChoices.Build(tree, null), default));
        Verify.That(choices.Any(c => c.SubjectCode == "Physics" && c.HasApprovedSources) &&
            choices.Any(c => c.SubjectCode == "Chemistry" && !c.HasApprovedSources), "choices say which subjects have an approved textbook");
        var physics = choices.First(c => c.EditionId == firstEdition && c.SubjectCode == "Physics");
        Verify.That(physics.GradeNameEn == "Grade 9" && physics.SubjectNameEn == "Physics" && physics.PathEn.Contains("Physics"),
            "each choice carries readable grade, subject and curriculum names");
        Verify.That(StudentCurriculumChoices.OnlyReadyChoice(choices.Where(c => c.EditionId == firstEdition).ToList())?.NodeId == firstSubject,
            "the only ready choice is preselected");
        Verify.That(StudentCurriculumChoices.OnlyReadyChoice(choices) is null, "with several ready choices nothing is preselected");
        Verify.That(StudentCurriculumChoices.Build(tree, "7").Count == 0, "a student verified in another grade sees no choices");

        Verify.That(LearningPracticeParser.Parse("The answer is 1 [S1]", 2).Count == 0,
            "malformed model questions are rejected rather than displayed");
        var leaky = LearningPracticeParser.Parse("MC|Which unit measures force?|newtons|kilograms|metres|1|The answer is newtons.|Wrong idea [S1]\n" +
            "SHORT|What does force equal?|mass times acceleration|Read the equation.|Wrong idea [S1]", 2);
        Verify.That(leaky.Count == 2 && leaky[0].Hint == "" && leaky[1].Hint == "Read the equation.",
            "a generated hint that contains the final answer is dropped, never shown");
        var thin = LearningPracticeParser.Parse("Practice questions:\nMC|Which unit measures force?|newtons|kilograms|metres|1 [S1]\nSHORT|What does force equal?|mass times acceleration [S1]", 2);
        Verify.That(thin.Count == 2 && thin[0].Hint == "" && thin[0].Misconception == "" && thin[1].Kind == "SHORT",
            "a missing hint or misconception is tolerated, and a heading line is ignored");
        Verify.That(LearningPracticeParser.Parse("MC|Which unit measures force?|newtons|newtons|metres|1|Think [S1]\nSHORT|What does force equal?|mass times acceleration|Think [S1]", 2).Count == 0 &&
            LearningPracticeParser.Parse("MC|Which unit?|newtons|kilograms|metres|4|Think [S1]\nSHORT|What?|x|Think [S1]", 2).Count == 0 &&
            LearningPracticeParser.Parse("MC|Which unit?|newtons|kilograms|metres|1|Think\nSHORT|What?|x|Think", 2).Count == 0,
            "duplicate choices, a bad correct-choice number or a missing source marker are still rejected");
        Verify.That(!StudentAiLearningService.ShortAnswerMatches("F = m a", "F=ma") && !StudentAiLearningService.ShortAnswerMatches("the force is newtons", "Newtons") &&
            StudentAiLearningService.ShortAnswerMatches("Newtons", "newtons") &&
            !StudentAiLearningService.ShortAnswerMatches("joules", "newtons") && !StudentAiLearningService.ShortAnswerMatches("", "newtons"),
            "short answers use conservative exact grading so longer, possibly negated text cannot earn false credit");
        Verify.That(StudentAiLearningService.RemoveTopicEcho("اشرحلي القوى\n\n1. الفكرة", "اشرحلي القوى").StartsWith("1.") &&
            StudentAiLearningService.RemoveTopicEcho("1. الفكرة\n2. القوة", "اشرحلي القوى").StartsWith("1."),
            "a repeated topic title is removed from the explanation and real content is kept");
        Verify.That(StudentAiLearningService.PracticeRequest("القوى", "ar").Length < 2000 && StudentAiLearningService.PracticeRequest("forces", "en").Length < 2000,
            "the practice request fits the engine's input limit");
        var noLab = await Learning(enabled, s => s.CreateAsync(independent, firstSubject, "metres per second squared", "Smart", "en", default));
        Verify.That((await Learning(enabled, s => s.GetAsync(independent, noLab.SessionId!.Value, default)))?.LabHref is null,
            "an unmatched topic has no invented lab link");
        var failed = await Learning(enabled, s => s.CreateAsync(independent, firstSubject,
            "force mass acceleration", "Smart", "en", default));
        using var providerDown = FaultContainer(FaultKind.Unavailable);
        var failureStatus = (await Learning(providerDown, s => s.ExplainAsync(independent, failed.SessionId!.Value, default))).Status;
        Verify.That(failureStatus == "ProviderUnavailable",
            "a provider failure leaves the session at Discover (status: " + failureStatus + ")");
        Verify.That((await Learning(enabled, s => s.GetAsync(independent, failed.SessionId!.Value, default)))?.Session.Stage == "Discover",
            "provider failures do not persist generated content");
        var slow = await Learning(enabled, s => s.CreateAsync(independent, firstSubject,
            "force mass acceleration", "Smart", "en", default));
        using var cancelled = new CancellationTokenSource();
        using var slowProvider = FaultContainer(FaultKind.Slow, cancelled.Cancel);   // cancelled when the model is really being asked
        var wasCancelled = false;
        try { await Learning(slowProvider, s => s.ExplainAsync(independent, slow.SessionId!.Value, cancelled.Token)); }
        catch (OperationCanceledException) { wasCancelled = true; }
        Verify.That(wasCancelled && (await Learning(enabled, s => s.GetAsync(independent, slow.SessionId!.Value, default)))?.Session.Stage == "Discover",
            "cancelling a model request keeps the session unadvanced (cancelled: " + wasCancelled + ")");
        await Run(world.Services, s => s.GetRequiredService<AiSourceAdminService>()
            .RevokeAuthorizationAsync(world.PlatformAdmin, sourceId, "verification withdrawal", default));
        var revoked = await Learning(enabled, s => s.GetAsync(independent, id, default));
        Verify.That(revoked is { ContentAvailable: false } && StudentAiSessionPage.From(revoked, null).Explanation is null,
            "revocation immediately hides saved AI content and citations");
        Verify.That((await Learning(enabled, s => s.FollowUpAsync(independent, id, "Why?", default))).Status == "SourcesChanged",
            "revoked material cannot be used on a follow-up");
    }

    internal static async Task<(Guid Edition, Guid Subject, Guid OtherSubject, string Source, Guid Chemistry)> SeedAsync(TestWorld w)
    {
        async Task<Guid> Node(Guid? parent, string kind, string code, string name) => Guid.Parse((await Run(w.Services,
            s => s.GetRequiredService<AiCurriculumService>().AddAsync(w.PlatformAdmin,
                new CurriculumNodeInput(parent, kind, code, name, name, 0), default))).Value!);
        var country = await Node(null, "Country", "JO", "Jordan");
        var curriculum = await Node(country, "Curriculum", "national", "National");
        var edition = await Node(curriculum, "Edition", "2026", "2026");
        var subject = await Node(await Node(edition, "Grade", "9", "Grade 9"), "Subject", "Physics", "Physics");
        var otherEdition = await Node(curriculum, "Edition", "2027", "2027");
        var otherSubject = await Node(await Node(otherEdition, "Grade", "9", "Grade 9"), "Subject", "Physics", "Physics");
        var chemistry = await Node(await Node(edition, "Grade", "10", "Grade 10"), "Subject", "Chemistry", "Chemistry");
        var sourceId = await AddSourceAsync(w, subject, "Approved physics",
            "Newton's second law states that force equals mass times acceleration. Force is measured in newtons. " +
            "Mass is measured in kilograms and acceleration in metres per second squared. " +
            // A real textbook has worked examples; the on-demand example feature retrieves them by their wording.
            "Worked example: given a mass of 2 kilograms and an acceleration of 3 metres per second squared, required: the force. " +
            "Solution: force equals mass times acceleration, so the force is 6 newtons.", approve: true);
        // The same subject in another edition has its own approved book, so it stays a valid choice.
        await AddSourceAsync(w, otherSubject, "Approved physics 2027",
            "Newton's second law states that force equals mass times acceleration. Force is measured in newtons.", approve: true);
        // Uploaded and ingested but never approved: it must not make Chemistry startable.
        await AddSourceAsync(w, chemistry, "Chemistry draft", "Atoms combine into molecules through chemical bonds.", approve: false);
        return (edition, subject, otherSubject, sourceId, chemistry);
    }

    private static async Task<string> AddSourceAsync(TestWorld w, Guid subjectNode, string title, string text, bool approve)
    {
        var upload = new UploadedFile("source.txt", Encoding.UTF8.GetByteCount(text), new MemoryStream(Encoding.UTF8.GetBytes(text)));
        var created = await Run(w.Services, s => s.GetRequiredService<AiSourceAdminService>().CreateAsync(w.Admin,
            new SourceInput(title, "Curriculum", subjectNode, "en", null, null), upload, default));
        var sourceId = created.Value!;
        var jobs = await Run(w.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiIngestionJob>().AsNoTracking()
            .Where(job => job.SourceId == sourceId).ToListAsync());
        foreach (var job in jobs) await Run(w.Services, async s => { await s.GetRequiredService<AiIngestionRunner>().RunAsync(job.Id, default); return true; });
        if (approve)
            await Run(w.Services, s => s.GetRequiredService<AiSourceAdminService>().ApproveVersionAsync(w.Admin, sourceId, 1, "permission on file", default));
        return sourceId;
    }

    private static async Task<TResult> Learning<TResult>(IServiceProvider root, Func<StudentAiLearningService, Task<TResult>> action) =>
        await Run(root, s => action(s.GetRequiredService<StudentAiLearningService>()));

    private static async Task<TResult> Run<TResult>(IServiceProvider root, Func<IServiceProvider, Task<TResult>> action)
    {
        await using var scope = root.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    /// <summary>Records every credit confirmation, so a check can count what a workflow charged.</summary>
    private sealed class ChargeLog : IAiUsageConfirmation
    {
        public List<EducationalTask> Tasks { get; } = [];
        public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
        {
            lock (Tasks) Tasks.Add(task);
            return Task.CompletedTask;
        }
    }

    private static void Replace<T>(IServiceCollection services, T instance) where T : class
    {
        var prior = services.Single(x => x.ServiceType == typeof(T));
        services.Remove(prior);
        services.AddSingleton(instance);
    }

    private enum FaultKind { Unavailable, Slow }

    private static ServiceProvider FaultContainer(FaultKind kind, Action? asked = null) => TestWorld.BuildServices(true, customize: services =>
    {
        Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
        Replace<IChatModelProvider>(services, new FaultProvider(kind, asked));
    });

    private sealed class FaultProvider(FaultKind kind, Action? asked) : IChatModelProvider
    {
        public string Name => "isolated-fault";
        public bool IsLocal => true;
        public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            // These faults happen while a lesson is written. A fault during the check of the title is covered by CurriculumGateChecks.
            if (request.Messages[0].Content.StartsWith("You read what a school student typed", StringComparison.Ordinal))
                return new ChatResponse(ScriptedChatProvider.TopicReading(request.Messages[^1].Content), "scripted", Name, TimeSpan.Zero, null, null, false);
            if (kind == FaultKind.Unavailable)
                throw new AiProviderException(AiErrorKind.Unavailable, Name, "isolated unavailable provider");
            asked?.Invoke();
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new ChatResponse("", "scripted", Name, TimeSpan.Zero, null, null, false);
        }
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        { yield return (await ChatAsync(request, ct)).Text; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) =>
            Task.FromResult(new ProviderHealth(true, "scripted", ["scripted"], null));
    }
}
