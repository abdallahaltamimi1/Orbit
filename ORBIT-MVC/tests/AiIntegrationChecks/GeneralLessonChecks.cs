using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.General;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// The two ways a teacher lesson is written with a hosted model: from passages of a textbook whose approval covers it, or, when there is none, from the title and the
/// objectives. A simulated provider keeps every request, so the checks read exactly what would have left ORBIT. No network.
/// </summary>
internal static class GeneralLessonChecks
{
    // Only the restricted book and the school's document have these words.
    private const string RestrictedWords = "different masses with the same applied force", SchoolWords = "zircon laboratory cupboard";
    private const string EnglishTopic = "force mass acceleration", ArabicTopic = "القانون الثاني لنيوتن";

    private const string General = """
        {"sourcesCoverTopic":true,
         "objectives":[{"key":"O1","text":"Calculate the acceleration of an object from its mass and the net force."},{"key":"O2","text":"Explain how the mass changes the acceleration."}],
         "priorKnowledge":[{"text":"A force is a push or a pull.","objectives":["O1"],"source":{"source":0,"quote":""}}],
         "explanations":[{"text":"The acceleration of an object grows with the net force and gets smaller with a larger mass.","objectives":["O2"],"source":{"source":3,"quote":"page 40 of the book"}},
           {"text":"PLANTED the net force has no effect on the acceleration.","objectives":["O1"],"source":{"source":0,"quote":""}}],
         "definitions":[],"rules":[],
         "formulas":[{"expression":"F = m × a","symbols":[{"symbol":"F","quantity":"net force","unit":"N"},{"symbol":"m","quantity":"mass","unit":"kg"},{"symbol":"a","quantity":"acceleration","unit":"m/s²"}],"source":{"source":0,"quote":""}}],
         "examples":[],"misconceptions":[],"applications":[],"diagrams":[],
         "activities":[],"phases":[],"support":[],
         "summary":[{"text":"A larger net force gives a larger acceleration.","objectives":["O1"],"source":{"source":0,"quote":""}}],
         "questions":[{"kind":"SHORT","objective":"O1","prompt":"A net force of 12 N acts on a cart of mass 3 kg. What is its acceleration?","options":[],"answer":"4 m/s²","hint":"","source":{"source":0,"quote":""}},
           {"kind":"SHORT","objective":"O1","prompt":"A net force of 12 N acts on a cart of mass 4 kg. What is its acceleration?","options":[],"answer":"8 m/s²","hint":"","source":{"source":0,"quote":""}},
           {"kind":"MC","objective":"O2","prompt":"What happens to the acceleration when the mass grows and the net force stays the same?","options":["It gets smaller","It gets larger","It stays the same"],"answer":"It gets smaller","hint":"","source":{"source":0,"quote":""}}]}
        """;

    /// <summary>The words of the demonstration source, with the number the request gave to their passage.</summary>
    private static string Grounded(string request)
    {
        const string law = "عند ثبات الكتلة يزداد التسارع بزيادة القوة المحصلة.", unit = "التسارع هو التغير في السرعة خلال وحدة الزمن";
        int Source(string words) => request.IndexOf(words, StringComparison.Ordinal) is >= 0 and var at && Regex.Matches(request[..at], @"<source id=""S(\d+)""") is { Count: > 0 } marks ? int.Parse(marks[^1].Groups[1].Value) : 0;
        string Cited(string text, string words, string key) => $$$"""{"text":"{{{text}}}","objectives":["{{{key}}}"],"source":{"source":{{{Source(words)}}},"quote":"{{{words}}}"}}""";
        return $$"""
            {"sourcesCoverTopic":true,"objectives":[{"key":"O1","text":"أن يفسر أثر القوة المحصلة في التسارع."},{"key":"O2","text":"أن يعرّف التسارع."}],
             "priorKnowledge":[],"explanations":[{{Cited(law, law, "O1")}},{{Cited(unit + ".", unit, "O2")}}],"definitions":[],"rules":[],"formulas":[],"examples":[],"misconceptions":[],
             "applications":[],"diagrams":[],"activities":[],"phases":[],"support":[],"summary":[{{Cited(law, law, "O1")}}],"questions":[]}
            """;
    }

