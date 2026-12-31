namespace Orbit.Web.Scheduling;

/// <summary>The figures that show whether a timetable is good, for the comparison before and after.</summary>
public sealed record TimetableQuality(int Placed, int Required, int TeacherGaps, int ClassGaps, int CrowdedSubjects, int Consecutive, int UnmetWishes);

/// <summary>
/// All rules of a timetable in ordinary C#. The solver's result, every drag and drop, and every publication pass through here, so a mistake in
/// the solver's model cannot reach the school.
/// </summary>
public static class TimetableCheck
{
    public static List<Issue> Check(TimetableProblem problem, IReadOnlyList<Lesson> lessons)
    {
        var issues = new List<Issue>();
        var facts = problem.Facts;
        var known = new List<(Lesson Lesson, Course Course)>();
        foreach (var lesson in lessons)
        {
            if (!problem.ById.TryGetValue(lesson.AssignmentId, out var course))
            {
                issues.Add(new("UnknownAssignment", IssueLevel.Conflict, Say("في الجدول حصة لا يقابلها إسناد نشط أو نصاب أسبوعي. أنشئ الجدول من جديد.", "A lesson has no active assignment or weekly requirement. Generate the timetable again."), Slot: lesson.Slot, AssignmentId: lesson.AssignmentId));
                continue;
            }
            if (lesson.Slot is < 0 or >= WeekGrid.Slots || !WeekGrid.Has(facts.Week.Open, lesson.Slot))
            {
                issues.Add(Of("ClosedPeriod", course, lesson.Slot, Say("خارج الدوام المحدد للمدرسة.", "is outside the school's teaching periods.")));
                continue;
            }
            known.Add((lesson, course));
        }

        CheckSections(problem, known, issues);
        CheckTeachers(problem, known, issues);
        CheckRooms(problem, known, issues);
        CheckSubjects(problem, known, issues);
        foreach (var rule in problem.Rules) CheckRule(problem, rule, known, issues);
        return issues;

        Issue Of(string code, Course course, int slot, string what) => new(code, IssueLevel.Conflict,
            $"{Label(facts, course)}{(slot is >= 0 and < WeekGrid.Slots ? $" ({WeekGrid.SlotName(slot)})" : "")}: {what}", course.SectionId, course.TeacherId, slot, course.AssignmentId, course.SubjectId);
    }

    private static void CheckSections(TimetableProblem problem, List<(Lesson Lesson, Course Course)> lessons, List<Issue> issues)
    {
        foreach (var same in lessons.GroupBy(x => (x.Course.SectionId, x.Lesson.Slot)).Where(group => group.Count() > 1))
            issues.Add(new("SectionConflict", IssueLevel.Conflict, Say(
                $"{problem.Facts.Sections[same.Key.SectionId].Name}: أكثر من حصة في {WeekGrid.SlotName(same.Key.Slot)}.",
                $"{problem.Facts.Sections[same.Key.SectionId].Name}: more than one lesson on {WeekGrid.SlotName(same.Key.Slot)}."), same.Key.SectionId, Slot: same.Key.Slot));
    }

