namespace Orbit.Web.Scheduling;

/// <summary>
/// Makes a complete timetable better without ever leaving the allowed ones. One step exchanges two periods for a class. A teacher who would then be in two
/// places takes the other class along, and so on until nobody is in two places:
/// <code>
/// Sunday 2 and Monday 5:   class A gives its teacher to Monday 5, where this teacher has class B   ->   B exchanges the same two periods
/// </code>
/// So every step keeps all lessons, and no class and no teacher is ever booked twice. Worse steps are accepted at first and hardly at the end (simulated
/// annealing). A fixed seed and a fixed number of steps: the same data gives the same timetable.
/// </summary>
internal sealed class TimetableImprover
{
    private const int StepsPerLesson = 1500;
    private const double Warm = 40, Cold = 0.4;

    private readonly TimetableProblem problem;
    private readonly int[] section, teacher, fairSubject, fairSection, fairTeacher;   // the class and teacher of each course; how many lessons a day are normal
    private readonly long[] closed, outside;                              // per teacher: periods without lessons, and lessons outside this plan
    private readonly bool[,] locked;                                      // class, slot
    private readonly int[,] ofSection, ofTeacher;                         // the course in each slot, or -1
    private readonly List<int>[] days;
    private readonly int[] open;

    private TimetableImprover(TimetableProblem problem, IReadOnlyList<Lesson> lessons)
    {
        this.problem = problem;
        var facts = problem.Facts;
        open = [.. WeekGrid.List(facts.Week.Open)];
        days = [.. Enumerable.Range(0, WeekGrid.Days).Select(day => facts.Week.OpenOn(day).ToList())];
        var sections = problem.Courses.Select(c => c.SectionId).Distinct().ToList();
        var teachers = problem.Courses.Select(c => c.TeacherId).Distinct().ToList();
        section = [.. problem.Courses.Select(c => sections.IndexOf(c.SectionId))];
        teacher = [.. problem.Courses.Select(c => teachers.IndexOf(c.TeacherId))];
        fairSubject = [.. problem.Courses.Select(problem.FairPerDay)];
        fairSection = [.. sections.Select(id => problem.FairPerDay(problem.Courses.Where(c => c.SectionId == id).Sum(c => c.Periods)))];
        outside = [.. teachers.Select(problem.BusyOf)];
        closed = [.. teachers.Select(id => ~facts.Week.Open | facts.Teachers[id].Unavailable | problem.BusyOf(id))];
        fairTeacher = [.. teachers.Select((id, t) =>
        {
            var total = problem.Courses.Where(c => c.TeacherId == id).Sum(c => c.Periods) + WeekGrid.List(outside[t]).Count;
            var free = Math.Max(1, days.Count(day => day.Any(slot => !WeekGrid.Has(facts.Teachers[id].Unavailable, slot))));
            return (total + free - 1) / free;
        })];

        (ofSection, ofTeacher, locked) = (new int[sections.Count, WeekGrid.Slots], new int[teachers.Count, WeekGrid.Slots], new bool[sections.Count, WeekGrid.Slots]);
        foreach (var slot in Enumerable.Range(0, WeekGrid.Slots))
        {
            for (var s = 0; s < sections.Count; s++) ofSection[s, slot] = -1;
            for (var t = 0; t < teachers.Count; t++) ofTeacher[t, slot] = -1;
        }
        var index = problem.Courses.Select((course, i) => (course.AssignmentId, i)).ToDictionary(x => x.AssignmentId, x => x.i);
        foreach (var lesson in lessons) (ofSection[section[index[lesson.AssignmentId]], lesson.Slot], ofTeacher[teacher[index[lesson.AssignmentId]], lesson.Slot]) = (index[lesson.AssignmentId], index[lesson.AssignmentId]);
        foreach (var lesson in lessons.Where(l => l.Locked)) locked[section[index[lesson.AssignmentId]], lesson.Slot] = true;
    }

    /// <summary>Only a plain weekly timetable: school rules, shared rooms, daily limits and an earlier timetable are left to the solver.</summary>
    public static bool Knows(TimetableProblem problem) => problem.Rules.Count == 0 && problem.Previous.Count == 0 &&
        problem.Courses.All(c => c.MaxPerDay is null && c.ResourceId is null && problem.Facts.Teachers[c.TeacherId].MaxPerDay is null);

    /// <summary>What a timetable costs, with the same prices as the solver's model.</summary>
    public static int Cost(TimetableProblem problem, IReadOnlyList<Lesson> lessons) => new TimetableImprover(problem, lessons).Cost();

    public static IReadOnlyList<Lesson> Improve(TimetableProblem problem, IReadOnlyList<Lesson> lessons, TimeSpan limit, CancellationToken ct) =>
        new TimetableImprover(problem, lessons).Run(lessons, limit, ct);

