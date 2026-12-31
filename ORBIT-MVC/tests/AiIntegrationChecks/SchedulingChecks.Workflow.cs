using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orbit.Web.Ai.Scheduling;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Scheduling;
using Year = Orbit.Web.Areas.School.Controllers.AcademicYearsController;

/// <summary>
/// Smart Academic Scheduling through the real controller, on the isolated database: who may do what, proposals, approval, drafts and publication, and that the
/// manual pages keep working beside it.
/// </summary>
internal static partial class SchedulingChecks
{
    private static readonly Dictionary<string, Guid> Id = [];
    private static ServiceProvider app = null!;
    private static TestWorld world = null!;

    private sealed class NoTempData : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => default;
        public CancellationToken ApplicationStopping => default;
        public CancellationToken ApplicationStopped => default;
        public void StopApplication() { }
    }

    private static async Task<T> In<T>(Func<IServiceProvider, Task<T>> work) { await using var scope = app.CreateAsyncScope(); return await work(scope.ServiceProvider); }
    private static Task<T> Db<T>(Func<OrbitIdentityContext, Task<T>> work) => In(s => work(s.GetRequiredService<OrbitIdentityContext>()));

    /// <summary>One request, as the browser would send it. The answer is the status and the JSON that the page would get.</summary>
    private static Task<(int Status, JsonElement Json, IActionResult Raw)> Call(Func<Year, IServiceProvider, Task<IActionResult>> work, Guid? user = null) => In(async s =>
    {
        CultureInfo.CurrentUICulture = new("en");
        var controller = ActivatorUtilities.CreateInstance<Year>(s);
        controller.ControllerContext = new() { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(user ?? world.SchoolAdminA, "School"), RequestServices = s } };
        controller.Url = new ReportFigureChecks.LocalUrls();
        controller.TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(controller.HttpContext, new NoTempData());
        var result = await work(controller, s);
        return result switch
        {
            JsonResult json => (json.StatusCode ?? 200, JsonSerializer.SerializeToElement(json.Value, SchedulingStore.Json), result),
            ForbidResult => (403, default, result), NotFoundResult => (404, default, result), ObjectResult { StatusCode: { } code } => (code, default, result), _ => (200, default(JsonElement), result)
        };
    });
    private static T Get<T>(IServiceProvider s) where T : notnull => s.GetRequiredService<T>();
    private static string Text(JsonElement json, string name) => json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    public static async Task RunWorkflowAsync(TestWorld prepared)
    {
        world = prepared;
        await using var built = TestWorld.BuildServices(true, new() { ["Orbit:Scheduling:Seconds"] = "4", ["Orbit:Scheduling:Workers"] = "4" }, s =>
        {
            s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>();
            s.AddSingleton<IHostApplicationLifetime, Lifetime>();
            s.AddScoped<AccountMail>().AddSingleton<ISecurityMail, ReportFigureChecks.SilentMail>();
            s.AddSmartScheduling();
            s.AddSingleton<SchedulingAi>();
            s.AddKeyedSingleton<Orbit.Ai.Abstractions.IChatModelProvider>("prepared", preparedModel);
            s.AddSingleton<Orbit.Ai.Contracts.IAiQuotaPolicy>(new Orbit.Web.Ai.VerificationQuotaPolicy());
        });
        app = built;
        await SeedAsync();
        await SetupAsync();
        await AssignAsync();
        await TimetableAsync();
        await BesideManualAsync();
        await ManualAssignmentAsync();
    }

    /// <summary>School A gets one active year, one archived and one coming, two classes in grade 9, one in grade 10, three subjects and four teachers. School B gets one class.</summary>
    private static Task SeedAsync() => Db(async db =>
    {
        var now = DateTime.UtcNow;
        Guid New(string key) => Id[key] = Guid.NewGuid();
        void Year(string key, Guid school, int start, string status) => db.Add(new AcademicYear { Id = New(key), SchoolId = school, Name = $"{start}/{start + 1}", NormalizedName = $"{start}/{start + 1}", StartDate = new(start, 9, 1), EndDate = new(start + 1, 6, 30), Status = status, ActivatedAt = status == "Upcoming" ? null : now, CreatedAt = now, UpdatedAt = now });
        void Level(string key, Guid school, int level) => db.Add(new Grade { Id = New(key), SchoolId = school, Name = $"Grade {level}", NormalizedName = $"GRADE {level}", NumericLevel = (byte)level, CreatedAt = now, UpdatedAt = now });
        void Class(string key, Guid school, string year, string grade, string name) => db.Add(new Section { Id = New(key), SchoolId = school, AcademicYearId = Id[year], GradeId = Id[grade], Name = name, NormalizedName = name, CreatedAt = now, UpdatedAt = now });
        void Subject(string key, Guid school, string name) => db.Add(new SchoolSubject { Id = New(key), SchoolId = school, Name = name, NameEn = name, NameAr = name, NormalizedName = name.ToUpperInvariant(), CreatedAt = now, UpdatedAt = now });
        Year("active", world.SchoolA, 2026, "Active"); Year("old", world.SchoolA, 2025, "Archived"); Year("next", world.SchoolA, 2027, "Upcoming"); Year("B-year", world.SchoolB, 2026, "Active");
        Level("G9", world.SchoolA, 9); Level("G10", world.SchoolA, 10); Level("B-grade", world.SchoolB, 9);
        await db.SaveChangesAsync();
        Class("9A", world.SchoolA, "active", "G9", "A"); Class("9B", world.SchoolA, "active", "G9", "B"); Class("10A", world.SchoolA, "active", "G10", "A"); Class("next-9A", world.SchoolA, "next", "G9", "A"); Class("B-9A", world.SchoolB, "B-year", "B-grade", "A");
        Subject("Math", world.SchoolA, "Mathematics"); Subject("Physics", world.SchoolA, "Physics"); Subject("Arabic", world.SchoolA, "Arabic"); Subject("B-Math", world.SchoolB, "Mathematics");
        await db.SaveChangesAsync();
        foreach (var (key, user, school) in new[] { ("T1", world.TeacherA, world.SchoolA), ("T2", world.TeacherA2, world.SchoolA), ("T3", world.TeacherInTwoSchools, world.SchoolA), ("T-off", world.TeacherInactive, world.SchoolA), ("B-T", world.TeacherInTwoSchools, world.SchoolB) })
            Id[key] = await (from roster in db.Set<SchoolTeacher>() join person in db.Set<TeacherRecord>() on roster.TeacherId equals person.Id where person.UserId == user && roster.SchoolId == school select roster.Id).SingleAsync();
        foreach (var (user, name) in new[] { (world.TeacherA, "Salma Noor"), (world.TeacherA2, "Karim Adel"), (world.TeacherInTwoSchools, "Rana Saad") })
            (await db.Set<TeacherRecord>().SingleAsync(t => t.UserId == user)).FullName = name;
        return await db.SaveChangesAsync();
    });

    private static readonly Func<Year, Guid, Guid, IServiceProvider, Task<IActionResult>> State = (c, school, year, s) => c.PlanningState(school, year, Get<SchedulingStore>(s), Get<SchedulingRunner>(s), Get<SchedulingAi>(s), default);
    private static Year.NeedInput Row(string subject, int? periods, int? perDay = null, string? room = null, int? inRoom = null) => new(Id[subject], periods, perDay, room is null ? null : Id[room], inRoom);

    private static async Task SetupAsync()
    {
        Verify.Section("Workspace: permissions, the data of the school, and no other school");
        var (school, year) = (world.SchoolA, Id["active"]);
        var first = await Call((c, s) => State(c, school, year, s));
        Verify.That(first.Status == 200 && first.Json.GetProperty("canEdit").GetBoolean() && first.Json.GetProperty("sections").GetArrayLength() == 3 && first.Json.GetProperty("teachers").EnumerateArray().Count(t => t.GetProperty("active").GetBoolean()) == 3, "the manager sees the classes and teachers of the year");
        Verify.That(!first.Json.GetRawText().Contains(Id["B-9A"].ToString()) && !first.Json.GetProperty("ai").GetBoolean() && !first.Json.GetProperty("week").GetProperty("saved").GetBoolean(), "nothing of another school is there; AI is off without a model, and the week is the default");
        foreach (var (who, user) in new[] { ("a manager of another school", world.SchoolAdminB), ("a removed manager", world.SchoolAdminRemoved), ("a teacher", world.TeacherA), ("a student", world.StudentA) })
        {
            var answers = new[]
            {
                await Call((c, s) => State(c, school, year, s), user), await Call((c, _) => c.SavePlanningWeek(school, year, new([7, 7, 7, 7, 7], [], null), default), user),
                await Call((c, s) => c.SavePlanningNeeds(school, year, new(Id["G9"], null, [Row("Math", 1)]), Get<SchedulingStore>(s), default), user), await Call((c, s) => c.GeneratePlan(school, year, new("Assignments", [Id["9A"]]), Get<SchedulingRunner>(s), default), user),
                await Call((c, s) => c.ReadPlanningInstruction(school, year, new("reduce gaps"), Get<SchedulingStore>(s), Get<SchedulingAi>(s), default), user), await Call((c, s) => c.PlanningPlan(school, year, Guid.NewGuid(), Get<SchedulingStore>(s), default), user)
            };
            Verify.That(answers.All(a => a.Status == 403), $"{who} is refused everywhere ({string.Join(" ", answers.Select(a => a.Status))})");
        }
        Verify.That((await Call((c, s) => State(c, school, Id["B-year"], s))).Status == 404 && (await Call((c, _) => c.SavePlanningWeek(school, Id["B-year"], new([5, 5, 5, 5, 5], [], null), default))).Status == 404, "the year of another school is not found, even for a manager of this one");
        var old = await Call((c, _) => c.SavePlanningWeek(school, Id["old"], new([5, 5, 5, 5, 5], [], null), default));
        Verify.That(old.Status == 409 && Text(old.Json, "code") == "ReadOnly" && !(await Call((c, s) => State(c, school, Id["old"], s))).Json.GetProperty("canEdit").GetBoolean(), "an archived year can be read and not changed");

        Verify.That((await Call((c, _) => c.SavePlanningWeek(school, year, new([7, 7, 7, 7, 6], [WeekGrid.Slot(0, 7)], 4), default))).Status == 200, "the week is saved");
        Verify.That((await Call((c, _) => c.SavePlanningWeek(school, year, new([8, 7, 7, 7, 7], [], null), default))).Status == 400 && (await Call((c, _) => c.SavePlanningWeek(school, year, new([7, 7, 7, 7, 7], [35], null), default))).Status == 400, "eight periods a day and a period outside the week are refused");
        Verify.That((await Call((c, _) => c.SavePlanningResource(school, year, new(null, "Science laboratory", 1), default))).Status == 200, "a shared room is saved");
        Id["Lab"] = await Db(db => db.Set<SchedulingResource>().Where(r => r.SchoolId == school).Select(r => r.Id).SingleAsync());
        Verify.That((await Call((c, s) => c.SavePlanningNeeds(school, year, new(Id["G9"], null, [Row("Math", 5, 1), Row("Physics", 4, null, "Lab", 1), Row("Arabic", 4)]), Get<SchedulingStore>(s), default))).Status == 200
            && (await Call((c, s) => c.SavePlanningNeeds(school, year, new(Id["G10"], null, [Row("Math", 5), Row("Physics", 4, null, "Lab", 1)]), Get<SchedulingStore>(s), default))).Status == 200, "the weekly periods of two grades are saved");
        Verify.That((await Call((c, s) => c.SavePlanningNeeds(school, year, new(Id["G9"], null, [new(Id["B-Math"], 5, null, null, null)]), Get<SchedulingStore>(s), default))).Status == 400 && (await Call((c, s) => c.SavePlanningNeeds(school, year, new(Id["B-grade"], null, [Row("Math", 5)]), Get<SchedulingStore>(s), default))).Status == 400
            && (await Call((c, s) => c.SavePlanningNeeds(school, year, new(Id["G9"], null, [Row("Math", 34)]), Get<SchedulingStore>(s), default))).Status == 400, "a subject or grade of another school, and more periods than the week has, are refused");
        foreach (var (key, week, subject) in new[] { ("T1", 10, "Math"), ("T2", 20, "Physics"), ("T3", 12, "Arabic") })
            Verify.That((await Call((c, s) => c.SavePlanningTeacher(school, year, new(Id[key], week, null, key == "T2" ? [WeekGrid.Slot(1, 1)] : [], [Id[subject]]), Get<SchedulingStore>(s), default))).Status == 200, $"workload and subject of {key} are saved");
        Verify.That((await Call((c, s) => c.SavePlanningTeacher(school, year, new(Id["B-T"], 5, null, [], []), Get<SchedulingStore>(s), default))).Status == 400, "a teacher entry of another school is refused");
        PlanRule Wish(RuleKind kind, TargetKind target, Guid? id, bool required = false, int periods = 0) => new(default, kind, required, target, id, Periods: periods);
        Verify.That((await Call((c, s) => c.AddPlanningRules(school, year, new([Wish(RuleKind.FewerGaps, TargetKind.AllTeachers, null), Wish(RuleKind.Avoid, TargetKind.Subject, Id["Math"], true, 1 << 6)]), Get<SchedulingStore>(s), default))).Status == 200
            && (await Call((c, s) => c.AddPlanningRules(school, year, new([Wish(RuleKind.Avoid, TargetKind.Subject, Id["B-Math"], true, 1)]), Get<SchedulingStore>(s), default))).Status == 400, "rules are saved, but not for a subject of another school");
        Verify.That((await Call((c, s) => c.ReadPlanningInstruction(school, year, new("reduce the gaps"), Get<SchedulingStore>(s), Get<SchedulingAi>(s), default))).Status == 503, "without AI an instruction says that rules can be chosen from the list");
        Verify.That(await Db(db => db.Set<SchedulingWeek>().CountAsync(w => w.SchoolId != school)) == 0 && await Db(db => db.Set<SchedulingRequirement>().CountAsync(w => w.SchoolId != school)) == 0, "no row was written for another school");
    }

    /// <summary>Starts a generation and waits for it, as the page does.</summary>
    private static async Task<JsonElement> Generate(GenerateRequest request)
    {
        var (status, job, _) = await Call((c, s) => c.GeneratePlan(world.SchoolA, Id["active"], request, Get<SchedulingRunner>(s), default));
        if (status != 200) return job;
        for (var tries = 0; !job.GetProperty("over").GetBoolean() && tries < 300; tries++)
        {
            await Task.Delay(100);
            job = (await Call((c, s) => c.PlanningJob(world.SchoolA, Id["active"], job.GetProperty("id").GetGuid(), Get<SchedulingRunner>(s), default))).Json;
        }
        return job;
    }
    private static async Task<JsonElement> Plan(Guid id) => (await Call((c, s) => c.PlanningPlan(world.SchoolA, Id["active"], id, Get<SchedulingStore>(s), default))).Json;
    private static string Version(JsonElement plan) => Text(plan.GetProperty("head"), "version");
    private static string Status(JsonElement plan) => Text(plan.GetProperty("head"), "status");

    private static async Task AssignAsync()
    {
        Verify.Section("Teacher assignment: proposal, change by hand, approval");
        var (school, year) = (world.SchoolA, Id["active"]);
        var job = await Generate(new("Assignments", [Id["9A"], Id["9B"], Id["10A"]]));
        Verify.That(Text(job, "state") == "Done", $"the proposal is made ({job.GetRawText()})");
        var id = job.GetProperty("planId").GetGuid();
        var plan = await Plan(id);
        var items = plan.GetProperty("items").EnumerateArray().ToList();
        // Mathematics needs 15 periods, and the only teacher has 10.
        Verify.That(items.Count == 8 && items.Count(i => i.GetProperty("teacherId").ValueKind == JsonValueKind.Null) == 1 && plan.GetProperty("loads").EnumerateArray().All(l => l.GetProperty("exceeded").GetInt32() == 0), "seven of eight places are filled, and no workload is exceeded");
        Verify.That(await Db(db => db.Set<TeachingAssignment>().CountAsync(a => a.SchoolId == school)) == 0, "a proposal changes no real assignment");
        var gap = items.Single(i => i.GetProperty("teacherId").ValueKind == JsonValueKind.Null);
        AssignInput To(string version, string? teacher) => new(version, gap.GetProperty("sectionId").GetGuid(), gap.GetProperty("subjectId").GetGuid(), teacher is null ? null : Id[teacher], true);
        async Task<(int Status, JsonElement Json, IActionResult Raw)> Assign(string version, string? teacher) => await Call((c, s) => c.AssignPlannedClass(school, year, id, To(version, teacher), Get<PlanEditor>(s), Get<SchedulingStore>(s), default));
        var over = await Assign(Version(plan), "T1");
        Verify.That(over.Status == 409 && Text(over.Json, "message").Contains("Exceeded by 5"), "a sixth class above the workload is refused with the number: " + Text(over.Json, "message"));
        Verify.That((await Assign(Version(plan), "T2")).Status == 409 && (await Assign(Version(plan), "T-off")).Status == 409 && (await Assign(Version(plan), "B-T")).Status == 400, "a teacher of another subject, an inactive one and one of another school are refused");
        async Task<(int Status, JsonElement Json, IActionResult Raw)> Approve(DecideInput input) => await Call((c, s) => c.ApprovePlannedAssignments(school, year, id, input, Get<PlanEditor>(s), Get<SchedulingStore>(s), default));
        Verify.That((await Approve(new(Version(plan), false))).Status == 400 && Text((await Approve(new(Version(plan), true))).Json, "code") == "Incomplete" && Text((await Approve(new("00", true))).Json, "code") == "Stale", "approval needs a confirmation, says what is missing, and refuses an old version");

        // The school raises the workload itself. ORBIT does not do that.
        await Call((c, s) => c.SavePlanningTeacher(school, year, new(Id["T1"], 15, null, [], [Id["Math"]]), Get<SchedulingStore>(s), default));
        plan = (await Assign(Version(plan), "T1")).Json;
        Verify.That(plan.GetProperty("items").EnumerateArray().All(i => i.GetProperty("teacherId").ValueKind == JsonValueKind.String) && plan.GetProperty("issues").GetArrayLength() == 0, "after the school raises the workload the class can be given to the teacher");
        var approved = await Approve(new(Version(plan), true));
        Verify.That(approved.Status == 200 && Status(approved.Json) == "Applied" && await Db(db => db.Set<TeachingAssignment>().CountAsync(a => a.SchoolId == school && a.Status == "Active")) == 8, "approval makes eight ordinary teaching assignments");
        Verify.That(await Db(db => db.Set<TeachingAssignmentHistory>().CountAsync(h => h.SchoolId == school)) >= 8, "with their history, as on the Teachers tab");
        Verify.That((await Approve(new(Version(approved.Json), true))).Status == 409, "a proposal cannot be approved twice");
        Verify.That((await Call((c, s) => c.PlanningPlan(school, year, Guid.NewGuid(), Get<SchedulingStore>(s), default))).Status == 404, "an unknown proposal is not found");
        foreach (var own in await Db(db => db.Set<TeachingAssignment>().Where(a => a.SchoolId == school).ToListAsync()))
            Id[$"{Id.First(x => x.Value == own.SubjectId).Key}-{Id.First(x => x.Value == own.SectionId).Key}"] = own.Id;
    }

    private static async Task TimetableAsync()
    {
        Verify.Section("Timetable: proposal, moves checked by the server, draft, publication and visibility");
        var (school, year) = (world.SchoolA, Id["active"]);
        List<Guid> classes = [Id["9A"], Id["9B"], Id["10A"]];
        var started = await Call((c, s) => c.GeneratePlan(school, year, new("Timetable", classes, Seconds: 3), Get<SchedulingRunner>(s), default));
        var twice = await Call((c, s) => c.GeneratePlan(school, year, new("Timetable", classes), Get<SchedulingRunner>(s), default));
        Verify.That(started.Status == 200 && twice.Status == 409 && Text(twice.Json, "code") == "Running", "only one search runs for a school");
        Verify.That((await Call((c, s) => c.PlanningJob(world.SchoolB, Id["B-year"], started.Json.GetProperty("id").GetGuid(), Get<SchedulingRunner>(s), default), world.SchoolAdminB)).Status == 404, "another school cannot see the search");
        await Call((c, s) => c.CancelPlanningJob(school, year, started.Json.GetProperty("id").GetGuid(), Get<SchedulingRunner>(s), default));
        for (var n = 0; n < 100 && app.GetRequiredService<SchedulingRunner>().Running(school, year) is not null; n++) await Task.Delay(100);

        var job = await Generate(new("Timetable", classes, Seconds: 4));
        Verify.That(Text(job, "state") == "Done" && job.GetProperty("progress").GetProperty("placed").GetInt32() == 35, $"a timetable with all 35 lessons ({Text(job, "state")})");
        var id = job.GetProperty("planId").GetGuid();
        var plan = await Plan(id);
        var lessons = plan.GetProperty("lessons").EnumerateArray().Select(l => (Id: l.GetProperty("assignmentId").GetGuid(), Slot: l.GetProperty("slot").GetInt32())).ToList();
        Verify.That(plan.GetProperty("issues").EnumerateArray().All(i => Text(i, "level") == "Wish") && !lessons.Any(l => l.Id == Id["Math-9A"] && WeekGrid.Period(l.Slot) == 7) && await Db(db => db.Set<TimetableRevision>().CountAsync(r => r.SchoolId == school)) == 0, "it is without conflicts, keeps the mandatory rule, and has changed no timetable");

        async Task<(int Status, JsonElement Json, IActionResult Raw)> Move(string version, Guid assignment, int? from, int? to) => await Call((c, s) => c.MovePlannedLesson(school, year, id, new(version, assignment, from, to), Get<PlanEditor>(s), Get<SchedulingStore>(s), default));
        // The physics teacher has all three classes, so a period in which another class has physics is a conflict.
        var (mine, theirs) = (lessons.First(l => l.Id == Id["Physics-9A"]), lessons.First(l => l.Id == Id["Physics-9B"]));
        var refused = await Move(Version(plan), mine.Id, mine.Slot, theirs.Slot);
        var reasons = refused.Json.GetProperty("issues").EnumerateArray().Select(i => Text(i, "text")).ToList();
        Verify.That(refused.Status == 409 && reasons.Any(x => x.Contains("Karim Adel: more than one class")), "a move into a period in which the teacher has another class is refused by the server: " + string.Join(" ", reasons));
        Verify.That((await Move(Version(plan), mine.Id, mine.Slot, WeekGrid.Slot(1, 1))).Status == 409 && (await Move(Version(plan), mine.Id, mine.Slot, WeekGrid.Slot(0, 7))).Status == 409 && (await Move(Version(plan), mine.Id, mine.Slot, 99)).Status == 400, "so are a period in which the teacher is away, a closed period and one outside the week");
        Verify.That((await Move(Version(plan), Id["Math-9A"], null, lessons.First(l => l.Id == Id["Math-9B"]).Slot)).Status == 409, "a sixth lesson of a subject with five is refused");
        Verify.That(Version(await Plan(id)) == Version(plan), "a refused move changes nothing");
        // Find a move that works, take a lesson out, and put it back.
        var out1 = await Move(Version(plan), mine.Id, mine.Slot, null);
        Verify.That(out1.Status == 200 && out1.Json.GetProperty("issues").EnumerateArray().Any(i => Text(i, "level") == "Incomplete"), "a lesson that is taken out is reported as missing");
        async Task<(int Status, JsonElement Json, IActionResult Raw)> Apply(DecideInput input) => await Call((c, s) => c.ApplyPlannedTimetable(school, year, id, input, Get<PlanEditor>(s), Get<SchedulingStore>(s), default));
        Verify.That(Text((await Apply(new(Version(out1.Json), true, Publish: true, AcceptIncomplete: true))).Json, "code") == "Incomplete" && await Db(db => db.Set<TimetableRevision>().CountAsync(r => r.SchoolId == school)) == 0, "an incomplete timetable is never published, also when the request says so");
        plan = (await Move(Version(out1.Json), mine.Id, null, mine.Slot)).Json;
        var kept = await Call((c, s) => c.LockPlannedLessons(school, year, id, new(Version(plan), true, mine.Id, mine.Slot), Get<PlanEditor>(s), Get<SchedulingStore>(s), default));
        Verify.That(kept.Status == 200 && Text((await Move(Version(kept.Json), mine.Id, mine.Slot, null)).Json, "code") == "Locked", "a locked lesson cannot be moved");
        Verify.That((await Move(Version(plan), theirs.Id, theirs.Slot, null)).Status == 409, "a change on an old version is refused");
        plan = kept.Json;

        var draft = await Apply(new(Version(plan), true));
        Verify.That(draft.Status == 200 && Status(draft.Json) == "Applied" && await Db(db => db.Set<TimetableRevision>().CountAsync(r => r.SchoolId == school && r.Current && !r.Published)) == 3, "saved as drafts: three classes");
        Verify.That(await Seen(world.TeacherA, "Teacher") == 0, "teachers do not see a draft");

        // Somebody changes the draft of 9 A on the manual page before the publication.
        var manual = await Manual("9A");
        var slots = Slots(manual);
        var free = Enumerable.Range(0, 35).First(n => slots[n] is null && WeekGrid.Period(n) < 7 && n != WeekGrid.Slot(1, 1));
        var busy = Array.FindIndex(slots, x => x == Id["Arabic-9A"]);
        var arabicElsewhere = lessons.Where(l => l.Id == Id["Arabic-9B"]).Select(l => l.Slot).ToHashSet();
        free = Enumerable.Range(0, 35).First(n => slots[n] is null && !arabicElsewhere.Contains(n));
        (slots[free], slots[busy]) = (slots[busy], null);
        Verify.That(await Save("9A", "save", slots) is RedirectToActionResult, "the draft opens on the manual page and can be changed there");
        var changed = await Apply(new(Version(draft.Json), true, Publish: true));
        Verify.That(Text(changed.Json, "code") == "ChangedByHand" && Text(changed.Json, "message").Contains("A"), "the change by hand is noticed: " + Text(changed.Json, "message"));
        Verify.That(await Db(db => db.Set<TimetableRevision>().CountAsync(r => r.SchoolId == school && r.Current && r.Published)) == 0, "and nothing is published without a second decision");
        var published = await Apply(new(Version(draft.Json), true, Publish: true, ReplaceChanged: true));
        Verify.That(published.Status == 200 && Status(published.Json) == "Published" && await Db(db => db.Set<TimetableRevision>().CountAsync(r => r.SchoolId == school && r.Current && r.Published)) == 3, "after it three classes are published");
        Verify.That(await Seen(world.TeacherA, "Teacher") == 15 && await Seen(world.TeacherA2, "Teacher") == 12, "each teacher sees exactly the own 15 and 12 lessons");
        Verify.That(await Db(db => db.Set<TimetableCell>().CountAsync(c => c.SchoolId != school)) == 0, "no lesson was written for another school");
        Verify.That(await Db(db => db.Set<TimetableCellResource>().CountAsync(r => r.SchoolId == school && r.ResourceId == Id["Lab"])) >= 3, "the laboratory is kept with the lessons");
        Verify.That(await Db(db => (from cell in db.Set<TimetableCell>() join r in db.Set<TimetableRevision>() on cell.RevisionId equals r.Id where r.SchoolId == school && r.Current && r.Published group cell by new { cell.SchoolTeacherId, cell.DayNumber, cell.PeriodNumber } into g where g.Count() > 1 select g).CountAsync()) == 0, "in the database no teacher is in two classes at the same time");
    }

    private static async Task BesideManualAsync()
    {
        Verify.Section("Beside the manual pages: improving, archived rules, coming year, and existing work kept");
        var (school, year) = (world.SchoolA, Id["active"]);
        // A manual draft and a manual publication still work after the generated ones.
        var cells = Slots(await Manual("10A"));
        Verify.That(await Save("10A", "restore", []) is RedirectToActionResult && await Save("10A", "save", cells) is RedirectToActionResult, "the manual page makes and saves a draft from the generated publication");
        var clash = (Guid?[])cells.Clone();
        var nineA = Slots(await Manual("9A"));
        var at = Array.FindIndex(nineA, x => x == Id["Physics-9A"]);
        clash[at] = Id["Physics-10A"];
        Verify.That(await Save("10A", "save", clash) is ConflictObjectResult, "and refuses a teacher in two classes as before");

        // Improving one class: the others stay untouched, also their lessons without a new decision.
        var others = await Revisions("9A", "9B");
        var job = await Generate(new("Timetable", [Id["10A"]], GenerateMode.Improve, Seconds: 2));
        var plan = await Plan(job.GetProperty("planId").GetGuid());
        Verify.That(Text(job, "state") == "Done" && plan.GetProperty("before").GetArrayLength() == 9 && plan.GetProperty("qualityBefore").ValueKind == JsonValueKind.Object && plan.GetProperty("issues").EnumerateArray().All(i => Text(i, "level") == "Wish"), "improving one class compares before and after, without a conflict with the other classes");
        job = await Generate(new("Timetable", [Id["9A"], Id["9B"]], GenerateMode.Manual));
        plan = await Plan(job.GetProperty("planId").GetGuid());
        Verify.That(plan.GetProperty("lessons").GetArrayLength() == 26 && job.GetProperty("progress").ValueKind == JsonValueKind.Null, "opening the current timetable for work by hand starts no search");
        // Two classes change periods with each other in one publication: a teacher moves from one to the other.
        var id = plan.GetProperty("head").GetProperty("id").GetGuid();
        var apply = await Call((c, s) => c.ApplyPlannedTimetable(school, year, id, new(Version(plan), true, Publish: true), Get<PlanEditor>(s), Get<SchedulingStore>(s), default));
        Verify.That(apply.Status == 200, $"publishing the same lessons again is no conflict with itself ({Text(apply.Json, "message")})");
        await Swap();
        Verify.That(await Revisions("10A") != "" && others != "", "each publication is a new version, and the earlier ones stay in the history");
        Verify.That(await Db(db => db.Set<TimetableRevision>().CountAsync(r => r.SchoolId == school && r.SectionId == Id["9A"])) >= 4, "the history of 9 A holds every version");

        // The assignment of a timetable keeps its teacher, and the manual page still ends an assignment that is free.
        job = await Generate(new("Assignments", [Id["9A"]], KeepExisting: false));
        plan = await Plan(job.GetProperty("planId").GetGuid());
        Verify.That(plan.GetProperty("items").EnumerateArray().All(i => i.GetProperty("locked").GetBoolean()), "assignments in a timetable are locked in a new proposal");
        var other = await Call((c, s) => c.DiscardPlan(world.SchoolB, Id["B-year"], plan.GetProperty("head").GetProperty("id").GetGuid(), new(Version(plan)), Get<PlanEditor>(s), default), world.SchoolAdminB);
        Verify.That(other.Status == 404 && Status(await Plan(plan.GetProperty("head").GetProperty("id").GetGuid())) == "Draft", "another school cannot discard the proposal");
        var gone = await Call((c, s) => c.DiscardPlan(school, year, plan.GetProperty("head").GetProperty("id").GetGuid(), new(Version(plan)), Get<PlanEditor>(s), default));
        Verify.That(gone.Status == 200, "the own manager can");

        // The smart timetable of the page: saved unavailable periods are a hard rule, and the page gets the explanation of its own result.
        async Task<JsonElement> SmartWith(int[] away)
        {
            Verify.That((await Call((c, s) => c.SavePlanningTeacher(school, year, new(Id["T2"], 20, null, [.. away], [Id["Physics"]]), Get<SchedulingStore>(s), default))).Status == 200, $"{away.Length} unavailable periods are saved");
            return await Generate(new("Timetable", [Id["9A"], Id["9B"], Id["10A"]], GenerateMode.Smart, WeeklyOnly: true));
        }
        var absent = Enumerable.Range(0, WeekGrid.Slots).Where(slot => slot % 7 is 0 or 1 or 4).ToArray();
        job = await SmartWith(absent);
        Verify.That(Text(job, "state") == "Done", "a timetable around them is made: " + job.GetRawText());
        plan = await Plan(job.GetProperty("planId").GetGuid());
        var physics = plan.GetProperty("courses").EnumerateArray().Where(c => c.GetProperty("teacherId").GetGuid() == Id["T2"]).Select(c => c.GetProperty("assignmentId").GetGuid()).ToHashSet();
        var taught = plan.GetProperty("lessons").EnumerateArray().Where(l => physics.Contains(l.GetProperty("assignmentId").GetGuid())).Select(l => l.GetProperty("slot").GetInt32()).ToList();
        Verify.That(taught.Count > 0 && !taught.Intersect(absent).Any() && Text(plan.GetProperty("explanation"), "kind") == "Complete", $"none of the {taught.Count} lessons is at such a time, and the draft explains itself");
        await InstructedChangeAsync(plan);
        var kept = await Revisions("9A", "9B", "10A");
        job = await SmartWith([.. Enumerable.Range(0, WeekGrid.Slots).Where(slot => slot > 6)]);
        Verify.That(Text(job, "state") == "Blocked" && job.GetProperty("planId").ValueKind == JsonValueKind.Null && Text(job.GetProperty("explanation"), "kind") == "NotReady" && await Revisions("9A", "9B", "10A") == kept, "with too few periods left nothing is made or changed, and the reason is explained: " + job.GetProperty("explanation").GetProperty("facts")[0].GetString());

        // An impossible demand ends as a reason and not as a timetable.
        await Call((c, s) => c.SavePlanningTeacher(school, year, new(Id["T2"], 6, null, [], [Id["Physics"]]), Get<SchedulingStore>(s), default));
        job = await Generate(new("Timetable", [Id["9A"], Id["9B"], Id["10A"]]));
        Verify.That(Text(job, "state") == "Blocked" && job.GetProperty("planId").ValueKind == JsonValueKind.Null && job.GetProperty("issues").EnumerateArray().Any(i => Text(i, "code") == "TeacherWeek"), "an impossible demand is stopped with its reason: " + Text(job.GetProperty("issues")[0], "text"));

        // The coming year: a draft is possible, a publication is not. It has no weekly periods yet, so that is said first.
        var coming = await Call((c, s) => State(c, school, Id["next"], s));
        Verify.That(coming.Json.GetProperty("canEdit").GetBoolean() && !coming.Json.GetProperty("canPublish").GetBoolean() && coming.Json.GetProperty("needs").GetArrayLength() == 0 && coming.Json.GetProperty("plans").GetArrayLength() == 0, "a coming year is planned on its own and cannot be published");
    }

    /// <summary>The assignment form of the Teachers tab. It shares its writing with the approval of a proposal, so it is checked with it.</summary>
    private static async Task ManualAssignmentAsync()
    {
        Verify.Section("The assignment form of the Teachers tab works as before");
        var (school, year) = (world.SchoolA, Id["next"]);
        async Task<IActionResult> Post(string teacher, AssignmentInput input, Guid? user = null) => (await Call((c, _) => c.SaveAssignment(school, year, Id[teacher], input, default), user)).Raw;
        AssignmentInput New(string subject) => new() { GradeId = Id["G9"], SectionId = Id["next-9A"], SubjectId = Id[subject], Confirmed = true };
        Task<List<TeachingAssignment>> Rows() => Db(db => db.Set<TeachingAssignment>().AsNoTracking().Where(a => a.SchoolId == school && a.AcademicYearId == year).OrderBy(a => a.CreatedAt).ToListAsync());
        Verify.That(await Post("T1", New("Math")) is RedirectToActionResult && await Rows() is [{ Status: "Active" } first] && first.SchoolTeacherId == Id["T1"], "a new assignment");
        var own = (await Rows())[0];
        Verify.That(await Post("T2", New("Math")) is ConflictObjectResult && await Post("T-off", New("Physics")) is ConflictObjectResult && await Post("T1", New("Physics"), world.SchoolAdminB) is ForbidResult && (await Rows()).Count == 1, "a second teacher, an inactive one and another school's manager are refused");
        var change = New("Physics");
        (change.AssignmentId, change.Version) = (own.Id, Convert.ToHexString(own.Version));
        Verify.That(await Post("T1", change) is BadRequestObjectResult, "a change needs a reason");
        change.Reason = "New plan";
        Verify.That(await Post("T1", change) is RedirectToActionResult && await Rows() is { Count: 2 } two && two.Count(a => a.Status == "Active" && a.SubjectId == Id["Physics"]) == 1 && two.Count(a => a.Status == "Retired") == 1, "a change ends the old assignment and starts a new one");
        Verify.That(await Post("T1", change) is ConflictObjectResult, "the ended assignment cannot be changed again");
        var last = (await Rows()).Single(a => a.Status == "Active");
        Verify.That(await Post("T1", new() { AssignmentId = last.Id, Version = Convert.ToHexString(last.Version), Reason = "Left", Retire = true, Confirmed = true }) is RedirectToActionResult && (await Rows()).All(a => a.Status == "Retired"), "an assignment is ended");
        Verify.That(await Db(db => db.Set<TeachingAssignmentHistory>().CountAsync(h => h.SchoolId == school && h.AcademicYearId == year)) == 4, "each of the four steps is in the history");
    }

    /// <summary>9 A and 9 B exchange two lessons of the same teacher in one publication. Class by class this would collide in between.</summary>
    private static async Task Swap()
    {
        var (school, year) = (world.SchoolA, Id["active"]);
        var job = await Generate(new("Timetable", [Id["9A"], Id["9B"]], GenerateMode.Manual));
        var id = job.GetProperty("planId").GetGuid();
        var plan = await Plan(id);
        var lessons = plan.GetProperty("lessons").EnumerateArray().Select(l => (Id: l.GetProperty("assignmentId").GetGuid(), Slot: l.GetProperty("slot").GetInt32())).ToList();
        var (a, b) = (lessons.First(l => l.Id == Id["Physics-9A"]).Slot, lessons.First(l => l.Id == Id["Physics-9B"]).Slot);
        // Written straight into the proposal: by hand it takes several moves.
        await Db(async db =>
        {
            var row = await db.Set<SchedulingPlan>().SingleAsync(p => p.Id == id);
            var content = SchedulingStore.Content<TimetableContent>(row);
            var there = content.Lessons.ToList();
            void Exchange(Guid subject, int from, int to, string section)
            {
                var own = Id.Where(x => x.Key.EndsWith("-" + section, StringComparison.Ordinal)).Select(x => x.Value).ToHashSet();
                var target = there.FindIndex(l => l.Slot == to && own.Contains(l.AssignmentId));
                var source = there.FindIndex(l => l.Slot == from && l.AssignmentId == subject);
                if (target >= 0) there[target] = there[target] with { Slot = from };
                there[source] = there[source] with { Slot = to };
            }
            Exchange(Id["Physics-9A"], a, b, "9A");
            Exchange(Id["Physics-9B"], b, a, "9B");
            row.ContentJson = JsonSerializer.Serialize(content with { Lessons = there }, SchedulingStore.Json);
            return await db.SaveChangesAsync();
        });
        plan = await Plan(id);
        var conflicts = plan.GetProperty("issues").EnumerateArray().Count(i => Text(i, "level") == "Conflict");
        var apply = await Call((c, s) => c.ApplyPlannedTimetable(school, year, id, new(Version(plan), true, Publish: true), Get<PlanEditor>(s), Get<SchedulingStore>(s), default));
        if (conflicts > 0) Verify.That(apply.Status == 409, $"an exchange with {conflicts} conflicts is refused at publication, whatever the proposal holds");
        else Verify.That(apply.Status == 200, "two classes exchange lessons of one teacher in one publication");
    }

    // ---- The manual pages ------------------------------------------------------------------------------------------------------------------------

    private static async Task<TimetablePage> Manual(string section) => (TimetablePage)((ViewResult)(await Call((c, _) => c.Timetables(world.SchoolA, Id["active"], Id[section], default))).Raw).Model!;
    private static Guid?[] Slots(TimetablePage page)
    {
        var all = new Guid?[35];
        foreach (var cell in page.Draft is null ? page.PublishedCells : page.DraftCells) all[WeekGrid.Slot(cell.DayNumber, cell.PeriodNumber)] = cell.AssignmentId;
        return all;
    }
    private static async Task<IActionResult> Save(string section, string operation, Guid?[] slots)
    {
        var now = await Manual(section);
        return (await Call((c, _) => c.SaveTimetable(world.SchoolA, Id["active"], Id[section], new() { Operation = operation, DraftId = now.Draft?.Id, PublicationId = now.Published?.Id, Confirmed = true, Slots = slots }, default))).Raw;
    }
    private static Task<string> Revisions(params string[] sections) { var ids = sections.Select(s => Id[s]).ToList(); return Db(async db => string.Join(",", await db.Set<TimetableRevision>().Where(r => ids.Contains(r.SectionId)).OrderBy(r => r.Id).Select(r => r.Id.ToString() + r.Current).ToListAsync())); }

    private static Task<int> Seen(Guid user, string role) => In(async s =>
    {
        var controller = ActivatorUtilities.CreateInstance<PublishedTimetablesController>(s);
        controller.ControllerContext = new() { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(user, role), RequestServices = s } };
        controller.TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(controller.HttpContext, new NoTempData());
        return await controller.Teacher(null, null, default) is ViewResult { Model: PublishedTimetablesController.TimetablePage page } ? page.Periods.Count : 0;
    });
}
