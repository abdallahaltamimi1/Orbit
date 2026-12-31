using Microsoft.AspNetCore.Mvc;
using Orbit.Web.Data;
using Orbit.Web.Scheduling;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    private static readonly SemaphoreSlim Regeneration = new(1);

    [HttpPost(Planned + "/plans/{id:guid}/review/{actionName}")]
    public async Task<IActionResult> ReviewDraft(Guid schoolId, Guid yearId, Guid id, string actionName,
        [FromBody] DraftEdit edit, [FromServices] SchedulingStore store, [FromServices] SchedulingRunner runner, CancellationToken ct)
    {
        if (edit is null || !ModelState.IsValid) return BadRequest();
        if (actionName == "save")
            return await Changing(schoolId, yearId, _ => DraftReview.SaveAsync(db, store, schoolId, yearId, id, edit, ct), ct,
                () => ShowPlan(schoolId, yearId, id, store, ct));
        var (year, refused) = await Reading(schoolId, yearId, ct);
        if (year is null) return refused!;
        if (year.Status == "Archived") return Answer(ReadOnly());
        var plan = await store.PlanAsync(schoolId, yearId, id, ct);
        if (plan is null) return NotFound();
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        var check = DraftReview.Validate(plan, facts, edit, out var candidate, actionName == "regenerate");
        if (!check.Done) return Answer(check);
        if (actionName == "regenerate")
        {
            if (!await Regeneration.WaitAsync(0, ct)) return Answer(new(409, Say("إعادة الإنشاء جارية.", "Regeneration already in progress.")));
            try
            {
                var result = DraftReview.Regenerate(facts, candidate!, runner.Options.Seconds, ct);
                if (!result.Outcome.Done) return Answer(result.Outcome);
                candidate = candidate! with { Lessons = result.Lessons! };
            }
            finally { Regeneration.Release(); }
        }
        else if (actionName != "validate") return NotFound();
        var problem = PlanEditor.ProblemOf(facts, candidate!);
        return Data(new { candidate!.Lessons, quality = TimetableCheck.Measure(problem, candidate.Lessons),
            issues = PlanEditor.IssuesOf(problem, candidate.Lessons) });
    }
}
