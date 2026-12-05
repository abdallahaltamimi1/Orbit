using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Data;
using Orbit.Web.Models;

internal static class StudentAiLearningChecks
{
    public static async Task RunAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        Verify.Section("Student AI: gated, persistent learning with source and owner boundaries");
        var (firstEdition, firstSubject, secondSubject, sourceId) = await SeedAsync(world);

        using var enabled = TestWorld.BuildServices(true, customize: services =>
        {
            Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(services, new ScriptedChatProvider());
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
        Verify.That((await Learning(enabled, s => s.PracticeAsync(independent, id, default))).Status == "Ok",
            "the learner can request formative practice");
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
        Verify.That((await Learning(enabled, s => s.GetAsync(independent, id, default)))?.LabHref == "/lab/forces.html",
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

        Verify.That(LearningPracticeParser.Parse("The answer is 1 [S1]", 2).Count == 0,
            "malformed model questions are rejected rather than displayed");
        Verify.That(LearningPracticeParser.Parse("MC|Which unit measures force?|newtons|kilograms|metres|1|The answer is newtons.|Wrong idea [S1]\n" +
            "SHORT|What does force equal?|mass times acceleration|Read the equation.|Wrong idea [S1]", 2).Count == 0,
            "a generated hint containing the final answer is rejected");
        var noLab = await Learning(enabled, s => s.CreateAsync(independent, firstSubject, "energy", "Smart", "en", default));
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
        using var slowProvider = FaultContainer(FaultKind.Slow);
        using var cancelled = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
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

    private static async Task<(Guid Edition, Guid Subject, Guid OtherSubject, string Source)> SeedAsync(TestWorld w)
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
        var text = "Newton's second law states that force equals mass times acceleration. Force is measured in newtons. " +
                   "Mass is measured in kilograms and acceleration in metres per second squared.";
        var upload = new UploadedFile("physics.txt", Encoding.UTF8.GetByteCount(text),
            new MemoryStream(Encoding.UTF8.GetBytes(text)));
        var created = await Run(w.Services, s => s.GetRequiredService<AiSourceAdminService>().CreateAsync(w.Admin,
            new SourceInput("Approved physics", "Curriculum", subject, "en", null, null), upload, default));
        var sourceId = created.Value!;
        var jobs = await Run(w.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiIngestionJob>().AsNoTracking().ToListAsync());
        foreach (var job in jobs) await Run(w.Services, async s => { await s.GetRequiredService<AiIngestionRunner>().RunAsync(job.Id, default); return true; });
        await Run(w.Services, s => s.GetRequiredService<AiSourceAdminService>().ApproveVersionAsync(w.Admin, sourceId, 1, "permission on file", default));
        return (edition, subject, otherSubject, sourceId);
    }

    private static async Task<TResult> Learning<TResult>(IServiceProvider root, Func<StudentAiLearningService, Task<TResult>> action) =>
        await Run(root, s => action(s.GetRequiredService<StudentAiLearningService>()));

    private static async Task<TResult> Run<TResult>(IServiceProvider root, Func<IServiceProvider, Task<TResult>> action)
    {
        await using var scope = root.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private static void Replace<T>(IServiceCollection services, T instance) where T : class
    {
        var prior = services.Single(x => x.ServiceType == typeof(T));
        services.Remove(prior);
        services.AddSingleton(instance);
    }

    private enum FaultKind { Unavailable, Slow }

    private static ServiceProvider FaultContainer(FaultKind kind) => TestWorld.BuildServices(true, customize: services =>
    {
        Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
        Replace<IChatModelProvider>(services, new FaultProvider(kind));
    });

    private sealed class FaultProvider(FaultKind kind) : IChatModelProvider
    {
        public string Name => "isolated-fault";
        public bool IsLocal => true;
        public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            if (kind == FaultKind.Unavailable)
                throw new AiProviderException(AiErrorKind.Unavailable, Name, "isolated unavailable provider");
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
