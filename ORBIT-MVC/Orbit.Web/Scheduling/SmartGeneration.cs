using static Orbit.Web.ServerText;

namespace Orbit.Web.Scheduling;

/// <summary>One school-wide run. No old lesson counts, optional rules or partial results.</summary>
public static class SmartGeneration
{
    public static Issue NoSolution => new("NoSolution", IssueLevel.Conflict, Say(
        "لا يوجد جدول كامل ممكن بهذه البيانات: لا يمكن وضع جميع الحصص المطلوبة دون تعارض. راجع الأنصبة وإسناد المعلمين وأوقات عدم توفرهم وفترات الأسبوع المفتوحة.",
        "No complete timetable is possible with this data: the required lessons cannot all be placed without a clash. Review the weekly periods, the teachers' classes and unavailable periods, and the open periods of the week."));
    public static Issue SearchLimit => new(nameof(SearchLimit), IssueLevel.Incomplete, Say(
        "توقف البحث قبل إيجاد جدول كامل. هذا لا يعني وجود تعارض في بيانات المدرسة. لم تُحفظ مسودة ولم يتغير شيء.",
        "The search stopped before it found a complete timetable. This does not mean that the school's data has a conflict. No draft was saved and nothing changed."));

    public static async Task<JobState> RunAsync(SchedulingJob job, SchedulingStore store, SchoolFacts source, CancellationToken ct)
    {
        job.State = JobState.Validating;
        var facts = source.WeeklyTimetable();
        var sections = facts.Sections.Keys.Order().ToList();
        var problem = TimetableProblem.Build(facts, sections);
        var issues = TimetableReadiness.Check(problem);
        if (issues.Count != 0 || problem.TotalPeriods == 0)
        {
            if (issues.Count == 0) issues.Add(new("NoPeriods", IssueLevel.Incomplete,
                Say("لا توجد حصص مطلوبة. حدّد الأنصبة أولاً.", "No periods are required. Set weekly workloads first.")));
            job.Issues = issues;
            job.Explanation = ResultExplanation.OfNotReady(issues);
            return JobState.Blocked;
        }
        var revisions = await store.RevisionsAsync(job.SchoolId, job.YearId, sections, ct);
        job.State = JobState.Searching;
        var result = TimetableSolver.Complete(problem, TimeSpan.FromSeconds(job.LimitSeconds), p => job.Progress = p, ct);
        if (!result.Found)
        {
            // Two different answers: the solver proved that the data cannot fit, or it stopped before it knew. Only the first is a conflict of the school.
            job.Issues = [result.Proven ? NoSolution : SearchLimit];
            job.Explanation = result.Proven ? ResultExplanation.OfImpossible(problem, FitsWithoutAbsences(problem, ct)) : ResultExplanation.OfSearchLimit(problem);
            return JobState.Blocked;
        }
        job.State = JobState.Verifying;
        var current = await store.ReadAsync(job.SchoolId, job.YearId, ct);
        var check = TimetableProblem.Build(current.WeeklyTimetable(), current.Sections.Keys.ToList());
        var findings = PlanEditor.IssuesOf(check, result.Lessons).Where(i => i.Level != IssueLevel.Wish).ToList();
        if (!sections.SequenceEqual(current.Sections.Keys.Order()) || !problem.Courses.SequenceEqual(check.Courses) ||
            result.Lessons.Count != check.TotalPeriods)
            findings.Add(new("Changed", IssueLevel.Conflict, Say("تغيّرت البيانات. راجع الأنصبة وأعد الإنشاء.", "School data changed. Review workloads and generate again.")));
        if (findings.Count > 0) { (job.Issues, job.Explanation) = (findings, ResultExplanation.OfNotReady(findings, searched: true)); return JobState.Blocked; }
        job.State = JobState.Saving;
        var before = sections.SelectMany(facts.CurrentLessons).Where(l => problem.ById.ContainsKey(l.AssignmentId))
            .Select(l => new Lesson(l.AssignmentId, l.Slot)).ToList();
        var content = new TimetableContent(sections, [.. result.Lessons], before, revisions, result.Proven, []) { WeeklyOnly = true };
        job.PlanId = await store.AddPlanAsync(job.SchoolId, job.YearId, job.UserId, job.Kind, content, ct);
        return JobState.Done;
    }

    /// <summary>Whether the unavailable periods alone are the reason that nothing fits. The answer only explains; no timetable of this question is ever used.</summary>
    public static bool? FitsWithoutAbsences(TimetableProblem problem, CancellationToken ct)
    {
        if (problem.Courses.All(course => problem.Facts.Teachers[course.TeacherId].Unavailable == 0)) return null;
        return TimetableSolver.CanPlace(TimetableProblem.Build(problem.Facts.AlwaysAvailable(), problem.Sections, problem.Locked), TimeSpan.FromSeconds(10), ct);
    }
}
