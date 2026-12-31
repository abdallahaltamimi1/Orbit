using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Providers.Ollama;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.Materials;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// The schools' own learning materials, with the real services on the isolated database. Two models are stand-ins: ORBIT's own one (behind the real Ollama client,
/// so the real choice between "inside" and "outside" is checked) and a hosted one. Both keep every request, so the checks read exactly what would have left ORBIT.
/// </summary>
internal static class LearningMaterialChecks
{
    private const string Friction = "Friction is a force that acts against the motion of a body. Friction on the school track is measured with the brass pulley.";
    private const string Sound = "The speed of sound in dry air is 340 metres per second.";
    private const string OrbitSound = "The speed of sound in dry air is 343 metres per second.";
    private const string OrbitInertia = "Inertia is the tendency of a body to keep its state of motion.";
    private const string QFriction = "What is friction on the school track?", QSound = "What is the speed of sound in dry air?", QInertia = "What is inertia?";
    /// <summary>Words that stand only in school A's materials.</summary>
    private static readonly string[] SchoolWords = ["brass pulley", "340 metres", "copper kettle"];

    // ---- the two models -------------------------------------------------------------------------------------------------------

    /// <summary>ORBIT's own model: the scripted answers behind the real Ollama client. It has no embeddings, so the search compares words only.</summary>
    private sealed class LocalModel : HttpMessageHandler
    {
        private readonly ScriptedChatProvider script = new();
        public readonly List<string> Seen = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct)
        {
            if (message.RequestUri?.AbsolutePath != "/api/chat") return new(HttpStatusCode.ServiceUnavailable);
            using var body = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            var messages = body.RootElement.GetProperty("messages").EnumerateArray().Select(x => new ChatMessage(
                x.GetProperty("role").GetString() switch { "system" => ChatRole.System, "assistant" => ChatRole.Assistant, _ => ChatRole.User }, x.GetProperty("content").GetString() ?? "")).ToList();
            lock (Seen) Seen.Add(string.Join('\n', messages.Select(x => x.Content)));
            var reply = await script.ChatAsync(new ChatRequest(messages), ct);
            // Like a real model, it says so when the passages it got do not have the answer.
            if (messages[^1].Content.Contains("inertia", StringComparison.OrdinalIgnoreCase) && messages[0].Content.Contains("<source id") && !messages[0].Content.Contains("tendency")) reply = reply with { Text = PromptBuilder.NoAnswerToken };
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { model = "local", message = new { role = "assistant", content = reply.Text }, done = true, done_reason = "stop" }) };
        }
    }

    /// <summary>The model outside ORBIT. Whatever stands in <see cref="Sent"/> has left the school.</summary>
    private sealed class HostedModel : IChatModelProvider
    {
        private readonly ScriptedChatProvider script = new();
        public readonly List<string> Sent = [];
        public string Name => "hosted-sim";
        public bool IsLocal => false;
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            lock (Sent) Sent.Add(string.Join('\n', request.Messages.Select(x => x.Content)));
            return script.ChatAsync(request, ct);
        }
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Charges : IAiUsageConfirmation
    {
        public int Count;
        public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) { Count++; return Task.CompletedTask; }
    }

    // ---- two invented schools -------------------------------------------------------------------------------------------------

    private sealed class Place
    {
        public Guid Year, NextYear, Physics, Chemistry, Grade9, Grade10, Section9A, Section9B, Section10A;
        public Guid YearB, PhysicsB, Grade9B, Section9OfB, Sara = Guid.NewGuid(), Tariq = Guid.NewGuid(), Unplaced = Guid.NewGuid();
        public Guid Node;
        public string InertiaBook = "", SoundBook = "";
    }

    public static async Task RunAsync(TestWorld w)
    {
        await w.ResetAiTablesAsync();
        var (local, hosted, charges) = (new LocalModel(), new HostedModel(), new Charges());
        var settings = new Dictionary<string, string?> { ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Lessons:TextTimeout"] = "00:01:00" };
        foreach (var task in new[] { "AnswerQuestion", "Explain", "TeacherLessonPlan" }) settings["Orbit:Ai:Providers:Routes:" + task] = "hosted-sim";
        foreach (var (role, tasks) in new[] { ("Student", new[] { "AnswerQuestion", "Explain" }), ("Teacher", ["AnswerQuestion", "TeacherLessonPlan"]) })
            for (var i = 0; i < tasks.Length; i++) settings[$"Orbit:Ai:Providers:HostedAccess:{role}:{i}"] = tasks[i];
        using var app = TestWorld.BuildServices(true, settings, services =>
        {
            Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
            Replace<IAiUsageConfirmation>(services, charges);
            services.AddKeyedSingleton<IChatModelProvider>("hosted-sim", hosted);
            services.AddHttpClient<OllamaProvider>().ConfigurePrimaryHttpMessageHandler(() => local);
        });
        foreach (var feature in new[] { AiFeature.SchoolWorkspace, AiFeature.StudentLearning, AiFeature.TeacherLessonStudio })
            await Run(app, s => s.GetRequiredService<AiFeatureService>().SetAsync(w.PlatformAdmin, feature, true, default));

        var place = await SeedSchoolsAsync(w, app);
        await ManagingAsync(w, app, place);
        await ReadingAsync(w, app, place);
        await SourcesAsync(w, app, place, local, hosted, charges);
        await HostedAsync(w, app, place, local, hosted);
        await LessonsAsync(w, app, place, hosted);
        await PagesAsync(w, app, place);
        Comparison();
        await CleanUpAsync(w, app, place);
    }

    /// <summary>Leaves the schools as they were: other checks add their own year and classes to the same two schools.</summary>
    private static async Task CleanUpAsync(TestWorld w, IServiceProvider app, Place p)
    {
        await w.ResetAiTablesAsync();
        Guid[] schools = [w.SchoolA, w.SchoolB], added = [p.Sara, p.Tariq, p.Unplaced];
        await Run(app, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            await db.Set<EnrollmentPlacement>().Where(x => schools.Contains(x.SchoolId)).ExecuteDeleteAsync();
            await db.Set<StudentEnrollment>().Where(x => schools.Contains(x.SchoolId)).ExecuteDeleteAsync();
            await db.Set<TeachingAssignment>().Where(x => schools.Contains(x.SchoolId)).ExecuteDeleteAsync();
            await db.Set<Section>().Where(x => schools.Contains(x.SchoolId)).ExecuteDeleteAsync();
            await db.Set<Grade>().Where(x => schools.Contains(x.SchoolId)).ExecuteDeleteAsync();
            await db.Set<SchoolSubject>().Where(x => schools.Contains(x.SchoolId)).ExecuteDeleteAsync();
            await db.Set<AcademicYear>().Where(x => schools.Contains(x.SchoolId)).ExecuteDeleteAsync();
            var records = await db.Set<StudentRecord>().Where(x => x.UserId != null && added.Contains(x.UserId.Value)).Select(x => x.Id).ToListAsync();
            await db.Set<SchoolStudent>().Where(x => records.Contains(x.StudentId)).ExecuteDeleteAsync();
            await db.Set<StudentRecord>().Where(x => records.Contains(x.Id)).ExecuteDeleteAsync();
            return await db.Users.Where(x => added.Contains(x.Id)).ExecuteDeleteAsync();
        });
    }

    private static async Task<Place> SeedSchoolsAsync(TestWorld w, IServiceProvider app)
    {
        var p = new Place();
        await using (var scope = app.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            var now = DateTime.UtcNow;
            AcademicYear Year(Guid school, string name, string status, int start) => new()
            {
                Id = Guid.NewGuid(), SchoolId = school, Name = name, NormalizedName = name, StartDate = new DateOnly(start, 9, 1), EndDate = new DateOnly(start + 1, 6, 30), Status = status,
                ActivatedAt = status == "Active" ? now : null, CreatedAt = now, UpdatedAt = now
            };
            Grade Grade(Guid school, byte level) => new() { Id = Guid.NewGuid(), SchoolId = school, Name = "Grade " + level, NormalizedName = "GRADE " + level, NumericLevel = level, CreatedAt = now, UpdatedAt = now };
            SchoolSubject Subject(Guid school, string name) => new() { Id = Guid.NewGuid(), SchoolId = school, Name = name, NormalizedName = name.ToUpperInvariant(), CreatedAt = now, UpdatedAt = now };
            Section Section(Guid school, Guid year, Guid grade, string name) => new() { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = year, GradeId = grade, Name = name, NormalizedName = name, CreatedAt = now, UpdatedAt = now };

            var (year, next, yearB) = (Year(w.SchoolA, "2026/2027", "Active", 2026), Year(w.SchoolA, "2027/2028", "Upcoming", 2027), Year(w.SchoolB, "2026/2027", "Active", 2026));
            var (nine, ten, nineB) = (Grade(w.SchoolA, 9), Grade(w.SchoolA, 10), Grade(w.SchoolB, 9));
            var (physics, chemistry, physicsB) = (Subject(w.SchoolA, "Physics"), Subject(w.SchoolA, "Chemistry"), Subject(w.SchoolB, "Physics"));
            db.AddRange(year, next, yearB, nine, ten, nineB, physics, chemistry, physicsB);
            await db.SaveChangesAsync();
            var (a, b, c, d) = (Section(w.SchoolA, year.Id, nine.Id, "A"), Section(w.SchoolA, year.Id, nine.Id, "B"), Section(w.SchoolA, year.Id, ten.Id, "A"), Section(w.SchoolB, yearB.Id, nineB.Id, "A"));
            db.AddRange(a, b, c, d);
            await db.SaveChangesAsync();
            (p.Year, p.NextYear, p.Physics, p.Chemistry, p.Grade9, p.Grade10, p.Section9A, p.Section9B, p.Section10A) = (year.Id, next.Id, physics.Id, chemistry.Id, nine.Id, ten.Id, a.Id, b.Id, c.Id);
            (p.YearB, p.PhysicsB, p.Grade9B, p.Section9OfB) = (yearB.Id, physicsB.Id, nineB.Id, d.Id);

            foreach (var id in new[] { p.Sara, p.Tariq, p.Unplaced })
            {
                db.Users.Add(new OrbitUser { Id = id, UserName = $"u{id:N}", NormalizedUserName = $"U{id:N}", Email = $"{id:N}@example.test", NormalizedEmail = $"{id:N}@EXAMPLE.TEST", DisplayName = "Test user",
                    SecurityStamp = Guid.NewGuid().ToString("N"), ConcurrencyStamp = Guid.NewGuid().ToString("N") });
                await db.SaveChangesAsync();
                var record = new StudentRecord { Id = Guid.NewGuid(), UserId = id, FullName = "Student" };
                db.AddRange(record, new SchoolStudent { SchoolId = w.SchoolA, StudentId = record.Id, StudentCode = "S" + id.ToString("N")[..6], NormalizedCode = "S" + id.ToString("N")[..6], Status = "Enrolled" });
                await db.SaveChangesAsync();
            }
            foreach (var (user, school, enrolledYear, section, grade, name) in new[] { (w.StudentA, w.SchoolA, year.Id, a.Id, "Grade 9", "A"), (p.Sara, w.SchoolA, year.Id, b.Id, "Grade 9", "B"),
                (p.Tariq, w.SchoolA, year.Id, c.Id, "Grade 10", "A"), (w.StudentB, w.SchoolB, yearB.Id, d.Id, "Grade 9", "A") })
            {
                var student = await db.Set<StudentRecord>().Where(x => x.UserId == user).Select(x => x.Id).SingleAsync();
                var member = await db.Set<SchoolStudent>().Where(x => x.StudentId == student && x.SchoolId == school).Select(x => x.Id).SingleAsync();
                var enrollment = new StudentEnrollment { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = enrolledYear, SchoolStudentId = member, StudentId = student, EnrolledAt = now.AddDays(-40), CreatedAt = now, UpdatedAt = now };
                db.Add(enrollment);
                await db.SaveChangesAsync();
                db.Add(new EnrollmentPlacement { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = enrolledYear, EnrollmentId = enrollment.Id, SectionId = section, EffectiveFrom = now.AddDays(-40),
                    GradeNameSnapshot = grade, SectionNameSnapshot = name, ActorId = w.SchoolAdminA, CreatedAt = now });
                await db.SaveChangesAsync();
            }
            // Teacher A teaches physics in 9 A. The second teacher teaches chemistry in 10 A.
            foreach (var (user, section, subject) in new[] { (w.TeacherA, a.Id, physics.Id), (w.TeacherA2, c.Id, chemistry.Id) })
            {
                var teacher = await db.Set<TeacherRecord>().Where(x => x.UserId == user).Select(x => x.Id).SingleAsync();
                var roster = await db.Set<SchoolTeacher>().Where(x => x.TeacherId == teacher && x.SchoolId == w.SchoolA).Select(x => x.Id).SingleAsync();
                db.Add(new TeachingAssignment { Id = Guid.NewGuid(), SchoolId = w.SchoolA, AcademicYearId = year.Id, SectionId = section, SubjectId = subject, SchoolTeacherId = roster, CreatedAt = now, UpdatedAt = now });
            }
            await db.SaveChangesAsync();
        }

        async Task<Guid> Node(Guid? parent, string kind, string code, string name) =>
            Guid.Parse((await Run(app, s => s.GetRequiredService<AiCurriculumService>().AddAsync(w.PlatformAdmin, new CurriculumNodeInput(parent, kind, code, name, name, 0), default))).Value!);
        var edition = await Node(await Node(await Node(null, "Country", "JO", "Jordan"), "Curriculum", "national", "National"), "Edition", "2026", "2026");
        p.Node = await Node(await Node(edition, "Grade", "9", "Grade 9"), "Subject", "Physics", "Physics");
        p.InertiaBook = await BookAsync("ORBIT motion", OrbitInertia);
        p.SoundBook = await BookAsync("ORBIT waves", OrbitSound);
        return p;

        async Task<string> BookAsync(string title, string text)
        {
            var made = await Run(app, s => s.GetRequiredService<AiSourceAdminService>().CreateAsync(w.Admin, new SourceInput(title, "Curriculum", p.Node, "en", null, null), Upload(text), default));
            await IngestAsync(app, made.Value!);
            await Run(app, s => s.GetRequiredService<AiSourceAdminService>().ApproveVersionAsync(w.Admin, made.Value!, 1, "ORBIT's own text", default, "Owned"));
            return made.Value!;
        }
    }

    private static UploadedFile Upload(string text) => new("notes.txt", Encoding.UTF8.GetByteCount(text), new MemoryStream(Encoding.UTF8.GetBytes(text)));

    private static async Task IngestAsync(IServiceProvider app, string sourceId)
    {
        foreach (var job in await Run(app, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiIngestionJob>().AsNoTracking().Where(x => x.SourceId == sourceId && x.Status == "Queued").Select(x => x.Id).ToListAsync()))
            await Run(app, async s => { await s.GetRequiredService<AiIngestionRunner>().RunAsync(job, default); return true; });
    }

    private static MaterialInput Input(Place p, string title, SourceAudience audience = SourceAudienceDefaults.All, Guid[]? sections = null) =>
        new(title, "en", p.Year, p.Physics, p.Grade9, sections ?? [], audience);

    private static async Task<string> MaterialAsync(IServiceProvider app, AiPrincipal manager, MaterialInput input, string text, bool approve = true)
    {
        var made = await Run(app, s => s.GetRequiredService<AiSourceAdminService>().CreateMaterialAsync(manager, input, Upload(text), default));
        Verify.That(made.Ok, $"'{input.Title}' is added by its school manager{(made.Ok ? "" : $" ({made.ErrorKey})")}");
        await IngestAsync(app, made.Value!);
        if (approve) await ApproveAsync(app, manager, made.Value!, 1);
        return made.Value!;
    }

    private static Task<AiAdminResult> ApproveAsync(IServiceProvider app, AiPrincipal manager, string id, int version) =>
        Run(app, s => s.GetRequiredService<AiSourceAdminService>().ApproveVersionAsync(manager, id, version, "Approved by the school", default));

    /// <summary>The person exactly as production builds it from the signed-in account.</summary>
    private static Task<AiPrincipal> WhoAsync(IServiceProvider app, Guid user, string role) => Run(app, s => s.GetRequiredService<IAiPrincipalResolver>().ResolveAsync(TestWorld.SignedIn(user, role), default));

    private static async Task<HashSet<string>> ReadableAsync(IServiceProvider app, Guid user, string role)
    {
        var who = await WhoAsync(app, user, role);
        return [.. (await Run(app, s => s.GetRequiredService<MaterialLibrary>().ListAsync(who, default))).Select(x => x.Id)];
    }

    private static async Task SetAsync(TestWorld w, IServiceProvider app, string mode, bool hosted)
    {
        var version = await Run(app, s => s.GetRequiredService<AiSourceAdminService>().MaterialSettingsAsync(w.SchoolManager, default));
        var saved = await Run(app, s => s.GetRequiredService<AiSourceAdminService>().SaveMaterialSettingsAsync(w.SchoolManager, mode, hosted, Convert.ToHexString(version.Version), default));
        Verify.That(saved.Ok, $"the manager sets {mode}, external processing {(hosted ? "on" : "off")}{(saved.Ok ? "" : $" ({saved.ErrorKey})")}");
    }

    private static async Task<MaterialAnswer> AskAsync(IServiceProvider app, Guid user, string role, Guid subject, Guid grade, string question)
    {
        var who = await WhoAsync(app, user, role);
        return await Run(app, s => s.GetRequiredService<MaterialQuestions>().AskAsync(who, subject, grade, question, default));
    }

    private static string Flat(MaterialAnswer answer) => $"[{answer.Status}] " + string.Join(" / ", answer.Parts.Select(x => $"{(x.School ? "school" : "ORBIT")}: {x.Text}")) + $" ({answer.Differences.Count} differences)";
    private static bool Leaked(IEnumerable<string> sent) => sent.Any(x => SchoolWords.Any(word => x.Contains(word, StringComparison.OrdinalIgnoreCase)));

    // ---- 1. what a manager may do ---------------------------------------------------------------------------------------------

    private static async Task ManagingAsync(TestWorld w, IServiceProvider app, Place p)
    {
        Verify.Section("Learning materials: only the school's own manager, and only the school's own places");
        Task<AiAdminResult> Add(AiPrincipal actor, MaterialInput input) => Run(app, s => s.GetRequiredService<AiSourceAdminService>().CreateMaterialAsync(actor, input, Upload(Friction), default));
        var good = Input(p, "Attempt");
        foreach (var (what, input, error) in new[]
        {
            ("a year of another school", good with { AcademicYearId = p.YearB }, "Error.Material.Year"), ("a subject of another school", good with { SubjectId = p.PhysicsB }, "Error.Material.Subject"),
            ("a grade of another school", good with { GradeId = p.Grade9B }, "Error.Material.Grade"), ("a class of another school", good with { SectionIds = [p.Section9OfB] }, "Error.Material.Sections"),
            ("a class of another grade", good with { SectionIds = [p.Section10A] }, "Error.Material.Sections"), ("no title", good with { Title = " " }, "Error.Source.Title"),
            ("no audience", good with { Audience = SourceAudience.None }, "Error.Source.Audience"), ("an unknown language", good with { Language = "fr" }, "Error.Source.Language")
        })
            Verify.That(await Add(w.SchoolManager, input) is { Ok: false } refused && refused.ErrorKey == error, $"{what} is refused");
        foreach (var (who, actor) in new[] { ("a teacher", w.Teacher), ("a student", w.Student), ("the ORBIT administrator", w.Admin), ("a manager without one clear school", new AiPrincipal(w.SchoolAdminBoth.ToString(), AiRole.SchoolAdmin)) })
        {
            Verify.That(!(await Add(actor, good)).Ok, $"{who} cannot add a material");
            Verify.That(!(await Run(app, s => s.GetRequiredService<AiSourceAdminService>().SaveMaterialSettingsAsync(actor, SchoolMaterialSettings.SchoolOnly, true, "", default))).Ok, $"{who} cannot change the school's settings");
        }
        Verify.That(await Run(app, s => s.GetRequiredService<OrbitIdentityContext>().Set<SchoolMaterial>().CountAsync()) == 0, "nothing was stored by any of these");

        var id = await MaterialAsync(app, w.SchoolManager, good with { Title = "Waiting" }, Friction, approve: false);
        async Task<T> Admin<T>(Func<AiSourceAdminService, Task<T>> work) => await Run(app, s => work(s.GetRequiredService<AiSourceAdminService>()));
        Verify.That(!(await ApproveAsync(app, w.OtherSchoolManager, id, 1)).Ok && !(await Admin(s => s.UpdateMaterialAsync(w.OtherSchoolManager, id, good, default))).Ok &&
            !(await Admin(s => s.RetireAsync(w.OtherSchoolManager, id, default))).Ok && await Admin(s => s.GetAsync(w.OtherSchoolManager, id, default)) is null &&
            await Admin(s => s.OpenOriginalAsync(w.OtherSchoolManager, id, 1, default)) is null, "the manager of another school can neither see, open, change, approve nor retire it");
        Verify.That((await Admin(s => s.ListAsync(w.SchoolManager, default))).All(x => x.Source.Id != id) && (await Admin(s => s.ListAsync(w.SchoolManager, default, learningMaterial: true))).Any(x => x.Source.Id == id),
            "it stands with the materials and not among the Knowledge Base documents");
        Verify.That((await Admin(s => s.UpdateAsync(w.SchoolManager, id, new SourceInput("Moved", "School", null, "en", null, null, "Policy"), default))).ErrorKey == "Error.NotFound", "and the Knowledge Base form cannot change it");
        Verify.That(!(await ReadableAsync(app, w.StudentA, "Student")).Contains(id) && !(await ReadableAsync(app, w.TeacherA, "Teacher")).Contains(id), "before the approval nobody can read it");
        await Admin(s => s.RetireAsync(w.SchoolManager, id, default));

        var stale = await Admin(s => s.SaveMaterialSettingsAsync(w.SchoolManager, SchoolMaterialSettings.SchoolThenOrbit, false, "", default));
        Verify.That(stale.Ok && (await Admin(s => s.SaveMaterialSettingsAsync(w.SchoolManager, SchoolMaterialSettings.SchoolOnly, true, "", default))).ErrorKey == "Error.Material.Changed",
            "a page that shows old settings cannot overwrite newer ones");
        Verify.That((await Admin(s => s.SaveMaterialSettingsAsync(w.SchoolManager, "Everything", false, "", default))).ErrorKey == "Error.Material.Mode", "an unknown mode is refused");
        Verify.That(await Run(app, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiAdminAuditEntry>().CountAsync(x => x.Action == "MaterialSettings" && x.TargetId == w.SchoolA.ToString())) == 1, "the saved change is in the audit log");
    }

    // ---- 2. who may read ------------------------------------------------------------------------------------------------------

    private static async Task ReadingAsync(TestWorld w, IServiceProvider app, Place p)
    {
        Verify.Section("Learning materials: school, grade, class, year, audience, approval and withdrawal");
        var all = await MaterialAsync(app, w.SchoolManager, Input(p, "Reading all"), Friction);
        var onlyA = await MaterialAsync(app, w.SchoolManager, Input(p, "Reading 9 A", sections: [p.Section9A]), Friction);
        var ten = await MaterialAsync(app, w.SchoolManager, Input(p, "Reading 10") with { GradeId = p.Grade10, SubjectId = p.Chemistry }, Friction);
        var staff = await MaterialAsync(app, w.SchoolManager, Input(p, "Reading teachers", SourceAudience.Teachers), Friction);
        var next = await MaterialAsync(app, w.SchoolManager, Input(p, "Reading next year") with { AcademicYearId = p.NextYear }, Friction);
        var other = await MaterialAsync(app, w.OtherSchoolManager, new("Reading B", "en", p.YearB, p.PhysicsB, p.Grade9B, [], SourceAudienceDefaults.All), Friction);

        async Task Sees(string what, Guid user, string role, params string[] expected)
        {
            var seen = await ReadableAsync(app, user, role);
            Verify.That(seen.SetEquals(expected), $"{what} ({seen.Count} of 6)");
        }
        await Sees("a student of 9 A reads the material of the grade and of the class", w.StudentA, "Student", all, onlyA);
        await Sees("a student of 9 B does not read the material of 9 A", p.Sara, "Student", all);
        await Sees("a student of grade 10 reads grade 10 only", p.Tariq, "Student", ten);
        await Sees("a student without a class reads nothing", p.Unplaced, "Student");
        await Sees("the physics teacher of 9 A also reads what is for teachers", w.TeacherA, "Teacher", all, onlyA, staff);
        await Sees("the chemistry teacher of grade 10 reads only that", w.TeacherA2, "Teacher", ten);
        await Sees("a student of school B reads school B's material only", w.StudentB, "Student", other);
        await Sees("a student without a school reads nothing", w.IndependentStudent, "Student");
        await Sees("a student of two schools reads nothing", w.StudentInTwoSchools, "Student");
        await Sees("a teacher of two schools reads nothing", w.TeacherInTwoSchools, "Teacher");
        await Sees("a teacher whose membership ended reads nothing", w.TeacherInactive, "Teacher");

        var student = await WhoAsync(app, w.StudentA, "Student");
        Task<OriginalDownload?> Open(AiPrincipal who, string id) => Run(app, s => s.GetRequiredService<MaterialLibrary>().OpenAsync(who, id, default));
        async Task<bool> Opens(AiPrincipal who, string id) { var file = await Open(who, id); if (file is null) return false; await file.Content.DisposeAsync(); return true; }
        Verify.That(await Opens(student, all) && !await Opens(student, staff) && !await Opens(student, ten) && !await Opens(student, next) && !await Opens(student, other) && !await Opens(student, "no-such-id"),
            "the file opens only for what the list shows: not another audience, grade, year or school");

        // Everything else that searches school documents asks without naming them, so it never finds a material.
        var chunks = await app.GetRequiredService<IKnowledgeStore>().GetReadableChunksAsync(new RetrievalFilter(student), false);
        Verify.That(chunks.Count > 0 && chunks.All(x => x.Source.Scope == SourceScope.Curriculum), "a search that does not name materials (the chat, for example) does not return them");
        var forged = await app.GetRequiredService<IKnowledgeStore>().GetReadableChunksAsync(new RetrievalFilter(student, SourceIds: [other, staff, ten, next]), false);
        Verify.That(forged.Count == 0, "naming materials of another school, audience, grade or year returns nothing");

        var admin = (Func<AiSourceAdminService, Task<AiAdminResult>> work) => Run(app, s => work(s.GetRequiredService<AiSourceAdminService>()));
        Verify.That((await admin(s => s.UpdateMaterialAsync(w.SchoolManager, all, Input(p, "Reading all", sections: [p.Section9B]), default))).Ok, "the manager limits the material to 9 B");
        await Sees("the student of 9 A loses it at once", w.StudentA, "Student", onlyA);
        await Sees("the student of 9 B keeps it", p.Sara, "Student", all);
        await admin(s => s.RevokeAuthorizationAsync(w.SchoolManager, onlyA, "withdrawn", default));
        await Sees("a withdrawn approval closes a material at once", w.StudentA, "Student");
        Verify.That(!await Opens(student, onlyA), "and its file");
        await admin(s => s.RestoreAuthorizationAsync(w.SchoolManager, onlyA, "approved again", default));
        await Sees("restoring the approval opens it again", w.StudentA, "Student", onlyA);
        // A new file waits for its own approval; the approved one stays in use.
        await admin(s => s.AddVersionAsync(w.SchoolManager, onlyA, Upload("The copper kettle now replaces the older measuring device on the track."), default));
        await IngestAsync(app, onlyA);
        async Task<string> Text() => string.Join(' ', (await app.GetRequiredService<IKnowledgeStore>().GetReadableChunksAsync(new RetrievalFilter(student, SourceIds: [onlyA]), false)).Select(x => x.Chunk.Text));
        Verify.That(await Text() == Friction, "a new version is not used before its approval");
        var second = await ApproveAsync(app, w.SchoolManager, onlyA, 2);
        var now = await Text();
        Verify.That(!now.Contains("pulley") && now.Contains("copper kettle"), $"after the approval it replaces the old one ({second.ErrorKey ?? "approved"}: {now})");

        await MoveAsync(p.Section9B);
        await Sees("a student who changes the class reads that class's material", w.StudentA, "Student", all);
        await MoveAsync(p.Section9A);
        foreach (var id in new[] { all, onlyA, ten, staff, next }) await admin(s => s.RetireAsync(w.SchoolManager, id, default));
        await admin(s => s.RetireAsync(w.OtherSchoolManager, other, default));
        await Sees("a retired material is gone", p.Sara, "Student");

        Task<int> MoveAsync(Guid section) => Run(app, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var member = await db.Set<StudentRecord>().Where(x => x.UserId == w.StudentA).Select(x => x.Id).SingleAsync();
            var enrollment = await db.Set<StudentEnrollment>().Where(x => x.StudentId == member).Select(x => x.Id).SingleAsync();
            return await db.Set<EnrollmentPlacement>().Where(x => x.EnrollmentId == enrollment).ExecuteUpdateAsync(x => x.SetProperty(y => y.SectionId, section));
        });
    }

    // ---- 3. which source answers ----------------------------------------------------------------------------------------------

    private static async Task SourcesAsync(TestWorld w, IServiceProvider app, Place p, LocalModel local, HostedModel hosted, Charges charges)
    {
        Verify.Section("Learning materials: the school first, ORBIT only when the school allows it, and never one mixed answer");
        Task<MaterialAnswer> Ask(string question, Guid? user = null) => AskAsync(app, user ?? w.StudentA, "Student", p.Physics, p.Grade9, question);
        Verify.That((await Ask(QInertia)).Status == "NoMaterial", "without a material there is no question box to answer");

        var friction = await MaterialAsync(app, w.SchoolManager, Input(p, "School friction"), Friction);
        await SetAsync(w, app, SchoolMaterialSettings.SchoolThenOrbit, hosted: false);
        var (before, sent) = (charges.Count, hosted.Sent.Count);
        var own = await Ask(QFriction);
        Verify.That(own is { Status: "Ok", Parts: [{ School: true }] } && own.Parts[0].Text.Contains("brass pulley") && own.Parts[0].Citations.All(x => x.SourceId == friction), $"the school's material answers, alone and with its name: {Flat(own)}");
        Verify.That(charges.Count == before + 1, "it is charged once");
        var teacher = await AskAsync(app, w.TeacherA, "Teacher", p.Physics, p.Grade9, QFriction);
        Verify.That(teacher is { Status: "Ok", Parts: [{ School: true }] }, $"the class's teacher gets the same: {Flat(teacher)}");
        foreach (var (what, user, role) in new[] { ("a student of another grade", p.Tariq, "Student"), ("a student of another school", w.StudentB, "Student"), ("a teacher of another subject", w.TeacherA2, "Teacher"), ("a student without a class", p.Unplaced, "Student") })
            Verify.That(await AskAsync(app, user, role, p.Physics, p.Grade9, QFriction) is { Status: "NoMaterial", Parts.Count: 0 }, $"{what} who sends the same ids is refused");

        var fallback = await Ask(QInertia);
        Verify.That(fallback is { Status: "Ok", Parts: [{ School: false }] } && fallback.Parts[0].Text.Contains("tendency") && fallback.Parts[0].Citations.All(x => x.SourceId == p.InertiaBook),
            $"what the material does not have comes from ORBIT, marked as ORBIT's: {Flat(fallback)}");
        before = charges.Count;
        var nowhere = await Ask("What is photosynthesis in green plants?");
        Verify.That(nowhere is { Status: "NotCovered", Parts.Count: 0 } && charges.Count == before, $"what neither source has is said to be missing, free of charge: {Flat(nowhere)}");

        await SetAsync(w, app, SchoolMaterialSettings.SchoolOnly, hosted: false);
        var asked = local.Seen.Count + hosted.Sent.Count;
        var only = await Ask(QInertia);
        Verify.That(only is { Status: "SchoolMaterialsOnly", Parts.Count: 0 } && charges.Count == before, $"with 'school materials only' ORBIT does not step in: {Flat(only)}");
        Verify.That(local.Seen.Count + hosted.Sent.Count == asked, "and no model was asked");
        Verify.That((await Ask(QFriction)).Parts is [{ School: true }], "the material itself still answers");

        // Both sources speak about the same thing and give different numbers.
        var sound = await MaterialAsync(app, w.SchoolManager, Input(p, "School sound"), Sound);
        Verify.That(await Ask(QSound) is { Status: "Ok", Parts: [{ School: true }], Differences.Count: 0 }, "with 'school materials only' ORBIT's other number is not brought in");
        await SetAsync(w, app, SchoolMaterialSettings.SchoolThenOrbit, hosted: false);
        before = charges.Count;
        var conflict = await Ask(QSound);
        Verify.That(conflict is { Status: "Ok", Parts: [{ School: true }, { School: false }] } && conflict.Parts[0].Text.Contains("340") && !conflict.Parts[0].Text.Contains("343") &&
            conflict.Parts[1].Text.Contains("343") && !conflict.Parts[1].Text.Contains("340"), $"when the sources disagree each one answers for itself, the school first: {Flat(conflict)}");
        Verify.That(conflict.Differences is [var one] && one.School.Contains("340") && one.SchoolSource.Contains("School sound") && one.Orbit.Contains("343") && one.OrbitSource.Contains("ORBIT waves"), "and the difference names both sentences and both sources");
        Verify.That(charges.Count == before + 1, "both answers together are charged once");
        Verify.That(!Leaked(hosted.Sent.Skip(sent)), "in all of this no word of the school's material left ORBIT");

        await Run(app, s => s.GetRequiredService<AiSourceAdminService>().RevokeAuthorizationAsync(w.SchoolManager, friction, "withdrawn", default));
        var gone = await Ask(QFriction);
        Verify.That(gone.Parts.All(x => !x.School) && !Flat(gone).Contains("pulley"), $"after the withdrawal the next question no longer uses the material: {Flat(gone)}");
        await Run(app, s => s.GetRequiredService<AiSourceAdminService>().RestoreAuthorizationAsync(w.SchoolManager, friction, "approved again", default));
        foreach (var bad in new[] { "", "x", "12345", new string('a', 501) }) Verify.That((await Ask(bad)).Status == "Invalid", $"a question of {bad.Length} characters without a real text is refused");
    }

    // ---- 4. what may leave ORBIT ----------------------------------------------------------------------------------------------

    private static async Task HostedAsync(TestWorld w, IServiceProvider app, Place p, LocalModel local, HostedModel hosted)
    {
        Verify.Section("Learning materials: external processing only for a school that allows it, checked for every request");
        Task<MaterialAnswer> Ask(string question) => AskAsync(app, w.StudentA, "Student", p.Physics, p.Grade9, question);
        hosted.Sent.Clear();
        var before = local.Seen.Count;
        Verify.That((await Ask(QFriction)).Status == "Ok" && hosted.Sent.Count == 0 && local.Seen.Count > before, "not allowed (the default): ORBIT's own model answers and nothing is sent");

        // The engine itself, even when a caller forgets to say that the material must stay inside.
        var who = await WhoAsync(app, w.StudentA, "Student");
        var ids = (await Run(app, s => s.GetRequiredService<SchoolMaterialSources>().ReadableAsync(who, default))).Select(x => x.Id).ToList();
        AiRequest Careless(IReadOnlyList<string> sources) => new(who, EducationalTask.AnswerQuestion, QFriction, ResponseLanguage: "en", SourceIds: sources, ChosenSources: true);
        var careless = await app.GetRequiredService<RagService>().AskAsync(Careless(ids));
        Verify.That(careless.Problem == AnswerProblem.SchoolMaterialPrivate && hosted.Sent.Count == 0, $"a request without that mark is stopped by the engine ({careless.Status}, {careless.Problem})");

        await SetAsync(w, app, SchoolMaterialSettings.SchoolThenOrbit, hosted: true);
        before = local.Seen.Count;
        Verify.That((await Ask(QFriction)) is { Status: "Ok", Parts: [{ School: true }] } && Leaked(hosted.Sent) && local.Seen.Count == before, "allowed: the hosted model answers from the material");
        // An ordinary document of the same school is not covered by the decision about materials.
        var policy = await Run(app, s => s.GetRequiredService<AiSourceAdminService>().CreateAsync(w.SchoolManager, new SourceInput("Friction policy", "School", null, "en", null, null, "Policy", SourceAudienceDefaults.All),
            Upload("Friction on the school track is reported to the copper kettle office."), default));
        await IngestAsync(app, policy.Value!);
        await ApproveAsync(app, w.SchoolManager, policy.Value!, 1);
        hosted.Sent.Clear();
        var document = await app.GetRequiredService<RagService>().AskAsync(Careless([policy.Value!]));
        Verify.That(document.Problem == AnswerProblem.SchoolMaterialPrivate && hosted.Sent.Count == 0, $"a Knowledge Base document is still never sent ({document.Status}, {document.Problem})");
        await Run(app, s => s.GetRequiredService<AiSourceAdminService>().RetireAsync(w.SchoolManager, policy.Value!, default));

        // School A's decision says nothing about school B.
        var foreign = await MaterialAsync(app, w.OtherSchoolManager, new("Friction B", "en", p.YearB, p.PhysicsB, p.Grade9B, [], SourceAudienceDefaults.All), "Friction in school B is measured with the copper kettle.");
        hosted.Sent.Clear();
        var answerB = await AskAsync(app, w.StudentB, "Student", p.PhysicsB, p.Grade9B, "What is friction measured with?");
        Verify.That(answerB is { Status: "Ok", Parts: [{ School: true }] } && hosted.Sent.Count == 0, $"another school that did not allow it stays inside: {Flat(answerB)}");
        var consent = app.GetRequiredService<ISchoolMaterialConsent>();
        Verify.That(await consent.MayLeaveAsync(w.SchoolA.ToString(), ids, default) && !await consent.MayLeaveAsync(w.SchoolA.ToString(), [.. ids, foreign], default) &&
            !await consent.MayLeaveAsync(w.SchoolB.ToString(), [foreign], default) && !await consent.MayLeaveAsync(w.SchoolA.ToString(), [], default) && !await consent.MayLeaveAsync("x", ids, default),
            "the permission covers exactly the own school's materials");

        await SetAsync(w, app, SchoolMaterialSettings.SchoolThenOrbit, hosted: false);
        hosted.Sent.Clear();
        Verify.That((await Ask(QFriction)).Status == "Ok" && hosted.Sent.Count == 0, "switched off again, the very next question stays inside");
        await Run(app, s => s.GetRequiredService<AiSourceAdminService>().RetireAsync(w.OtherSchoolManager, foreign, default));
    }

    // ---- 5. lessons -----------------------------------------------------------------------------------------------------------

    private static async Task LessonsAsync(TestWorld w, IServiceProvider app, Place p, HostedModel hosted)
    {
        Verify.Section("Learning materials: lessons of students and teachers");
        Task<T> Learn<T>(Func<StudentAiLearningService, Task<T>> work) => Run(app, s => work(s.GetRequiredService<StudentAiLearningService>()));
        var student = await WhoAsync(app, w.StudentA, "Student");
        hosted.Sent.Clear();
        var started = await Learn(s => s.StartAsync(student, p.Node, "friction school track", "Smart", "en", default));
        var lesson = await Learn(s => s.GetAsync(student, started.SessionId ?? Guid.Empty, default));
        Verify.That(started.Status == "Ok" && lesson!.State.ExplanationCitations.Count > 0 && lesson.State.ExplanationCitations.All(x => x.SourceTitle == "School friction (School material)"),
            $"a student's lesson is written from the school's material and says so ({started.Status}: {string.Join(", ", lesson?.State.ExplanationCitations.Select(x => x.SourceTitle) ?? [])})");
        Verify.That(!Leaked(hosted.Sent), "without leaving ORBIT");
        if (lesson is null) return;
        var id = lesson.Session.Id;
        var asked = await Learn(s => s.FollowUpAsync(student, id, QInertia, default));
        lesson = (await Learn(s => s.GetAsync(student, id, default)))!;
        Verify.That(asked.Status == "Ok" && lesson.State.Turns[^1].Citations.All(x => x.SourceTitle.EndsWith("(ORBIT curriculum)")), $"a question the material does not answer is answered from ORBIT, with its name ({asked.Status})");

        var sound = await Learn(s => s.StartAsync(student, p.Node, "speed of sound in dry air", "Smart", "en", default));
        var soundLesson = await Learn(s => s.GetAsync(student, sound.SessionId ?? Guid.Empty, default));
        Verify.That(sound.Status == "Ok" && soundLesson!.State.Explanation!.Contains("340") && !soundLesson.State.Explanation.Contains("343") && soundLesson.State.Differences is [{ } difference] && difference.Orbit.Contains("343"),
            $"a lesson keeps to the school's number and notes ORBIT's other one beside it ({sound.Status}, {soundLesson?.State.Differences?.Count ?? 0})");

        var inertia = await Learn(s => s.StartAsync(student, p.Node, "inertia tendency state of motion", "Smart", "en", default));
        var orbitLesson = await Learn(s => s.GetAsync(student, inertia.SessionId ?? Guid.Empty, default));
        Verify.That(inertia.Status == "Ok" && orbitLesson!.State.ExplanationCitations.All(x => x.SourceTitle == "ORBIT motion (ORBIT curriculum)"), $"a topic only ORBIT has becomes an ORBIT lesson ({inertia.Status})");
        await SetAsync(w, app, SchoolMaterialSettings.SchoolOnly, hosted: false);
        Verify.That((await Learn(s => s.ExampleAsync(student, inertia.SessionId!.Value, default))).Status == "SchoolSourcesChanged", "after the change to 'school materials only' that lesson gets no new text");
        Verify.That((await Learn(s => s.StartAsync(student, p.Node, "inertia tendency of a body", "Smart", "en", default))).Status == "SchoolMaterialsOnly", "and a new one on the topic is refused with the reason");

        await SetAsync(w, app, SchoolMaterialSettings.SchoolThenOrbit, hosted: false);
        var independent = await WhoAsync(app, w.IndependentStudent, "Student");
        var plain = await Learn(s => s.StartAsync(independent, p.Node, "inertia tendency state of motion", "Smart", "en", default));
        var plainLesson = await Learn(s => s.GetAsync(independent, plain.SessionId ?? Guid.Empty, default));
        Verify.That(plain.Status == "Ok" && plainLesson!.State.ExplanationCitations.All(x => x.SourceTitle == "ORBIT motion"), $"for a student without a school everything is as before ({plain.Status})");

        // The teacher's lesson, from the same material.
        var teacher = await WhoAsync(app, w.TeacherA, "Teacher");
        hosted.Sent.Clear();
        var made = await Studio(app, s => s.GenerateAsync(teacher, new TeacherStudioInput { NodeId = p.Node, LessonSource = "Custom", Topic = "Friction on the school track", Language = "en", Workflow = "Create", Strategy = "inq", Format = "docx" }, default));
        var draft = made.Id is { } draftId ? await Studio(app, s => s.GetAsync(teacher, draftId, default)) : null;
        Verify.That(made.Status == "Ok" && draft is { Sources.Count: > 0 } && draft.Sources.All(x => x.Title == "School friction (School material)"),
            $"a teacher's lesson is written from the school's material and says so ({made.Status}: {string.Join(", ", draft?.Sources.Select(x => x.Title) ?? [])})");
        Verify.That(!Leaked(hosted.Sent), "without leaving ORBIT");

        var friction = (await Run(app, s => s.GetRequiredService<SchoolMaterialSources>().ReadableAsync(student, default))).Single(x => x.Title == "School friction").Id;
        await Run(app, s => s.GetRequiredService<AiSourceAdminService>().RevokeAuthorizationAsync(w.SchoolManager, friction, "withdrawn", default));
        Verify.That(await Learn(s => s.GetAsync(student, id, default)) is { ContentAvailable: false }, "when the approval is withdrawn, a saved lesson made from it closes too");
        Verify.That(made.Id is not { } saved || await Studio(app, s => s.GetAsync(teacher, saved, default)) is { SourcesReadable: false }, "also the teacher's");
        await Run(app, s => s.GetRequiredService<AiSourceAdminService>().RestoreAuthorizationAsync(w.SchoolManager, friction, "approved again", default));
    }

    // ---- 6. the pages' own guards ---------------------------------------------------------------------------------------------

    private static async Task PagesAsync(TestWorld w, IServiceProvider app, Place p)
    {
        Verify.Section("Learning materials: the controllers let in only the right people");
        var type = typeof(SchoolMaterialsController);
        var actions = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(x => typeof(Task<IActionResult>).IsAssignableFrom(x.ReturnType)).ToList();
        Verify.That(type.GetCustomAttribute<AuthorizeAttribute>()?.Roles == "School" && type.GetCustomAttribute<AutoValidateAntiforgeryTokenAttribute>() is not null && type.GetCustomAttribute<ResponseCacheAttribute>()?.NoStore == true,
            "the manager's pages: role School, anti-forgery on, never cached");
        Verify.That(actions.Count == 15 && actions.All(x => x.GetParameters().Single(y => y.Name == "schoolId").GetCustomAttribute<FromRouteAttribute>() is not null), $"all {actions.Count} actions take the school from the address only");
        var reading = new[] { "Index", "Jobs", "Details", "Original" };
        Verify.That(actions.All(x => reading.Contains(x.Name) ? x.GetCustomAttribute<HttpGetAttribute>() is not null : x.GetCustomAttributes<HttpMethodAttribute>().All(y => y is HttpPostAttribute)), "every change is a POST");

        var material = await MaterialAsync(app, w.SchoolManager, Input(p, "Page material"), Friction);
        var document = await Run(app, s => s.GetRequiredService<AiSourceAdminService>().CreateAsync(w.SchoolManager, new SourceInput("Page document", "School", null, "en", null, null, "Policy", SourceAudienceDefaults.All), Upload(Friction), default));
        Task<IActionResult> Manage(Guid user, Func<SchoolMaterialsController, Task<IActionResult>> action) => ControllerAsync(app, TestWorld.SignedIn(user, "School"), action);
        Verify.That(await Manage(w.SchoolAdminA, c => c.Index(w.SchoolA, default)) is ViewResult && await Manage(w.SchoolAdminA, c => c.Details(w.SchoolA, material, default)) is ViewResult, "the school's manager opens the pages");
        foreach (var (what, user) in new[] { ("another school's manager", w.SchoolAdminB), ("a removed manager", w.SchoolAdminRemoved), ("the manager of an unapproved school", w.SchoolAdminPending) })
            Verify.That(await Manage(user, c => c.Index(w.SchoolA, default)) is ForbidResult && await Manage(user, c => c.Settings(w.SchoolA, "SchoolOnly", true, "", default)) is ForbidResult &&
                await Manage(user, c => c.Original(w.SchoolA, material, 1, default)) is ForbidResult, $"{what} is refused: page, settings and file");
        Verify.That(await Manage(w.SchoolAdminB, c => c.Details(w.SchoolB, material, default)) is NotFoundResult && await Manage(w.SchoolAdminB, c => c.Revoke(w.SchoolB, material, "x", default)) is NotFoundResult, "school A's material under school B's address does not exist");
        Verify.That(await Manage(w.SchoolAdminA, c => c.Details(w.SchoolA, document.Value!, default)) is NotFoundResult && await Manage(w.SchoolAdminA, c => c.Approve(w.SchoolA, document.Value!, 1, "x", default)) is NotFoundResult,
            "a Knowledge Base document does not exist on the materials pages");
        Verify.That(await ControllerAsync<SchoolAiKnowledgeController>(app, TestWorld.SignedIn(w.SchoolAdminA, "School"), c => c.Details(w.SchoolA, material, default)) is LocalRedirectResult moved && moved.Url.EndsWith($"/ai/materials/{material}"),
            "and the Knowledge Base page of a material leads to its own page");

        Task<IActionResult> Read(Guid user, string role, Func<LearningMaterialsController, Task<IActionResult>> action) => ControllerAsync(app, TestWorld.SignedIn(user, role), action);
        static LearningMaterialsPage? Page(IActionResult result) => (result as ViewResult)?.Model as LearningMaterialsPage;
        Verify.That(typeof(LearningMaterialsController).GetCustomAttribute<AuthorizeAttribute>()?.Roles == "Student,Teacher" && typeof(LearningMaterialsController).GetCustomAttribute<AutoValidateAntiforgeryTokenAttribute>() is not null,
            "the readers' page: roles Student and Teacher, anti-forgery on");
        Verify.That(Page(await Read(w.StudentA, "Student", c => c.Index(default))) is { CanAsk: true } mine && mine.Items.Any(x => x.Id == material), "a student sees the material and the question box");
        Verify.That(Page(await Read(p.Tariq, "Student", c => c.Index(default)))?.Items.Count == 0 && await Read(p.Tariq, "Student", c => c.Open(material, default)) is NotFoundResult, "a student of another grade sees and opens nothing");
        Verify.That(await Read(w.StudentB, "Student", c => c.Open(material, default)) is NotFoundResult && await Read(w.IndependentStudent, "Student", c => c.Index(default)) is NotFoundResult && await Read(w.SchoolAdminA, "School", c => c.Index(default)) is NotFoundResult,
            "another school's student, a student without a school and a manager do not get in");
        Verify.That(Page(await Read(w.StudentA, "Student", c => c.Ask($"{p.Physics}|{p.Grade9}", QFriction, default)))?.Answer is { Status: "Ok" } && Page(await Read(w.StudentA, "Student", c => c.Ask("nonsense", QFriction, default)))?.Answer is { Status: "Invalid" },
            "a question is answered; a changed form value is refused");

        async Task Switch(AiFeature feature, bool on) => await Run(app, s => s.GetRequiredService<AiFeatureService>().SetAsync(w.PlatformAdmin, feature, on, default));
        await Switch(AiFeature.StudentLearning, false);
        Verify.That(Page(await Read(w.StudentA, "Student", c => c.Index(default))) is { CanAsk: false } && await Read(w.StudentA, "Student", c => c.Ask($"{p.Physics}|{p.Grade9}", QFriction, default)) is NotFoundResult, "student AI off: files only, no questions");
        await Switch(AiFeature.StudentLearning, true);
        await Switch(AiFeature.SchoolWorkspace, false);
        Verify.That(await Manage(w.SchoolAdminA, c => c.Index(w.SchoolA, default)) is NotFoundResult && await Read(w.StudentA, "Student", c => c.Index(default)) is NotFoundResult && await Read(w.StudentA, "Student", c => c.Open(material, default)) is NotFoundResult,
            "school AI off: none of these pages exists");
        await Switch(AiFeature.SchoolWorkspace, true);

        // Every text the pages and the audit list build at run time exists in both languages.
        var text = app.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizerFactory>();
        var (school, shared, errors) = (text.Create(typeof(Orbit.Web.Resources.SchoolAiResource)), text.Create(typeof(Orbit.Web.Resources.SharedResource)), text.Create(typeof(Orbit.Web.Resources.AiAdminResource)));
        var (students, teachers) = (text.Create(typeof(Orbit.Web.Resources.StudentAiResource)), text.Create(typeof(Orbit.Web.Resources.TeacherAiResource)));
        foreach (var culture in new[] { "ar", "en" })
        {
            System.Globalization.CultureInfo.CurrentUICulture = new(culture);
            var missing = new[] { "Action.MaterialCreated", "Action.MaterialEdited", "Materials.Mode.SchoolOnly.Text", "Materials.Mode.SchoolThenOrbit.Text", "Materials.Hosted.On.Text", "Materials.Hosted.Off.Text" }.Where(x => school[x].ResourceNotFound)
                .Concat(new[] { "NotReady", "Year", "Subject", "Grade", "Sections", "Mode", "Changed" }.Select(x => "Error.Material." + x).Append("Error.School.NoSchool").Append("Error.Source.Audience").Where(x => errors[x].ResourceNotFound))
                .Concat(new[] { "Invalid", "NoMaterial", "Busy", "QuotaClosed", "SchoolMaterialsOnly", "NotCovered", "NotVerified", "Error" }.Select(x => "Materials.Status." + x).Append("Nav.LearningMaterials").Where(x => shared[x].ResourceNotFound))
                .Concat(new[] { "Status.SchoolMaterialsOnly", "Status.SchoolSourcesChanged" }.Where(x => students[x].ResourceNotFound || teachers[x].ResourceNotFound)).ToList();
            Verify.That(missing.Count == 0, $"every text exists for '{culture}'{(missing.Count == 0 ? "" : ": missing " + string.Join(", ", missing))}");
        }
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.InvariantCulture;
    }

    private static async Task<IActionResult> ControllerAsync<T>(IServiceProvider app, System.Security.Claims.ClaimsPrincipal user, Func<T, Task<IActionResult>> action) where T : Controller
    {
        await using var scope = app.CreateAsyncScope();
        var controller = ActivatorUtilities.CreateInstance<T>(scope.ServiceProvider);
        var http = new DefaultHttpContext { User = user, RequestServices = scope.ServiceProvider };
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        controller.TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(http, new NoTempData());
        controller.ViewData = new(new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(), new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary());
        return await action(controller);
    }

    private sealed class NoTempData : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    // ---- 7. the comparison itself ---------------------------------------------------------------------------------------------

    private static void Comparison()
    {
        Verify.Section("Learning materials: which sentences count as a disagreement");
        static int Differ(string school, string orbit) => SourceComparison.Differences(school + " [S1].", [new NamedSource("S1", "School notes, 1")],
            [new RetrievedChunk(new Chunk { Ordinal = 0, PageStart = 1, PageEnd = 1, Text = orbit + "." }, new KnowledgeSource { Id = "o", Title = "ORBIT", Subject = "Physics", GradeLevel = "9", Language = "en", Scope = SourceScope.Curriculum }, 1, 1, 0)]).Count;
        Verify.That(Differ("Water boils at 100 degrees at sea level", "Water boils at 90 degrees at sea level") == 1, "another number");
        Verify.That(Differ("The resistance increases when the wire gets longer", "The resistance decreases when the wire gets longer") == 1, "the opposite direction");
        Verify.That(Differ("Sound travels through an empty vacuum chamber", "Sound does not travel through an empty vacuum chamber") == 1, "one of them says 'not'");
        Verify.That(Differ("تقاس سرعة الصوت في الهواء وتساوي 340 مترا", "تقاس سرعة الصوت في الهواء وتساوي 343 مترا") == 1, "another number in Arabic");
        Verify.That(Differ("Water boils at 100 degrees at sea level", "Water boils at 100 degrees at sea level") == 0, "the same sentence is no disagreement");
        Verify.That(Differ("Water boils at 100 degrees at sea level", "Copper melts at 1085 degrees in a furnace") == 0, "two different subjects are no disagreement");
    }
}
