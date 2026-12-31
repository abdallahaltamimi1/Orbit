using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Scheduling;

/// <summary>What happened to a request. Status is the HTTP status; Issues are the findings that stopped it.</summary>
public sealed record PlanOutcome(int Status, string? Message = null, IReadOnlyList<Issue>? Issues = null, string? Code = null)
{
    public static readonly PlanOutcome Ok = new(200);
    public bool Done => Status == 200;
}

public sealed record MoveInput(string? Version, Guid AssignmentId, int? From, int? To);
public sealed record LockInput(string? Version, bool Locked, Guid? AssignmentId = null, int? Slot = null, Guid? SectionId = null);
public sealed record AssignInput(string? Version, Guid SectionId, Guid SubjectId, Guid? TeacherId, bool Locked);
/// <param name="AcceptIncomplete">The manager has seen that something is still missing. It never helps with a conflict, and never with publishing.</param>
/// <param name="ReplaceChanged">The manager has seen that a timetable was changed by hand after the proposal was made.</param>
public sealed record DecideInput(string? Version, bool Confirmed, bool Publish = false, bool AcceptIncomplete = false, bool ReplaceChanged = false);

/// <summary>
/// Changes a proposal by hand and carries out the decision about it. The caller holds the transaction with the lock on the school and has checked the
/// permission. Every step reads the school again and runs the check in ordinary code, so nothing that the browser sends is believed.
/// </summary>
public sealed class PlanEditor(OrbitIdentityContext db, SchedulingStore store)
{
    public static string VersionOf(SchedulingPlan plan) => Convert.ToHexString(plan.Version);

    /// <summary>The problem that a stored proposal answers, with the school as it is now.</summary>
    public static TimetableProblem ProblemOf(SchoolFacts facts, TimetableContent content) =>
        TimetableProblem.Build(content.WeeklyOnly ? facts.WeeklyTimetable(content.Away) : facts, content.Sections, [.. content.Lessons.Where(lesson => lesson.Locked)], content.Before);

    /// <summary>All findings about a stored timetable: what is missing in the school's data, and what is wrong with the lessons.</summary>
    public static List<Issue> IssuesOf(TimetableProblem problem, IReadOnlyList<Lesson> lessons) =>
        [.. TimetableReadiness.Check(problem).Where(issue => issue.Level == IssueLevel.Incomplete || issue.Code is "TeacherWeek" or "InactiveTeacher").Concat(TimetableCheck.Check(problem, lessons)).DistinctBy(issue => issue.Text)];

    // ---- Changes by hand ----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Moves a lesson (From and To), places a missing one (To alone) or takes one out (From alone). A lesson that is already in the new place changes
    /// places with it. The change is refused when it would break a mandatory rule that was kept before.
    /// </summary>
    public async Task<PlanOutcome> MoveAsync(Guid schoolId, Guid yearId, Guid planId, MoveInput input, CancellationToken ct)
    {
        var (plan, refused) = await OpenAsync(schoolId, yearId, planId, SchedulingPlan.Timetable, input.Version, ct);
        if (plan is null) return refused!;
        var content = SchedulingStore.Content<TimetableContent>(plan);
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        var problem = ProblemOf(facts, content);
        if (!problem.ById.TryGetValue(input.AssignmentId, out var course) || input.From is null && input.To is null || input.From == input.To || input.To is < 0 or >= WeekGrid.Slots)
            return new(400, Say("لا يمكن نقل هذه الحصة.", "This lesson cannot be moved."));

        var lessons = content.Lessons.ToList();
        var moved = input.From is { } from ? lessons.FirstOrDefault(l => l.AssignmentId == input.AssignmentId && l.Slot == from) : null;
        if (input.From is not null && moved is null) return Changed();
        if (moved is { Locked: true }) return new(409, Say("الحصة مثبتة. ألغِ تثبيتها أولًا.", "The lesson is locked. Unlock it first."), Code: "Locked");
        if (moved is null && lessons.Count(l => l.AssignmentId == course.AssignmentId) >= course.Periods)
            return new(409, Say("اكتمل عدد الحصص الأسبوعية لهذه المادة.", "This subject already has all its weekly periods."), Code: "Complete");
        if (moved is not null) lessons.Remove(moved);
        if (input.To is { } to)
        {
            var there = lessons.FirstOrDefault(l => l.Slot == to && problem.ById.GetValueOrDefault(l.AssignmentId)?.SectionId == course.SectionId);
            if (there is { Locked: true }) return new(409, Say("في هذا الموعد حصة مثبتة.", "There is a locked lesson in this period."), Code: "Locked");
            if (there is not null) lessons.Remove(there);
            // Without an old place the lesson that was there goes back to the list of lessons without a period.
            if (there is not null && moved is not null) lessons.Add(there with { Slot = moved.Slot });
            var roomLeft = course.ResourcePeriods > lessons.Count(l => l.AssignmentId == course.AssignmentId && l.ResourceId is not null);
            lessons.Add(new Lesson(course.AssignmentId, to, false, moved is not null ? moved.ResourceId : roomLeft ? course.ResourceId : null));
        }

        if (content.WeeklyOnly) problem = TimetableProblem.Build(facts.WeeklyTimetable(content.Away), content.Sections);
        if (content.WeeklyOnly && Stopping(IssuesOf(problem, lessons), false) is { } refusedMove) return refusedMove;
        var before = TimetableCheck.Check(problem, content.Lessons).Where(i => i.Level == IssueLevel.Conflict).Select(i => i.Text).ToHashSet();
        var broken = TimetableCheck.Check(problem, lessons).Where(i => i.Level == IssueLevel.Conflict && !before.Contains(i.Text)).ToList();
        if (broken.Count > 0) return new(409, broken[0].Text, broken, "Conflict");
        return await SaveAsync(plan, content with { Lessons = lessons, Proven = false }, ct);
    }