    private static void CheckTeachers(TimetableProblem problem, List<(Lesson Lesson, Course Course)> lessons, List<Issue> issues)
    {
        var facts = problem.Facts;
        foreach (var own in lessons.GroupBy(x => x.Course.TeacherId))
        {
            var (id, busy) = (own.Key, problem.BusyOf(own.Key));
            var teacher = facts.Teachers.GetValueOrDefault(id);
            var name = teacher?.Name ?? "";
            if (teacher is not { Active: true })
                issues.Add(new("InactiveTeacher", IssueLevel.Conflict, Say($"{name}: المعلم غير نشط في المدرسة.", $"{name}: the teacher is not active in the school."), TeacherId: id));
            foreach (var slot in own.GroupBy(x => x.Lesson.Slot))
            {
                var classes = string.Join(Say(" و", " and "), slot.Select(x => facts.Sections[x.Course.SectionId].Name).Distinct());
                if (slot.Count() > 1)
                    issues.Add(new("TeacherConflict", IssueLevel.Conflict, Say($"{name}: أكثر من شعبة في {WeekGrid.SlotName(slot.Key)} ({classes}).", $"{name}: more than one class on {WeekGrid.SlotName(slot.Key)} ({classes})."), TeacherId: id, Slot: slot.Key));
                if (WeekGrid.Has(busy, slot.Key))
                {
                    var other = facts.Saved.First(x => x.TeacherId == id && x.Slot == slot.Key && !problem.Sections.Contains(x.SectionId));
                    var place = facts.Sections.GetValueOrDefault(other.SectionId)?.Name ?? "";
                    issues.Add(new("TeacherConflict", IssueLevel.Conflict, Say($"{name}: لديه حصة في {place} خارج هذه الخطة في {WeekGrid.SlotName(slot.Key)}.", $"{name}: already teaches {place}, which is outside this plan, on {WeekGrid.SlotName(slot.Key)}."), slot.First().Course.SectionId, id, slot.Key));
                }
                if (teacher is not null && WeekGrid.Has(teacher.Unavailable, slot.Key))
                    issues.Add(new("TeacherUnavailable", IssueLevel.Conflict, Say($"{name}: غير متاح في {WeekGrid.SlotName(slot.Key)} ({classes}).", $"{name}: not available on {WeekGrid.SlotName(slot.Key)} ({classes})."), slot.First().Course.SectionId, id, slot.Key));
            }
            // A lesson in the draft and in the publication of another class at the same time is one period of work, so the bits are counted.
            var mask = own.Aggregate(busy, (bits, x) => bits | 1L << x.Lesson.Slot);
            for (var day = 0; day < WeekGrid.Days; day++)
                if (teacher?.MaxPerDay is { } most && TimetableProblem.CountOn(mask, day) > most)
                    issues.Add(new("TeacherDay", IssueLevel.Conflict, Say($"{name}: {TimetableProblem.CountOn(mask, day)} حصص يوم {WeekGrid.DayName(day)}، والحد {most}.", $"{name}: {TimetableProblem.CountOn(mask, day)} lessons on {WeekGrid.DayName(day)}, the limit is {most}."), TeacherId: id, Slot: WeekGrid.Slot(day, 1)));
            var total = System.Numerics.BitOperations.PopCount((ulong)mask);
            if (teacher?.MaxPerWeek is { } limit && total > limit)
                issues.Add(new("TeacherWeek", IssueLevel.Conflict, Say($"{name}: {total} حصة في الأسبوع، والنصاب {limit}.", $"{name}: {total} lessons a week, the workload is {limit}."), TeacherId: id));
        }
    }

    private static void CheckRooms(TimetableProblem problem, List<(Lesson Lesson, Course Course)> lessons, List<Issue> issues)
    {
        foreach (var use in lessons.Where(x => x.Lesson.ResourceId is not null).GroupBy(x => (Room: x.Lesson.ResourceId!.Value, x.Lesson.Slot)))
        {
            if (!problem.Facts.Resources.TryGetValue(use.Key.Room, out var room))
            {
                issues.Add(new("UnknownRoom", IssueLevel.Conflict, Say("في الجدول قاعة لم تعد موجودة.", "The timetable uses a room that no longer exists."), Slot: use.Key.Slot));
                continue;
            }
            var total = use.Count() + problem.RoomUse.GetValueOrDefault(use.Key);
            if (total > room.Capacity)
                issues.Add(new("RoomConflict", IssueLevel.Conflict, Say($"{room.Name}: {total} شعب في {WeekGrid.SlotName(use.Key.Slot)}، والسعة {room.Capacity}.", $"{room.Name}: {total} classes on {WeekGrid.SlotName(use.Key.Slot)}, there is room for {room.Capacity}."), use.First().Course.SectionId, Slot: use.Key.Slot));
        }
    }

