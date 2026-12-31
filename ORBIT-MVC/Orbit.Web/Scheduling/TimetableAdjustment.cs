using Orbit.Web.Data;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Scheduling;

/// <summary>
/// Makes a revised proposal from a timetable and new unavailable periods. Everything else stays: assignments, weekly periods, workloads and locked lessons are
/// given, and as few lessons as possible move. The timetable that it started from is never written.
/// </summary>
public static class TimetableAdjustment
{
    private sealed record Current(List<Guid> Sections, List<Lesson> Lessons, Dictionary<Guid, long> Away, Dictionary<Guid, Guid?[]>? Base, List<Lesson> Origin);

    public static async Task<JobState> RunAsync(SchedulingJob job, GenerateRequest request, SchedulingStore store, SchoolFacts facts, CancellationToken ct)
    {
        job.State = JobState.Validating;
        var plan = request.PlanId is { } id ? await store.PlanAsync(job.SchoolId, job.YearId, id, ct) : await store.LastDecidedTimetableAsync(job.SchoolId, job.YearId, ct);
        var now = Of(plan, facts);
        var away = now.Away.ToDictionary();
        foreach (var (teacher, mask) in request.Away ?? new Dictionary<Guid, long>()) away[teacher] = away.GetValueOrDefault(teacher) | mask;

        var problem = TimetableProblem.Build(facts.WeeklyTimetable(away), now.Sections, [.. now.Lessons.Where(lesson => lesson.Locked)], now.Lessons);
        List<Issue> issues = now.Lessons.Count == 0 ? [new("NoTimetable", IssueLevel.Incomplete, Say("لا يوجد جدول لتعديله. أنشئ الجدول أولًا.", "There is no timetable to change. Generate one first."))] : [.. Surplus(problem, now.Lessons)];
        if (issues.Count == 0) issues = [.. TimetableReadiness.Check(problem).Where(issue => issue.Level != IssueLevel.Wish)];
        if (issues.Count > 0) return Refuse(job, issues, ResultExplanation.OfNotReady(issues));

        job.State = JobState.Searching;
        var result = TimetableSolver.Adjust(problem, TimeSpan.FromSeconds(job.LimitSeconds), progress => job.Progress = progress, ct);
        if (!result.Found)
            return Refuse(job, [result.Proven ? SmartGeneration.NoSolution : SmartGeneration.SearchLimit], result.Proven ? ResultExplanation.OfImpossible(problem, SmartGeneration.FitsWithoutAbsences(problem, ct)) : ResultExplanation.OfSearchLimit(problem));

        // Ordinary code proves the result against the school as it is at this moment, before anything is stored.
        job.State = JobState.Verifying;
        var check = TimetableProblem.Build((await store.ReadAsync(job.SchoolId, job.YearId, ct)).WeeklyTimetable(away), now.Sections, problem.Locked, now.Lessons);
        var findings = PlanEditor.IssuesOf(check, result.Lessons).Where(issue => issue.Level != IssueLevel.Wish).ToList();
        if (!problem.Courses.SequenceEqual(check.Courses) || result.Lessons.Count != check.TotalPeriods || problem.Locked.Any(locked => !result.Lessons.Any(l => l.Locked && l.AssignmentId == locked.AssignmentId && l.Slot == locked.Slot)))
            findings.Add(new("Changed", IssueLevel.Conflict, Say("تغيّرت بيانات المدرسة أثناء البحث. حاول مرة أخرى.", "The school's data changed during the search. Try again.")));
        if (findings.Count > 0) return Refuse(job, findings, ResultExplanation.OfNotReady(findings, searched: true));

        job.State = JobState.Saving;
        var content = new TimetableContent(now.Sections, [.. result.Lessons], now.Origin, now.Base ?? await store.RevisionsAsync(job.SchoolId, job.YearId, now.Sections, ct), false, []) { WeeklyOnly = true, Away = away };
        job.PlanId = await store.AddPlanAsync(job.SchoolId, job.YearId, job.UserId, job.Kind, content, ct);
        return JobState.Done;
    }