    public async Task<PlanOutcome> LockAsync(Guid schoolId, Guid yearId, Guid planId, LockInput input, CancellationToken ct)
    {
        var (plan, refused) = await OpenAsync(schoolId, yearId, planId, SchedulingPlan.Timetable, input.Version, ct);
        if (plan is null) return refused!;
        var content = SchedulingStore.Content<TimetableContent>(plan);
        var problem = ProblemOf(await store.ReadAsync(schoolId, yearId, ct), content);
        bool Chosen(Lesson lesson) => input.AssignmentId is { } id ? lesson.AssignmentId == id && (input.Slot is null || lesson.Slot == input.Slot) :
            input.SectionId is null || problem.ById.GetValueOrDefault(lesson.AssignmentId)?.SectionId == input.SectionId;
        return await SaveAsync(plan, content with { Lessons = [.. content.Lessons.Select(lesson => Chosen(lesson) ? lesson with { Locked = input.Locked } : lesson)] }, ct);
    }

    /// <summary>Gives a subject of a class to a teacher, or to nobody. The workload and the teacher's subjects are checked here again.</summary>
    public async Task<PlanOutcome> AssignAsync(Guid schoolId, Guid yearId, Guid planId, AssignInput input, CancellationToken ct)
    {
        var (plan, refused) = await OpenAsync(schoolId, yearId, planId, SchedulingPlan.Assignments, input.Version, ct);
        if (plan is null) return refused!;
        var content = SchedulingStore.Content<AssignmentContent>(plan);
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        var at = content.Items.FindIndex(item => item.SectionId == input.SectionId && item.SubjectId == input.SubjectId);
        if (at < 0 || input.TeacherId is { } teacher && !facts.Teachers.ContainsKey(teacher)) return new(400, Say("الاختيار غير موجود في هذا التوزيع.", "The choice is not part of this assignment."));
        var items = content.Items.ToList();
        items[at] = items[at] with { TeacherId = input.TeacherId, Locked = input.Locked && input.TeacherId is not null };
        var before = AssignmentPlan.Check(facts, content.Items).Where(i => i.Level == IssueLevel.Conflict).Select(i => i.Text).ToHashSet();
        var broken = AssignmentPlan.Check(facts, items).Where(i => i.Level == IssueLevel.Conflict && !before.Contains(i.Text)).ToList();
        if (broken.Count > 0) return new(409, broken[0].Text, broken, "Conflict");
        return await SaveAsync(plan, content with { Items = items, Proven = false }, ct);
    }

    // ---- Decisions ----------------------------------------------------------------------------------------------------------------------

    /// <summary>Approves a distribution: it becomes ordinary teaching assignments, the same as those made on the Teachers tab.</summary>
    public async Task<PlanOutcome> ApproveAsync(Guid schoolId, Guid yearId, Guid planId, Guid actor, DecideInput input, CancellationToken ct)
    {
        var (plan, refused) = await OpenAsync(schoolId, yearId, planId, SchedulingPlan.Assignments, input.Version, ct);
        if (plan is null) return refused!;
        if (!input.Confirmed) return NotConfirmed();
        var content = SchedulingStore.Content<AssignmentContent>(plan);
        var issues = AssignmentPlan.Check(await store.ReadAsync(schoolId, yearId, ct), content.Items);
        if (Stopping(issues, input.AcceptIncomplete) is { } stopped) return stopped;
        await store.WriteAssignmentsAsync(schoolId, yearId, content.Items, actor, Say("الجدول الدراسي الذكي", "Smart Timetable"), ct);
        return await DecideAsync(plan, SchedulingPlan.Applied, actor, ct);
    }

