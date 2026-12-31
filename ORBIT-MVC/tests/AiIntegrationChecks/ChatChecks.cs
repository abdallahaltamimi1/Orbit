using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Models;

/// <summary>
/// Phase 5.2.5: the floating chatbot's server side, with the REAL services on the isolated database. Only two things are
/// stand-ins, and only in the "chat container" built here: an allow-all quota policy and a scripted model (the very classes
/// the isolated verification host uses). The default container keeps the real closed quota policy, which is checked too.
/// </summary>
internal static class ChatChecks
{
    private const string Global = "الكتاب الوطني: الحركة في بعد واحد. السرعة المتجهة هي الإزاحة مقسومة على الزمن وتقاس بوحدة المتر لكل ثانية.";
    private const string SchoolMaterial = "مذكرة المدرسة الأولى: الضغط هو القوة المؤثرة عموديا على وحدة المساحة ويقاس بوحدة الباسكال.";
    private const string Policy = "سياسة الحضور: على الطالب الحضور قبل بداية الحصة الأولى بعشر دقائق ويجب تقديم عذر مكتوب عند الغياب.";
    private const string TeacherKey = "دليل المعلم: مفتاح الإجابة للسؤال الخامس هو أربعة أمتار ويجب شرح خطوات الحل للطلاب.";
    private const string OtherSchool = "مذكرة مدرسة باء: الشغل هو القوة مضروبة في الإزاحة ويقاس بوحدة الجول.";
    private const string Edition2026 = "الطبعة الأولى: قانون نيوتن الثاني ينص على أن القوة تساوي الكتلة مضروبة في التسارع.";
    private const string Edition2027 = "الطبعة الثانية: قانون نيوتن الثاني ينص على أن القوة تساوي الكتلة مضروبة في التسارع وتقاس بالنيوتن.";

    private const string QGlobal = "ما هي السرعة المتجهة؟";
    private const string QMaterial = "ما هو الضغط؟";
    private const string QPolicy = "ماذا تقول سياسة الحضور عن الحضور قبل الحصة؟";
    private const string QTeacherKey = "ما مفتاح الإجابة للسؤال الخامس؟";
    private const string QOtherSchool = "ما هو الشغل؟";
    private const string QEditions = "ما نص قانون نيوتن الثاني؟";

