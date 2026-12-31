using System.Numerics;

namespace Orbit.Web.Scheduling;

/// <summary>
/// What can be known before the solver runs, by counting. These answers are exact and name the cause ("needs 28 periods but is free in 24"), which a
/// solver cannot do. Blocking findings stop a generation.
/// </summary>
public static class TimetableReadiness
{
    public static List<Issue> Check(TimetableProblem problem)
    {
        var (facts, issues) = (problem.Facts, new List<Issue>());
        if (problem.Sections.Count == 0) issues.Add(new("NoSections", IssueLevel.Conflict, Say("اختر شعبة واحدة على الأقل.", "Choose at least one class.")));

        foreach (var need in facts.Needs.Values.Where(n => n.Periods > 0 && problem.Sections.Contains(n.SectionId)))
            if (!facts.Assignments.Values.Any(a => a.SectionId == need.SectionId && a.SubjectId == need.SubjectId)) issues.Add(TimetableCheck.NoTeacher(facts, need));
        foreach (var assignment in facts.Assignments.Values.Where(a => problem.Sections.Contains(a.SectionId) && !problem.ById.ContainsKey(a.Id)))
            if (!facts.Needs.ContainsKey((assignment.SectionId, assignment.SubjectId)))
                issues.Add(new("NoRequirement", IssueLevel.Incomplete, Say(
                    $"{facts.Subjects.GetValueOrDefault(assignment.SubjectId)?.Name} · {facts.Sections[assignment.SectionId].Name}: عدد الحصص الأسبوعية غير محدد.",
                    $"{facts.Subjects.GetValueOrDefault(assignment.SubjectId)?.Name} · {facts.Sections[assignment.SectionId].Name}: the weekly periods are not set."), assignment.SectionId, assignment.TeacherId, AssignmentId: assignment.Id, SubjectId: assignment.SubjectId));
        foreach (var section in problem.Sections.Where(id => problem.Courses.All(c => c.SectionId != id) && !issues.Any(i => i.SectionId == id)))
            issues.Add(new("EmptySection", IssueLevel.Incomplete, Say($"{facts.Sections[section].Name}: لا توجد مواد أو حصص أسبوعية.", $"{facts.Sections[section].Name}: no subjects or weekly periods."), section));

        foreach (var own in problem.Courses.GroupBy(c => c.SectionId))
            if (own.Sum(c => c.Periods) is var total && total > facts.Week.OpenCount)
                issues.Add(new("SectionFull", IssueLevel.Conflict, Say(
                    $"{facts.Sections[own.Key].Name}: المطلوب {total} حصة، والأسبوع فيه {facts.Week.OpenCount} فقط.",
                    $"{facts.Sections[own.Key].Name}: {total} periods are required, but the week has only {facts.Week.OpenCount}."), own.Key));

        foreach (var own in problem.Courses.GroupBy(c => c.TeacherId)) CheckTeacher(problem, own.Key, own.Sum(c => c.Periods), issues);
        foreach (var course in problem.Courses) CheckCourse(problem, course, issues);
        foreach (var room in problem.Courses.Where(c => c.ResourceId is not null).GroupBy(c => c.ResourceId!.Value)) CheckRoom(problem, room.Key, room.Sum(c => c.ResourcePeriods), issues);

        // Locked lessons are given, so a conflict among them can never be solved by moving something else.
        issues.AddRange(TimetableCheck.Check(problem, problem.Locked).Where(issue => issue.Level == IssueLevel.Conflict)
            .Select(issue => issue with { Text = Say("حصص مثبتة: ", "Locked lessons: ") + issue.Text }));
        return issues;
    }