    private static void CheckSubjects(TimetableProblem problem, List<(Lesson Lesson, Course Course)> lessons, List<Issue> issues)
    {
        var placed = lessons.ToLookup(x => x.Course.AssignmentId, x => x.Lesson);
        foreach (var course in problem.Courses)
        {
            var own = placed[course.AssignmentId].ToList();
            var label = Label(problem.Facts, course);
            if (own.Count < course.Periods)
                issues.Add(new("MissingLessons", IssueLevel.Incomplete, Say($"{label}: وُضعت {own.Count} من {course.Periods} حصص.", $"{label}: {own.Count} of {course.Periods} lessons are placed."), course.SectionId, course.TeacherId, AssignmentId: course.AssignmentId, SubjectId: course.SubjectId));
            if (own.Count > course.Periods)
                issues.Add(new("TooManyLessons", IssueLevel.Conflict, Say($"{label}: {own.Count} حصص، والمطلوب {course.Periods}.", $"{label}: {own.Count} lessons, but {course.Periods} are required."), course.SectionId, course.TeacherId, AssignmentId: course.AssignmentId, SubjectId: course.SubjectId));
            var inRoom = own.Count(lesson => lesson.ResourceId is not null && lesson.ResourceId == course.ResourceId);
            if (own.Any(lesson => lesson.ResourceId is not null && lesson.ResourceId != course.ResourceId) || inRoom > course.ResourcePeriods)
                issues.Add(new("RoomNotNeeded", IssueLevel.Conflict, Say($"{label}: حجز قاعة غير مطلوب.", $"{label}: a room is used that is not required."), course.SectionId, AssignmentId: course.AssignmentId));
            else if (inRoom < course.ResourcePeriods)
                issues.Add(new("MissingRoom", IssueLevel.Incomplete, Say($"{label}: {inRoom} من {course.ResourcePeriods} حصص في {problem.Facts.Resources.GetValueOrDefault(course.ResourceId ?? default)?.Name}.", $"{label}: {inRoom} of {course.ResourcePeriods} lessons are in {problem.Facts.Resources.GetValueOrDefault(course.ResourceId ?? default)?.Name}."), course.SectionId, AssignmentId: course.AssignmentId));
            if (course.MaxPerDay is { } most)
                foreach (var day in own.GroupBy(lesson => WeekGrid.Day(lesson.Slot)).Where(group => group.Count() > most))
                    issues.Add(new("SubjectDay", IssueLevel.Conflict, Say($"{label}: {day.Count()} حصص يوم {WeekGrid.DayName(day.Key)}، والحد {most}.", $"{label}: {day.Count()} lessons on {WeekGrid.DayName(day.Key)}, the limit is {most}."), course.SectionId, Slot: day.First().Slot, AssignmentId: course.AssignmentId));
        }
        // A subject that is required but has no approved teacher can never be complete.
        foreach (var need in problem.Facts.Needs.Values.Where(n => n.Periods > 0 && problem.Sections.Contains(n.SectionId)))
            if (!problem.Courses.Any(c => c.SectionId == need.SectionId && c.SubjectId == need.SubjectId))
                issues.Add(NoTeacher(problem.Facts, need));
    }

    internal static Issue NoTeacher(SchoolFacts facts, Need need) => new("NoTeacher", IssueLevel.Incomplete, Say(
        $"{facts.Subjects[need.SubjectId].Name} · {facts.Sections[need.SectionId].Name}: لا يوجد معلم معتمد ({need.Periods} حصص).",
        $"{facts.Subjects[need.SubjectId].Name} · {facts.Sections[need.SectionId].Name}: no approved teacher ({need.Periods} periods)."), need.SectionId, SubjectId: need.SubjectId);