    private sealed class Hosted(Func<ChatRequest, string>? lesson = null, AiErrorKind? fails = null, string review = "PART 3: the net force does change the acceleration") : IChatModelProvider
    {
        public readonly List<string> Sent = [];
        public int GeneralLessons, GroundedLessons, Corrections, Reviews;
        public string Name => "hosted-sim";
        public bool IsLocal => false;
        public ProviderCapabilities Capabilities => new(false, StructuredOutputSupport.JsonSchema, NestedJson: true);
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            var (system, asked) = (request.Messages[0].Content, request.Messages[^1].Content);
            Sent.Add(string.Join("\n", request.Messages.Select(x => x.Content)));
            if (fails is { } kind) throw new AiProviderException(kind, Name, "simulated");
            return Task.FromResult(new ChatResponse(Answer(), "hosted-model", Name, TimeSpan.FromMilliseconds(5), 10, 10, false));
            string Answer()
            {
                if (system.Contains("independent science reviewer")) { Reviews++; return Reviews == 1 ? review : "NONE"; }
                if (asked.Contains("failed their checks")) { Corrections++; return "{}"; }
                if (request.Schema is not null && system.Contains("no textbook")) { GeneralLessons++; return lesson?.Invoke(request) ?? General; }
                if (request.Schema is not null) { GroundedLessons++; return Grounded(asked + "\n" + system); }
                return "NONE";
            }
        }
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Charges : IAiUsageConfirmation
    {
        public int Count;
        public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) { Interlocked.Increment(ref Count); return Task.CompletedTask; }
    }
    private sealed class ClosedQuota : IAiQuotaPolicy
    {
        public Task<bool> TryConsumeAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) => Task.FromResult(false);
    }

    private static string DemoText()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ORBIT.sln"))) folder = folder.Parent;
        return File.ReadAllText(Path.Combine(folder!.FullName, "docs", "demo-sources", "physics-grade9-forces-ar.txt"));
    }

    public static async Task RunAsync(TestWorld world)
    {
        Verify.Section("Lessons with a hosted model: textbook-based or general (simulated provider)");
        await world.ResetAiTablesAsync();
        var (node, _, restricted) = await SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        var subject = await Run(world.Services, async s => (await s.GetRequiredService<OrbitIdentityContext>().Set<AiKnowledgeSource>().AsNoTracking().SingleAsync(x => x.Id == restricted)).CurriculumNodeId);
        async Task<string> Upload(AiPrincipal who, SourceInput source, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var made = await Run(world.Services, s => s.GetRequiredService<AiSourceAdminService>().CreateAsync(who, source, new UploadedFile("source.txt", bytes.Length, new MemoryStream(bytes)), default));
            foreach (var job in await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiIngestionJob>().AsNoTracking().Where(x => x.SourceId == made.Value).ToListAsync()))
                await Run(world.Services, async s => { await s.GetRequiredService<AiIngestionRunner>().RunAsync(job.Id, default); return true; });
            return made.Value!;
        }
        async Task Approve(AiPrincipal who, string id, string? basis) => await Run(world.Services, s => s.GetRequiredService<AiSourceAdminService>().ApproveVersionAsync(who, id, 1, "Text of this check", default, basis));
        var school = await Upload(world.SchoolManager, new SourceInput("School notes", "School", subject, "en", null, null, "EducationalMaterial"), $"Force equals mass times acceleration. The {SchoolWords} holds the force meters.");
        await Approve(world.SchoolManager, school, null);

        async Task<(TeacherStudioResult Result, TeacherStudioPage? Page, Hosted Model, int Charged)> Create(string topic, string language, Hosted? model = null, string? objectives = null, IAiQuotaPolicy? quota = null,
            string workflow = "Create", bool allowed = true)
        {
            var (hosted, charges) = (model ?? new Hosted(), new Charges());
            var settings = new Dictionary<string, string?> { ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Features:TeacherLessonStudio"] = "true" };
            if (allowed) settings["Orbit:Ai:Providers:HostedAccess:Teacher:0"] = "TeacherLessonPlan";
            using var services = TestWorld.BuildServices(true, settings, s =>
            {
                Replace<IAiQuotaPolicy>(s, quota ?? new VerificationQuotaPolicy());
                Replace<IAiUsageConfirmation>(s, charges);
                Replace<IChatModelProvider>(s, hosted);
                if (Environment.GetEnvironmentVariable("ORBIT_CHECK_LOG") == "1") s.AddLogging(x => Microsoft.Extensions.Logging.ConsoleLoggerExtensions.AddSimpleConsole(x, o => o.SingleLine = true));
            });
            var input = new TeacherStudioInput { NodeId = node, Topic = topic, Language = language, Workflow = workflow, Strategy = "inq", Format = "docx", Planned = workflow == "Create", LearningObjectives = objectives };
            var result = await Studio(services, s => s.GenerateAsync(world.Teacher, input, default));
            return (result, result.Id is { } id ? await Studio(services, s => s.GetAsync(world.Teacher, id, default)) : null, hosted, charges.Count);
        }
        async Task<int> Drafts() => await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().CountAsync());
        static bool Leaks(Hosted model) => model.Sent.Any(x => x.Contains(RestrictedWords, StringComparison.OrdinalIgnoreCase) || x.Contains(SchoolWords, StringComparison.OrdinalIgnoreCase) || x.Contains("Approved physics", StringComparison.OrdinalIgnoreCase));

        // ---- The textbook may not be sent: a general lesson -----------------------------------------------------------------------
        var (result, page, model, charged) = await Create(EnglishTopic, "en", objectives: "Compare the acceleration of two carts");
        Verify.That(result.Status == "Ok" && page is not null, $"a restricted textbook no longer stops the lesson (status {result.Status})");
        if (page is null) return;
        Verify.That(model is { GeneralLessons: 1, GroundedLessons: 0 } && !Leaks(model), $"it is written without a word of the restricted book or of the school's document ({model.Sent.Count} requests)");
        Verify.That(model.Sent[0].Contains(EnglishTopic) && model.Sent[0].Contains("Compare the acceleration of two carts"), "the request has the title and the teacher's objectives");
        Verify.That(charged == 1, $"it is charged once, after it was saved ({charged})");
        var set = TeacherAssessment.Read(page.Draft.AssessmentJson);
        Verify.That(set.General && page.Sources.Count == 0 && page.SourcesReadable && page.Sections.All(x => !x.Body.Contains("[S")), "it is marked as general, and names no source or page, also not the one the model made up");
        Verify.That(set.Models is ["hosted-model"], "the model that wrote it is recorded");
        Verify.That(LessonOutcome.Of(page) == LessonOutcome.NeedsTeacherReview && page.Lesson!.Items().Except(page.Lesson.Assessment).All(x => x.Check.Status != ItemStatus.Verified), $"no part of its text is called verified ({LessonOutcome.Of(page)})");
        var open = LessonOutcome.OpenFindings(page);
        Verify.That(open.Any(x => x.Rule == GeneralLesson.Finding), "the teacher has to accept that it has no textbook");
        Verify.That(model.Reviews == 1 && model.Corrections == 1 && open.Any(x => x.Text.Contains("PLANTED")), $"a planted wrong statement is found by the review and waits for the teacher ({string.Join(" | ", open.Select(x => x.Rule + ": " + x.Text))})");
        Verify.That(TeacherLessonSharing.Unverified(set, page.Sections, false) == "ShareUnverified", "it cannot be shared with students before that");
        Verify.That(set.Questions.Any(x => x.Prompt.Contains("3 kg") && x.Check == QuestionCheck.Confirmed) && set.Questions.All(x => !x.Prompt.Contains("4 kg")), "ORBIT calculates a question's key again: a right one is confirmed, a wrong one is left out");
        Verify.That(set.Questions.Any(x => x.Options.Count == 3 && x is { Check: QuestionCheck.Review, CheckReason: GeneralLesson.QuestionReason }), "a question that cannot be calculated waits for the teacher");

        // ---- The label is in every document ---------------------------------------------------------------------------------------
        using (var word = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(new MemoryStream(new TeacherStudioExport().Word(page)), false))
            Verify.That(word.MainDocumentPart!.Document!.InnerText.Contains(GeneralLesson.Label(false)), "the Word file says that it is not based on a textbook");
        Verify.That(TeacherLessonSharing.Body(page, page.Sections, null, false).Contains(GeneralLesson.Label(false)), "so does the text for students");
        Verify.That(System.Text.Json.JsonSerializer.Serialize(TeacherStudioDeckAdapter.Build(page, "Physics", "9")).Contains(GeneralLesson.ShortLabel(false)), "and the first slide");

        // ---- What the teacher can do with it --------------------------------------------------------------------------------------
        async Task<TeacherStudioPage> Again(Guid id) => (await Studio(world.Services, s => s.GetAsync(world.Teacher, id, default)))!;
        string Version(TeacherStudioPage of) => Convert.ToHexString(of.Draft.Version);
        Verify.That((await Studio(world.Services, s => s.RegenerateAsync(world.Teacher, page.Draft.Id, "Concepts", Version(page), default))).Status == "GeneralRegenerate" &&
            (await Studio(world.Services, s => s.GenerateAssessmentAsync(world.Teacher, page.Draft.Id, Version(page), default))).Status == "GeneralQuestions", "no part of it is written again from a textbook, with a clear reason");
        var copy = await Studio(world.Services, s => s.DuplicateAsync(world.Teacher, page.Draft.Id, default));
        Verify.That(copy.Id is { } copied && GeneralLesson.Is((await Again(copied)).Draft), "a copy keeps the mark");
        var preparation = await Studio(world.Services, s => s.ContinueAsPreparationAsync(world.Teacher, page.Draft.Id, default));
        Verify.That(preparation is { Status: "Ok", Id: { } prepared } && await Again(prepared) is { SourcesReadable: true, Draft.Workflow: "Prepare" } made && GeneralLesson.Is(made.Draft) &&
            LessonPreparationTemplate.Values(made, "Physics", "9", null)["Topic"].Contains(GeneralLesson.ShortLabel(false)), $"its official preparation is made and says the same (status {preparation.Status})");
        for (var i = 0; i < 20 && TeacherStudioService.ReviewItems(await Again(page.Draft.Id)) is [var first, ..]; i++)
            await Studio(world.Services, async s => await s.AcceptReviewItemAsync(world.Teacher, page.Draft.Id, Version(await Again(page.Draft.Id)), first.Id, default));
        var accepted = await Again(page.Draft.Id);
        Verify.That(TeacherLessonSharing.Unverified(TeacherAssessment.Read(accepted.Draft.AssessmentJson), accepted.Sections, true) is null && LessonOutcome.Of(accepted) != LessonOutcome.Verified && GeneralLesson.Is(accepted.Draft),
            $"after the teacher accepted every point it may be shared, still marked and never called verified ({LessonOutcome.Of(accepted)})");

        // ---- Nothing else became weaker -------------------------------------------------------------------------------------------
        var before = await Drafts();
        var wrong = await Create(EnglishTopic, "en", new Hosted(_ => General.Replace("\"sourcesCoverTopic\":true", "\"sourcesCoverTopic\":false")));
        Verify.That(wrong.Result.Status == GeneralLessonWriter.TopicUnclear && wrong.Charged == 0, $"a title that is no lesson topic is refused ({wrong.Result.Status})");
        var personal = await Create(EnglishTopic, "en", objectives: "Send the results to sara.test@example.com");
        Verify.That(personal.Result.Status == AnswerProblem.PersonalDetails && personal.Model.Sent.Count == 0, $"personal details in the objectives are never sent ({personal.Result.Status}, {personal.Model.Sent.Count})");
        var closed = await Create(EnglishTopic, "en", allowed: false);
        Verify.That(closed.Result.Status == AnswerProblem.ExternalNotAllowed && closed.Model.Sent.Count == 0, $"a role without access to the hosted model sends nothing ({closed.Result.Status})");
        var full = await Create(EnglishTopic, "en", quota: new ClosedQuota());
        Verify.That(full.Result.Status == "QuotaClosed" && full.Model.Sent.Count == 0, $"the usage limit still counts ({full.Result.Status})");
        foreach (var (kind, status) in new[] { (AiErrorKind.Timeout, "Timeout"), (AiErrorKind.RateLimited, AnswerProblem.ProviderBusy), (AiErrorKind.Unauthorized, AnswerProblem.ProviderKey), (AiErrorKind.Unavailable, "ProviderUnavailable") })
        {
            var failed = await Create(EnglishTopic, "en", new Hosted(fails: kind));
            Verify.That(failed.Result.Status == status && failed.Charged == 0 && failed.Model.Sent.Count == 1, $"{kind}: a clear message, no other model and no charge ({failed.Result.Status})");
        }
        var broken = await Create(EnglishTopic, "en", new Hosted(_ => "not a lesson"));
        Verify.That(broken.Result.Status == "InvalidModelOutput" && broken.Model.GeneralLessons == 2 && broken.Charged == 0, $"an unreadable answer is asked for once more and then refused ({broken.Result.Status}, {broken.Model.GeneralLessons})");
        Verify.That(await Drafts() == before, "none of these saved a lesson");
        var direct = await Create(EnglishTopic, "en", workflow: "Prepare");
        Verify.That(direct is { Result.Status: "Ok", Charged: 1, Page.Draft.Workflow: "Prepare" } && GeneralLesson.Is(direct.Page.Draft) && !Leaks(direct.Model), $"a preparation asked for directly is written the same way ({direct.Result.Status}, charged {direct.Charged})");

        // ---- The demonstration source, approved for external processing -----------------------------------------------------------
        var text = DemoText();
        var demo = await Upload(world.Admin, new SourceInput("Demo physics", "Curriculum", subject, "ar", null, null), text);
        await Approve(world.Admin, demo, HostedTextbooks.OrbitOnly);
        var inside = await Create(ArabicTopic, "ar", new Hosted(_ => throw new AiProviderException(AiErrorKind.Timeout, "hosted-sim", "stop here")));
        Verify.That(inside.Model.Sent.Count == 1 && !inside.Model.Sent[0].Contains("عند ثبات الكتلة"), "approved for ORBIT only, its text is not sent");
        await Approve(world.Admin, demo, "Owned");
        var grounded = await Create(ArabicTopic, "ar");
        Verify.That(grounded.Result.Status == "Ok" && grounded.Model is { GroundedLessons: 1, GeneralLessons: 0 } && grounded.Charged == 1, $"approved as owned, the lesson is written from it ({grounded.Result.Status}, charged {grounded.Charged})");
        Verify.That(grounded.Page is { Sources.Count: > 0 } based && based.Sources.All(x => x.SourceId == demo) && !GeneralLesson.Is(based.Draft) && based.Sections.Any(x => x.Body.Contains("[S1]")), "it cites only the demonstration source and is not marked as general");
        Verify.That(grounded.Page?.Lesson?.Explanations.Any(x => x.Check is { Status: ItemStatus.Verified, Evidence.Sentence.Length: > 0 }) == true, "its statements are verified against the passages");
        Verify.That(!Leaks(grounded.Model) && grounded.Model.Sent[0].Contains("عند ثبات الكتلة"), "the restricted book and the school's document of the same subject are still not sent");
        var other = await Create("photosynthesis chlorophyll", "en");
        Verify.That(other.Result.Status == "Ok" && other.Page is { Sources.Count: 0 } && GeneralLesson.Is(other.Page.Draft) && !Leaks(other.Model), $"a topic the approved source does not have becomes a general lesson ({other.Result.Status})");
    }
}
