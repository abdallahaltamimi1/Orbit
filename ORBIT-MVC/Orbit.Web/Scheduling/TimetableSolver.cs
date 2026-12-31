using Google.OrTools.Sat;

namespace Orbit.Web.Scheduling;

/// <summary>What the solver reports while it works. Every number comes from the solver itself.</summary>
/// <param name="Solutions">How many better timetables were found so far.</param>
public sealed record SolverProgress(int Solutions, int Placed, int Required, double Objective, double Bound);

/// <param name="Proven">True when no better timetable exists. False when the time ended first; the best one found is returned.</param>
public sealed record SolverResult(IReadOnlyList<Lesson> Lessons, bool Found, bool Proven, double Seconds, IReadOnlyList<string> Relaxed);

/// <summary>
/// Places the lessons with Google OR-Tools CP-SAT. This is the only file that knows how a timetable is written as a solver model:
/// <code>
/// x[course, slot] = 1   the class has this subject in this period
/// room[course, slot] = 1   and that lesson is in the shared room
/// </code>
/// Mandatory rules are constraints, so a found timetable cannot break them. A lesson that does not fit stays unplaced at a very high cost: the
/// school then sees which lessons are missing instead of only "impossible". Wishes are smaller costs.
/// </summary>
public sealed class TimetableSolver
{
    // The order of importance. One missing lesson is worse than every wish together.
    private const int Missing = 20_000, MissingRoom = 5_000, Wish = 25, Moved = 1;
    internal const int ClassGap = 60, Crowded = 15, ClassBalance = 10, Repeated = 8, TeacherGap = 4, LongRun = 4, DayBalance = 2;
    internal const int UsualRun = 4;
    private const int GivenUp = 100;
    // The work one complete timetable may cost, in the solver's own measure, so the same school gives the same answer on every computer.
    private const double Budget = 2;

    private readonly TimetableProblem problem;
    private readonly bool explain;
    private readonly bool complete;
    private readonly bool placing;
    private readonly IReadOnlyList<Lesson> start;
    private readonly CpModel model = new();
    private readonly List<(IntVar Var, int Cost)> costs = [];
    private readonly Dictionary<(int Course, int Slot), BoolVar> x = [];
    private readonly Dictionary<(int Course, int Slot), BoolVar> rooms = [];
    private readonly List<IntVar> missing = [];
    private readonly Dictionary<string, BoolVar> relaxed = [];
    private readonly List<int> open;
    private readonly HashSet<(Guid, int)> locked;
    private double used;
    /// <summary>Lessons that are not where the previous timetable has them.</summary>
    private readonly List<BoolVar> moves = [];
    private bool fewest;
    private int? mostMoves;

    /// <param name="placing">Only the mandatory rules. The wishes are not even part of the model.</param>
    /// <param name="start">A timetable that is known to be allowed. The search begins there.</param>
    private TimetableSolver(TimetableProblem problem, bool explain, bool complete = false, bool placing = false, IReadOnlyList<Lesson>? start = null)
    {
        (this.complete, this.placing, this.start) = (complete, placing, start ?? []);
        (this.problem, this.explain) = (problem, explain);
        open = WeekGrid.List(problem.Facts.Week.Open);
        locked = [.. problem.Locked.Select(lesson => (lesson.AssignmentId, lesson.Slot))];
    }

    /// <summary>
    /// Every lesson or nothing, one question after the other. First all lessons are placed under the mandatory rules alone: a small question whose answer is a
    /// timetable or the proof that none exists. Then this timetable is made better by exchanging lessons, and the solver uses the rest of its budget to find a
    /// still better one or to prove that there is none. Asking for all of it at once spent the whole budget of a school with 18 classes on the wishes, before the
    /// first timetable was found. One thread, a fixed budget and a fixed number of steps: the same data gives the same answer. The clock is only a safety limit.
    /// </summary>
    public static SolverResult Complete(TimetableProblem problem, TimeSpan limit, Action<SolverProgress>? report = null, CancellationToken ct = default)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var place = new TimetableSolver(problem, explain: false, complete: true, placing: true);
        var placed = place.Run(limit, 1, report, ct, Budget);
        if (!placed.Found) return placed;