    /// <summary>An open proposal is the timetable that is being worked on. After a decision, and without a proposal, it is the saved timetable of today.</summary>
    private static Current Of(SchedulingPlan? plan, SchoolFacts facts)
    {
        var content = plan is null ? null : SchedulingStore.Content<TimetableContent>(plan) is { WeeklyOnly: true } own ? own : null;
        if (content is not null && plan!.Status == SchedulingPlan.Draft) return new(content.Sections, [.. content.Lessons.Select(lesson => lesson with { ResourceId = null })], content.Away, content.Base,
            // The rules of earlier instructions are listed with the new one, so their moves are too: all are counted from the timetable before the first instruction.
            content.Away.Count > 0 ? content.Before : content.Lessons);

        var locked = content?.Lessons.Where(lesson => lesson.Locked).Select(lesson => (lesson.AssignmentId, lesson.Slot)).ToHashSet() ?? [];
        var saved = facts.Sections.Keys.Order().SelectMany(facts.CurrentLessons).ToList();
        // What an earlier instruction kept free stays free, unless the school has placed a lesson there since.
        var away = content?.Away.ToDictionary(row => row.Key, row => row.Value & ~saved.Where(lesson => lesson.TeacherId == row.Key).Aggregate(0L, (mask, lesson) => mask | 1L << lesson.Slot)) ?? [];
        List<Lesson> lessons = [.. saved.Select(lesson => new Lesson(lesson.AssignmentId, lesson.Slot, locked.Contains((lesson.AssignmentId, lesson.Slot))))];
        return new([.. saved.Select(lesson => lesson.SectionId).Distinct()], lessons, away, null, lessons);
    }

    /// <summary>Lessons that the weekly periods no longer ask for. The solver would leave them out, and an instruction about a teacher's time must never do that.</summary>
    private static IEnumerable<Issue> Surplus(TimetableProblem problem, List<Lesson> lessons) => lessons.GroupBy(lesson => lesson.AssignmentId)
        .Select(own => (Course: problem.ById.GetValueOrDefault(own.Key), Placed: own.Count())).Where(row => row.Course is null || row.Placed > row.Course.Periods).Take(6)
        .Select(row => new Issue("Surplus", IssueLevel.Conflict, row.Course is null
            ? Say("في الجدول الحالي حصص لم يعد لها إسناد أو نصاب أسبوعي. أنشئ الجدول من جديد أولًا.", "The current timetable has lessons that no longer have an assignment or weekly periods. Generate the timetable again first.")
            : Say($"{TimetableCheck.Label(problem.Facts, row.Course)}: في الجدول {row.Placed} حصص، والنصاب {row.Course.Periods}. راجع الأنصبة أولًا.", $"{TimetableCheck.Label(problem.Facts, row.Course)}: the timetable has {row.Placed} lessons, but {row.Course.Periods} are required. Review the weekly periods first.")))
        .DistinctBy(issue => issue.Text);

    private static JobState Refuse(SchedulingJob job, List<Issue> issues, ResultExplanation why)
    {
        var unchanged = Say("الجدول الحالي لم يتغير، ولم تُنشأ مسودة.", "The current timetable is unchanged, and no proposal was made.");
        (job.Issues, job.Explanation) = (issues, why with
        {
            Title = why.Kind == ResultKind.SearchLimit ? why.Title : Say("لا يمكن تنفيذ هذا التعديل", "This change is not possible"),
            Facts = [.. why.Facts, unchanged],
            Steps = why.Kind == ResultKind.NotReady ? [Say("غيّر التعليمات أو عالج السبب أعلاه، ثم حاول مرة أخرى.", "Change the instruction or resolve the reason above, then try again.")] : why.Steps
        });
        return JobState.Blocked;
    }
}