    private static void CheckRule(TimetableProblem problem, PlanRule rule, List<(Lesson Lesson, Course Course)> lessons, List<Issue> issues)
    {
        var level = rule.Required ? IssueLevel.Conflict : IssueLevel.Wish;
        var broken = new List<(Lesson Lesson, Course Course)>();
        var own = rule.Target == TargetKind.Resource
            ? lessons.Where(x => x.Lesson.ResourceId == rule.TargetId).ToList()
            : lessons.Where(x => problem.Applies(rule, x.Course)).ToList();
        switch (rule.Kind)
        {
            case RuleKind.Avoid or RuleKind.Only:
                broken.AddRange(own.Where(x => !rule.Allows(x.Lesson.Slot)));
                break;
            case RuleKind.MaxPerDay when rule.Target == TargetKind.Subject:
                broken.AddRange(own.GroupBy(x => (x.Course.AssignmentId, WeekGrid.Day(x.Lesson.Slot))).Where(day => day.Count() > rule.Count).Select(day => day.Last()));
                break;
            case RuleKind.MaxPerDay:
                foreach (var teacher in own.GroupBy(x => x.Course.TeacherId))
                {
                    var mask = teacher.Aggregate(problem.BusyOf(teacher.Key), (bits, x) => bits | 1L << x.Lesson.Slot);
                    broken.AddRange(teacher.GroupBy(x => WeekGrid.Day(x.Lesson.Slot)).Where(day => TimetableProblem.CountOn(mask, day.Key) > rule.Count).Select(day => day.Last()));
                }
                break;
            case RuleKind.Spread:
                broken.AddRange(own.GroupBy(x => (x.Course.AssignmentId, WeekGrid.Day(x.Lesson.Slot))).Where(day => day.Count() > problem.FairPerDay(day.First().Course)).Select(day => day.Last()));
                break;
            case RuleKind.NoConsecutive when rule.Count is { } most:
                foreach (var teacher in own.GroupBy(x => x.Course.TeacherId))
                    broken.AddRange(teacher.Where(x => RunEndingAt(problem, teacher.Aggregate(problem.BusyOf(teacher.Key), (bits, y) => bits | 1L << y.Lesson.Slot), x.Lesson.Slot) > most));
                break;
            case RuleKind.NoConsecutive:
                broken.AddRange(own.Where(x => own.Any(y => y.Course.AssignmentId == x.Course.AssignmentId && problem.Facts.Week.Follows(y.Lesson.Slot, x.Lesson.Slot))));
                break;
        }
        // One line for a rule, however many lessons break it. The first places are named.
        if (broken.Count == 0) return;
        var places = string.Join(Say("، ", "; "), broken.Take(3).Select(x => $"{problem.Facts.Sections[x.Course.SectionId].Name} {WeekGrid.SlotName(x.Lesson.Slot)}"));
        issues.Add(new("Rule", level, $"{PlanRules.Describe(rule, problem.Facts)}. {Say($"لم تتحقق في {broken.Count}: ", $"Not met in {broken.Count}: ")}{places}", broken[0].Course.SectionId, broken[0].Course.TeacherId, broken[0].Lesson.Slot, broken[0].Course.AssignmentId));
    }

    private static int RunEndingAt(TimetableProblem problem, long mask, int slot)
    {
        var length = 1;
        while (slot > 0 && problem.Facts.Week.Follows(slot - 1, slot) && WeekGrid.Has(mask, slot - 1)) { slot--; length++; }
        return length;
    }

    public static TimetableQuality Measure(TimetableProblem problem, IReadOnlyList<Lesson> lessons)
    {
        var known = lessons.Where(lesson => problem.ById.ContainsKey(lesson.AssignmentId)).Select(lesson => (Lesson: lesson, Course: problem.ById[lesson.AssignmentId])).ToList();
        var teachers = known.GroupBy(x => x.Course.TeacherId).Sum(own => Gaps(own.Aggregate(problem.BusyOf(own.Key), (bits, x) => bits | 1L << x.Lesson.Slot), problem.Facts.Week, fromFirst: false));
        var classes = known.GroupBy(x => x.Course.SectionId).Sum(own => Gaps(own.Aggregate(0L, (bits, x) => bits | 1L << x.Lesson.Slot), problem.Facts.Week, fromFirst: true));
        var days = known.GroupBy(x => (x.Course.AssignmentId, WeekGrid.Day(x.Lesson.Slot))).ToList();
        return new(known.Count, problem.TotalPeriods, teachers, classes,
            days.Sum(day => Math.Max(0, day.Count() - problem.FairPerDay(day.First().Course))),
            days.Sum(day => day.Count(x => day.Any(y => problem.Facts.Week.Follows(y.Lesson.Slot, x.Lesson.Slot)))),
            Check(problem, lessons).Count(issue => issue.Level == IssueLevel.Wish));
    }

    /// <summary>Empty open periods that are followed by a lesson on the same day. For a teacher only those after the first lesson count.</summary>
    private static int Gaps(long mask, SchoolWeek week, bool fromFirst)
    {
        var gaps = 0;
        for (var day = 0; day < WeekGrid.Days; day++)
        {
            var open = week.OpenOn(day).ToList();
            var first = open.FindIndex(slot => WeekGrid.Has(mask, slot));
            var last = open.FindLastIndex(slot => WeekGrid.Has(mask, slot));
            if (last < 0) continue;
            gaps += open.Skip(fromFirst ? 0 : first).Take(last - (fromFirst ? 0 : first)).Count(slot => !WeekGrid.Has(mask, slot));
        }
        return gaps;
    }

    internal static string Label(SchoolFacts facts, Course course) => $"{facts.Subjects.GetValueOrDefault(course.SubjectId)?.Name} · {facts.Sections.GetValueOrDefault(course.SectionId)?.Name}";
    private static string Say(string arabic, string english) => ServerText.Say(arabic, english);
}