        var known = TimetableImprover.Knows(problem);
        var lessons = known ? TimetableImprover.Improve(problem, placed.Lessons, limit - clock.Elapsed, ct) : placed.Lessons;
        var cost = known ? TimetableImprover.Cost(problem, lessons) : int.MaxValue;
        var proven = cost == 0;   // nothing left to wish for
        var (time, work) = (limit - clock.Elapsed, Math.Min(Budget - place.used, known ? Budget / 4 : Budget));
        if (!proven && time > TimeSpan.Zero && work > 0)
        {
            var last = new TimetableSolver(problem, explain: false, complete: true, start: lessons).Run(time, 1, null, ct, work);
            if (last.Found && (!known || TimetableImprover.Cost(problem, last.Lessons) <= cost)) (lessons, proven) = (last.Lessons, last.Proven);
        }
        return new(lessons, true, proven, clock.Elapsed.TotalSeconds, []);
    }

    /// <summary>
    /// The previous timetable under rules that have changed. First the smallest number of moved lessons is looked for, under the mandatory rules alone. Then, with no
    /// more moves than that, the arrangement with the fewest gaps. Every lesson is placed or there is no result.
    /// </summary>
    public static SolverResult Adjust(TimetableProblem problem, TimeSpan limit, Action<SolverProgress>? report = null, CancellationToken ct = default)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var least = new TimetableSolver(problem, explain: false, complete: true, placing: true) { fewest = true };
        var placed = least.Run(limit, 1, report, ct, Budget);
        if (!placed.Found || least.moves.Count == 0 || limit <= clock.Elapsed) return placed;
        var stays = problem.Previous.Select(lesson => (lesson.AssignmentId, lesson.Slot)).ToHashSet();
        var nicer = new TimetableSolver(problem, explain: false, complete: true, start: placed.Lessons) { mostMoves = placed.Lessons.Count(lesson => !stays.Contains((lesson.AssignmentId, lesson.Slot))) }
            .Run(limit - clock.Elapsed, 1, null, ct, Budget / 2);
        return (nicer.Found ? nicer : placed) with { Seconds = clock.Elapsed.TotalSeconds };
    }

    /// <summary>Whether all lessons can be placed under the mandatory rules. Null when the budget ends before this is known.</summary>
    public static bool? CanPlace(TimetableProblem problem, TimeSpan limit, CancellationToken ct = default) =>
        new TimetableSolver(problem, explain: false, complete: true, placing: true).Run(limit, 1, null, ct, Budget) is var result && result.Found ? true : result.Proven ? false : null;

    /// <summary>The best timetable that can be found within the time.</summary>
    public static SolverResult Solve(TimetableProblem problem, TimeSpan limit, int workers, Action<SolverProgress>? report = null, CancellationToken ct = default) =>
        new TimetableSolver(problem, explain: false).Run(limit, workers, report, ct);

    /// <summary>
    /// Asks a second question when lessons are missing: which mandatory rules would have to give way so that everything fits? The rules in the answer are
    /// suggestions for the school. The timetable of this run is never used.
    /// </summary>
    public static IReadOnlyList<string> Explain(TimetableProblem problem, TimeSpan limit, int workers, CancellationToken ct = default) =>
        new TimetableSolver(problem, explain: true).Run(limit, workers, null, ct).Relaxed;

    private SolverResult Run(TimeSpan limit, int workers, Action<SolverProgress>? report, CancellationToken ct, double? budget = null)
    {
        AddLessons();
        AddSections();
        AddTeachers();
        AddRooms();
        AddSubjects();
        foreach (var rule in problem.Rules) AddRule(rule);
        if (mostMoves is { } most) model.Add(LinearExpr.Sum(moves) <= most);
        if (!placing || fewest) model.Minimize(LinearExpr.WeightedSum(costs.Select(c => (LinearExpr)c.Var), costs.Select(c => (long)c.Cost)));

        // A fixed seed: the same data starts the same search.
        var solver = new CpSolver { StringParameters = FormattableString.Invariant($"max_time_in_seconds:{limit.TotalSeconds:0.##},num_workers:{workers},random_seed:7") };
        if (budget is { } work) solver.StringParameters += FormattableString.Invariant($",max_deterministic_time:{work:0.####}");
        using var callback = new Progress(missing, problem.TotalPeriods, report);
        using var stop = ct.Register(callback.StopSearch);
        var status = solver.Solve(model, callback);
        used = solver.Response.DeterministicTime;
        ct.ThrowIfCancellationRequested();
        if (status is not (CpSolverStatus.Optimal or CpSolverStatus.Feasible)) return new([], false, status == CpSolverStatus.Infeasible, solver.WallTime(), []);

        var lessons = x.Where(pair => solver.BooleanValue(pair.Value)).Select(pair =>
        {
            var course = problem.Courses[pair.Key.Course];
            var inRoom = rooms.TryGetValue(pair.Key, out var room) && solver.BooleanValue(room);
            return new Lesson(course.AssignmentId, pair.Key.Slot, locked.Contains((course.AssignmentId, pair.Key.Slot)), inRoom ? course.ResourceId : null);
        }).OrderBy(lesson => lesson.Slot).ToList();
        return new(lessons, true, status == CpSolverStatus.Optimal, solver.WallTime(), [.. relaxed.Where(pair => solver.BooleanValue(pair.Value)).Select(pair => pair.Key)]);
    }

    /// <summary>Null in a normal run: the rule holds. In the explaining run, a switch that gives the rule up at a cost.</summary>
    private BoolVar? Switch(string text)
    {
        if (!explain) return null;
        if (relaxed.TryGetValue(text, out var known)) return known;
        var given = relaxed[text] = model.NewBoolVar("give_up_" + relaxed.Count);
        costs.Add((given, GivenUp));
        return given;
    }

    private void AtMost(LinearExpr sum, int most, string rule)
    {
        if (Switch(rule) is { } given) model.Add(sum <= most + WeekGrid.Slots * given); else model.Add(sum <= most);
    }

    private void AddLessons()
    {
        var previous = problem.Previous.Select(lesson => (lesson.AssignmentId, lesson.Slot)).ToHashSet();
        var known = start.Select(lesson => (lesson.AssignmentId, lesson.Slot)).ToHashSet();
        for (var c = 0; c < problem.Courses.Count; c++)
        {
            var course = problem.Courses[c];
            var teacher = problem.Facts.Teachers[course.TeacherId];
            foreach (var slot in open.Where(slot => !WeekGrid.Has(problem.BusyOf(course.TeacherId), slot)))
            {
                var isLocked = locked.Contains((course.AssignmentId, slot));
                var free = !WeekGrid.Has(teacher.Unavailable, slot);
                if (!free && !explain && !isLocked) continue;
                var here = x[(c, slot)] = model.NewBoolVar($"x_{c}_{slot}");
                if (isLocked) model.Add(here == 1);
                else if (!free) model.Add(here <= Switch(Say($"أوقات عدم توفر {teacher.Name}", $"Unavailable times of {teacher.Name}"))!);
                if (previous.Count > 0)
                {
                    // Every lesson counts once: it is either where it was, or it moved.
                    if (!previous.Contains((course.AssignmentId, slot))) { costs.Add((here, Moved)); moves.Add(here); }
                    if (known.Count == 0) model.AddHint(here, previous.Contains((course.AssignmentId, slot)) ? 1 : 0);
                }
                if (known.Count > 0) model.AddHint(here, known.Contains((course.AssignmentId, slot)) ? 1 : 0);
            }
            var unplaced = model.NewIntVar(0, complete ? 0 : course.Periods, "missing_" + c);
            model.Add(LinearExpr.Sum(Of(c)) + unplaced == course.Periods);
            missing.Add(unplaced);
            costs.Add((unplaced, Missing));
        }
    }

    private IEnumerable<BoolVar> Of(int course) => open.Where(slot => x.ContainsKey((course, slot))).Select(slot => x[(course, slot)]);
    private IEnumerable<BoolVar> Of(int course, int day) => open.Where(slot => WeekGrid.Day(slot) == day && x.ContainsKey((course, slot))).Select(slot => x[(course, slot)]);
    private IEnumerable<(int Index, Course Course)> Courses(Func<Course, bool> which) => problem.Courses.Select((course, index) => (index, course)).Where(pair => which(pair.course));

    private void AddSections()
    {
        foreach (var section in problem.Sections)
        {
            var own = Courses(c => c.SectionId == section).ToList();
            var busy = new Dictionary<int, LinearExpr>();
            foreach (var slot in open)
            {
                var here = own.Where(pair => x.ContainsKey((pair.Index, slot))).Select(pair => x[(pair.Index, slot)]).ToList();
                if (here.Count > 0) model.AddAtMostOne(here);
                busy[slot] = LinearExpr.Sum(here);
            }
            // Empty periods of a class belong to the end of the day.
            for (var day = 0; day < WeekGrid.Days; day++) AddGaps([.. problem.Facts.Week.OpenOn(day)], busy, ClassGap, fromFirst: true);
            // A whole new timetable shares the lessons of a class out over the week. The second lesson too many on a day counts twice.
            var fair = problem.FairPerDay(own.Sum(pair => pair.Course.Periods));
            for (var day = 0; complete && day < WeekGrid.Days; day++)
                foreach (var most in new[] { fair, fair + 1 }) Above(LinearExpr.Sum(problem.Facts.Week.OpenOn(day).Select(slot => busy[slot])), most, ClassBalance);
        }
    }

    private void AddTeachers()
    {
        var gapWishes = problem.Rules.Where(rule => rule.Kind == RuleKind.FewerGaps).Select(rule => problem.Facts.TeachersOf(rule)!).ToList();
        foreach (var id in problem.Courses.Select(c => c.TeacherId).Distinct())
        {
            var (teacher, outside) = (problem.Facts.Teachers[id], problem.BusyOf(id));
            var own = Courses(c => c.TeacherId == id).ToList();
            var busy = new Dictionary<int, LinearExpr>();
            foreach (var slot in open)
            {
                var here = own.Where(pair => x.ContainsKey((pair.Index, slot))).Select(pair => x[(pair.Index, slot)]).ToList();
                if (here.Count > 0) model.AddAtMostOne(here);
                busy[slot] = LinearExpr.Sum(here) + (WeekGrid.Has(outside, slot) ? 1 : 0);
            }
            var total = own.Sum(pair => pair.Course.Periods) + System.Numerics.BitOperations.PopCount((ulong)outside);
            var days = Enumerable.Range(0, WeekGrid.Days).Where(day => problem.Facts.Week.OpenOn(day).Any(slot => !WeekGrid.Has(teacher.Unavailable, slot))).ToList();
            var fair = (total + Math.Max(1, days.Count) - 1) / Math.Max(1, days.Count);
            var gapCost = TeacherGap * (gapWishes.Any(who => who.Contains(id)) ? 4 : 1);
            foreach (var day in days)
            {
                List<int> slots = [.. problem.Facts.Week.OpenOn(day)];
                var load = LinearExpr.Sum(slots.Select(slot => busy[slot]));
                if (teacher.MaxPerDay is { } most) AtMost(load, most, Say($"الحد اليومي لحصص {teacher.Name} ({most})", $"The daily limit of {teacher.Name} ({most})"));
                Above(load, fair, DayBalance);
                AddGaps(slots, busy, gapCost, fromFirst: false);
                AddRuns(slots, busy, UsualRun, null, LongRun);
            }
        }
    }

    private void AddRooms()
    {
        for (var c = 0; c < problem.Courses.Count; c++)
        {
            var course = problem.Courses[c];
            if (course.ResourceId is null) continue;
            var own = new List<BoolVar>();
            foreach (var slot in open.Where(slot => x.ContainsKey((c, slot))))
            {
                var room = rooms[(c, slot)] = model.NewBoolVar($"room_{c}_{slot}");
                model.AddImplication(room, x[(c, slot)]);
                if (problem.Locked.FirstOrDefault(lesson => lesson.AssignmentId == course.AssignmentId && lesson.Slot == slot) is { } fixedLesson) model.Add(room == (fixedLesson.ResourceId is null ? 0 : 1));
                own.Add(room);
            }
            var without = model.NewIntVar(0, course.ResourcePeriods, "no_room_" + c);
            model.Add(LinearExpr.Sum(own) + without == course.ResourcePeriods);
            costs.Add((without, MissingRoom));
        }
        foreach (var use in rooms.GroupBy(pair => (Room: problem.Courses[pair.Key.Course].ResourceId!.Value, pair.Key.Slot)))
        {
            var room = problem.Facts.Resources[use.Key.Room];
            AtMost(LinearExpr.Sum(use.Select(pair => pair.Value)), Math.Max(0, room.Capacity - problem.RoomUse.GetValueOrDefault(use.Key)), Say($"سعة {room.Name} ({room.Capacity})", $"The capacity of {room.Name} ({room.Capacity})"));
        }
    }

    private void AddSubjects()
    {
        for (var c = 0; c < problem.Courses.Count; c++)
        {
            var course = problem.Courses[c];
            for (var day = 0; day < WeekGrid.Days; day++)
            {
                var lessons = LinearExpr.Sum(Of(c, day));
                if (course.MaxPerDay is { } most) AtMost(lessons, most, Say($"الحد اليومي لمادة {problem.Facts.Subjects[course.SubjectId].Name}", $"The daily limit of {problem.Facts.Subjects[course.SubjectId].Name}"));
                Above(lessons, problem.FairPerDay(course), Crowded);
            }
            AddRepeats(c, null, Repeated);
        }
    }

    private void AddRule(PlanRule rule)
    {
        var text = PlanRules.Describe(rule, problem.Facts);
        var courses = Courses(c => problem.Applies(rule, c)).ToList();
        switch (rule.Kind)
        {
            case RuleKind.Avoid or RuleKind.Only:
                var places = rule.Target == TargetKind.Resource
                    ? rooms.Where(pair => problem.Courses[pair.Key.Course].ResourceId == rule.TargetId)
                    : x.Where(pair => problem.Applies(rule, problem.Courses[pair.Key.Course]));
                foreach (var (key, lesson) in places.Where(pair => !rule.Allows(pair.Key.Slot)))
                    if (!rule.Required) costs.Add((lesson, Wish));
                    else if (Switch(text) is { } given) model.AddImplication(lesson, given);
                    else model.Add(lesson == 0);
                break;
            case RuleKind.MaxPerDay when rule.Target == TargetKind.Subject:
                foreach (var (index, _) in courses)
                    for (var day = 0; day < WeekGrid.Days; day++) Limit(rule, LinearExpr.Sum(Of(index, day)), rule.Count!.Value, text);
                break;
            case RuleKind.MaxPerDay:
                foreach (var teacher in courses.GroupBy(pair => pair.Course.TeacherId))
                    for (var day = 0; day < WeekGrid.Days; day++)
                        Limit(rule, LinearExpr.Sum(teacher.SelectMany(pair => Of(pair.Index, day))) + TimetableProblem.CountOn(problem.BusyOf(teacher.Key), day), rule.Count!.Value, text);
                break;
            case RuleKind.Spread:
                foreach (var (index, course) in courses)
                    for (var day = 0; day < WeekGrid.Days; day++) Limit(rule, LinearExpr.Sum(Of(index, day)), problem.FairPerDay(course), text);
                break;
            case RuleKind.NoConsecutive when rule.Count is { } most:
                foreach (var teacher in courses.GroupBy(pair => pair.Course.TeacherId))
                {
                    // Every lesson of the teacher counts, also those outside the rule's subject and outside this plan.
                    var all = Courses(c => c.TeacherId == teacher.Key).ToList();
                    var busy = open.ToDictionary(slot => slot, slot => LinearExpr.Sum(all.Where(pair => x.ContainsKey((pair.Index, slot))).Select(pair => x[(pair.Index, slot)])) + (WeekGrid.Has(problem.BusyOf(teacher.Key), slot) ? 1 : 0));
                    for (var day = 0; day < WeekGrid.Days; day++) AddRuns([.. problem.Facts.Week.OpenOn(day)], busy, most, rule.Required ? text : null, Wish);
                }
                break;
            case RuleKind.NoConsecutive:
                foreach (var (index, _) in courses) AddRepeats(index, rule.Required ? text : null, Wish);
                break;
        }
    }

    private void Limit(PlanRule rule, LinearExpr sum, int most, string text)
    {
        if (rule.Required) AtMost(sum, most, text); else Above(sum, most, Wish);
    }

    /// <summary>Costs for everything above a limit.</summary>
    private void Above(LinearExpr sum, int most, int cost)
    {
        if (placing) return;
        var over = model.NewIntVar(0, WeekGrid.Periods, "over_" + costs.Count);
        model.Add(over >= sum - most);
        costs.Add((over, cost));
    }

    /// <summary>
    /// An empty period with a lesson later on the same day. later[p] is 1 when any period after p has a lesson, and earlier[p] the same for the periods before:
    /// gap at p when later and (for teachers) earlier and not busy.
    /// </summary>
    private void AddGaps(List<int> slots, Dictionary<int, LinearExpr> busy, int cost, bool fromFirst)
    {
        if (placing || slots.Count < 2) return;
        var later = slots.Select((_, i) => model.NewBoolVar($"later_{costs.Count}_{i}")).ToList();
        var earlier = fromFirst ? null : slots.Select((_, i) => model.NewBoolVar($"earlier_{costs.Count}_{i}")).ToList();
        for (var i = slots.Count - 2; i >= 0; i--)
        {
            model.Add(later[i] >= busy[slots[i + 1]]);
            model.Add(later[i] >= later[i + 1]);
        }
        for (var i = 1; earlier is not null && i < slots.Count; i++)
        {
            model.Add(earlier[i] >= busy[slots[i - 1]]);
            model.Add(earlier[i] >= earlier[i - 1]);
        }
        for (var i = fromFirst ? 0 : 1; i < slots.Count - 1; i++)
        {
            var gap = model.NewBoolVar($"gap_{costs.Count}");
            if (earlier is null) model.Add(gap >= later[i] - busy[slots[i]]); else model.Add(gap >= later[i] + earlier[i] - 1 - busy[slots[i]]);
            costs.Add((gap, cost));
        }
    }

    /// <summary>At most this many lessons without a pause. A break of the school ends a run.</summary>
    private void AddRuns(List<int> slots, Dictionary<int, LinearExpr> busy, int most, string? required, int cost)
    {
        for (var start = 0; start + most < slots.Count; start++)
        {
            var window = slots.GetRange(start, most + 1);
            if (window.Zip(window.Skip(1)).Any(pair => !problem.Facts.Week.Follows(pair.First, pair.Second))) continue;
            var sum = LinearExpr.Sum(window.Select(slot => busy[slot]));
            if (required is not null) AtMost(sum, most, required); else Above(sum, most, cost);
        }
    }

    /// <summary>The same subject twice in a row in one class.</summary>
    private void AddRepeats(int course, string? required, int cost)
    {
        foreach (var slot in open.Where(slot => problem.Facts.Week.Follows(slot, slot + 1) && x.ContainsKey((course, slot)) && x.ContainsKey((course, slot + 1))))
        {
            var pair = LinearExpr.Sum([x[(course, slot)], x[(course, slot + 1)]]);
            if (required is not null) AtMost(pair, 1, required); else Above(pair, 1, cost);
        }
    }

    private static string Say(string arabic, string english) => ServerText.Say(arabic, english);

    private sealed class Progress(List<IntVar> missing, int required, Action<SolverProgress>? report) : CpSolverSolutionCallback
    {
        private int solutions;
        public override void OnSolutionCallback() =>
            report?.Invoke(new(++solutions, required - (int)missing.Sum(Value), required, ObjectiveValue(), BestObjectiveBound()));
    }
}
