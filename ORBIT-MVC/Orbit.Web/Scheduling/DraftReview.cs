using System.Text.Json;
using Orbit.Web.Data;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Scheduling;

public sealed record DraftEdit(string Version, List<Lesson> Lessons);

/// <summary>Preview has no writes. Save repeats these checks under the controller's school lock.</summary>
public static class DraftReview
{
    public static PlanOutcome Validate(SchedulingPlan plan, SchoolFacts facts, DraftEdit edit, out TimetableContent? candidate, bool regenerate = false)
    {
        candidate = null;
        if (plan.Status != SchedulingPlan.Draft || plan.Kind != SchedulingPlan.Timetable || PlanEditor.VersionOf(plan) != edit.Version)
            return new(409, Say("تغيّرت المسودة. أعد تحميلها.", "Draft changed. Reload before editing."), Code: "DraftChanged");
        var old = SchedulingStore.Content<TimetableContent>(plan);
        if (!old.WeeklyOnly || edit.Lessons is null || edit.Lessons.Count > old.Sections.Count * WeekGrid.Slots ||
            edit.Lessons.Any(l => l is null || l.Slot is < 0 or >= WeekGrid.Slots || l.ResourceId != null) ||
            old.Sections.Any(id => !facts.Sections.ContainsKey(id)))
            return new(400, Say("بيانات الجدول غير صالحة.", "Invalid timetable data."));
        var positions = edit.Lessons.Select(l => (l.AssignmentId, l.Slot)).ToHashSet();
        if (old.Lessons.Any(l => l.Locked && !positions.Contains((l.AssignmentId, l.Slot))))
            return new(409, Say("احفظ إلغاء التثبيت قبل النقل.", "Save the unlock before moving a previously locked lesson."));
        var updated = old with { Lessons = edit.Lessons, Proven = false };
        var problem = TimetableProblem.Build(facts.WeeklyTimetable(old.Away), old.Sections, edit.Lessons.Where(l => l.Locked).ToList());
        // An outdated unlocked placement may itself be the reason to regenerate.
        // Only the locks become constraints. No submitted placement is persisted here.
        if (regenerate)
        {
            candidate = updated;
            return PlanOutcome.Ok;
        }
        var errors = PlanEditor.IssuesOf(problem, edit.Lessons).Where(i => i.Level != IssueLevel.Wish).ToList();
        if (errors.Count != 0) return new(409, errors[0].Text, errors);
        if (positions.Count != edit.Lessons.Count || problem.TotalPeriods == 0 || problem.TotalPeriods != edit.Lessons.Count)
            return new(409, Say("حصص ناقصة أو مكررة.", "Missing or duplicate lessons."));
        candidate = updated;
        return PlanOutcome.Ok;
    }

    public static async Task<PlanOutcome> SaveAsync(OrbitIdentityContext db, SchedulingStore store, Guid school, Guid year, Guid id, DraftEdit edit, CancellationToken ct)
    {
        var plan = await store.PlanAsync(school, year, id, ct);
        if (plan is null) return new(404);
        var result = Validate(plan, await store.ReadAsync(school, year, ct), edit, out var content);
        if (!result.Done) return result;
        plan.ContentJson = JsonSerializer.Serialize(content, SchedulingStore.Json);
        await db.SaveChangesAsync(ct);
        return result;
    }

    public static (PlanOutcome Outcome, List<Lesson>? Lessons) Regenerate(SchoolFacts facts, TimetableContent original, int seconds, CancellationToken ct)
    {
        var locked = original.Lessons.Where(l => l.Locked).ToList();
        var problem = TimetableProblem.Build(facts.WeeklyTimetable(original.Away), original.Sections, locked);
        var errors = TimetableReadiness.Check(problem);
        if (errors.Count > 0) return (new(409, errors[0].Text, errors), null);
        var result = TimetableSolver.Complete(problem, TimeSpan.FromSeconds(seconds), null, ct);
        if (!result.Found)
        {
            var context = string.Join(" · ", locked.Where(l => problem.ById.ContainsKey(l.AssignmentId)).Take(6).Select(l =>
            {
                var c = problem.ById[l.AssignmentId];
                return $"{facts.Sections[c.SectionId].Name} / {facts.Teachers[c.TeacherId].Name} / {WeekGrid.SlotName(l.Slot)}";
            }));
            return (result.Proven
                ? new(409, Say("لا يوجد توزيع كامل مع التثبيت الحالي. راجع الحصص المثبتة ", "No complete placement with the current constraints. Review locks ") + context, Code: SmartGeneration.NoSolution.Code)
                : new(409, Say("توقف البحث قبل إيجاد جدول كامل. هذا ليس تعارضًا في البيانات، والمسودة لم تتغير.", "The search stopped before it found a complete timetable. This is not a conflict in the data, and the draft is unchanged."), Code: SmartGeneration.SearchLimit.Code), null);
        }
        var issues = PlanEditor.IssuesOf(problem, result.Lessons).Where(i => i.Level != IssueLevel.Wish).ToList();
        if (issues.Count > 0) return (new(409, issues[0].Text, issues), null);
        if (locked.Except(result.Lessons).Any() || result.Lessons.Count != problem.TotalPeriods)
            return (new(409, Say("تعذّر الحفاظ على التثبيت.", "Cannot preserve all locked lessons.")), null);
        return (PlanOutcome.Ok, [.. result.Lessons]);
    }
}
