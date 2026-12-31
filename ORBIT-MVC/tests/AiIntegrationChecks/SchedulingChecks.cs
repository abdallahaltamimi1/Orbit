using System.Diagnostics;
using System.Globalization;
using Orbit.Web.Ai.Scheduling;
using Orbit.Web.Scheduling;

/// <summary>
/// Smart Academic Scheduling without a database and without a model: the solvers, the check in ordinary code, and the reading of an answer. The school is
/// invented. A result of a solver is always judged by rules written again in this file, not by the product's own check alone.
/// </summary>
internal static partial class SchedulingChecks
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(8);
    private static Guid G(int n) => new(n, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]);

    // Grade 1 and 2; classes 11 to 14; Math 21, Physics 22, Arabic 23; teachers 31 to 36; the laboratory 41.
    private static readonly Guid Math = G(21), Physics = G(22), Arabic = G(23), Lab = G(41);

    private sealed class School
    {
        public SchoolWeek Week = SchoolWeek.Default;
        public Dictionary<Guid, FactTeacher> Teachers = [];
        public Dictionary<(Guid, Guid), Need> Needs = [];
        public Dictionary<Guid, Teaching> Assignments = [];
        public List<SavedLesson> Saved = [];
        public List<PlanRule> Rules = [];
        public int LabCapacity = 1;
        public int Classes = 4;

        public School Teacher(int id, string name, int? week, params Guid[] subjects) { Teachers[G(id)] = new(G(id), name, true, week, null, 0, subjects.ToHashSet()); return this; }
        public School Change(int id, Func<FactTeacher, FactTeacher> change) { Teachers[G(id)] = change(Teachers[G(id)]); return this; }
        public School Need(int section, Guid subject, int periods, int? perDay = null, int lab = 0) { Needs[(G(section), subject)] = new(G(section), subject, periods, perDay, lab > 0 ? Lab : null, lab); return this; }
        public School Teach(int id, int section, Guid subject, int teacher, bool used = false) { Assignments[G(id)] = new(G(id), G(section), subject, G(teacher), used); return this; }
        public School Rule(RuleKind kind, bool required, TargetKind target, Guid? id = null, TargetKind? second = null, Guid? secondId = null, int days = 0, int periods = 0, int? count = null)
        { Rules.Add(new(Guid.NewGuid(), kind, required, target, id, second, secondId, days, periods, count)); return this; }

        public SchoolFacts Facts() => new()
        {
            Week = Week, Grades = new Dictionary<Guid, string> { [G(1)] = "الصف التاسع", [G(2)] = "الصف العاشر" },
            Sections = Enumerable.Range(11, Classes).ToDictionary(n => G(n), n => new FactSection(G(n), G(n < 13 ? 1 : 2), $"الصف {(n < 13 ? "التاسع" : "العاشر")} · {"أبجدهوزحطيكلمن"[(n - 11) % 14]}")),
            Subjects = new Dictionary<Guid, FactSubject> { [Math] = new(Math, "الرياضيات", "الرياضيات"), [Physics] = new(Physics, "الفيزياء", "الفيزياء"), [Arabic] = new(Arabic, "اللغة العربية", "اللغة العربية") },
            Teachers = Teachers, Resources = new Dictionary<Guid, FactResource> { [Lab] = new(Lab, "مختبر العلوم", LabCapacity) }, Needs = Needs, Assignments = Assignments, Saved = Saved, Rules = Rules
        };
        public IReadOnlyList<Guid> All => [.. Enumerable.Range(11, Classes).Select(G)];
    }

    /// <summary>Two classes with three subjects and three teachers: 13 lessons for each class.</summary>
    private static School Small()
    {
        var school = new School { Classes = 2 }.Teacher(31, "سامي النور", 20, Math).Teacher(32, "هدى الريان", 20, Physics).Teacher(33, "ليلى الكرم", 20, Arabic);
        foreach (var section in new[] { 11, 12 })
            school.Need(section, Math, 5).Need(section, Physics, 4, lab: 1).Need(section, Arabic, 4)
                .Teach(section * 10 + 1, section, Math, 31).Teach(section * 10 + 2, section, Physics, 32).Teach(section * 10 + 3, section, Arabic, 33);
        return school;
    }

    /// <summary>The mandatory rules written a second time, in the plainest way.</summary>
    private static string Broken(SchoolFacts facts, IReadOnlyList<Lesson> lessons, bool complete = true)
    {
        var rows = lessons.Select(l => (l.Slot, l.ResourceId, Own: facts.Assignments[l.AssignmentId])).ToList();
        var wrong = new List<string>();
        if (rows.GroupBy(r => (r.Own.SectionId, r.Slot)).Any(g => g.Count() > 1)) wrong.Add("a class twice");
        if (rows.GroupBy(r => (r.Own.TeacherId, r.Slot)).Any(g => g.Count() > 1)) wrong.Add("a teacher twice");
        if (rows.Where(r => r.ResourceId is not null).GroupBy(r => (r.ResourceId, r.Slot)).Any(g => g.Count() > facts.Resources[g.Key.ResourceId!.Value].Capacity)) wrong.Add("a full room");
        if (rows.Any(r => (facts.Week.Open >> r.Slot & 1) == 0)) wrong.Add("a closed period");
        if (rows.Any(r => (facts.Teachers[r.Own.TeacherId].Unavailable >> r.Slot & 1) == 1)) wrong.Add("a teacher who is away");
        if (rows.GroupBy(r => r.Own.TeacherId).Any(g => g.Count() > facts.Teachers[g.Key].MaxPerWeek)) wrong.Add("above the workload");
        if (complete) foreach (var own in facts.Assignments.Values)
            if (rows.Count(r => r.Own.Id == own.Id) != facts.Needs[(own.SectionId, own.SubjectId)].Periods) wrong.Add($"{facts.Subjects[own.SubjectId].Name} is not complete");
        return string.Join(", ", wrong);
    }
    private static bool HasConflict(IEnumerable<Issue> issues, string? code = null) => issues.Any(i => i.Level == IssueLevel.Conflict && (code is null || i.Code == code));
    private static SolverResult Place(TimetableProblem problem, TimeSpan? limit = null) => TimetableSolver.Solve(problem, limit ?? Limit, 4);

    public static void RunEngine()
    {
        CultureInfo.CurrentUICulture = new("en");
        WeeklyTimetable();
        CompleteTimetable();
        Availability();
        InstructedTimes();
        SentencesOfManagers();
        QuotesOfModels();
        Distribution();
        Placement();
        Impossible();
        ByHand();
        Instructions();
    }

    private static void WeeklyTimetable()
    {
        Verify.Section("Smart Timetable: weekly periods with the school's existing assignments");
        var school = Small().Change(31, t => t with { Unavailable = 0b11, MaxPerDay = 1 })
            .Need(11, Physics, 6, perDay: 1, lab: 2)
            .Rule(RuleKind.Only, true, TargetKind.SubjectTeachers, Math, periods: 1);
        school.Week = new([7, 6, 6, 6, 6], 1, 3);
        var original = school.Facts();
        var previous = new TimetableContent([G(11), G(12)], [], [], new(), false, []);
        var legacy = PlanEditor.ProblemOf(original, previous);
        var current = PlanEditor.ProblemOf(original, previous with { WeeklyOnly = true });
        Verify.That(HasConflict(TimetableReadiness.Check(legacy)) && legacy.Rules.Count == 1 &&
            original.Needs[(G(11), Physics)].ResourcePeriods == 2, "old proposals and stored settings are unchanged");
        Verify.That(!HasConflict(TimetableReadiness.Check(current)) && current.Rules.Count == 0 &&
            current.Courses.All(c => c.ResourceId is null && c.MaxPerDay is null), "retired settings cannot block new proposals");
        Verify.That(current.Courses.Count == original.Assignments.Count && current.Courses.All(c =>
            original.Assignments[c.AssignmentId].TeacherId == c.TeacherId) && current.Facts.Week == original.Week,
            "approved assignment identities and the saved week are reused");
        var result = Place(current);
        Verify.That(result.Found && Broken(current.Facts, result.Lessons) == "" &&
            PlanEditor.IssuesOf(current, result.Lessons).All(i => i.Level == IssueLevel.Wish),
            "the existing solver and publication checks agree on the weekly plan");
        Verify.That(current.Facts.Teachers[G(31)].Unavailable == 0b11, "saved unavailable periods are kept for a new proposal");
        school.Change(31, teacher => teacher with { Unavailable = WeekGrid.All });
        Verify.That(HasConflict(TimetableReadiness.Check(PlanEditor.ProblemOf(school.Facts(), previous with { WeeklyOnly = true }))), "a teacher who is never available stops a new proposal");
        school.Change(31, teacher => teacher with { Unavailable = 0 });
        school.Change(31, teacher => teacher with { MaxPerWeek = 1 });
        Verify.That(HasConflict(TimetableReadiness.Check(PlanEditor.ProblemOf(school.Facts(), previous with { WeeklyOnly = true })), "TeacherWeek"),
            "weekly teacher workloads are still enforced");
    }

    /// <summary>Every lesson or nothing, for a school of the size that once ended at the search limit: 18 classes, 6 subjects, 20 periods a class.</summary>
    private static void CompleteTimetable()
    {
        Verify.Section("Smart Timetable: a complete timetable for the whole school");
        var facts = Whole(18, [5, 4, 4, 3, 2, 2], 25);
        var problem = TimetableProblem.Build(facts, [.. facts.Sections.Keys]);
        var watch = Stopwatch.StartNew();
        var found = TimetableSolver.Complete(problem, TimeSpan.FromSeconds(30));
        var quality = TimetableCheck.Measure(problem, found.Lessons);
        Verify.That(found.Found && found.Lessons.Count == 360 && Broken(facts, found.Lessons) == "" && TimetableCheck.Check(problem, found.Lessons).All(i => i.Level == IssueLevel.Wish),
            $"18 classes, {facts.Teachers.Count} teachers, 360 lessons: complete in {watch.Elapsed.TotalSeconds:0.0} s");
        Verify.That(quality.ClassGaps == 0, $"no class has an empty period inside its day ({quality})");
        Verify.That(TimetableSolver.Complete(problem, TimeSpan.FromSeconds(30)).Lessons.SequenceEqual(found.Lessons), "the same data gives the same timetable");

        var locked = found.Lessons.Where((_, i) => i % 3 == 0).Select(l => l with { Locked = true }).ToList();
        var teacher = facts.Teachers.Keys.First();
        var taken = problem.Courses.Where(c => c.TeacherId == teacher).Select(c => c.AssignmentId).ToHashSet();
        var away = facts.Teachers[teacher] with { Unavailable = 0b11 & ~locked.Where(l => taken.Contains(l.AssignmentId)).Aggregate(0L, (mask, l) => mask | 1L << l.Slot) };
        facts = Whole(18, [5, 4, 4, 3, 2, 2], 25, away);
        found = TimetableSolver.Complete(TimetableProblem.Build(facts, [.. facts.Sections.Keys], locked), TimeSpan.FromSeconds(30));
        Verify.That(found.Lessons.Count == 360 && Broken(facts, found.Lessons) == "" && !locked.Except(found.Lessons).Any(), "locked lessons stay and a teacher who is away gets no lesson");

        // Twelve lessons whose teachers are all free in the same ten periods only: every count is fine, and still nothing fits.
        facts = Whole(1, [4, 4, 4], 25);
        facts = Whole(1, [4, 4, 4], 25, [.. facts.Teachers.Values.Select(t => t with { Unavailable = WeekGrid.All & ~((1L << 10) - 1) })]);
        problem = TimetableProblem.Build(facts, [.. facts.Sections.Keys]);
        found = TimetableSolver.Complete(problem, TimeSpan.FromSeconds(30));
        Verify.That(TimetableReadiness.Check(problem).Count == 0 && found is { Found: false, Proven: true }, "data that cannot fit is proven impossible, not a search limit");
        Verify.That(SmartGeneration.NoSolution.Level == IssueLevel.Conflict && SmartGeneration.SearchLimit is { Level: IssueLevel.Incomplete, Code: "SearchLimit" }, "the page can tell a conflict from a search limit");
    }

    /// <summary>Unavailable periods are a hard rule, and the explanation says what the run really found.</summary>
    private static void Availability()
    {
        Verify.Section("Smart Timetable: unavailable periods, and the explanation of a result");
        // Everybody is away for a different fifth of the week, one whole day.
        SchoolFacts Away(int classes, int[] periods, Func<FactTeacher, int, long> away)
        {
            var plain = Whole(classes, periods, 25);
            return Whole(classes, periods, 25, [.. plain.Teachers.Values.Select((t, i) => t with { Unavailable = away(t, i) })]).WeeklyTimetable();
        }
        TimetableProblem Of(SchoolFacts facts) => TimetableProblem.Build(facts, [.. facts.Sections.Keys]);
        string All(ResultExplanation told) => string.Join(" ", [told.Title, .. told.Facts, .. told.Steps]);

        var problem = Of(Away(18, [5, 4, 4, 3, 2, 2], (_, i) => 0b1111111L << i % 5 * 7));
        var found = TimetableSolver.Complete(problem, TimeSpan.FromSeconds(30));
        Verify.That(TimetableReadiness.Check(problem).Count == 0 && found.Lessons.Count == 360 && Broken(problem.Facts, found.Lessons) == "", "every teacher is away one day: all 360 lessons, none at such a time");
        var issues = TimetableCheck.Check(problem, found.Lessons);
        var told = ResultExplanation.OfDraft(problem, found.Lessons, issues, found.Proven);
        Verify.That(told.Kind == ResultKind.Complete && All(told).Contains("360 of 360") && All(told).Contains("unpublished draft"), "the draft is explained with its own figures: " + told.Facts[0]);
        var course = problem.Courses[0];
        var moved = found.Lessons.ToList();
        var at = moved.FindIndex(l => l.AssignmentId == course.AssignmentId);
        moved[at] = moved[at] with { Slot = System.Numerics.BitOperations.TrailingZeroCount(problem.Facts.Teachers[course.TeacherId].Unavailable) };
        issues = TimetableCheck.Check(problem, moved);
        told = ResultExplanation.OfDraft(problem, moved, issues, false);
        Verify.That(HasConflict(issues) && told.Kind == ResultKind.NeedsChanges && !All(told).Contains("no lesson is at a time"), "a lesson moved into an unavailable period is a conflict, and the explanation does not call the draft complete");

        // Counting is enough: 25 lessons, and the teacher is there in 10 periods.
        problem = Of(Away(5, [5], (_, _) => WeekGrid.All & ~((1L << 10) - 1)));
        var reasons = TimetableReadiness.Check(problem);
        told = ResultExplanation.OfNotReady(reasons);
        Verify.That(HasConflict(reasons) && told.Kind == ResultKind.NotReady && told.Facts.Contains(reasons[0].Text) && All(told).Contains("did not start"), "too few available periods are named before any search: " + reasons[0].Text);

        // Each count is fine, but twelve lessons share ten periods. Without the absences they fit.
        problem = Of(Away(1, [4, 4, 4], (_, _) => WeekGrid.All & ~((1L << 10) - 1)));
        found = TimetableSolver.Complete(problem, TimeSpan.FromSeconds(30));
        var alone = SmartGeneration.FitsWithoutAbsences(problem, default);
        told = ResultExplanation.OfImpossible(problem, alone);
        Verify.That(found is { Found: false, Proven: true } && alone == true && told.Kind == ResultKind.Impossible && All(told).Contains("proved") && All(told).Contains("T1: needs 4 lessons and is available in 10 periods"), "absences that make it impossible are proven and named");
        Verify.That(SmartGeneration.FitsWithoutAbsences(Of(Whole(1, [4], 25)), default) is null && !All(ResultExplanation.OfImpossible(problem, null)).Contains("cause"), "without absences, or without an answer, no cause is claimed");

        told = ResultExplanation.OfSearchLimit(problem);
        Verify.That(told.Kind == ResultKind.SearchLimit && All(told).Contains("without proving") && All(told).Contains("No draft was saved") && !All(told).Contains("No complete timetable is possible"), "a search limit is explained as unknown, not as impossible");
        CultureInfo.CurrentUICulture = new("ar");
        Verify.That(All(ResultExplanation.OfSearchLimit(problem)).Contains("دون إثبات استحالته") && All(ResultExplanation.OfImpossible(problem, true)).Contains("نتيجة مؤكدة"), "and in Arabic");
        CultureInfo.CurrentUICulture = new("en");
    }

    /// <summary>A school in which each teacher has one subject and takes classes up to the limit.</summary>
    private static SchoolFacts Whole(int classes, int[] periods, int perTeacher, params FactTeacher[] changed)
    {
        var (needs, teaching, teachers) = (new Dictionary<(Guid, Guid), Need>(), new Dictionary<Guid, Teaching>(), new Dictionary<Guid, FactTeacher>());
        for (var s = 0; s < periods.Length; s++)
            for (var (c, load) = (1, perTeacher); c <= classes; c++)
            {
                if ((load += periods[s]) > perTeacher) { load = periods[s]; teachers[G(500 + teachers.Count)] = new(G(500 + teachers.Count), $"T{teachers.Count + 1}", true, perTeacher, null, 0, new HashSet<Guid> { G(300 + s) }); }
                needs[(G(100 + c), G(300 + s))] = new(G(100 + c), G(300 + s), periods[s]);
                teaching[G(1000 * c + s)] = new(G(1000 * c + s), G(100 + c), G(300 + s), G(499 + teachers.Count));
            }
        foreach (var teacher in changed) teachers[teacher.Id] = teacher;
        return new SchoolFacts
        {
            Week = SchoolWeek.Default, Grades = new Dictionary<Guid, string> { [G(1)] = "Grade" }, Sections = Enumerable.Range(101, classes).ToDictionary(G, n => new FactSection(G(n), G(1), $"Class {n - 100}")),
            Subjects = Enumerable.Range(300, periods.Length).ToDictionary(G, n => new FactSubject(G(n), $"Subject {n - 299}", $"Subject {n - 299}")), Teachers = teachers,
            Resources = new Dictionary<Guid, FactResource>(), Needs = needs, Assignments = teaching, Saved = [], Rules = []
        };
    }

    // ---- Teacher assignment --------------------------------------------------------------------------------------------------------------------

    private static void Distribution()
    {
        Verify.Section("Teacher assignment: workloads, coverage, qualifications, locks and balance");
        // Four classes with 5 periods of mathematics: 20 periods. The workloads are 20 and 10, so a fair share is about 13 and 7.
        var school = new School().Teacher(31, "سامي النور", 20, Math).Teacher(32, "هدى الريان", 10, Math).Teacher(33, "ليلى الكرم", 20, Physics);
        foreach (var section in new[] { 11, 12, 13, 14 }) school.Need(section, Math, 5).Need(section, Physics, 3);
        var facts = school.Facts();
        var (items, proven) = AssignmentPlan.Solve(facts, AssignmentPlan.Start(facts, school.All, true), Limit, 4);
        int Load(List<AssignmentItem> of, int teacher) => of.Where(i => i.TeacherId == G(teacher)).Sum(i => i.Periods);
        Verify.That(items.Count == 8 && items.All(i => i.TeacherId is not null) && proven, "every subject of every class has exactly one teacher, and the result is proven to be the best");
        Verify.That(items.All(i => school.Teachers[i.TeacherId!.Value].Subjects.Contains(i.SubjectId)), "only teachers of the subject are chosen");
        Verify.That(Load(items, 31) is 10 or 15 && Load(items, 32) is 5 or 10 && Load(items, 31) + Load(items, 32) == 20, $"the periods follow the workloads 20 and 10: {Load(items, 31)} and {Load(items, 32)}");
        Verify.That(AssignmentPlan.Check(facts, items).Count == 0, "the check finds nothing");
        var load = AssignmentPlan.Loads(facts, items).Single(l => l.TeacherId == G(33));
        Verify.That(load is { Assigned: 12, Before: 0, Limit: 20, Remaining: 8, Exceeded: 0, Classes: 4 }, "assigned, remaining and classes of a teacher are right");

        // Too little capacity: nothing is exceeded, and the gap is said.
        school.Change(31, t => t with { MaxPerWeek = 10 }).Change(32, t => t with { MaxPerWeek = 5 });
        facts = school.Facts();
        (items, _) = AssignmentPlan.Solve(facts, AssignmentPlan.Start(facts, school.All, true), Limit, 4);
        Verify.That(Load(items, 31) == 10 && Load(items, 32) == 5 && items.Count(i => i.TeacherId is null) == 1, "with too little capacity one class stays open and no workload is exceeded");
        var open = AssignmentPlan.Check(facts, items);
        Verify.That(open is [{ Code: "NoTeacher", Level: IssueLevel.Incomplete }] && open[0].Text.Contains("needs 5 periods") && open[0].Text.Contains("is 0"), "the open class is explained with the figures: " + open[0].Text);
        var forced = items.Select(i => i.TeacherId is null ? i with { TeacherId = G(32) } : i).ToList();
        Verify.That(HasConflict(AssignmentPlan.Check(facts, forced), "Overload") && AssignmentPlan.Loads(facts, forced).Single(l => l.TeacherId == G(32)).Exceeded == 5, "a workload that is exceeded by hand is a conflict with the number");

        // Missing data is never invented.
        school.Change(31, t => t with { MaxPerWeek = null }).Change(32, t => t with { MaxPerWeek = null });
        facts = school.Facts();
        (items, _) = AssignmentPlan.Solve(facts, AssignmentPlan.Start(facts, school.All, true), Limit, 4);
        Verify.That(items.Where(i => i.SubjectId == Math).All(i => i.TeacherId is null) && AssignmentPlan.Check(facts, items).Any(i => i.Text.Contains("workload of the teachers of this subject is not set")), "a teacher without a workload gets nothing new, and the reason is said");

        school.Change(31, t => t with { MaxPerWeek = 20, HasAccount = false }).Change(32, t => t with { MaxPerWeek = 20, HasAccount = false });
        facts = school.Facts();
        (items, _) = AssignmentPlan.Solve(facts, AssignmentPlan.Start(facts, school.All, true), Limit, 4);
        Verify.That(items.Where(i => i.SubjectId == Math).All(i => i.TeacherId is null) && AssignmentPlan.Check(facts, items).Any(i => i.Text.Contains("no ORBIT account")) && HasConflict(AssignmentPlan.Check(facts, [.. items.Select(i => i with { TeacherId = G(31) })]), "NoAccount"), "a teacher without an account cannot get a class, because each assignment opens a channel");

        // Existing and locked assignments.
        school = new School().Teacher(31, "سامي النور", 20, Math).Teacher(32, "هدى الريان", 20, Math).Teacher(33, "ليلى الكرم", 20, Physics);
        foreach (var section in new[] { 11, 12, 13, 14 }) school.Need(section, Math, 5);
        school.Teach(1, 11, Math, 31, used: true).Teach(2, 12, Math, 31).Teach(3, 13, Math, 31).Teach(4, 14, Math, 31);
        facts = school.Facts();
        var kept = AssignmentPlan.Solve(facts, AssignmentPlan.Start(facts, school.All, true), Limit, 4).Items;
        Verify.That(kept.All(i => i.TeacherId == G(31) && i.Existing is not null), "existing assignments stay when the school wants to keep them");
        var shared = AssignmentPlan.Solve(facts, AssignmentPlan.Start(facts, school.All, false), Limit, 4).Items;
        Verify.That(Load(shared, 31) == 10 && Load(shared, 32) == 10 && shared.Single(i => i.SectionId == G(11)).TeacherId == G(31), "otherwise they are balanced, but the one that a timetable uses keeps its teacher");
        var start = AssignmentPlan.Start(facts, school.All, false);
        var locked = AssignmentPlan.Solve(facts, [.. start.Select(i => i.SectionId == G(14) ? i with { TeacherId = G(31), Locked = true } : i)], Limit, 4).Items;
        Verify.That(locked.Single(i => i.SectionId == G(14)) is { Locked: true } own && own.TeacherId == G(31), "a place that the manager locked is not changed");
        Verify.That(HasConflict(AssignmentPlan.Check(facts, [.. start.Select(i => i.SectionId == G(11) ? i with { TeacherId = G(32) } : i)]), "InTimetable"), "the teacher of an assignment in a timetable cannot be changed here");
        Verify.That(HasConflict(AssignmentPlan.Check(facts, [.. start.Select(i => i.SectionId == G(12) ? i with { TeacherId = G(33) } : i)]), "NotQualified"), "a teacher of another subject is a conflict");
        Verify.That(HasConflict(AssignmentPlan.Check(facts, [.. start, start[0]]), "Duplicate"), "the same subject twice in a class is a conflict");

        // Rules of the school.
        school.Assignments.Clear();
        school.Rule(RuleKind.NotAssigned, true, TargetKind.Teacher, G(31), TargetKind.Grade, G(2)).Rule(RuleKind.Assigned, true, TargetKind.Teacher, G(32), TargetKind.Section, G(11));
        facts = school.Facts();
        items = AssignmentPlan.Solve(facts, AssignmentPlan.Start(facts, school.All, true), Limit, 4).Items;
        Verify.That(items.Where(i => i.SectionId == G(13) || i.SectionId == G(14)).All(i => i.TeacherId == G(32)) && items.Single(i => i.SectionId == G(11)).TeacherId == G(32) && !HasConflict(AssignmentPlan.Check(facts, items)), "\"not in grade 10\" and \"teaches 9 A\" are both kept");
        Verify.That(HasConflict(AssignmentPlan.Check(facts, [.. items.Select(i => i with { TeacherId = G(31) })]), "Rule"), "a distribution against a mandatory rule is a conflict");
    }

    // ---- Timetable -----------------------------------------------------------------------------------------------------------------------------

    private static void Placement()
    {
        Verify.Section("Timetable: complete, without conflicts, with the school's rules, locks and rooms");
        var school = Small();
        var facts = school.Facts();
        var problem = TimetableProblem.Build(facts, school.All);
        var found = Place(problem);
        var issues = TimetableCheck.Check(problem, found.Lessons);
        Verify.That(found.Found && Broken(facts, found.Lessons) == "", $"all 26 lessons are placed without a conflict ({Broken(facts, found.Lessons)})");
        Verify.That(!issues.Any(i => i.Level != IssueLevel.Wish) && found.Lessons.Count(l => l.ResourceId == Lab) == 2, "the check agrees, and both laboratory lessons have the laboratory");
        var quality = TimetableCheck.Measure(problem, found.Lessons);
        Verify.That(quality is { Placed: 26, Required: 26, CrowdedSubjects: 0, ClassGaps: 0 }, $"subjects are spread over the week and the classes have no gaps ({quality})");

        // A shorter week with a break, a teacher who is away and mandatory rules, in every combination that the page offers.
        school = Small();
        school.Week = new([6, 6, 6, 6, 5], 1L << WeekGrid.Slot(0, 1), 3);
        school.Change(31, t => t with { Unavailable = WeekGrid.Mask(Enumerable.Range(WeekGrid.Slot(1, 1), 7))!.Value, MaxPerDay = 3 });
        school.Rule(RuleKind.Avoid, true, TargetKind.SubjectTeachers, Math, periods: 1 << 5).Rule(RuleKind.Only, true, TargetKind.Resource, Lab, days: 1 << 2)
            .Rule(RuleKind.Spread, true, TargetKind.Subject, Physics).Rule(RuleKind.NoConsecutive, true, TargetKind.AllTeachers, count: 3).Rule(RuleKind.MaxPerDay, true, TargetKind.Teacher, G(33), count: 2).Rule(RuleKind.FewerGaps, false, TargetKind.AllTeachers);
        facts = school.Facts();
        problem = TimetableProblem.Build(facts, school.All);
        Verify.That(!TimetableReadiness.Check(problem).Any(i => i.Level != IssueLevel.Wish), "nothing stands in the way before the search");
        found = Place(problem);
        issues = TimetableCheck.Check(problem, found.Lessons);
        List<int> Of(int teacher) => [.. found.Lessons.Where(l => facts.Assignments[l.AssignmentId].TeacherId == G(teacher)).Select(l => l.Slot)];
        Verify.That(found.Found && Broken(facts, found.Lessons) == "" && !issues.Any(i => i.Level != IssueLevel.Wish), $"a complete timetable for the shorter week ({Broken(facts, found.Lessons)} {string.Join(" ", issues.Select(i => i.Text))})");
        Verify.That(Of(31).All(s => WeekGrid.Day(s) != 1 && WeekGrid.Period(s) != 6) && Of(31).GroupBy(WeekGrid.Day).All(d => d.Count() <= 3), "the mathematics teacher: not on the day away, not in the sixth period, at most 3 a day");
        Verify.That(found.Lessons.Where(l => l.ResourceId is not null).All(l => WeekGrid.Day(l.Slot) == 2), "the laboratory only on Tuesday");
        Verify.That(found.Lessons.Where(l => facts.Assignments[l.AssignmentId].SubjectId == Physics).GroupBy(l => (l.AssignmentId, WeekGrid.Day(l.Slot))).All(d => d.Count() == 1), "physics on different days");
        Verify.That(Of(33).GroupBy(WeekGrid.Day).All(d => d.Count() <= 2), "a limit for one teacher a day");

        // Locked lessons, and an existing timetable that is improved.
        school = Small();
        facts = school.Facts();
        Lesson[] fixedLessons = [new(G(111), WeekGrid.Slot(4, 7), true), new(G(121), WeekGrid.Slot(0, 6), true), new(G(112), WeekGrid.Slot(3, 5), true, Lab)];
        problem = TimetableProblem.Build(facts, school.All, fixedLessons);
        found = Place(problem);
        Verify.That(Broken(facts, found.Lessons) == "" && fixedLessons.All(l => found.Lessons.Any(n => n.AssignmentId == l.AssignmentId && n.Slot == l.Slot && n.Locked && n.ResourceId == l.ResourceId)), "locked lessons stay in their period and room");
        // A bad but valid timetable: mathematics three times on one day and late lessons with gaps.
        var poor = new List<Lesson>(found.Lessons.Where(l => !l.Locked));
        problem = TimetableProblem.Build(facts, school.All, [], found.Lessons);
        var again = Place(problem);
        var moved = again.Lessons.Count(l => !found.Lessons.Any(o => o.AssignmentId == l.AssignmentId && o.Slot == l.Slot));
        var (before, after) = (TimetableCheck.Measure(problem, found.Lessons), TimetableCheck.Measure(problem, again.Lessons));
        Verify.That(Broken(facts, again.Lessons) == "" && moved <= 13 && after.TeacherGaps + after.ClassGaps <= before.TeacherGaps + before.ClassGaps, $"improving moves only some lessons ({moved} of 26; gaps {before.TeacherGaps + before.ClassGaps} to {after.TeacherGaps + after.ClassGaps})");

        // Classes outside the plan: their teacher and their room are taken.
        school = Small();
        var teacherBusy = Enumerable.Range(0, 5).Select(day => WeekGrid.Slot(day, 1)).ToList();
        school.Saved.AddRange(teacherBusy.Select((slot, i) => new SavedLesson(G(121), G(12), Math, G(31), slot, false)));
        school.Saved.Add(new(G(122), G(12), Physics, G(32), WeekGrid.Slot(2, 2), true, Lab));
        facts = school.Facts();
        problem = TimetableProblem.Build(facts, [G(11)]);
        found = Place(problem);
        Verify.That(found.Lessons.Count == 13 && found.Lessons.All(l => facts.Assignments[l.AssignmentId].TeacherId != G(31) || !teacherBusy.Contains(l.Slot)) && found.Lessons.All(l => l.ResourceId is null || l.Slot != WeekGrid.Slot(2, 2)), "one class alone: the periods that its teachers and the laboratory have in another class stay free");
        Verify.That(HasConflict(TimetableCheck.Check(problem, [new(G(111), teacherBusy[0])]), "TeacherConflict") && HasConflict(TimetableCheck.Check(problem, [new(G(112), WeekGrid.Slot(2, 2), false, Lab)]), "RoomConflict"), "the check sees both conflicts with the class outside the plan");

        // A school of an ordinary size.
        school = new School { Classes = 14 };
        for (var n = 0; n < 6; n++) school.Teacher(50 + n, "معلم" + n, 25, Math).Teacher(60 + n, "فيزياء" + n, 25, Physics).Teacher(70 + n, "عربي" + n, 25, Arabic);
        for (var c = 0; c < 14; c++)
            school.Need(11 + c, Math, 8).Need(11 + c, Physics, 7, lab: 1).Need(11 + c, Arabic, 8).Teach(1000 + c, 11 + c, Math, 50 + c % 6).Teach(2000 + c, 11 + c, Physics, 60 + c % 6).Teach(3000 + c, 11 + c, Arabic, 70 + c % 6);
        facts = school.Facts();
        problem = TimetableProblem.Build(facts, school.All);
        var watch = Stopwatch.StartNew();
        var seen = new List<SolverProgress>();
        found = TimetableSolver.Solve(problem, TimeSpan.FromSeconds(12), 4, seen.Add);
        quality = TimetableCheck.Measure(problem, found.Lessons);
        Verify.That(Broken(facts, found.Lessons) == "" && !HasConflict(TimetableCheck.Check(problem, found.Lessons)), $"14 classes, 18 teachers, 322 lessons: complete in {watch.Elapsed.TotalSeconds:0.0} s ({quality})");
        Verify.That(seen.Count > 0 && seen[^1].Placed == 322 && seen.Zip(seen.Skip(1)).All(p => p.Second.Objective <= p.First.Objective), $"the progress comes from the solver: {seen.Count} better timetables, the last one with all lessons");
        watch.Restart();
        using var stop = new CancellationTokenSource(700);
        var cancelled = false;
        try { TimetableSolver.Solve(problem, TimeSpan.FromSeconds(60), 4, null, stop.Token); } catch (OperationCanceledException) { cancelled = true; }
        Verify.That(cancelled && watch.Elapsed.TotalSeconds < 10, $"a search can be stopped ({watch.Elapsed.TotalSeconds:0.0} s)");
    }

    private static void Impossible()
    {
        Verify.Section("Timetable: impossible requirements are found and explained");
        var school = Small().Need(11, Math, 30);
        var issues = TimetableReadiness.Check(TimetableProblem.Build(school.Facts(), school.All));
        Verify.That(HasConflict(issues, "SectionFull"), "more periods than the week has: " + issues.First(i => i.Code == "SectionFull").Text);
        school = Small().Change(31, t => t with { MaxPerWeek = 8 });
        issues = TimetableReadiness.Check(TimetableProblem.Build(school.Facts(), school.All));
        Verify.That(HasConflict(issues, "TeacherWeek"), "assignments above the workload: " + issues.First(i => i.Code == "TeacherWeek").Text);
        school = Small().Change(31, t => t with { Unavailable = WeekGrid.All & ~0b1111111L });
        issues = TimetableReadiness.Check(TimetableProblem.Build(school.Facts(), school.All));
        Verify.That(issues.Any(i => i.Level == IssueLevel.Conflict && i.Text.Contains("سامي النور")), "a teacher with too few free periods is named: " + issues.First(i => i.Level == IssueLevel.Conflict).Text);
        school = Small();
        school.Teachers[G(31)] = school.Teachers[G(31)] with { Active = false };
        Verify.That(HasConflict(TimetableReadiness.Check(TimetableProblem.Build(school.Facts(), school.All)), "InactiveTeacher"), "an inactive teacher stops the search");
        school = Small();
        school.Assignments.Remove(G(111));
        Verify.That(TimetableReadiness.Check(TimetableProblem.Build(school.Facts(), school.All)).Any(i => i is { Code: "NoTeacher", Level: IssueLevel.Incomplete }), "a subject without an approved teacher is said to be missing");

        // Each figure is fine alone, but the rules together leave no place: mathematics of both classes (10) only in the first period (5).
        school = Small().Rule(RuleKind.Only, true, TargetKind.SubjectTeachers, Math, periods: 1);
        var facts = school.Facts();
        var problem = TimetableProblem.Build(facts, school.All);
        var found = Place(problem);
        issues = TimetableCheck.Check(problem, found.Lessons);
        Verify.That(!HasConflict(issues) && issues.Any(i => i is { Code: "MissingLessons", Level: IssueLevel.Incomplete }) && Broken(facts, found.Lessons, complete: false) == "", "an impossible rule never gives a wrong timetable: what fits is placed, and the rest is reported as missing");
        var why = TimetableSolver.Explain(problem, TimeSpan.FromSeconds(10), 4);
        Verify.That(why.Count > 0 && why.Any(text => text.Contains("only", StringComparison.OrdinalIgnoreCase)), "the suggestion names the rule to relax: " + string.Join(" | ", why));

        // Two locked lessons of one teacher at the same time.
        problem = TimetableProblem.Build(Small().Facts(), Small().All, [new(G(111), 0, true), new(G(121), 0, true)]);
        found = Place(problem);
        Verify.That(!found.Found || HasConflict(TimetableCheck.Check(problem, found.Lessons)), "locked lessons that contradict each other give no timetable");
    }

    private static void ByHand()
    {
        Verify.Section("Timetable: the check of a change by hand");
        var school = Small();
        school.LabCapacity = 1;
        school.Change(32, t => t with { Unavailable = 1L << 10 });
        school.Rule(RuleKind.Avoid, true, TargetKind.Grade, G(1), periods: 1 << 6);
        var problem = TimetableProblem.Build(school.Facts(), school.All);
        string Codes(params (int Assignment, int Slot, Guid? Room)[] lessons) => string.Join(",", TimetableCheck.Check(problem, [.. lessons.Select(l => new Lesson(G(l.Assignment), l.Slot, false, l.Room))]).Where(i => i.Level == IssueLevel.Conflict).Select(i => i.Code).Distinct().Order());
        Verify.That(Codes((111, 0, null), (112, 0, null)) == "SectionConflict", "two subjects of a class at the same time");
        Verify.That(Codes((111, 0, null), (121, 0, null)) == "TeacherConflict", "one teacher in two classes at the same time");
        Verify.That(Codes((112, 0, Lab), (122, 1, Lab)) == "" && Codes((112, 10, null)) == "TeacherUnavailable", "the laboratory in two periods is fine; a period in which the teacher is away is not");
        Verify.That(Codes((111, 6, null)) == "Rule", "a period that a mandatory rule forbids");
        Verify.That(Codes([.. Enumerable.Range(0, 6).Select(n => (111, n, (Guid?)null))]).Contains("TooManyLessons"), "more lessons than the subject needs");
        Verify.That(Codes((999, 0, (Guid?)null)) == "UnknownAssignment" && Codes((111, 35, (Guid?)null)) == "ClosedPeriod" && Codes((111, -1, (Guid?)null)) == "ClosedPeriod", "an unknown assignment and periods outside the week");
        Verify.That(Codes((111, 0, Lab)) == "RoomNotNeeded", "a room for a subject that does not need it");
        school = Small();
        school.Teach(200, 12, Physics, 34).Teacher(34, "رنا السعد", 20, Physics);
        school.Assignments.Remove(G(122));
        problem = TimetableProblem.Build(school.Facts(), school.All);
        Verify.That(Codes((112, 0, Lab), (200, 0, Lab)) == "RoomConflict", "two classes of different teachers in one laboratory");
    }

    // ---- Typed instructions, with answers of a stand-in model ----------------------------------------------------------------------------------------

    private static string Rule(string source, string kind, string target, string? id = null, bool required = true, string days = "", string periods = "", string count = "null", string second = "null", string secondId = "null") =>
        $$"""{"source":"{{source}}","kind":"{{kind}}","required":{{(required ? "true" : "false")}},"target":"{{target}}","id":{{(id is null ? "null" : $"\"{id}\"")}},"second":{{second}},"secondId":{{secondId}},"days":[{{days}}],"periods":[{{periods}}],"count":{{count}}}""";
    private static string Reply(string rules = "", string unsupported = "", string questions = "") => $$"""{"rules":[{{rules}}],"unsupported":[{{unsupported}}],"questions":[{{questions}}]}""";

    private static void Instructions()
    {
        Verify.Section("Instructions: the five examples, refusals, questions and names, with a stand-in for the model");
        var facts = Small().Teacher(34, "سامي الحداد", 20, Physics).Facts();
        CultureInfo.CurrentUICulture = new("ar");
        (InstructionReading? Reading, string Problem) Read(string text, string reply, bool last = false) => InstructionCheck.Check(reply, InstructionRequest.Of(text, facts, "ar"), last);
        string Label(InstructionRequest request, Guid id) => request.Labels.Single(l => l.Value.Id == id).Key;
        var labels = InstructionRequest.Of("قلل الحصص الفارغة", facts, "ar");
        var (m, p, r) = (Label(labels, Math), Label(labels, Physics), Label(labels, Lab));

        (string Text, string Rule, Func<PlanRule, bool> Right)[] examples =
        [
            ("لا تعطِ معلم الرياضيات الحصة السابعة", Rule("لا تعطِ معلم الرياضيات الحصة السابعة", "Avoid", "SubjectTeachers", m, periods: "7"), x => x is { Kind: RuleKind.Avoid, Required: true, Target: TargetKind.SubjectTeachers, Periods: 64, Days: 0 } && x.TargetId == Math),
            ("وزع حصص الفيزياء على أيام الأسبوع", Rule("وزع حصص الفيزياء على أيام الأسبوع", "Spread", "Subject", p), x => x is { Kind: RuleKind.Spread, Required: true } && x.TargetId == Physics),
            ("خلي حصص المختبر يوم الثلاثاء", Rule("حصص المختبر يوم الثلاثاء", "Only", "Resource", r, days: "\"Tuesday\""), x => x is { Kind: RuleKind.Only, Days: 4, Periods: 0 } && x.TargetId == Lab),
            ("قلل الحصص الفارغة للمعلمين", Rule("قلل الحصص الفارغة للمعلمين", "FewerGaps", "AllTeachers"), x => x is { Kind: RuleKind.FewerGaps, Required: false }),
            ("وزع الشعب بالتساوي بين معلمي الرياضيات حسب أنصبتهم", Rule("وزع الشعب بالتساوي بين معلمي الرياضيات", "BalanceLoad", "SubjectTeachers", m), x => x is { Kind: RuleKind.BalanceLoad, Required: false, IsAboutAssignments: true } && x.TargetId == Math)
        ];
        foreach (var (text, rule, right) in examples)
        {
            var reading = Read(text, Reply(rule)).Reading;
            Verify.That(InstructionRequest.Of(text, facts, "ar").Named.Question is null && reading is { Rules: [var own], Unsupported.Count: 0, Questions.Count: 0 } && right(own), $"{text}: {(reading is { Rules: [var said] } ? PlanRules.Describe(said, facts) : "no rule")}");
        }
        CultureInfo.CurrentUICulture = new("en");
        Verify.That(Read("Give physics no first period if possible", Reply(Rule("Give physics no first period", "Avoid", "Subject", p, required: false, periods: "1"))).Reading is { Rules: [{ Required: false, Kind: RuleKind.Avoid, Periods: 1 }] }, "an English wish stays a wish");
        CultureInfo.CurrentUICulture = new("ar");

        const string two = "لا تعطِ معلم الرياضيات الحصة السابعة واجعل الراتب أعلى";
        var mixed = Read(two, Reply(Rule("لا تعطِ معلم الرياضيات الحصة السابعة", "Avoid", "SubjectTeachers", m, periods: "7"), """{"source":"واجعل الراتب أعلى","reason":"الرواتب ليست من الجدول."}""")).Reading;
        Verify.That(mixed is { Rules.Count: 1, Unsupported: [{ Source: "واجعل الراتب أعلى" }] }, "a part that cannot be a rule is named, and the rest is kept");
        Verify.That(Read("خفف يوم الأحد", Reply(questions: "\"لمن تريد تخفيف يوم الأحد؟\"")).Reading is { Rules.Count: 0, Questions.Count: 1 }, "an unclear instruction comes back as a question");

        // What a model must not be able to do.
        var added = Reply(Rule("كل المعلمين يأخذون يوم إجازة", "Avoid", "AllTeachers", days: "\"Sunday\""));
        Verify.That(Read("قلل الحصص الفارغة", added).Reading is null && Read("قلل الحصص الفارغة", added, last: true).Reading is { Rules.Count: 0, Unsupported.Count: 1 }, "a rule that the manager did not write is refused");
        Verify.That(Read("لا فيزياء يوم الأحد", Reply(Rule("لا فيزياء يوم الأحد", "Avoid", "Subject", "M99", days: "\"Sunday\""))).Reading is null, "an unknown label is refused");
        Verify.That(Read("لا فيزياء يوم الجمعة", Reply(Rule("لا فيزياء يوم الجمعة", "Avoid", "Subject", p, days: "\"Friday\""))).Reading is null && Read("لا فيزياء الحصة التاسعة", Reply(Rule("لا فيزياء الحصة التاسعة", "Avoid", "Subject", p, periods: "9"))).Reading is null, "a day or period outside the week is refused");
        Verify.That(Read("قلل الحصص", "Here is your timetable: ...").Reading is null && Read("قلل الحصص", """{"timetable":[]}""").Reading is null && Read("قلل الحصص", Reply()).Reading is null, "text, another object and an empty answer are refused");
        Verify.That(Read("قلل الحصص الفارغة", Reply(Rule("قلل الحصص الفارغة", "FewerGaps", "AllTeachers", required: true))).Reading is { Rules: [{ Required: false }] }, "a wish that cannot be promised never becomes mandatory");

        // Teachers' names stay in the school.
        var named = InstructionRequest.Of("لا تعطِ الأستاذة هدى الريان الحصة الأولى", facts, "ar");
        Verify.That(named.Named.Question is null && !named.Messages.Any(x => x.Content.Contains("هدى") || x.Content.Contains("الريان")) && named.Labels["T1"] == (TargetKind.Teacher, G(32)), "the name of a teacher is replaced before anything is sent");
        var back = InstructionCheck.Check(Reply(Rule("لا تعطِ الأستاذة [T1] الحصة الأولى", "Avoid", "Teacher", "T1", periods: "1")), named, false).Value;
        Verify.That(back is { Rules: [{ Target: TargetKind.Teacher, Note: { } note } x] } && x.TargetId == G(32) && note.Contains("هدى الريان"), "and comes back in the rule and in the quoted words");
        Verify.That(InstructionRequest.Of("لا تعطِ الأستاذ سامي الحصة الأولى", facts, "ar").Named.Question is { } which && which.Contains("سامي النور") && which.Contains("سامي الحداد"), "two teachers with the same first name: the manager is asked, and nothing is sent");
        Verify.That(InstructionRequest.Of("لا تعطِ الأستاذ مروان الحصة الأولى", facts, "ar").Named.Question is not null, "a name that nobody has is asked about");
        Verify.That(labels.Messages.All(x => !facts.Teachers.Values.Any(t => x.Content.Contains(t.Name))), "without a name in the instruction no teacher is mentioned to the model at all");

        // Everybody else stays in the school too: students, parents, and people whom no list of ORBIT knows. All names are invented.
        (string Text, string[] Names)[] people =
        [
            ("لا تضع حصص الفيزياء يوم الأحد لأن الطالب تامر الشوابكة يغيب", ["تامر", "الشوابكة"]), ("ولي أمر جود طلب تخفيف الحصص يوم الخميس", ["جود"]), ("المعلم مروان لا يأخذ الحصة الأولى", ["مروان"]),
            ("قلل حصص الرياضيات عند ساهر", ["ساهر"]), ("خفف يوم الأحد من أجل سعيد", ["سعيد"]), ("No physics on Sunday because Layth Harding is absent", ["Layth", "Harding"]), ("give june a free day, says keating", ["june", "keating"])
        ];
        foreach (var (text, names) in people)
        {
            var request = InstructionRequest.Of(text, facts, "ar");
            Verify.That(request.Named.Question is not null || names.All(n => !request.Messages[1].Content.Contains(n)), $"nobody's name is sent: {text} -> {request.Named.Text}");
        }
        const string withStudent = "لا تضع الفيزياء يوم الأحد لأن الطالب تامر الشوابكة يغيب";
        var kept = InstructionRequest.Of(withStudent, facts, "ar");
        var returned = InstructionCheck.Check(Reply(Rule("لا تضع الفيزياء يوم الأحد لأن الطالب [N1] يغيب", "Avoid", "Subject", p, days: "\"Sunday\"")), kept, false).Value;
        Verify.That(returned is { Rules: [{ Note: withStudent }] }, "the manager reads the own words again, with the name");
        Verify.That(examples.All(x => InstructionRequest.Of(x.Text, facts, "ar").Named.Text == x.Text), "the words of an ordinary instruction are sent as they are" + string.Concat(examples.Select(x => InstructionRequest.Of(x.Text, facts, "ar").Named.Text).Where(x => x.Contains("[N")).Select(x => " | " + x)));
        Verify.That(typeof(Orbit.Web.Areas.School.Controllers.AcademicYearsController).GetMethod("ReadPlanningInstruction")!.GetCustomAttributes(typeof(Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute), false) is [Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute { PolicyName: { } policy }]
            && Orbit.Web.Infrastructure.WorkRateLimits.PerMinute.ContainsKey(policy), "instructions have a limit per person and minute");

        Verify.That(Enum.GetValues<RuleKind>().All(PlanRules.Targets.ContainsKey), "each kind of rule has its list of targets");
        Verify.That(PlanRules.Problem(new(default, RuleKind.Avoid, true, TargetKind.Teacher, G(777), Days: 1), facts) is not null && PlanRules.Problem(new(default, RuleKind.Avoid, true, TargetKind.Subject, Math), facts) is not null
            && PlanRules.Problem(new(default, (RuleKind)99, true, TargetKind.Subject, Math), facts) is not null && PlanRules.Problem(new(default, RuleKind.MaxPerDay, true, TargetKind.Subject, Math, Count: 9), facts) is not null, "a rule about somebody else's school, without a period, of an unknown kind or with a wrong number is refused");
    }
}
