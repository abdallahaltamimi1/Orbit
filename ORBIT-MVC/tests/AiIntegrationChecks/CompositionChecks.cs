using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Providers.Ollama;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Data;

/// <summary>Dependency-injection wiring, start-up settings, quota, usage log and one full question through the engine on SQL Server.</summary>
internal static class CompositionChecks
{
    public static async Task RunAsync(TestWorld w)
    {
        Verify.Section("Dependency injection: the engine is wired through ASP.NET Core services");
        var provider = w.Services;
        Verify.That(provider.GetRequiredService<IKnowledgeStore>() is CancellationAwareKnowledgeStore && provider.GetRequiredService<SqlServerKnowledgeStore>() is not null, "the engine's store is the SQL Server store, behind the wrapper that reports cancelled queries");
        Verify.That(provider.GetServices<IKnowledgeStore>().Count() == 1, "exactly one store is registered (the SQLite harness store is not)");
        // (The Ollama concurrency limit is a process-wide gate keyed by endpoint, so it holds even though chat and embeddings
        // are two provider instances.)
        Verify.That(provider.GetRequiredService<IChatModelProvider>() is OllamaProvider && provider.GetRequiredService<IEmbeddingProvider>() is OllamaProvider,
            "chat and embeddings are served by the Ollama provider behind provider-neutral interfaces");
        Verify.That(provider.GetRequiredService<RagService>() is not null && provider.GetRequiredService<IngestionService>() is not null &&
            provider.GetRequiredService<HybridRetriever>() is not null, "RagService, IngestionService and HybridRetriever resolve (no scope violations)");
        await using (var scope = provider.CreateAsyncScope())
        {
            Verify.That(scope.ServiceProvider.GetRequiredService<IAiPrincipalResolver>() is AiPrincipalResolver &&
                scope.ServiceProvider.GetRequiredService<IAiUsageLog>() is SqlServerAiUsageLog, "per-request services resolve inside a request scope");
        }
        Verify.That(!await provider.GetRequiredService<IAiQuotaPolicy>().TryConsumeAsync(w.Student, EducationalTask.AnswerQuestion),
            "the quota policy fails closed until real limits exist");

        Verify.Section("Development-only AI access: authenticated local use without commercial quotas");
        var localSettings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [DevelopmentAiSetup.SettingName] = "true"
        }).Build();
        var localServices = new ServiceCollection();
        localServices.AddSingleton<IAiQuotaPolicy, ClosedAiQuotaPolicy>();
        localServices.AddDevelopmentAiIfRequested(localSettings, new TestEnvironment());
        using (var local = localServices.BuildServiceProvider())
        {
            var policy = local.GetRequiredService<IAiQuotaPolicy>();
            Verify.That(policy is DevelopmentAiAccess &&
                await policy.TryConsumeAsync(w.Student, EducationalTask.AnswerQuestion) &&
                await policy.TryConsumeAsync(w.Teacher, EducationalTask.TeacherLessonPlan),
                "student and teacher AI calls are allowed locally without a commercial quota");
            Verify.That(!await policy.TryConsumeAsync(AiPrincipal.Anonymous, EducationalTask.AnswerQuestion),
                "anonymous callers cannot use local AI access");
        }
        bool productionRejected;
        try
        {
            new ServiceCollection().AddDevelopmentAiIfRequested(localSettings,
                new TestEnvironment { EnvironmentName = "Production" });
            productionRejected = false;
        }
        catch (InvalidOperationException) { productionRejected = true; }
        Verify.That(productionRejected,
            "the Development access setting is rejected outside Development");

        Verify.Section("Start-up settings: AI is off by default, and wrong values are caught when it is on");
        using (var untouched = TestWorld.BuildServices(aiEnabled: null))
            Verify.That(!untouched.GetRequiredService<AiFeatureGate>().IsEnabled, "with no setting at all the feature gate is closed");
        using (var off = TestWorld.BuildServices(aiEnabled: false, new() { ["Orbit:Ai:Ollama:BaseUrl"] = "not a url" }))
        {
            Verify.That(!off.GetRequiredService<AiFeatureGate>().IsEnabled, "Enabled=false closes the gate");
            Verify.That(Succeeds(() => off.GetRequiredService<IOptions<AiOptions>>().Value),
                "settings are not validated while AI is off (a disabled feature cannot stop the application)");
        }
        using (var on = TestWorld.BuildServices(aiEnabled: true))
        {
            Verify.That(on.GetRequiredService<AiFeatureGate>().IsEnabled, "Enabled=true opens the gate");
            Verify.That(Succeeds(() => on.GetRequiredService<IOptions<AiOptions>>().Value), "the default settings are valid");
        }
        Verify.That(RejectedWhenEnabled("Orbit:Ai:Ollama:BaseUrl", "http://user:secret@localhost:11434"), "a base URL containing credentials is rejected");
        Verify.That(RejectedWhenEnabled("Orbit:Ai:Ollama:BaseUrl", "ftp://localhost"), "a non-http base URL is rejected");
        Verify.That(RejectedWhenEnabled("Orbit:Ai:Ollama:MaxConcurrentRequests", "50"), "an excessive concurrency limit is rejected");
        Verify.That(RejectedWhenEnabled("Orbit:Ai:Ollama:ChatTimeout", "05:00:00"), "an excessive generation timeout is rejected");
        Verify.That(RejectedWhenEnabled("Orbit:Ai:Rag:MaxContextChars", "900000"), "an excessive prompt size is rejected");

        Verify.Section("Usage log: who, when, what kind - never the question or the answer");
        await w.ResetAiTablesAsync();
        await using (var scope = provider.CreateAsyncScope())
        {
            var log = scope.ServiceProvider.GetRequiredService<IAiUsageLog>();
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            await log.RecordAsync(new AiUsageEntry(w.Student.UserId, w.Student.SchoolId, AiRole.Student, EducationalTask.Hint,
                AnswerStatus.Grounded, "test-model", TimeSpan.FromMilliseconds(1234), 3, DateTimeOffset.UtcNow));
            var saved = await db.Set<AiUsageRecord>().AsNoTracking().SingleAsync();
            Verify.That(saved.UserId.ToString() == w.Student.UserId && saved.SchoolId?.ToString() == w.Student.SchoolId &&
                saved.Role == "Student" && saved.Task == "Hint" && saved.Status == "Grounded" && saved.ElapsedMilliseconds == 1234 && saved.SourceCount == 3,
                "one request is stored with its metadata");
            var columns = await db.Database.SqlQueryRaw<string>(
                "SELECT COLUMN_NAME AS [Value] FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'ai' AND TABLE_NAME = 'UsageLog'").ToListAsync();
            Verify.That(columns.Count > 0 && !columns.Any(name => new[] { "prompt", "question", "answer", "text", "input", "message" }
                .Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase))),
                "the table has no column that could hold prompt or answer text");

            await Verify.ThrowsAsync<ArgumentException>(() => log.RecordAsync(new AiUsageEntry("anonymous", null, AiRole.Anonymous,
                EducationalTask.Hint, AnswerStatus.Grounded, null, TimeSpan.Zero, 0, DateTimeOffset.UtcNow)), "an anonymous request is not recorded");
            await Verify.ThrowsAsync<DbUpdateException>(() => log.RecordAsync(new AiUsageEntry(Guid.NewGuid().ToString(), null, AiRole.Student,
                EducationalTask.Hint, AnswerStatus.Grounded, null, TimeSpan.Zero, 0, DateTimeOffset.UtcNow)), "a user that does not exist is refused by the database");

            var tracked = await db.Set<AiUsageRecord>().SingleAsync();
            tracked.Status = "Error";
            await Verify.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(), "usage history cannot be edited (append-only)");
            db.ChangeTracker.Clear();
            db.Set<AiUsageRecord>().Remove(await db.Set<AiUsageRecord>().SingleAsync());
            await Verify.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(), "usage history cannot be deleted (append-only)");
        }

        await QuestionThroughTheEngineAsync(w);
    }

    /// <summary>
    /// A full question: signed-in user -> principal resolver -> RagService -> retrieval from SQL Server -> model -> cited answer.
    /// Only the language model is a fake (no Ollama needed); everything else is the real code.
    /// </summary>
    private static async Task QuestionThroughTheEngineAsync(TestWorld w)
    {
        Verify.Section("End to end: signed-in user -> resolver -> RagService -> SQL Server store (fake language model)");
        await w.ResetAiTablesAsync();
        var ingest = w.Services.GetRequiredService<IngestionService>();
        var text = "الدرس الثاني: القياس والأرقام المعنوية. الأرقام المعنوية هي الأرقام التي تنتج من عملية القياس وتشمل رقما مقدرا واحدا. " +
                   "عند الضرب نحتفظ بعدد من الأرقام المعنوية يساوي أقل عدد في الأرقام المعطاة.";
        await ingest.IngestAsync(w.SchoolManager, new KnowledgeSource
        {
            Id = "school-a-physics", Title = "Physics notes of school A", Subject = "Physics", GradeLevel = "9", Language = "ar",
            Scope = SourceScope.School, SchoolKind = SchoolSourceKind.EducationalMaterial, Audience = SourceAudienceDefaults.All, OwnerSchoolId = w.SchoolA.ToString(), Authorization = AuthorizationStatus.Authorized, LicenseNote = "Test licence note"
        }, new MemoryStream(Encoding.UTF8.GetBytes(text)), "notes.txt");
        await StoreChecks.ActivateAsync(w, "school-a-physics", 1);   // stands in for the approval step

        var chat = new FakeChat("الأرقام المعنوية هي الأرقام التي تنتج من عملية القياس وتشمل رقما مقدرا واحدا [S1].");
        var rag = new RagService(w.Services.GetRequiredService<HybridRetriever>(), chat,
            w.Services.GetRequiredService<IOptions<AiOptions>>(), NullLogger<RagService>.Instance);

        AiPrincipal studentA, studentB;
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var resolver = scope.ServiceProvider.GetRequiredService<IAiPrincipalResolver>();
            studentA = await resolver.ResolveAsync(TestWorld.SignedIn(w.StudentA, "Student"));
            studentB = await resolver.ResolveAsync(TestWorld.SignedIn(w.StudentB, "Student"));
        }

        var answer = await rag.AskAsync(new AiRequest(studentA, EducationalTask.AnswerQuestion, "ما هي الأرقام المعنوية؟"));
        Verify.That(answer.Status == AnswerStatus.Grounded && answer.Citations.Any(c => c.SourceId == "school-a-physics" && c.Version == 1),
            "a student of school A gets a grounded answer citing school A's source and version");
        Verify.That(chat.Calls == 1 && chat.LastPrompt.Contains("الأرقام المعنوية هي الأرقام التي تنتج"), "the retrieved text reached the model prompt");
        Verify.That(!chat.LastPrompt.Contains(studentA.UserId), "the prompt contains no user identifier");

        var callsBefore = chat.Calls;
        var foreign = await rag.AskAsync(new AiRequest(studentB, EducationalTask.AnswerQuestion, "ما هي الأرقام المعنوية؟"));
        Verify.That(foreign.Status == AnswerStatus.NoRelevantSources && foreign.Citations.Count == 0 && chat.Calls == callsBefore,
            "a student of school B is told nothing was found, and the model was not even called");

        var anonymous = await rag.AskAsync(new AiRequest(AiPrincipal.Anonymous, EducationalTask.AnswerQuestion, "ما هي الأرقام المعنوية؟"));
        Verify.That(!anonymous.IsSuccess && chat.Calls == callsBefore, "an anonymous caller is refused without calling the model");

        var lessonPlan = await rag.AskAsync(new AiRequest(studentA, EducationalTask.TeacherLessonPlan, "خطة درس عن الأرقام المعنوية"));
        Verify.That(!lessonPlan.IsSuccess && chat.Calls == callsBefore, "a student cannot use the teacher-only lesson plan task");
    }

    private static bool Succeeds(Func<object> read)
    {
        try { read(); return true; }
        catch (OptionsValidationException) { return false; }
    }

    private static bool RejectedWhenEnabled(string key, string value)
    {
        using var services = TestWorld.BuildServices(aiEnabled: true, new() { [key] = value });
        try { _ = services.GetRequiredService<IOptions<AiOptions>>().Value; return false; }
        catch (OptionsValidationException) { return true; }
        catch (InvalidOperationException) { return true; }   // binding a malformed value (e.g. a bad TimeSpan) also stops start-up
        catch (FormatException) { return true; }
    }

    /// <summary>A stand-in language model: returns a fixed answer and remembers what it was asked.</summary>
    private sealed class FakeChat(string answer) : IChatModelProvider
    {
        public int Calls { get; private set; }
        public string LastPrompt { get; private set; } = "";
        public string Name => "fake";
        public bool IsLocal => true;

        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastPrompt = string.Join("\n", request.Messages.Select(m => m.Content));
            return Task.FromResult(new ChatResponse(answer, "fake-model", "fake", TimeSpan.FromMilliseconds(5), 10, 10, false));
        }

        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProviderHealth(true, "fake", [], null));
    }
}
