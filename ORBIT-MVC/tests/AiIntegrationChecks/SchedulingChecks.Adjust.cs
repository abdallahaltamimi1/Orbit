using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Web.Ai.Scheduling;
using Orbit.Web.Data;
using Orbit.Web.Scheduling;

/// <summary>Changing a timetable by a sentence: prepared replies stand in for the model, everything behind them is real. No request leaves this computer.</summary>
internal static partial class SchedulingChecks
{
    private sealed class Prepared : IChatModelProvider
    {
        public string Reply = "";
        public List<string> Sent { get; } = [];
        public string Name => "prepared";
        public bool IsLocal => true;
        public ProviderCapabilities Capabilities => new(true);
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            Sent.Add(string.Join("\n", request.Messages.Skip(1).Select(message => message.Content)));
            return Task.FromResult(new ChatResponse(Reply, "prepared", Name, TimeSpan.Zero, 1, 1, false));
        }
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { yield return (await ChatAsync(request, ct)).Text; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new ProviderHealth(true, null, [], null));
    }
    private static readonly Prepared preparedModel = new();

    private static void InstructedTimes()
    {
        Verify.Section("Change by instruction: a sentence becomes unavailable periods, or a question");
        var facts = new School().Teacher(31, "Abdallah Nasser", 20, Math).Teacher(32, "Dalia Haddad", 20, Physics).Teacher(33, "Ahmad Saleh", 20, Math).Teacher(34, "Ahmad Karam", 20, Physics)
            .Need(11, Math, 5).Need(11, Physics, 4).Facts();
        AvailabilityReading Of(string text, params string[] rules)
        {
            var request = InstructionRequest.Of(text, facts, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
            if (request.Named.Question is { } question) return new([], [], [question]);
            // The words of the manager as they were sent are the source of each rule, unless the check gives another one.
            var reply = Reply(string.Join(",", rules.Select(rule => rule.Replace("$all", request.Named.Text))));
            return InstructionCheck.Check(reply, request, true).Value is { } reading ? AvailabilityCheck.Check(text, reading, facts) : new([], [], ["refused"]);
        }
        string Away(string days, string periods = "", string source = "$all", string id = "T1", string kind = "Avoid", bool required = true) => Rule(source, kind, "Teacher", id, required, string.Join(",", days.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(day => $"\"{day}\"")), periods);
        long Bits(int day, params int[] periods) => periods.Aggregate(0L, (mask, period) => mask | 1L << WeekGrid.Slot(day, period));
        void Reads(string text, int teacher, long mask, params string[] rules)
        {
            var reading = Of(text, rules);
            Verify.That(reading.Questions.Count == 0 && reading.Away.Count == 1 && reading.Away.GetValueOrDefault(G(teacher)) == mask, $"{text} -> {string.Join(" | ", reading.Understood.Concat(reading.Questions))}");
        }
        void Asks(string text, string why, params string[] rules)
        {
            var reading = Of(text, rules);
            Verify.That(reading.Questions.Count > 0 && reading.Away.Count == 0, $"{why}: {text} -> {string.Join(" | ", reading.Questions)}");
        }

        CultureInfo.CurrentUICulture = new("en");
        int[] whole = [1, 2, 3, 4, 5, 6, 7];
        Reads("Teacher Abdallah is unavailable on Sunday.", 31, Bits(0, whole), Away("Sunday"));
        Reads("Teacher Dalia cannot teach the first period on Monday.", 32, Bits(1, 1), Away("Monday", "1"));
        Reads("Teacher Ahmad Saleh must finish before period five on Thursday.", 33, Bits(4, 5, 6, 7), Away("Thursday", "5,6,7"));
        Reads("Dalia is not available from Sunday to Tuesday", 32, Bits(0, whole) | Bits(1, whole) | Bits(2, whole), Away("Sunday Monday Tuesday"));
        CultureInfo.CurrentUICulture = new("ar");
        facts = new School().Teacher(31, "عبدالله ناصر", 20, Math).Teacher(32, "داليا حداد", 20, Physics).Teacher(33, "أحمد صالح", 20, Math).Need(11, Math, 5).Need(11, Physics, 4).Facts();
        Reads("المعلم عبدالله غير متاح يوم الأحد", 31, Bits(0, whole), Away("Sunday"));
        Reads("المعلمة داليا لا تستطيع تدريس الحصة الأولى يوم الاثنين", 32, Bits(1, 1), Away("Monday", "1"));
        Reads("يجب أن ينتهي المعلم أحمد قبل الحصة الخامسة يوم الخميس", 33, Bits(4, 5, 6, 7), Away("Thursday", "5,6,7"));

        CultureInfo.CurrentUICulture = new("en");
        facts = new School().Teacher(31, "Abdallah Nasser", 20, Math).Teacher(32, "Dalia Haddad", 20, Physics).Teacher(33, "Ahmad Saleh", 20, Math).Teacher(34, "Ahmad Karam", 20, Physics)
            .Need(11, Math, 5).Need(11, Physics, 4).Facts();
        var two = Of("Teacher Abdallah is unavailable on Sunday and Teacher Dalia cannot teach the first period on Monday", Away("Sunday", source: "[T1] is unavailable on Sunday"), Away("Monday", "1", "[T2] cannot teach the first period on Monday", "T2"));
        Verify.That(two.Away.Count == 2 && two.Away[G(31)] == Bits(0, whole) && two.Away[G(32)] == Bits(1, 1), "two teachers in one sentence: " + string.Join(" | ", two.Understood.Concat(two.Questions)));
        Asks("Teacher Ahmad is unavailable on Sunday", "two teachers of this name", Away("Sunday"));
        Asks("Mr Layth is unavailable on Sunday", "nobody of this name", Away("Sunday"));
        Asks("Teacher Abdallah is unavailable on Sunday", "a wrong day of the model", Away("Monday"));
        Asks("Teacher Abdallah is unavailable on Sunday", "a day more than was written", Away("Sunday Monday"));
        Asks("Teacher Dalia cannot teach the first period on Monday", "a whole day instead of one period", Away("Monday"));
        Asks("Teacher Dalia cannot teach the first period on Monday", "a wrong period of the model", Away("Monday", "5"));
        Asks("Teacher Ahmad Saleh must finish before period five on Thursday", "the opposite periods", Away("Thursday", "1,2,3,4"));
        Asks("Teacher Ahmad Saleh must finish before period five on Thursday", "every other day closed too", Away("Thursday", "1,2,3,4", kind: "Only"));
        Asks("Teacher Abdallah and Teacher Dalia are unavailable on Sunday", "a teacher who was left out", Away("Sunday"));
        Asks("Teacher Abdallah is unavailable on Sunday and Tuesday", "a day that was left out", Away("Sunday"));
        Asks("Teacher Abdallah should be free on Sunday if possible", "a wish and not an order", Away("Sunday", required: false));
        Asks("Teacher Abdallah is not assigned to Physics", "something else than a teacher's time", Rule("$all", "NotAssigned", "Teacher", "T1", second: "\"Subject\"", secondId: "\"M1\""));
        var asked = AvailabilityCheck.Check("Teacher Abdallah is busy", new([], [], ["On which day?"]), facts);
        Verify.That(asked.Questions is ["On which day?"] && asked.Away.Count == 0, "a question of the model reaches the manager, and nothing is generated");
        var sent = InstructionRequest.Of("Teacher Abdallah is unavailable on Sunday.", facts, "en").Messages[1].Content;
        Verify.That(!sent.Contains("Abdallah") && sent.Contains("[T1]"), "the teacher's name is not sent");
        // A hidden word would take the meaning out of the sentence.
        foreach (var text in new[] { "Teacher Abdallah is unavailable on Sunday.", "Teacher Dalia cannot teach the first period on Monday.", "Teacher Ahmad Saleh must finish before period five on Thursday.", "Dalia is not available after the third period on Wednesday", "Abdallah leaves early on Tuesday, after period four",
            "المعلم غير متاح يوم الأحد", "المعلمة لا تستطيع تدريس الحصة الأولى يوم الاثنين", "يجب أن ينتهي المعلم قبل الحصة الخامسة يوم الخميس", "المعلم لا يداوم يوم الثلاثاء", "المعلمة مشغولة بعد الحصة الرابعة يوم الأربعاء" })
        {
            var masked = InstructionRequest.Of(text, facts, "en").Named.Text;
            Verify.That(!masked.Contains("[N"), "the words are sent as they are: " + masked);
        }

        Verify.Section("Change by instruction: the smallest change of the whole school's timetable");
        var school = Whole(18, [5, 4, 4, 3, 2, 2], 25);
        List<Guid> all = [.. school.Sections.Keys];
        var before = TimetableSolver.Complete(TimetableProblem.Build(school, all), TimeSpan.FromSeconds(30)).Lessons;
        var plain = TimetableProblem.Build(school, all);
        foreach (var (name, teacher, mask) in new[] { ("a day off", 500, Bits(0, whole)), ("one period", 503, Bits(1, 1)), ("an early end", 506, Bits(4, 5, 6, 7)) })
        {
            var own = before.Where(l => plain.ById[l.AssignmentId].TeacherId == G(teacher)).ToList();
            var inWay = own.Count(l => WeekGrid.Has(mask, l.Slot));
            // Locked lessons of other teachers, in a third of the classes.
            var locked = before.Where(l => plain.ById[l.AssignmentId].TeacherId != G(teacher)).Where((_, i) => i % 7 == 0).Select(l => l with { Locked = true }).ToList();
            var problem = TimetableProblem.Build(school.WeeklyTimetable(new Dictionary<Guid, long> { [G(teacher)] = mask }), all, locked, before);
            var watch = Stopwatch.StartNew();
            var after = TimetableSolver.Adjust(problem, TimeSpan.FromSeconds(30));
            var seconds = watch.Elapsed.TotalSeconds;
            var moved = after.Lessons.Count(l => !before.Any(b => b.AssignmentId == l.AssignmentId && b.Slot == l.Slot));
            Dictionary<Guid, int> Loads(IEnumerable<Lesson> lessons) => lessons.GroupBy(l => l.AssignmentId).ToDictionary(g => g.Key, g => g.Count());
            var (old, now) = (Loads(before), Loads(after.Lessons));
            Verify.That(after.Found && after.Lessons.Count == 360 && Broken(problem.Facts, after.Lessons) == "" && old.Count == now.Count && old.All(l => now[l.Key] == l.Value), $"{name}: 360 lessons, every assignment keeps its lessons, no conflict");
            Verify.That(locked.All(l => after.Lessons.Any(n => n.Locked && n.AssignmentId == l.AssignmentId && n.Slot == l.Slot)), $"{name}: all {locked.Count} locked lessons stay");
            var quality = TimetableCheck.Measure(problem, after.Lessons);
            Verify.That(moved >= inWay && moved <= System.Math.Max(2, 5 * inWay), $"{name}: {inWay} lessons were in the way, {moved} of 360 move ({seconds:0.0} s, class gaps {quality.ClassGaps}, teacher gaps {quality.TeacherGaps})");
        }
        // The teacher has 25 lessons and three days left.
        var none = TimetableProblem.Build(school.WeeklyTimetable(new Dictionary<Guid, long> { [G(500)] = Bits(0, whole) | Bits(1, whole) }), all, [], before);
        Verify.That(HasConflict(TimetableReadiness.Check(none), "TeacherFull"), "too little time left is named by counting: " + TimetableReadiness.Check(none).FirstOrDefault()?.Text);
    }

    /// <summary>Through the real controller: the proposal, its origin, refusals and who may ask.</summary>
    private static async Task InstructedChangeAsync(JsonElement draft)
    {
        Verify.Section("Change by instruction through the page's own requests");
        var (school, year) = (world.SchoolA, Id["active"]);
        SchedulingAi Ai(IServiceProvider s) => new(Options.Create(new SchedulingAiOptions { Enabled = true, Provider = "prepared" }), s.GetRequiredService<IOptions<AiOptions>>(), s.GetRequiredService<Orbit.Web.Ai.AiFeatureGate>(), s.GetRequiredService<IServiceScopeFactory>(), s);
        async Task<(int Status, JsonElement Json)> Ask(string text, string reply, Guid? plan, string? version, Guid? user = null, Guid? where = null)
        {
            preparedModel.Reply = reply;
            var (status, json, _) = await Call((c, s) => c.AdjustTimetable(where ?? school, year, new(text, plan, version), Get<SchedulingStore>(s), Ai(s), Get<SchedulingRunner>(s), default), user);
            if (status != 200 || !json.TryGetProperty("job", out var job)) return (status, json);
            for (var tries = 0; !job.GetProperty("over").GetBoolean() && tries < 300; tries++)
            {
                await Task.Delay(100);
                job = (await Call((c, s) => c.PlanningJob(school, year, job.GetProperty("id").GetGuid(), Get<SchedulingRunner>(s), default))).Json;
            }
            return (status, job);
        }
        var id = draft.GetProperty("head").GetProperty("id").GetGuid();
        Task<string> Stored(Guid plan) => Db(db => db.Set<SchedulingPlan>().Where(p => p.Id == plan).Select(p => p.ContentJson + p.Status).SingleAsync());
        Task<int> Plans() => Db(db => db.Set<SchedulingPlan>().CountAsync(p => p.SchoolId == school));
        var (origin, revisions, count) = (await Stored(id), await Revisions("9A", "9B", "10A"), await Plans());

        const string text = "Teacher Salma is unavailable on Sunday";
        var reply = Reply(Rule("Teacher [T1] is unavailable on Sunday", "Avoid", "Teacher", "T1", days: "\"Sunday\""));
        var refused = new List<int>();
        foreach (var user in new[] { world.SchoolAdminB, world.SchoolAdminRemoved, world.TeacherA, world.StudentA }) refused.Add((await Ask(text, reply, id, Version(draft), user)).Status);
        Verify.That(refused.All(status => status == 403) && preparedModel.Sent.Count == 0, "other managers, teachers and students are refused before anything is read");
        Verify.That((await Ask(text, reply, id, "00")).Status == 409 && preparedModel.Sent.Count == 0, "an outdated proposal is refused before anything is read");
        Verify.That((await Call((c, s) => c.GeneratePlan(school, year, new("Timetable", [Id["9A"]], GenerateMode.Adjust), Get<SchedulingRunner>(s), default))).Status == 400, "the ordinary generation cannot be used for this");
        var unclear = await Ask("Teacher Salma is busy", Reply(questions: "\"On which day?\""), id, Version(draft));
        Verify.That(unclear.Status == 200 && unclear.Json.GetProperty("questions").GetArrayLength() == 1 && !unclear.Json.TryGetProperty("job", out _) && await Plans() == count, "an unclear sentence is a question, and nothing is generated");

        var (_, job) = await Ask(text, reply, id, Version(draft));
        Verify.That(Text(job, "state") == "Done" && preparedModel.Sent.All(sent => !sent.Contains("Salma")), "the revised proposal is made: " + (Text(job, "state") == "Done" ? "" : job.GetRawText()));
        var plan = await Plan(job.GetProperty("planId").GetGuid());
        (Guid Id, int Slot)[] Lessons(string name) => [.. plan.GetProperty(name).EnumerateArray().Select(l => (l.GetProperty("assignmentId").GetGuid(), l.GetProperty("slot").GetInt32()))];
        var salma = plan.GetProperty("courses").EnumerateArray().Where(c => c.GetProperty("teacherId").GetGuid() == Id["T1"]).Select(c => c.GetProperty("assignmentId").GetGuid()).ToHashSet();
        var (old, now) = (Lessons("before"), Lessons("lessons"));
        Verify.That(salma.Count > 0 && !now.Any(l => salma.Contains(l.Id) && l.Slot < 7) && plan.GetProperty("issues").EnumerateArray().All(i => Text(i, "level") == "Wish"), "she has no lesson on Sunday, and no rule is broken");
        Verify.That(old.Length == now.Length && old.GroupBy(l => l.Id).All(g => now.Count(l => l.Id == g.Key) == g.Count()), $"every assignment keeps its number of lessons; {now.Except(old).Count()} of {now.Length} moved");
        Verify.That(Status(plan) == "Draft" && plan.GetProperty("away").GetArrayLength() == 1 && plan.GetProperty("away")[0].GetProperty("text").GetString() == "Salma Noor: Sunday, all day", "the proposal is a draft and names the rule: " + plan.GetProperty("away").GetRawText());
        Verify.That(await Stored(id) == origin && await Revisions("9A", "9B", "10A") == revisions, "the earlier proposal and the saved timetables are unchanged");
        Verify.That(await Db(db => db.Set<SchedulingTeacher>().Where(t => t.SchoolId == school && t.SchoolTeacherId == Id["T1"]).Select(t => t.UnavailablePeriods).SingleAsync()) == 0, "nothing is written into the teacher's settings");

        // The rule holds for every later step of this proposal.
        var facts = await In(s => Get<SchedulingStore>(s).ReadAsync(school, year, default));
        var row = await Db(db => db.Set<SchedulingPlan>().AsNoTracking().SingleAsync(p => p.Id == job.GetProperty("planId").GetGuid()));
        var content = SchedulingStore.Content<TimetableContent>(row);
        var broken = content.Lessons.ToList();
        var at = broken.FindIndex(l => salma.Contains(l.AssignmentId));
        broken[at] = broken[at] with { Slot = Enumerable.Range(1, 6).First(slot => !broken.Any(l => l.Slot == slot && facts.Assignments[l.AssignmentId].SectionId == facts.Assignments[broken[at].AssignmentId].SectionId)) };
        Verify.That(DraftReview.Validate(row, facts, new(PlanEditor.VersionOf(row), broken), out _).Status == 409, "a lesson of hers cannot be moved back to Sunday by hand");
        Verify.That(DraftReview.Regenerate(facts, content, 4, default) is { Outcome.Done: true, Lessons: { } again } && !again.Any(l => salma.Contains(l.AssignmentId) && l.Slot < 7), "regenerating keeps it as well");

        // A second instruction starts from this proposal and keeps the first rule.
        var next = await Ask("Teacher Rana cannot teach the first period on Monday", Reply(Rule("Teacher [T1] cannot teach the first period on Monday", "Avoid", "Teacher", "T1", days: "\"Monday\"", periods: "1")), row.Id, Version(plan));
        var second = await Plan(next.Json.GetProperty("planId").GetGuid());
        Verify.That(second.GetProperty("away").GetArrayLength() == 2 && !second.GetProperty("lessons").EnumerateArray().Any(l => salma.Contains(l.GetProperty("assignmentId").GetGuid()) && l.GetProperty("slot").GetInt32() < 7), "a second instruction keeps the first one");
        Verify.That(second.GetProperty("before").GetRawText() == plan.GetProperty("before").GetRawText(), "its changes are counted from the timetable before the first instruction");

        count = await Plans();
        var impossible = await Ask("Teacher Salma is unavailable on Sunday, Monday, Tuesday and Wednesday", Reply(Rule("Teacher [T1] is unavailable on Sunday, Monday, Tuesday and Wednesday", "Avoid", "Teacher", "T1", days: "\"Sunday\",\"Monday\",\"Tuesday\",\"Wednesday\"")), row.Id, Version(plan));
        var why = impossible.Json.GetProperty("explanation");
        Verify.That(Text(impossible.Json, "state") == "Blocked" && await Plans() == count && await Stored(row.Id) == row.ContentJson + row.Status && why.GetProperty("facts").GetArrayLength() >= 2, $"an impossible request is explained and changes nothing: {Text(why, "title")}: {string.Join(" ", why.GetProperty("facts").EnumerateArray())}");

        // Without an open proposal the saved timetable of today is the start.
        var saved = await Ask(text, reply, null, null);
        Verify.That(Text(saved.Json, "state") is "Done" or "Blocked" && await Revisions("9A", "9B", "10A") == revisions, $"from the saved timetable:  {Text(saved.Json, "state")} {(saved.Json.GetProperty("explanation").ValueKind == JsonValueKind.Object ? saved.Json.GetProperty("explanation").GetProperty("facts").GetRawText() : "")}");
        if (Text(saved.Json, "state") != "Done") return;

        var own = await Plan(saved.Json.GetProperty("planId").GetGuid());
        Task<(int Status, JsonElement Json, Microsoft.AspNetCore.Mvc.IActionResult Raw)> Approve(bool confirmed) => Call((c, s) => c.ApplyPlannedTimetable(school, year, saved.Json.GetProperty("planId").GetGuid(), new(Version(own), confirmed), Get<PlanEditor>(s), Get<SchedulingStore>(s), default));
        Verify.That((await Approve(false)).Status != 200 && await Revisions("9A", "9B", "10A") == revisions, "without the school's confirmation nothing is saved");
        var approved = await Approve(true);
        var after = await In(s => Get<SchedulingStore>(s).ReadAsync(school, year, default));
        var hers = after.Sections.Keys.SelectMany(after.CurrentLessons).Where(l => l.TeacherId == Id["T1"]).ToList();
        Verify.That(approved.Status == 200 && await Revisions("9A", "9B", "10A") != revisions && hers.Count > 0 && hers.All(l => l.Slot >= 7), $"after approval her {hers.Count} saved lessons keep Sunday free: {approved.Status}");
    }
}