    private sealed class RecordingProvider : IChatModelProvider
    {
        private readonly ScriptedChatProvider _inner = new();
        public List<ChatRequest> Requests { get; } = [];
        public string Name => _inner.Name;
        public bool IsLocal => true;
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default) { lock (Requests) Requests.Add(request); return _inner.ChatAsync(request, cancellationToken); }
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) => _inner.StreamAsync(request, cancellationToken);
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => _inner.CheckHealthAsync(cancellationToken);
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    public static async Task RunAsync(TestWorld w)
    {
        await w.ResetAiTablesAsync();
        var ids = await SeedAsync(w);
        var provider = new RecordingProvider();
        var clock = new ManualClock();
        using var chat = TestWorld.BuildServices(aiEnabled: true, customize: services =>
        {
            Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(services, provider);
            Replace<TimeProvider>(services, clock);
        });

        await GatesAndQuotaAsync(w, chat);
        await KnowledgeBoundariesAsync(w, chat, ids);
        await ConversationsAsync(w, chat, provider, clock);
        await FailuresAndLimitsAsync(w, chat, provider);
        await NavigationAsync(w, chat);
        await VerificationSetupAsync(w);
        await SchoolInformationAsync(w);   // last: it uses the real clock, and the checks above their own
        await SchoolQuotingAsync(w);
    }

    // ---- 1. gates and the closed quota -------------------------------------------------------------------------------

    private static async Task GatesAndQuotaAsync(TestWorld w, ServiceProvider chat)
    {
        Verify.Section("Chatbot: feature switches, identity guard and the closed quota policy");
        var student = TestWorld.SignedIn(w.StudentA, "Student");
        Verify.That(await Controller(chat, student, c => c.Send(new ChatMessageInput(null, QGlobal), default)) is NotFoundResult, "chatbot switch off: the message endpoint answers 404");
        Verify.That(await Controller(chat, student, c => c.Transcript("x", default)) is NotFoundResult && await Controller(chat, student, c => c.Delete("x", default)) is NotFoundResult, "and so do the other endpoints");

        await Run<AiFeatureService, AiAdminResult>(w.Services, s => s.SetAsync(w.PlatformAdmin, AiFeature.Chatbot, true, default));
        using (var masterOff = TestWorld.BuildServices(aiEnabled: false))
        {
            await using var scope = masterOff.CreateAsyncScope();
            Verify.That(!await scope.ServiceProvider.GetRequiredService<AiFeatureService>().IsEnabledAsync(AiFeature.Chatbot, default), "master switch off: the chatbot stays unavailable even though its own switch is on");
        }
        Verify.That(await Controller(chat, student, c => c.Send(new ChatMessageInput(null, QGlobal), default)) is OkObjectResult, "both switches on: a student is served");
        Verify.That(await Controller(chat, new System.Security.Claims.ClaimsPrincipal(), c => c.Send(new ChatMessageInput(null, QGlobal), default)) is ForbidResult, "a visitor without an identity is refused");
        Verify.That(await Controller(chat, TestWorld.SignedIn(w.StudentA, "Student", "Teacher"), c => c.Send(new ChatMessageInput(null, QGlobal), default)) is ForbidResult, "an account with two roles is refused (the identity is ambiguous)");
        Verify.That(await Controller(chat, TestWorld.SignedIn(Guid.NewGuid(), "Hacker"), c => c.Send(new ChatMessageInput(null, QGlobal), default)) is ForbidResult, "an unknown role is refused");
        Verify.That(await Controller(chat, student, c => c.Send(null, default)) is BadRequestResult, "an empty body is a bad request");

        // The DEFAULT container still has the real, closed quota policy and no scripted model: nothing reaches AI.
        Verify.That(w.Services.GetRequiredService<IAiQuotaPolicy>() is ClosedAiQuotaPolicy, "the production quota policy is still the closed one");
        Verify.That(w.Services.GetRequiredService<IChatModelProvider>().GetType().Name == "OllamaProvider", "and the production model is still the real provider");
        var usageBefore = await UsageCountAsync(w);
        var closed = await Send(w.Services, w.Student, null, QGlobal);
        Verify.That(closed.Status == ChatStatus.QuotaClosed && closed.Citations.Count == 0 && closed.Text.Length > 10, "with the closed quota a student gets a clear 'not available yet' message and no AI call");
        Verify.That(await UsageCountAsync(w) == usageBefore, "a refused request leaves no usage row (no AI was used)");
    }

    // ---- 2. what each role may be told ----------------------------------------------------------------------------------

    private sealed record Ids(Guid Edition26, Guid Edition27);

    private static async Task<Ids> SeedAsync(TestWorld w)
    {
        // Curriculum: two editions that both contain Grade 9 Physics.
        async Task<Guid> Node(Guid? parent, string kind, string code, string ar, string en) =>
            Guid.Parse((await Run<AiCurriculumService, AiAdminResult>(w.Services, s => s.AddAsync(w.PlatformAdmin, new CurriculumNodeInput(parent, kind, code, ar, en, 0), default))).Value!);
        var country = await Node(null, "Country", "JO", "الأردن", "Jordan");
        var curriculum = await Node(country, "Curriculum", "national", "الوطني", "National");
        var e26 = await Node(curriculum, "Edition", "2026", "٢٠٢٦", "2026");
        var subject26 = await Node(await Node(e26, "Grade", "9", "التاسع", "Grade 9"), "Subject", "Physics", "الفيزياء", "Physics");
        var e27 = await Node(curriculum, "Edition", "2027", "٢٠٢٧", "2027");
        var subject27 = await Node(await Node(e27, "Grade", "9", "التاسع", "Grade 9"), "Subject", "Physics", "الفيزياء", "Physics");

        string Global(string title, string scope, Guid node, string text) =>
            Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.CreateAsync(w.PlatformAdmin, new SourceInput(title, scope, node, "ar", null, null), Upload(title + ".txt", text), default)).Result.Value!;
        var globals = new[] { Global("National book", "Curriculum", subject26, ChatChecks.Global), Global("Teacher guide", "TeacherOnly", subject26, TeacherKey),
            Global("Physics 2026", "Curriculum", subject26, Edition2026), Global("Physics 2027", "Curriculum", subject27, Edition2027) };
        string School(AiPrincipal who, string title, string kind, Guid? node, string text) =>
            Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.CreateAsync(who, new SourceInput(title, "School", node, "ar", null, null, kind), Upload(title + ".txt", text), default)).Result.Value!;
        var schools = new[] { (w.SchoolManager, School(w.SchoolManager, "School A notes", "EducationalMaterial", subject26, SchoolMaterial)),
            (w.SchoolManager, School(w.SchoolManager, "School A attendance policy", "Policy", null, Policy)),
            (w.OtherSchoolManager, School(w.OtherSchoolManager, "School B notes", "EducationalMaterial", subject26, OtherSchool)) };

        foreach (var job in (await Run<OrbitIdentityContext, List<AiIngestionJob>>(w.Services, db => db.Set<AiIngestionJob>().ToListAsync())).OrderBy(j => j.CreatedAt))
            await Run<AiIngestionRunner, bool>(w.Services, async runner => { await runner.RunAsync(job.Id, default); return true; });
        foreach (var id in globals) await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.ApproveVersionAsync(w.PlatformAdmin, id, 1, "Permission on file", default));
        foreach (var (who, id) in schools) await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.ApproveVersionAsync(who, id, 1, "Approved by the school", default));
        return new Ids(e26, e27);
    }

    private static async Task KnowledgeBoundariesAsync(TestWorld w, ServiceProvider chat, Ids ids)
    {
        Verify.Section("Chatbot: answers come only from approved sources the person may read (school, role, edition)");
        var teacherB = new AiPrincipal(Guid.NewGuid().ToString(), AiRole.Teacher, w.SchoolB.ToString());
        async Task<ChatReply> Ask(AiPrincipal who, string question) => await Send(chat, who, null, question);
        bool Cites(ChatReply r, string title) => r.Citations.Any(c => c.Title == title);

        var global = await Ask(w.Student, QGlobal);
        Verify.That(global.Status == ChatStatus.Answered && Cites(global, "National book") && global.Text.Contains("السرعة المتجهة") && global.Text.Contains("[S1]"), "a student gets a grounded answer from a global source, with its citation");
        Verify.That(global.Citations.All(c => c.Version == 1 && c.PageStart >= 1 && c.Excerpt.Length > 0), "the citation carries the title, version, pages and an excerpt");

        var own = await Ask(w.Student, QMaterial);
        Verify.That(own.Status == ChatStatus.Answered && Cites(own, "School A notes"), "a student reads their own school's learning material");
        Verify.That((await Ask(w.OtherSchoolStudent, QMaterial)).Status == ChatStatus.NoSources, "a student of another school gets nothing from it");
        Verify.That((await Ask(w.OtherSchoolStudent, QOtherSchool)) is { Status: ChatStatus.Answered } theirs && Cites(theirs, "School B notes"), "and gets their own school's material");
        Verify.That((await Ask(w.Student, QOtherSchool)).Status == ChatStatus.NoSources, "a student never receives another school's material");
        Verify.That((await Ask(teacherB, QMaterial)).Status == ChatStatus.NoSources && (await Ask(teacherB, QPolicy)).Status == ChatStatus.NoSources, "a teacher of another school gets neither school A's material nor its policy");

        Verify.That((await Ask(w.Student, QPolicy)).Status == ChatStatus.NoSources, "a student does NOT get the staff-only policy");
        Verify.That((await Ask(w.Teacher, QPolicy)) is { Status: ChatStatus.Answered } policy && Cites(policy, "School A attendance policy"), "a teacher of the school does");
        // Owner's decision 2026-12-26 (it replaces the one of the same morning): managers add these documents, so their chat reads those of their own school too.
        Verify.That((await Ask(w.SchoolManager, QPolicy)) is { Status: ChatStatus.Answered } managed && Cites(managed, "School A attendance policy"), "and so does the manager of the school");
        Verify.That((await Ask(w.OtherSchoolManager, QPolicy)).Status == ChatStatus.NoSources && (await Ask(w.SchoolManager, QOtherSchool)).Status == ChatStatus.NoSources, "a manager gets nothing of another school");

        Verify.That((await Ask(w.Student, QTeacherKey)).Status == ChatStatus.NoSources, "a student never receives the teacher answer key (protected assessment material)");
        Verify.That((await Ask(w.Teacher, QTeacherKey)).Status == ChatStatus.Answered, "a teacher does");

        Verify.That((await Ask(w.Admin, QGlobal)).Status == ChatStatus.Answered, "the ORBIT admin's chat answers from global knowledge");
        Verify.That((await Ask(w.Admin, QMaterial)).Status == ChatStatus.NoSources && (await Ask(w.Admin, QPolicy)).Status == ChatStatus.NoSources && (await Ask(w.Admin, QOtherSchool)).Status == ChatStatus.NoSources,
            "but never from any school's private material (even though platform admins may read it elsewhere)");

        var editions = await Ask(w.Student, QEditions);
        var titles = editions.Citations.Select(c => c.Title).Distinct().ToList();
        Verify.That(editions.Status == ChatStatus.Answered && titles.Count == 1 && titles[0] is "Physics 2026" or "Physics 2027", $"two curriculum editions never mix in one answer (cited: {string.Join(", ", titles)})");

        // Authorization changes apply at once: revoking a source removes it from the next chat answer.
        var schoolSource = (await Run<AiSourceAdminService, IReadOnlyList<SourceListRow>>(w.Services, s => s.ListAsync(w.SchoolManager, default))).Single(r => r.Source.Title == "School A notes").Source.Id;
        await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.RevokeAuthorizationAsync(w.SchoolManager, schoolSource, "withdrawn", default));
        Verify.That((await Ask(w.Student, QMaterial)).Status == ChatStatus.NoSources, "a revoked source is gone from the very next answer");
        await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.RestoreAuthorizationAsync(w.SchoolManager, schoolSource, "restored", default));

        Verify.That(await UsageCountAsync(w) > 10, "every AI request wrote a usage row");
        await using var scope = w.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var row = await db.Set<AiUsageRecord>().OrderByDescending(r => r.At).FirstAsync();
        Verify.That(row.Task == "Chat" && !typeof(AiUsageRecord).GetProperties().Any(p => p.Name.Contains("Question") || p.Name.Contains("Answer") || p.Name.Contains("Text")),
            "the usage row says what kind of request it was, and has no column for the question or the answer");
    }

    // ---- 2c. quoting the school's documents, and never waiting forever -------------------------------------------------------

    /// <summary>A model that never answers, like a large model on a server that is too slow for it.</summary>
    private sealed class SilentProvider : IChatModelProvider
    {
        private readonly ScriptedChatProvider _inner = new();
        public int Calls;
        public string Name => _inner.Name;
        public bool IsLocal => true;
        public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) => _inner.StreamAsync(request, cancellationToken);
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => _inner.CheckHealthAsync(cancellationToken);
    }

    private static async Task SchoolQuotingAsync(TestWorld w)
    {
        Verify.Section("Chatbot: school documents are quoted when the model is off or too slow, and nobody waits forever");
        await w.ResetAiTablesAsync();
        async Task Add(AiPrincipal manager, string title, string text)
        {
            var id = (await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.CreateAsync(manager, new SourceInput(title, "School", null, "ar", null, null, "Policy", Audience: SourceAudienceDefaults.All), ChatChecks.Upload(title + ".txt", text), default))).Value!;
            var job = await Run<OrbitIdentityContext, Guid>(w.Services, db => db.Set<AiIngestionJob>().Where(j => j.SourceId == id).Select(j => j.Id).SingleAsync());
            await Run<AiIngestionRunner, bool>(w.Services, async runner => { await runner.RunAsync(job, default); return true; });
            await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.ApproveVersionAsync(manager, id, 1, "Approved by the school", default));
        }
        // Times with their two sides swapped, as an older extraction stored them.
        await Add(w.SchoolManager, "Circular", "تعميم داخلي للطلبة. أولا: أوقات الدوام الطابور الصباحي 45:7 صباحا ونهاية الدوام 30:1 ظهرا. ثانيا: تعليمات المدرسة الالتزام بالزي المدرسي واحترام المعلمين.");
        await Add(w.SchoolManager, "Policy", "سياسة المدرسة. .1 الدوام المدرسي الدوام من الساعة 8:00 صباحاG حتى 2:00 ظهرا. .2 الحضور والغياب يبلغ ولي الأمر المدرسة بالغياب في اليوم نفسه.");
        await Add(w.OtherSchoolManager, "Other", ".1 الدوام المدرسي الدوام من الساعة 9:15 صباحا.");

        async Task<(ChatReply Reply, TimeSpan Took)> Ask(Guid user, string question, int modelSeconds, IChatModelProvider model, int answerSeconds = 60)
        {
            using var services = TestWorld.BuildServices(aiEnabled: true, new()
            {
                ["Orbit:Ai:Chat:SchoolModelSeconds"] = modelSeconds.ToString(), ["Orbit:Ai:Chat:AnswerTimeoutSeconds"] = answerSeconds.ToString()
            }, s => { Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy()); Replace<IChatModelProvider>(s, model); });
            await using var scope = services.CreateAsyncScope();
            var who = await scope.ServiceProvider.GetRequiredService<IAiPrincipalResolver>().ResolveAsync(TestWorld.SignedIn(user, "Student"));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var reply = await scope.ServiceProvider.GetRequiredService<AiChatService>().SendAsync(who, null, question, default);
            return (reply, watch.Elapsed);
        }

        var silent = new SilentProvider();
        foreach (var question in new[] { "اوقات الدوام", "متى يبدأ الدوام؟", "الساعة كم بنبلش دوام؟", "What are the school working hours?" })
        {
            var (reply, _) = await Ask(w.StudentA, question, 0, silent);
            Verify.That(reply.Status == ChatStatus.Answered && reply.Text.Contains("8:00") && reply.Text.Contains("7:45") && reply.Text.Contains("1:30") && !reply.Text.Contains("9:15"),
                $"'{question}' quotes school A's hours with the times the right way round: [{reply.Status}] {reply.Text}");
            Verify.That(reply.Citations.Count == 2 && !reply.Text.Contains("G "), "both documents are cited and the stray letter is gone");
        }
        Verify.That(silent.Calls == 0, "with SchoolModelSeconds 0 no model is asked");

        var (hours, _) = await Ask(w.StudentA, "اوقات الدوام", 0, silent);
        var view = hours.School!;
        Verify.That(view.Rtl && view.Warning is not null && view.Answer.Count == 3 && view.Answer.Any(a => a.Contains("«Circular»") && a.Contains("1:30") && !a.Contains("2:00"))
            && view.Answer.Any(a => a.Contains("«Policy»") && a.Contains("2:00") && !a.Contains("1:30")), "differing hours are listed per document, none is chosen: " + string.Join(" / ", view.Answer));
        var (ends, _) = await Ask(w.StudentA, "What time does school end?", 0, silent);
        Verify.That(!ends.School!.Rtl && ends.School.Answer.Any(a => a.Contains("School ends") && a.Contains("p.m.")) && ends.School.Answer.Any(a => a.Contains("«Policy»") && !a.Contains("8:00")) && ends.School.Answer.Any(a => a.Contains("«Circular»")),
            "a question about the end is answered with the end only: " + string.Join(" / ", ends.School.Answer));
        await Add(w.SchoolManager, "Timetable", "تعليمات المدرسة • عدم استخدام الهاتف أثناء الحصص. • احترام المعلمين. ثانيا: أوقات الدوام النشاط الوقت الطابور الصباحي 7:45 صباحا الاستراحة 10:15 – 10:35 صباحا نهاية الدوام 1:30 ظهرا <img src=x onerror=alert(1)>");
        var (table, _) = await Ask(w.StudentA, "اوقات الدوام", 0, silent);
        var schedule = table.School!.Sections.Single(p => p.Source == "Timetable");
        Verify.That(schedule.Rows.Count == 3 && schedule.Rows[1] == new SchoolFact("الاستراحة", "10:15 – 10:35 صباحا") && schedule.Points.Single().Contains("<img"),
            "a flattened schedule becomes rows, and markup in a document stays plain text");
        var (phone, _) = await Ask(w.StudentA, "ما هي تعليمات المدرسة بخصوص الهاتف؟", 0, silent);
        Verify.That(phone.School!.Sections.Count == 0 && phone.School.Answer.Single().StartsWith("عدم استخدام الهاتف") && !phone.Text.Contains("احترام"), "a narrow question gets only its sentence: " + phone.Text);

        var (rules, _) = await Ask(w.StudentA, "ما هي تعليمات المدرسة؟", 0, silent);
        Verify.That(rules.Status == ChatStatus.Answered && rules.Text.Contains("الزي المدرسي"), "the instructions are quoted: " + rules.Text);
        var (holiday, _) = await Ask(w.StudentA, "متى العطلة المدرسية؟", 0, silent);
        Verify.That(holiday.Status == ChatStatus.NoSources && holiday.Citations.Count == 0, "what the documents do not say is not invented: " + holiday.Text);
        var (foreign, _) = await Ask(w.StudentB, "اوقات الدوام", 0, silent);
        Verify.That(foreign.Text.Contains("9:15") && !foreign.Text.Contains("8:00") && !foreign.Text.Contains("7:45"), "a student of school B reads only school B's hours");

        // Natural questions, none of which uses the wording of a heading. No model is asked for any of them.
        await Add(w.SchoolManager, "Conduct", ".1 الحضور والغياب يبلغ ولي الأمر المدرسة بالغياب في اليوم نفسه. يقدم الطالب عذرا خلال ثلاثة أيام. .2 السلوك يسجل التأخر بعد الساعة 8:00. عدم استخدام الهاتف أثناء الحصص إلا بإذن المعلم. يمنع التنمر. يمنع الغش.");
        var calls = silent.Calls;
        foreach (var (question, expected) in new[] { ("هل مسموح الهاتف؟", "الهاتف"), ("بقدر أجيب تلفوني عالمدرسة؟", "الهاتف"), ("Can I bring my phone to school?", "الهاتف"),
            ("ماذا أفعل إذا غبت؟", "الغياب"), ("شو أعمل إذا تأخرت؟", "التأخر"), ("الموبايل؟", "الهاتف"), ("هل التنمر ممنوع؟", "التنمر"), ("هل الغش مسموح؟", "الغش") })
        {
            var (found, _) = await Ask(w.StudentA, question, 0, silent);
            Verify.That(found.Status == ChatStatus.Answered && found.School is not null && found.Text.Contains(expected), $"'{question}' is answered from the school's documents: [{found.Status}] {found.Text}");
        }
        foreach (var question in new[] { "هل مسموح السباحة بالمدرسة؟", "Are pets allowed at school?" })
        {
            var (missing, _) = await Ask(w.StudentA, question, 0, silent);
            Verify.That(missing.Status == ChatStatus.NoSources && missing.Citations.Count == 0 && missing.Text.Length > 10, $"'{question}' is not in the documents and says so: [{missing.Status}] {missing.Text}");
        }
        var (stranger, _) = await Ask(w.StudentB, "هل مسموح الهاتف؟", 0, silent);
        Verify.That(!stranger.Text.Contains("الهاتف أثناء") && stranger.Citations.All(c => c.Title == "Other"), "another school's rule is never shown: " + stranger.Text);
        Verify.That(silent.Calls == calls, "none of these asked a model");
        foreach (var question in new[] { "ما هي علاماتي؟", "متى امتحان الرياضيات؟", "اشرح قانون نيوتن الثاني", "What is my timetable?" })
            Verify.That(!SchoolQuestions.MayBeAboutDocuments(new ChatWords(question)) || !SchoolQuestions.AsksForRule(new ChatWords(question)), $"'{question}' is not taken for a school rule");

        var (slow, took) = await Ask(w.StudentA, "اوقات الدوام", 5, silent, 8);
        Verify.That(silent.Calls == 1 && slow.Status == ChatStatus.Answered && slow.Text.Contains("8:00") && took < TimeSpan.FromSeconds(8), $"a model that never answers is dropped after 5 s and the document is quoted ({took.TotalSeconds:F1} s)");
        var (none, waited) = await Ask(w.IndependentStudent, "What is Newton's second law?", 0, silent, 5);
        Verify.That(waited < TimeSpan.FromSeconds(8) && none.Status != ChatStatus.Answered, $"a question without school documents also ends within the limit: [{none.Status}] ({waited.TotalSeconds:F1} s)");
    }

    // ---- 2b. questions about the school itself -----------------------------------------------------------------------------

    /// <summary>Stands in for the hosted model that sorts questions: it always answers with the entry it was told to choose.</summary>
    private sealed class SortingModel : IChatModelProvider
    {
        public string Entry { get; set; } = "unclear";
        public bool Down { get; set; }
        public bool Stuck { get; set; }
        public List<ChatRequest> Requests { get; } = [];
        public string Name => "sorting";
        public bool IsLocal => false;
        public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            if (Stuck) await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            if (Down) throw new AiProviderException(AiErrorKind.Unavailable, Name, "scripted: down");
            return new ChatResponse(JsonSerializer.Serialize(new { intent = Entry }), "scripted", Name, TimeSpan.Zero, 1, 1, false);
        }
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { yield return (await ChatAsync(request, ct)).Text; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new ProviderHealth(true, null, [], null));
    }

    /// <summary>
    /// "When does the school day start?" must reach the documents of the person's own school, and only those. Every person signs in through the real
    /// identity resolver, so a missing or a second school is decided by the database, as in the application.
    /// </summary>
    private static async Task SchoolInformationAsync(TestWorld w)
    {
        Verify.Section("Chatbot: questions about the school reach the approved documents of that school");
        const string Question = "متى يبدأ الدوام المدرسي صباحا؟", StaffQuestion = "متى يبدأ اجتماع المعلمين الأسبوعي؟", PendingQuestion = "أين تتجمع حافلات الرحلة المدرسية؟";
        async Task<string> Upload(AiPrincipal manager, string title, SourceAudience audience, string text, bool approve = true)
        {
            var id = (await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.CreateAsync(manager, new SourceInput(title, "School", null, "ar", null, null, "Policy", Audience: audience), ChatChecks.Upload(title + ".txt", text), default))).Value!;
            var job = await Run<OrbitIdentityContext, Guid>(w.Services, db => db.Set<AiIngestionJob>().Where(j => j.SourceId == id).Select(j => j.Id).SingleAsync());
            await Run<AiIngestionRunner, bool>(w.Services, async runner => { await runner.RunAsync(job, default); return true; });
            if (approve) await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.ApproveVersionAsync(manager, id, 1, "Approved by the school", default));
            return id;
        }
        const string DayA = "School A day", DayB = "School B day", Staff = "School A staff", Trip = "School A trip";
        var dayA = await Upload(w.SchoolManager, DayA, SourceAudienceDefaults.All, "يبدأ الدوام المدرسي في مدرستنا الساعة السابعة والنصف صباحا وينتهي الساعة الثانية ظهرا. هذا موعد الدوام من الأحد إلى الخميس.");
        var dayB = await Upload(w.OtherSchoolManager, DayB, SourceAudienceDefaults.All, "يبدأ الدوام المدرسي في مدرستنا الساعة الثامنة صباحا وينتهي الساعة الثالثة ظهرا.");
        var staff = await Upload(w.SchoolManager, Staff, SourceAudience.Management | SourceAudience.Teachers, "يبدأ اجتماع المعلمين الأسبوعي يوم الثلاثاء الساعة الواحدة ظهرا في غرفة المصادر.");
        var trip = await Upload(w.SchoolManager, Trip, SourceAudienceDefaults.All, "تتجمع حافلات الرحلة المدرسية أمام البوابة الشرقية يوم الخميس.", approve: false);

        var (sorting, local) = (new SortingModel(), new RecordingProvider());
        ServiceProvider Build(string sorter) => TestWorld.BuildServices(aiEnabled: true, new() { ["Orbit:Ai:Assistant:Provider"] = sorter, ["Orbit:Ai:Providers:HostedAllowed"] = "true" }, services =>
        {
            Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(services, local);
            services.AddKeyedSingleton<IChatModelProvider>("sorting", sorting);
        });
        using var chat = Build("sorting");
        using var byWords = Build("");
        async Task<ChatReply> Ask(Guid user, string role, string question, string entry, ServiceProvider? with = null, ChatPage? page = null)
        {
            sorting.Entry = entry;
            await using var scope = (with ?? chat).CreateAsyncScope();
            var who = await scope.ServiceProvider.GetRequiredService<IAiPrincipalResolver>().ResolveAsync(TestWorld.SignedIn(user, role));
            return await scope.ServiceProvider.GetRequiredService<AiChatService>().SendAsync(who, null, question, default, page);
        }
        static bool Only(ChatReply r, string title) => r.Status == ChatStatus.Answered && r.Citations.Count > 0 && r.Citations.All(c => c.Title == title);
        static string Flat(ChatReply r) => $"[{r.Status}] {r.Text} ({string.Join(", ", r.Citations.Select(c => c.Title))})";

        foreach (var entry in new[] { "school_information", "unclear" })
        {
            var (student, teacher, other) = (await Ask(w.StudentA, "Student", Question, entry), await Ask(w.TeacherA, "Teacher", Question, entry), await Ask(w.StudentB, "Student", Question, entry));
            Verify.That(Only(student, DayA) && Only(teacher, DayA), $"{entry}: a student and a teacher of school A are answered from school A's document: {Flat(student)}");
            Verify.That(Only(other, DayB), $"{entry}: the same question of a student of school B is answered from school B's: {Flat(other)}");
        }
        Verify.That(sorting.Requests.All(r => !string.Join('\n', r.Messages.Select(m => m.Content)).Contains("السابعة")), "the model that sorts questions never sees the text of a document");
        Verify.That(Only(await Ask(w.StudentA, "Student", Question, "unclear", page: new ChatPage($"/schools/{w.SchoolB}/dashboard", null, null, null)), DayA), "a page of another school in the request changes nothing");

        Verify.That(Only(await Ask(w.TeacherA, "Teacher", StaffQuestion, "school_information"), Staff), "a teacher reads a document for teachers");
        Verify.That(await Ask(w.StudentA, "Student", StaffQuestion, "school_information") is { Status: ChatStatus.NoSources, Citations.Count: 0 }, "a student does not: the audience still decides");
        Verify.That(await Ask(w.StudentA, "Student", PendingQuestion, "school_information") is { Status: ChatStatus.NoSources, Citations.Count: 0 }, "a document that is not approved yet is not used");
        Verify.That(await Ask(w.StudentA, "Student", "xyzzy plugh", "unclear") is { Status: ChatStatus.Answered, Citations.Count: 0 } lost && lost.Text.Contains("did not fully understand"), "a question the documents do not answer still gets the honest 'not understood'");
        var asked = local.Requests.Count;
        foreach (var (user, role, what) in new[] { (w.IndependentStudent, "Student", "a student without a school"), (w.StudentInTwoSchools, "Student", "a student in two schools"), (w.IndependentTeacher, "Teacher", "a teacher without a school"),
            (w.TeacherInTwoSchools, "Teacher", "a teacher in two schools"), (w.TeacherInactive, "Teacher", "a teacher whose membership ended"), (w.SchoolAdminBoth, "School", "a manager of two schools"),
            (w.SchoolAdminRemoved, "School", "a manager whose membership ended"), (w.SchoolAdminPending, "School", "the manager of a school that is not approved"), (w.PlatformAdmin, "Admin", "the ORBIT admin") })
            foreach (var entry in new[] { "school_information", "unclear", "learning" })
                Verify.That(await Ask(user, role, Question, entry) is { Citations.Count: 0 } none && !none.Text.Contains("السابعة") && !none.Text.Contains("الثامنة"), $"{what} gets no school document ({entry})");
        Verify.That(local.Requests.Count == asked, "and for none of them was the answering model asked");

        Verify.That(Only(await Ask(w.StudentA, "Student", Question, "", byWords), DayA), "without the sorting model the question reaches the documents too");

        // The owner's own words, and the same question in English. The sorting model is wrong, writes nonsense or is down: clear words still reach the documents.
        const string Hours = "School A hours", English = "What time does the school day start?";
        var hours = await Upload(w.SchoolManager, Hours, SourceAudienceDefaults.All, "School hours: the school day starts at 7:30 in the morning and ends at 2:00 in the afternoon. Students wear the school uniform.");
        foreach (var entry in new[] { "unclear", "learning", "not_offered", "help", "open:Nav.Timetable", "no such entry", "" })
        {
            var (arabic, day, english) = (await Ask(w.StudentA, "Student", "متى موعد الدوام", entry), await Ask(w.TeacherA, "Teacher", "موعد دوام المدرسة", entry), await Ask(w.StudentA, "Student", English, entry));
            Verify.That(Only(arabic, DayA) && Only(day, DayA) && Only(english, Hours) && english.Text.Contains("7:30"), $"clear words win over the entry '{entry}': {Flat(english)} / {Flat(arabic)}");
        }
        sorting.Down = true;
        Verify.That(Only(await Ask(w.StudentA, "Student", English, ""), Hours), "and they win while the sorting model is down");
        sorting.Down = false;
        Verify.That(Only(await Ask(w.StudentA, "Student", English, "", byWords), Hours), "and without a sorting model");
        Verify.That(await Ask(w.StudentB, "Student", English, "unclear") is { Citations.Count: 0 } foreign && !foreign.Text.Contains("7:30"), "a student of school B gets nothing of school A's hours");

        // Clear words choose the place to look, never the permission: a document that waits for approval stays closed until it is approved.
        const string Holiday = "School A holiday", HolidayQuestion = "When is the school holiday?";
        var holiday = await Upload(w.SchoolManager, Holiday, SourceAudienceDefaults.All, "The school holiday is on Sunday the tenth of January. The school holiday lasts one week.", approve: false);
        Verify.That((await Ask(w.StudentA, "Student", HolidayQuestion, "")).Citations.All(c => c.Title != Holiday), "an unapproved document is not used for a clear question");
        await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.ApproveVersionAsync(w.SchoolManager, holiday, 1, "Approved by the school", default));
        Verify.That(Only(await Ask(w.StudentA, "Student", HolidayQuestion, ""), Holiday), "the same question finds it after the approval");
        Verify.That((await Ask(w.StudentB, "Student", HolidayQuestion, "")).Citations.Count == 0, "and another school still gets nothing");
        await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.RetireAsync(w.SchoolManager, holiday, default));

        // Only clear words skip the sorting model.
        bool Clear(string asked) => SchoolQuestions.IsClear(new ChatWords(asked));
        Verify.That(new[] { English, "When does school open?", "What is the school uniform?", "متى موعد الدوام", "متى تبدأ المدرسة؟", "ما هو الزي المدرسي؟" }.All(Clear), "questions about the school are recognised in both languages");
        Verify.That(!new[] { "What is uniform motion?", "وظيفة بدوام جزئي", "When is my next meeting?", "Create an announcement about school hours", "انشر إعلان عن موعد الدوام", "How many students broke the school rules?", "ما قانون نيوتن الثاني؟" }.Any(Clear),
            "a lesson, a job, a meeting, an order and a figure are not");

        // Without one clear school nothing is searched, and the person is told why instead of "I did not understand".
        var beforeUnclear = local.Requests.Count;
        foreach (var (entry, with) in new[] { ("school_information", chat), ("unclear", chat), ("learning", chat), ("", byWords) })
            foreach (var (user, role, what) in new[] { (w.StudentInTwoSchools, "Student", "a student in two schools"), (w.SchoolAdminBoth, "School", "a manager of two schools"),
                (w.SchoolAdminRemoved, "School", "a manager whose membership ended"), (w.SchoolAdminPending, "School", "the manager of a school that is not approved") })
            {
                var nowhere = await Ask(user, role, English, entry, with);
                Verify.That(nowhere is { Citations.Count: 0 } && nowhere.Text.Contains("one verified school"), $"{what} is told that the school is not clear ({entry}): {Flat(nowhere)}");
            }
        Verify.That(local.Requests.Count == beforeUnclear, "and the answering model was not asked");

        await TurnsAsync();
        await ManagerAsync();
        Verify.That(!(await Ask(w.StudentA, "Student", "How many AI credits do I have?", "credits")).Text.Contains("documents"), "a question about the person's own data keeps its own answer");
        await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.RetireAsync(w.SchoolManager, hours, default));
        await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.RevokeAuthorizationAsync(w.SchoolManager, dayA, "withdrawn", default));
        Verify.That(await Ask(w.StudentA, "Student", Question, "school_information") is { Status: ChatStatus.NoSources, Citations.Count: 0 }, "a revoked document is gone from the next answer");

        foreach (var (manager, id) in new[] { (w.SchoolManager, dayA), (w.OtherSchoolManager, dayB), (w.SchoolManager, staff), (w.SchoolManager, trip) })
            await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.RetireAsync(manager, id, default));

        // Going to a page and asking about its content, with a sorting model that is wrong or that never answers.
        async Task TurnsAsync()
        {
            Verify.Section("Chatbot: a page is opened without a model, and every turn ends");
            using var slow = TestWorld.BuildServices(aiEnabled: true, new() { ["Orbit:Ai:Assistant:Provider"] = "sorting", ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Chat:SchoolModelSeconds"] = "0", ["Orbit:Ai:Chat:AnswerTimeoutSeconds"] = "5" }, services =>
            {
                Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
                Replace<IChatModelProvider>(services, local);
                services.AddKeyedSingleton<IChatModelProvider>("sorting", sorting);
            });
            await using var scope = slow.CreateAsyncScope();
            async Task<ChatReply> Send(Guid user, string role, string question, string? conversation = null, CancellationToken stop = default) => await scope.ServiceProvider.GetRequiredService<AiChatService>().SendAsync(
                await scope.ServiceProvider.GetRequiredService<IAiPrincipalResolver>().ResolveAsync(TestWorld.SignedIn(user, role)), conversation, question, stop);
            sorting.Entry = "learning";
            sorting.Stuck = true;
            var calls = sorting.Requests.Count;
            foreach (var (user, role, question, path) in new[]
            {
                (w.StudentA, "Student", "ادخل جدولي", "/student/timetable"), (w.StudentA, "Student", "ادخل على القنوات التعليمية", "/channel-workspace"),
                (w.TeacherA, "Teacher", "ادخل جدولي", "/teacher/timetable"), (w.TeacherA, "Teacher", "ادخل على القنوات التعليمية", "/teacher/channels"),
                (w.SchoolAdminA, "School", "ادخل على القنوات التعليمية", $"/school-channels?schoolId={w.SchoolA}"), (w.PlatformAdmin, "Admin", "ادخل على المستخدمين", "/admin/users")
            })
                Verify.That(await Send(user, role, question) is { OpenPage: true, Kind: ChatKinds.Navigation, Links.Count: 1 } moved && moved.Links[0].Href == path, $"{role}: {question} -> {path}");
            foreach (var (user, role) in new[] { (w.StudentA, "Student"), (w.TeacherA, "Teacher") })
            {
                var open = await Send(user, role, "ادخل جدولي");
                var today = await Send(user, role, "شو جدولي اليوم؟", open.ConversationId);
                var next = await Send(user, role, "وبكرا؟", open.ConversationId);
                Verify.That(new[] { today, next }.All(r => r is { OpenPage: false, Status: not ChatStatus.Timeout } && r.Kind != ChatKinds.Navigation) && today.ConversationId == open.ConversationId, $"{role}: today's timetable and the follow-up are information: {Flat(today)} / {Flat(next)}");
            }
            Verify.That(sorting.Requests.Count == calls, "none of these asked a model");

            const string Unclear = "احكيلي شي عن وضع الأمور عندي";
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var late = await Send(w.StudentA, "Student", Unclear);
            Verify.That(late is { Status: ChatStatus.Timeout, Text.Length: > 0, OpenPage: false } && watch.Elapsed < TimeSpan.FromSeconds(10), $"a sorting model that never answers ends as a time limit after {watch.Elapsed.TotalSeconds:0.0} s: {Flat(late)}");
            Verify.That(await Send(w.StudentA, "Student", "ادخل جدولي", late.ConversationId) is { OpenPage: true } after && after.ConversationId == late.ConversationId, "and the conversation goes on afterwards");
            using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
            var stopped = await Send(w.StudentA, "Student", Unclear, late.ConversationId, stop.Token);
            Verify.That(stopped.Status == ChatStatus.Cancelled, "Stop is a cancellation, not a time limit: " + Flat(stopped));
            sorting.Stuck = false;
        }

        // A manager asks about the documents that they are responsible for: their own school, approved, with management in the audience.
        async Task ManagerAsync()
        {
            async Task<ChatReply> Manager(Guid user, string question, string entry, ServiceProvider? with = null, ChatPage? page = null) => await Ask(user, "School", question, entry, with, page);
            foreach (var entry in new[] { "school_information", "unclear", "learning", "" })
            {
                var (a, b) = (await Manager(w.SchoolAdminA, Question, entry), await Manager(w.SchoolAdminB, Question, entry));
                Verify.That(Only(a, DayA) && Only(b, DayB), $"each manager is answered from the document of their own school ({entry}): {Flat(a)} / {Flat(b)}");
            }
            Verify.That(Only(await Manager(w.SchoolAdminA, English, "", byWords), Hours), "the manager is answered without the sorting model too");
            Verify.That(await Manager(w.SchoolAdminB, English, "unclear") is { Citations.Count: 0 } foreign && !foreign.Text.Contains("7:30"), "the manager of school B gets nothing of school A's hours");
            Verify.That(Only(await Manager(w.SchoolAdminA, Question, "unclear", page: new ChatPage($"/schools/{w.SchoolB}/dashboard", null, null, null)), DayA), "a page of another school in the request changes nothing for the manager");

            // This question is not one of the clear ones, so the entry of the sorting model decides.
            Verify.That(Only(await Manager(w.SchoolAdminA, StaffQuestion, "school_information"), Staff), "the manager reads a document for management and teachers");
            Verify.That(await Manager(w.SchoolAdminA, PendingQuestion, "school_information") is { Status: ChatStatus.NoSources, Citations.Count: 0 }, "a document that is not approved is not used, even for the manager who uploaded it");
            await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.ChangeAudienceAsync(w.SchoolManager, staff, SourceAudience.Teachers, default));
            Verify.That(await Manager(w.SchoolAdminA, StaffQuestion, "school_information") is { Citations.Count: 0 }, "a document without management in its audience stays closed");
            await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.ChangeAudienceAsync(w.SchoolManager, staff, SourceAudience.Management | SourceAudience.Teachers, default));

            await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.RevokeAuthorizationAsync(w.SchoolManager, hours, "withdrawn", default));
            Verify.That(await Manager(w.SchoolAdminA, English, "") is { Citations.Count: 0 } revoked && !revoked.Text.Contains("7:30"), "a revoked document is gone from the manager's next answer");
            await Run<AiSourceAdminService, AiAdminResult>(w.Services, s => s.RestoreAuthorizationAsync(w.SchoolManager, hours, "restored", default));
        }
    }

    // ---- 3. conversations ---------------------------------------------------------------------------------------------

    private static async Task ConversationsAsync(TestWorld w, ServiceProvider chat, RecordingProvider provider, ManualClock clock)
    {
        Verify.Section("Chatbot: conversations are bounded, owned by one person and forgotten");
        var first = await Send(chat, w.Student, null, QGlobal);
        var second = await Send(chat, w.Student, first.ConversationId, "والإزاحة؟");
        Verify.That(second.ConversationId == first.ConversationId, "a follow-up stays in the same conversation");
        ChatRequest lastRequest; lock (provider.Requests) lastRequest = provider.Requests.Last();
        Verify.That(lastRequest.Messages.Count(m => m.Role == ChatRole.User) == 2 && lastRequest.Messages.Any(m => m.Role == ChatRole.Assistant), "the follow-up reaches the model together with the earlier question and answer");

        for (var i = 0; i < 6; i++) await Send(chat, w.Student, first.ConversationId, QGlobal);
        lock (provider.Requests) lastRequest = provider.Requests.Last();
        Verify.That(lastRequest.Messages.Count <= 1 + 6 + 1, $"never more than 6 earlier messages go to the model ({lastRequest.Messages.Count} sent)");
        var store = chat.GetRequiredService<ChatConversationStore>();
        var stored = store.Find(first.ConversationId, w.Student)!;
        Verify.That(store.Snapshot(stored).Count <= 24, $"at most 24 messages are kept ({store.Snapshot(stored).Count} stored)");

        Verify.That(store.Find(first.ConversationId, w.OtherSchoolStudent) is null && store.Find(first.ConversationId, w.Teacher) is null && store.Find(first.ConversationId, AiPrincipal.Anonymous) is null,
            "another student, a teacher and an anonymous caller cannot open the conversation");
        Verify.That(store.Find(first.ConversationId, w.Student with { Role = AiRole.Teacher }) is null && store.Find(first.ConversationId, w.Student with { SchoolId = w.SchoolB.ToString() }) is null,
            "the same account with another role or school cannot open it either");
        var stolen = await Send(chat, w.OtherSchoolStudent, first.ConversationId, QOtherSchool);
        Verify.That(stolen.ConversationId != first.ConversationId && store.Find(first.ConversationId, w.Student) is not null, "using someone else's conversation id only starts a NEW conversation and leaves theirs untouched");
        Verify.That(!(await Run<ChatConversationStore, IReadOnlyList<ChatTurn>>(chat, s => Task.FromResult(s.Snapshot(s.Find(stolen.ConversationId, w.OtherSchoolStudent)!)))).Any(t => t.Text.Contains("السرعة")),
            "the new conversation contains none of the other person's messages");

        var student = TestWorld.SignedIn(w.StudentA, "Student");
        Verify.That(await Controller(chat, student, c => c.Transcript(first.ConversationId, default)) is OkObjectResult, "the owner can read the transcript (page changes keep the conversation)");
        Verify.That(await Controller(chat, TestWorld.SignedIn(w.StudentB, "Student"), c => c.Transcript(first.ConversationId, default)) is NotFoundResult, "another student gets 404 for it");
        await Controller(chat, TestWorld.SignedIn(w.StudentB, "Student"), c => c.Delete(first.ConversationId, default));
        Verify.That(store.Find(first.ConversationId, w.Student) is not null, "another student cannot delete it");
        Verify.That(await Controller(chat, student, c => c.Delete(first.ConversationId, default)) is NoContentResult && store.Find(first.ConversationId, w.Student) is null, "'New conversation' (delete) forgets it on the server");

        // Persistence (ai.ChatConversations): memory is only the working copy; the stored copy is owner-only and bounded in time.
        clock.Advance(TimeSpan.FromSeconds(1));   // distinct last-use times (the manual clock otherwise gives every conversation the same instant)
        var idle = await Send(chat, w.Teacher, null, QGlobal);
        clock.Advance(TimeSpan.FromMinutes(31));
        var reloaded = store.Find(idle.ConversationId, w.Teacher);
        Verify.That(reloaded is not null && store.Snapshot(reloaded).Count == 2,
            "after 30 idle minutes a conversation leaves memory but is reloaded from storage for its owner, with its messages");
        Verify.That(store.Find(idle.ConversationId, w.Student) is null && store.Find(idle.ConversationId, w.Teacher with { SchoolId = w.SchoolB.ToString() }) is null,
            "the stored copy is still invisible to anyone else, or to the same account in another school");
        var persistence = chat.GetRequiredService<ChatConversationPersistence>();
        var restarted = new ChatConversationStore(Microsoft.Extensions.Options.Options.Create(new ChatOptions()), clock, persistence);
        Verify.That(restarted.Find(idle.ConversationId, w.Teacher) is { } survived && restarted.Snapshot(survived).Count == 2,
            "a conversation survives an application restart (a new store over the same database)");
        Verify.That(restarted.Latest(w.Teacher)?.Id == idle.ConversationId && restarted.Latest(w.OtherSchoolStudent)?.Id != idle.ConversationId,
            "a new tab resumes the owner's latest conversation, never someone else's");
        Verify.That(await Controller(chat, TestWorld.SignedIn(w.StudentA, "Student"), c => c.Latest(default)) is OkObjectResult or NotFoundResult,
            "GET ai/chat/conversations/latest answers for a signed-in person");
        var history = restarted.History(w.Teacher);
        Verify.That(history.Any(h => h.Id == idle.ConversationId && h.Title.Length > 0 && h.Messages == 2) && restarted.History(w.Student).All(h => h.Id != idle.ConversationId),
            "the owner's conversation history lists it with a title from the first question; nobody else's history does");
        Verify.That(await Controller(chat, TestWorld.SignedIn(w.StudentA, "Student"), c => c.History(default)) is OkObjectResult,
            "GET ai/chat/conversations returns the signed-in person's own history");
        clock.Advance(TimeSpan.FromDays(31));
        var later = new ChatConversationStore(Microsoft.Extensions.Options.Options.Create(new ChatOptions()), clock, persistence);
        Verify.That(later.Find(idle.ConversationId, w.Teacher) is not null, "with no approved retention policy nothing is deleted silently: still there after 31 days");
        var policy = new ChatConversationPersistence(chat.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new ChatOptions { PersistDays = 30 }), clock, chat.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ChatConversationPersistence>>());
        var withPolicy = new ChatConversationStore(Microsoft.Extensions.Options.Options.Create(new ChatOptions { PersistDays = 30 }), clock, policy);
        Verify.That(withPolicy.Find(idle.ConversationId, w.Teacher) is null, "an explicitly configured 30-day policy hides it");
        withPolicy.Start(w.Teacher);   // starting a conversation applies the configured policy
        Verify.That(await Run<Orbit.Web.Data.OrbitIdentityContext, bool>(chat, db => db.Set<Orbit.Web.Data.ChatConversationRecord>().AnyAsync(x => x.Id == idle.ConversationId)) == false,
            "and deletes the expired row, only because that policy was configured");
        var ids = new List<string>();
        for (var i = 0; i < 4; i++) ids.Add((await Send(chat, w.SchoolManager, null, QGlobal)).ConversationId);
        Verify.That(ids.All(id => store.Find(id, w.SchoolManager) is not null), "starting new conversations keeps the earlier ones: all 4 can be reopened (memory holds 3, storage keeps all)");
        Verify.That(ids.All(id => store.History(w.SchoolManager).Any(h => h.Id == id)), "and all 4 appear in the person's history");
        store.Remove(ids[0], w.SchoolManager);
        Verify.That(store.Find(ids[0], w.SchoolManager) is null && store.History(w.SchoolManager).All(h => h.Id != ids[0]) && store.Find(ids[1], w.SchoolManager) is not null,
            "explicit deletion removes exactly that conversation and leaves the others");
        Verify.That((await Send(chat, w.Teacher, "no-such-conversation", QGlobal)).ConversationId != "no-such-conversation", "an unknown conversation id is replaced by a new conversation");

        // A change of who may read what (here: the school manager changes a source's audience) must not let earlier answers live on.
        // Those answers were built from sources the person may no longer be allowed to read; they are neither shown again nor sent
        // to the model as conversation history.
        var remembered = await Send(chat, w.Student, null, QMaterial);
        var withHistory = await Send(chat, w.Student, remembered.ConversationId, QMaterial);
        lock (provider.Requests) lastRequest = provider.Requests.Last();
        Verify.That(withHistory.ConversationId == remembered.ConversationId && lastRequest.Messages.Any(m => m.Role == ChatRole.Assistant),
            "control: without any change the follow-up keeps its conversation and sends the earlier answer as history");
        var schoolSource = (await Run<AiSourceAdminService, IReadOnlyList<SourceListRow>>(chat, s => s.ListAsync(w.SchoolManager, default)))
            .First(row => row.Source.SchoolKind == "EducationalMaterial").Source;
        var newAudience = schoolSource.Audience == SourceAudienceDefaults.All ? SourceAudience.Management | SourceAudience.Teachers : SourceAudienceDefaults.All;
        Verify.That((await Run<AiSourceAdminService, AiAdminResult>(chat, s => s.ChangeAudienceAsync(w.SchoolManager, schoolSource.Id, newAudience, default))).Ok, "the manager changes the audience");
        Verify.That(await Controller(chat, student, c => c.Transcript(remembered.ConversationId, default)) is NotFoundResult && store.Find(remembered.ConversationId, w.Student) is null,
            "the old conversation can no longer be opened (its earlier answers and citations are not shown again)");
        var afterChange = await Send(chat, w.Student, remembered.ConversationId, QGlobal);   // a national question still reaches the model
        lock (provider.Requests) lastRequest = provider.Requests.Last();
        Verify.That(afterChange.ConversationId != remembered.ConversationId && !lastRequest.Messages.Any(m => m.Role == ChatRole.Assistant),
            "the next message starts a fresh conversation and the model receives none of the old answers");
        await Run<AiSourceAdminService, AiAdminResult>(chat, s => s.ChangeAudienceAsync(w.SchoolManager, schoolSource.Id, schoolSource.Audience, default));

        // Memory stays bounded: expired conversations of people who never come back are swept away by anybody else's activity.
        for (var user = 0; user < 30; user++) await Send(chat, new AiPrincipal(Guid.NewGuid().ToString(), AiRole.Student, w.SchoolA.ToString()), null, QGlobal);
        var heldBefore = store.Count;
        Verify.That(heldBefore >= 30, $"{heldBefore} conversations are held while people are active");
        clock.Advance(TimeSpan.FromMinutes(31));
        Verify.That(store.Find("anything", w.Teacher) is null && store.Count == 0, "after 31 idle minutes one lookup by anybody sweeps all expired conversations away (0 left, no growth without activity)");
        var fresh = await Send(chat, w.Student, null, QGlobal);
        Verify.That(store.Count == 1 && store.Find(fresh.ConversationId, w.Student) is not null, "memory holds only the new conversation afterwards");
    }

    // ---- 4. failures, cancellation, duplicates, limits ------------------------------------------------------------------

    private static async Task FailuresAndLimitsAsync(TestWorld w, ServiceProvider chat, RecordingProvider provider)
    {
        Verify.Section("Chatbot: provider failures, timeout, cancellation, duplicate submissions and limits");
        var down = await Send(chat, w.Student, null, QGlobal + " F.A.I.L.D.O.W.N");
        Verify.That(down.Status == ChatStatus.Unavailable && !down.Text.Contains("scripted") && down.Text.Length > 10, "an unavailable AI service gives a friendly message, never the provider's own text");
        var slow = await Send(chat, w.Student, null, QGlobal + " F.A.I.L.T.I.M.E");
        Verify.That(slow.Status == ChatStatus.Timeout, "a timeout is reported as a timeout");

        var conversation = (await Send(chat, w.Student, null, QGlobal)).ConversationId;
        await Send(chat, w.Student, conversation, QGlobal + " F.A.I.L.D.O.W.N");
        await Send(chat, w.Student, conversation, QMaterial);
        ChatRequest last; lock (provider.Requests) last = provider.Requests.Last();
        Verify.That(last.Messages.Count(m => m.Role == ChatRole.User) == 2, "a failed message is not sent to the model again as history (only answered pairs are)");

        var tooLong = await Send(chat, w.Student, conversation, new string('س', 1001));
        var empty = await Send(chat, w.Student, conversation, "   ");
        Verify.That(tooLong.Status == ChatStatus.Rejected && empty.Status == ChatStatus.Rejected, "an empty message and one over 1000 characters are rejected");
        var html = await Send(chat, w.Student, null, QGlobal + " H.T.M.L.W.O.R.D");
        Verify.That(html.Status == ChatStatus.Answered && html.Text.Contains("<img"), "model output containing HTML is returned as plain text (the page puts it in as text, never as markup)");

        // Duplicate submission: the first message is still being answered, so a second one in the same conversation is refused.
        var busyConversation = (await Send(chat, w.Teacher, null, QGlobal)).ConversationId;
        using var cancel = new CancellationTokenSource();
        var slowSend = Send(chat, w.Teacher, busyConversation, QGlobal + " S.L.O.W.W.O.R.D", cancel.Token);
        await Task.Delay(500);
        var duplicate = await Send(chat, w.Teacher, busyConversation, QGlobal);
        Verify.That(duplicate.Status == ChatStatus.Busy, "a second message while the first is pending is refused (409 for the browser)");
        var busyHttp = await Controller(chat, TestWorld.SignedIn(w.TeacherA, "Teacher"), c => c.Send(new ChatMessageInput(busyConversation, QGlobal), default));
        Verify.That(busyHttp is ObjectResult { StatusCode: 409 }, "the endpoint answers 409 Conflict for it");
        cancel.Cancel();
        var cancelled = await slowSend;
        Verify.That(cancelled.Status == ChatStatus.Cancelled, "cancelling (the Stop button) cancels the model call");
        var store = chat.GetRequiredService<ChatConversationStore>();
        Verify.That(!store.Snapshot(store.Find(busyConversation, w.Teacher)!).Any(t => t.Text.Contains("S.L.O.W.W.O.R.D")), "a cancelled message leaves no trace in the conversation");
        Verify.That((await Send(chat, w.Teacher, busyConversation, QGlobal)).Status == ChatStatus.Answered, "and the conversation works again afterwards");

        // Server-wide capacity: with one slot, a second person is told to wait while the first is being answered.
        using var small = TestWorld.BuildServices(aiEnabled: true, new() { ["Orbit:Ai:Chat:MaxActiveRequests"] = "1" }, services =>
        {
            Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(services, new RecordingProvider());
        });
        using var stop = new CancellationTokenSource();
        var occupying = Send(small, w.Student, null, QGlobal + " S.L.O.W.W.O.R.D", stop.Token);
        await Task.Delay(500);
        Verify.That((await Send(small, w.OtherSchoolStudent, null, QGlobal)).Status == ChatStatus.Busy, "when the server is at capacity another person is told to wait");
        stop.Cancel();
        await occupying;
        Verify.That((await Send(small, w.OtherSchoolStudent, null, QGlobal)).Status == ChatStatus.Answered, "and is served as soon as the slot is free");

        await Verify.ThrowsAsync<Microsoft.Extensions.Options.OptionsValidationException>(() =>
        {
            using var bad = TestWorld.BuildServices(aiEnabled: true, new() { ["Orbit:Ai:Chat:MaxMessageChars"] = "5" });
            using var scope = bad.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ChatOptions>>().Value;
            return Task.CompletedTask;
        }, "an out-of-range chat limit is a configuration error");
    }

    // ---- 5. verified navigation ----------------------------------------------------------------------------------------------

    private static async Task NavigationAsync(TestWorld w, ServiceProvider chat)
    {
        Verify.Section("Chatbot: page suggestions are real routes from the person's own sidebar");
        await using var scope = chat.CreateAsyncScope();
        var navigator = scope.ServiceProvider.GetRequiredService<ChatNavigator>();
        HashSet<string> Real(AiRole role, string? school)
        {
            var name = role switch { AiRole.Student => "student", AiRole.Teacher => "teacher", AiRole.SchoolAdmin => "school", _ => "admin" };
            Guid? id = school is null ? null : Guid.Parse(school);
            return WorkspaceNavigation.For(name, id, schoolAiEnabled: role == AiRole.SchoolAdmin && id is not null)
                .Groups.SelectMany(g => g.Items).Concat(role == AiRole.Student && id is not null ? WorkspaceNavigation.EnrolledStudentPages : []).Select(i => i.Href).ToHashSet();
        }

        var timetable = navigator.Match(w.Student, "Where can I find my timetable?");
        Verify.That(timetable.Any(l => l.Href == "/student/timetable"), "a student asking about the timetable is pointed to it");
        Verify.That(navigator.Match(w.Student, "Open My Schedule").Any(l => l.Href == "/student/timetable"), "the name in the sidebar works too");
        Verify.That(navigator.Match(w.Teacher, "Show me my timetable").Any(l => l.Href == "/teacher/timetable"), "a teacher asking about the timetable is pointed to it");
        Verify.That(navigator.Match(w.Student, "أين أجد جدولي الدراسي؟").Any(l => l.Href == "/student/timetable"), "the same question in Arabic works");
        var years = navigator.Match(w.SchoolManager, "Where do I manage academic years?");
        Verify.That(years.Any(l => l.Href == $"/schools/{w.SchoolA}/academic-years"), "a school admin is pointed to THEIR school's academic years");
        Verify.That(navigator.Match(w.SchoolManager, "Where do I manage academic years?").All(l => !l.Href.Contains(w.SchoolB.ToString())), "never to another school's page");
        Verify.That(navigator.Match(w.Teacher, "Where do I create a lesson plan?").Any(l => l.Href == "/teacher/lesson-workspace"), "a teacher is pointed to the Lessons workspace (the single entry for creating and preparing lessons)");
        Verify.That(navigator.Match(w.Admin, "How do I manage AI knowledge sources?").Any(l => l.Href == "/admin/ai"), "the ORBIT admin is pointed to AI management");
        Verify.That(navigator.Match(w.Admin, "Where can I find the audit history?").Any(l => l.Href.StartsWith("/admin/")), "and to the audit history");
        Verify.That(navigator.Match(w.Student, "xyzzy plugh").Count == 0, "a question that matches no page gives no link");

        foreach (var (who, name) in new[] { (w.Student, "student"), (w.Teacher, "teacher"), (w.SchoolManager, "school admin"), (w.Admin, "ORBIT admin") })
        {
            var real = Real(who.Role, who.SchoolId);
            var offered = new[] { "timetable", "academic years", "audit history", "AI management", "lesson planner", "notifications", "settings", "subjects", "school channels", "profile", "school reviews" }
                .SelectMany(q => navigator.Match(who, q)).ToList();
            Verify.That(offered.Count > 0 && offered.All(l => real.Contains(l.Href)), $"every link offered to a {name} exists in that role's sidebar ({offered.Count} checked)");
        }
        var forStudent = new[] { "audit history", "AI management", "academic years", "school reviews" }.SelectMany(q => navigator.Match(w.Student, q)).ToList();
        Verify.That(forStudent.All(l => !l.Href.StartsWith("/admin") && !l.Href.Contains("/academic-years")), "a student is never pointed to admin or school-management pages");
    }

    // ---- 6. the verification-only configuration cannot leak into a real deployment -------------------------------------------

    private static Task VerificationSetupAsync(TestWorld w)
    {
        Verify.Section("Chatbot: the verification stand-ins can only be switched on in the isolated test environment");
        static Microsoft.Extensions.Configuration.IConfiguration Config(bool on) =>
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [VerificationAiSetup.SettingName] = on ? "true" : "false" }).Build();
        static ServiceCollection Fresh() { var s = new ServiceCollection(); s.AddSingleton<IAiQuotaPolicy, ClosedAiQuotaPolicy>(); return s; }
        var development = new TestEnvironment { EnvironmentName = "Development" };
        var isolated = new TestEnvironment { EnvironmentName = "AreaMigrationTest" };

        var untouched = Fresh().AddVerificationAiIfRequested(Config(false), development);
        Verify.That(untouched.Single(d => d.ServiceType == typeof(IAiQuotaPolicy)).ImplementationType == typeof(ClosedAiQuotaPolicy), "without the setting nothing changes");
        Verify.That(Throws(() => Fresh().AddVerificationAiIfRequested(Config(true), development)), "asking for it in Development stops the application");
        Verify.That(Throws(() => Fresh().AddVerificationAiIfRequested(Config(true), new TestEnvironment { EnvironmentName = "Production" })), "and in Production");
        var enabled = Fresh().AddVerificationAiIfRequested(Config(true), isolated);
        Verify.That(enabled.Single(d => d.ServiceType == typeof(IAiQuotaPolicy)).ImplementationType == typeof(VerificationQuotaPolicy) &&
                    enabled.Single(d => d.ServiceType == typeof(IChatModelProvider)).ImplementationType == typeof(ScriptedChatProvider), "only the isolated environment gets the allow-all quota and the scripted model");

        // Phase 5.2.9: the REAL-model verification mode keeps the real provider and only swaps in a bounded quota.
        static Microsoft.Extensions.Configuration.IConfiguration RealConfig(bool real, bool scripted = false) =>
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { [VerificationAiSetup.RealProviderSettingName] = real ? "true" : "false", [VerificationAiSetup.SettingName] = scripted ? "true" : "false" }).Build();
        Verify.That(Throws(() => Fresh().AddVerificationAiIfRequested(RealConfig(true), development)) &&
                    Throws(() => Fresh().AddVerificationAiIfRequested(RealConfig(true), new TestEnvironment { EnvironmentName = "Production" })),
            "the real-model verification quota also refuses to start outside the isolated test environment");
        Verify.That(Throws(() => Fresh().AddVerificationAiIfRequested(RealConfig(true, scripted: true), isolated)),
            "the scripted model and the real-model mode cannot be on together (the real one must really be real)");
        var real = Fresh().AddVerificationAiIfRequested(RealConfig(true), isolated);
        Verify.That(real.Single(d => d.ServiceType == typeof(IAiQuotaPolicy)).ImplementationType == typeof(BoundedVerificationQuotaPolicy) &&
                    real.All(d => d.ServiceType != typeof(IChatModelProvider)), "the real-model mode swaps only the quota policy: no model provider is replaced");

        var bounded = new BoundedVerificationQuotaPolicy(Microsoft.Extensions.Options.Options.Create(new BoundedVerificationQuotaOptions { MaxRequestsPerUser = 2, MaxRequestsInTotal = 3 }));
        var one = new AiPrincipal("user-one", AiRole.Student); var two = new AiPrincipal("user-two", AiRole.Teacher);
        var results = new List<bool>();
        foreach (var p in new[] { one, one, one, two, two }) results.Add(bounded.TryConsumeAsync(p, EducationalTask.AnswerQuestion).GetAwaiter().GetResult());
        Verify.That(results.SequenceEqual(new[] { true, true, false, true, false }),
            "the bounded quota gives each person a fixed number of requests and the host a fixed total, then refuses");
        return Task.CompletedTask;

        static bool Throws(Action action) { try { action(); return false; } catch (InvalidOperationException) { return true; } }
    }

    // ---- helpers --------------------------------------------------------------------------------------------------------

    private static void Replace<T>(IServiceCollection services, T instance) where T : class
    {
        foreach (var existing in services.Where(s => s.ServiceType == typeof(T)).ToList()) services.Remove(existing);
        services.AddSingleton(instance);
    }

    private static async Task<ChatReply> Send(IServiceProvider root, AiPrincipal who, string? conversationId, string text, CancellationToken ct = default)
    {
        await using var scope = root.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AiChatService>().SendAsync(who, conversationId, text, ct);
    }

    private static async Task<TResult> Run<TService, TResult>(IServiceProvider root, Func<TService, Task<TResult>> call) where TService : notnull
    {
        await using var scope = root.CreateAsyncScope();
        return await call(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private static async Task<IActionResult> Controller(IServiceProvider root, System.Security.Claims.ClaimsPrincipal user, Func<AiChatController, Task<IActionResult>> action)
    {
        await using var scope = root.CreateAsyncScope();
        var controller = ActivatorUtilities.CreateInstance<AiChatController>(scope.ServiceProvider);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user, RequestServices = scope.ServiceProvider } };
        return await action(controller);
    }

    private static UploadedFile Upload(string name, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return new UploadedFile(name, bytes.Length, new MemoryStream(bytes));
    }

    private static async Task<int> UsageCountAsync(TestWorld w) =>
        await Run<OrbitIdentityContext, int>(w.Services, db => db.Set<AiUsageRecord>().CountAsync());
}