    private IReadOnlyList<Lesson> Run(IReadOnlyList<Lesson> lessons, TimeSpan limit, CancellationToken ct)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var random = new Random(7);
        var (classes, teachers) = (new List<int>(), new List<int>());
        var steps = StepsPerLesson * lessons.Count;
        var (now, best) = (Cost(), int.MaxValue);
        var kept = (int[,])ofSection.Clone();
        best = now;
        for (var step = 0; step < steps && best > 0; step++)
        {
            if (step % 4096 == 0)
            {
                ct.ThrowIfCancellationRequested();
                if (clock.Elapsed > limit) break;
            }
            var (a, b, first) = (open[random.Next(open.Length)], open[random.Next(open.Length)], random.Next(ofSection.GetLength(0)));
            if (a == b || !Chain(first, a, b, classes, teachers)) continue;
            var before = Cost(classes, teachers, a, b);
            Exchange(classes, teachers, a, b);
            var change = Cost(classes, teachers, a, b) - before;
            var heat = Warm * Math.Pow(Cold / Warm, (double)step / steps);
            if (change > 0 && random.NextDouble() >= Math.Exp(-change / heat)) { Exchange(classes, teachers, a, b); continue; }
            now += change;
            if (now < best) (best, kept) = (now, Copy(kept));
        }
        var fixedPlaces = lessons.Where(l => l.Locked).Select(l => (l.AssignmentId, l.Slot)).ToHashSet();
        return [.. from slot in open from s in Enumerable.Range(0, kept.GetLength(0)) where kept[s, slot] >= 0
                   let id = problem.Courses[kept[s, slot]].AssignmentId select new Lesson(id, slot, fixedPlaces.Contains((id, slot)))];
    }

    private int[,] Copy(int[,] into) { Array.Copy(ofSection, into, ofSection.Length); return into; }

    /// <summary>All classes that have to exchange the periods a and b together with the first one. False when nothing moves, or a lesson may not go there.</summary>
    private bool Chain(int first, int a, int b, List<int> classes, List<int> teachers)
    {
        classes.Clear();
        teachers.Clear();
        if (ofSection[first, a] < 0 && ofSection[first, b] < 0) return false;
        classes.Add(first);
        for (var i = 0; i < classes.Count; i++)
        {
            if (locked[classes[i], a] || locked[classes[i], b]) return false;
            if (!Follow(ofSection[classes[i], a], b) || !Follow(ofSection[classes[i], b], a)) return false;
        }
        return true;

        bool Follow(int course, int to)
        {
            if (course < 0) return true;
            var t = teacher[course];
            if (WeekGrid.Has(closed[t], to)) return false;
            if (!teachers.Contains(t)) teachers.Add(t);
            if (ofTeacher[t, to] is >= 0 and var other && !classes.Contains(section[other])) classes.Add(section[other]);
            return true;
        }
    }

    private void Exchange(List<int> classes, List<int> teachers, int a, int b)
    {
        foreach (var s in classes) (ofSection[s, a], ofSection[s, b]) = (ofSection[s, b], ofSection[s, a]);
        foreach (var t in teachers) (ofTeacher[t, a], ofTeacher[t, b]) = (ofTeacher[t, b], ofTeacher[t, a]);
    }

    private int Cost() => Enumerable.Range(0, WeekGrid.Days).Sum(day => Enumerable.Range(0, ofSection.GetLength(0)).Sum(s => OfClass(s, day)) + Enumerable.Range(0, ofTeacher.GetLength(0)).Sum(t => OfTeacher(t, day)));

    /// <summary>Every wish is about one class or one teacher on one day, so only what a step touches is counted again.</summary>
    private int Cost(List<int> classes, List<int> teachers, int a, int b)
    {
        var (sum, one, two) = (0, WeekGrid.Day(a), WeekGrid.Day(b));
        foreach (var s in classes) sum += OfClass(s, one) + (one == two ? 0 : OfClass(s, two));
        foreach (var t in teachers) sum += OfTeacher(t, one) + (one == two ? 0 : OfTeacher(t, two));
        return sum;
    }

    private int OfClass(int s, int day)
    {
        var (cost, empty, load) = (0, 0, 0);
        for (var i = 0; i < days[day].Count; i++)
        {
            var course = ofSection[s, days[day][i]];
            if (course < 0) { empty++; continue; }
            (cost, empty, load) = (cost + empty * TimetableSolver.ClassGap, 0, load + 1);
            if (i > 0 && ofSection[s, days[day][i - 1]] == course && problem.Facts.Week.Follows(days[day][i - 1], days[day][i])) cost += TimetableSolver.Repeated;
            // The lessons of this subject so far today: each one above the normal number costs once.
            var same = 1;
            for (var j = 0; j < i; j++) if (ofSection[s, days[day][j]] == course) same++;
            if (same > fairSubject[course]) cost += TimetableSolver.Crowded;
        }
        return cost + (Math.Max(0, load - fairSection[s]) + Math.Max(0, load - fairSection[s] - 1)) * TimetableSolver.ClassBalance;
    }

    private int OfTeacher(int t, int day)
    {
        var (cost, empty, run, load) = (0, 0, 0, 0);
        for (var i = 0; i < days[day].Count; i++)
        {
            var slot = days[day][i];
            if (i > 0 && !problem.Facts.Week.Follows(days[day][i - 1], slot)) run = 0;
            if (ofTeacher[t, slot] < 0 && !WeekGrid.Has(outside[t], slot)) { (empty, run) = (empty + 1, 0); continue; }
            if (load++ > 0) cost += empty * TimetableSolver.TeacherGap;
            empty = 0;
            if (++run > TimetableSolver.UsualRun) cost += TimetableSolver.LongRun;
        }
        return cost + Math.Max(0, load - fairTeacher[t]) * TimetableSolver.DayBalance;
    }
}