    /// <summary>Saves a timetable as the draft of its classes, or publishes it to teachers and students.</summary>
    public async Task<PlanOutcome> ApplyAsync(Guid schoolId, Guid yearId, Guid planId, Guid actor, DecideInput input, bool yearIsActive, CancellationToken ct)
    {
        var (plan, refused) = await OpenAsync(schoolId, yearId, planId, SchedulingPlan.Timetable, input.Version, ct, alsoApplied: input.Publish);
        if (plan is null) return refused!;
        if (!input.Confirmed) return NotConfirmed();
        if (input.Publish && !yearIsActive) return new(409, Say("يمكن النشر في السنة النشطة فقط. احفظ الجدول كمسودة الآن.", "Only the active year can be published. Save the timetable as a draft for now."), Code: "Year");
        var content = SchedulingStore.Content<TimetableContent>(plan);
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        if (content.Sections.Any(id => !facts.Sections.ContainsKey(id))) return Changed();
        var problem = ProblemOf(facts, content);
        if (content.WeeklyOnly)
            problem = TimetableProblem.Build(facts.WeeklyTimetable(content.Away), content.Sections, content.Lessons.Where(l => l.Locked).ToList());
        if (Stopping(IssuesOf(problem, content.Lessons), input.AcceptIncomplete && !input.Publish) is { } stopped) return stopped;

        var now = await store.RevisionsAsync(schoolId, yearId, content.Sections, ct);
        var changed = content.Sections.Where(id => !now[id].SequenceEqual(content.Base.GetValueOrDefault(id) ?? [null, null])).ToList();
        if (changed.Count > 0 && !input.ReplaceChanged)
        {
            var names = string.Join(Say("، ", ", "), changed.Take(5).Select(id => facts.Sections[id].Name));
            return new(409, Say($"تغيّر جدول هذه الشعب يدويًا بعد إنشاء المقترح: {names}. هل تريد استبداله؟ تبقى النسخة السابقة في السجل.",
                $"The timetable of these classes was changed by hand after this proposal was made: {names}. Replace it? The earlier version stays in the history."), Code: "ChangedByHand");
        }
        await store.WriteTimetableAsync(schoolId, yearId, problem, content.Lessons, input.Publish, actor, ct);
        // From now on "changed by hand" means: changed after this decision.
        plan.ContentJson = JsonSerializer.Serialize(content with { Base = await store.RevisionsAsync(schoolId, yearId, content.Sections, ct) }, SchedulingStore.Json);
        return await DecideAsync(plan, input.Publish ? SchedulingPlan.Published : SchedulingPlan.Applied, actor, ct);
    }

    public async Task<PlanOutcome> DiscardAsync(Guid schoolId, Guid yearId, Guid planId, Guid actor, string? version, CancellationToken ct)
    {
        var plan = await store.PlanAsync(schoolId, yearId, planId, ct);
        if (plan is null) return new(404);
        return plan.Status != SchedulingPlan.Draft || VersionOf(plan) != version ? Changed() : await DecideAsync(plan, SchedulingPlan.Discarded, actor, ct);
    }

    // ---- Shared -------------------------------------------------------------------------------------------------------------------------

    private async Task<(SchedulingPlan? Plan, PlanOutcome? Refused)> OpenAsync(Guid schoolId, Guid yearId, Guid planId, string kind, string? version, CancellationToken ct, bool alsoApplied = false)
    {
        var plan = await store.PlanAsync(schoolId, yearId, planId, ct);
        if (plan is null || plan.Kind != kind) return (null, new(404, Say("المقترح غير موجود.", "The proposal does not exist.")));
        var open = plan.Status == SchedulingPlan.Draft || alsoApplied && plan.Status == SchedulingPlan.Applied;
        return !open || VersionOf(plan) != version ? (null, Changed()) : (plan, null);
    }

    private static PlanOutcome? Stopping(List<Issue> issues, bool acceptIncomplete)
    {
        var conflicts = issues.Where(i => i.Level == IssueLevel.Conflict).ToList();
        if (conflicts.Count > 0) return new(409, conflicts[0].Text, conflicts, "Conflict");
        var missing = issues.Where(i => i.Level == IssueLevel.Incomplete).ToList();
        return missing.Count > 0 && !acceptIncomplete ? new(409, missing[0].Text, missing, "Incomplete") : null;
    }

    private async Task<PlanOutcome> SaveAsync<T>(SchedulingPlan plan, T content, CancellationToken ct)
    {
        plan.ContentJson = JsonSerializer.Serialize(content, SchedulingStore.Json);
        await db.SaveChangesAsync(ct);
        return PlanOutcome.Ok;
    }

    private async Task<PlanOutcome> DecideAsync(SchedulingPlan plan, string status, Guid actor, CancellationToken ct)
    {
        (plan.Status, plan.DecidedById, plan.DecidedAt) = (status, actor, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return PlanOutcome.Ok;
    }

    private static PlanOutcome NotConfirmed() => new(400, Say("يلزم تأكيد صريح.", "An explicit confirmation is needed."));
    private static PlanOutcome Changed() => new(409, Say("تغيّر المقترح منذ فتحه. حدّث الصفحة.", "The proposal changed since it was opened. Reload the page."), Code: "Stale");
    private static string Say(string arabic, string english) => ServerText.Say(arabic, english);
}