    private static void CheckTeacher(TimetableProblem problem, Guid id, int periods, List<Issue> issues)
    {
        if (problem.Facts.Teachers.GetValueOrDefault(id) is not { Active: true } teacher)
        {
            issues.Add(new("InactiveTeacher", IssueLevel.Conflict, Say($"{problem.Facts.Teachers.GetValueOrDefault(id)?.Name}: المعلم غير نشط في المدرسة.", $"{problem.Facts.Teachers.GetValueOrDefault(id)?.Name}: the teacher is not active in the school."), TeacherId: id));
            return;
        }
        var busy = problem.BusyOf(id);
        var total = periods + BitOperations.PopCount((ulong)busy);
        if (teacher.MaxPerWeek is { } limit && total > limit)
            issues.Add(new("TeacherWeek", IssueLevel.Conflict, Say(
                $"{teacher.Name}: {total} حصة مسندة، والنصاب {limit}. عدّل النصاب أو أعد توزيع الشعب.",
                $"{teacher.Name}: {total} periods are assigned, the workload is {limit}. Change the workload or share out the classes again."), TeacherId: id));

        long free = 0;
        foreach (var slot in WeekGrid.List(problem.Facts.Week.Open & ~teacher.Unavailable & ~busy))
            if (problem.Rules.Where(r => r.Required && problem.Facts.TeachersOf(r)?.Contains(id) == true).All(r => r.Allows(slot))) free |= 1L << slot;
        var available = Enumerable.Range(0, WeekGrid.Days).Sum(day => Math.Min(TimetableProblem.CountOn(free, day), Math.Max(0, (teacher.MaxPerDay ?? 7) - TimetableProblem.CountOn(busy, day))));
        if (periods > available)
            issues.Add(new("TeacherFull", IssueLevel.Conflict, Say(
                $"{teacher.Name}: يحتاج {periods} حصة، والمتاح له {available} بعد أوقات عدم التوفر والحد اليومي والقواعد الإلزامية.",
                $"{teacher.Name}: needs {periods} periods, but only {available} are free after unavailable times, the daily limit and mandatory rules."), TeacherId: id));
    }

    private static void CheckCourse(TimetableProblem problem, Course course, List<Issue> issues)
    {
        var rules = problem.Rules.Where(r => r.Required && problem.Applies(r, course)).ToList();
        var most = rules.Where(r => r.Kind == RuleKind.MaxPerDay && r.Target == TargetKind.Subject).Select(r => r.Count!.Value).Append(course.MaxPerDay ?? 7).Min();
        var teacher = problem.Facts.Teachers.GetValueOrDefault(course.TeacherId);
        var free = problem.Facts.Week.Open & ~(teacher?.Unavailable ?? 0) & ~problem.BusyOf(course.TeacherId);
        var possible = Enumerable.Range(0, WeekGrid.Days).Sum(day => Math.Min(most, problem.Facts.Week.OpenOn(day).Count(slot => WeekGrid.Has(free, slot) && rules.All(r => r.Allows(slot)))));
        if (course.Periods <= possible) return;
        var because = rules.Count == 0 ? "" : Say(" القواعد: ", " Rules: ") + string.Join(Say("؛ ", "; "), rules.Take(3).Select(r => PlanRules.Describe(r, problem.Facts)));
        issues.Add(new("CourseFull", IssueLevel.Conflict, Say(
            $"{TimetableCheck.Label(problem.Facts, course)}: المطلوب {course.Periods} حصص، والممكن {possible} فقط.{because}",
            $"{TimetableCheck.Label(problem.Facts, course)}: {course.Periods} lessons are required, but only {possible} are possible.{because}"), course.SectionId, course.TeacherId, AssignmentId: course.AssignmentId, SubjectId: course.SubjectId));
    }

    private static void CheckRoom(TimetableProblem problem, Guid id, int periods, List<Issue> issues)
    {
        if (!problem.Facts.Resources.TryGetValue(id, out var room)) return;
        var rules = problem.Rules.Where(r => r.Required && r.Target == TargetKind.Resource && r.TargetId == id).ToList();
        var places = WeekGrid.List(problem.Facts.Week.Open).Where(slot => rules.All(r => r.Allows(slot))).Sum(slot => Math.Max(0, room.Capacity - problem.RoomUse.GetValueOrDefault((id, slot))));
        if (periods > places)
            issues.Add(new("RoomFull", IssueLevel.Conflict, Say(
                $"{room.Name}: المطلوب {periods} حصة، والمتاح {places}. زد السعة أو عدد الأيام أو قلّل حصص القاعة.",
                $"{room.Name}: {periods} periods are required, but {places} are free. Allow more days, more classes at once, or fewer periods in this room.")));
    }

    private static string Say(string arabic, string english) => ServerText.Say(arabic, english);
}
