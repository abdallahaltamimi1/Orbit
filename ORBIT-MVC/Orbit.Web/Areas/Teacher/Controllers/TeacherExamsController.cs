using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Teacher.Controllers;

[Area("Teacher")]
[Authorize(Roles = "Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("teacher/exams")]
public sealed class TeacherExamsController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    ExamGradeQueries grades) : Controller
{
    private async Task<OrbitUser?> Actor() =>
        (await users.GetUserAsync(User)) is { AccountStatus: "Active", MustChangePassword: false } user ? user : null;

    private IQueryable<ExamAssessment> Mine(Guid userId) =>
        from exam in db.Set<ExamAssessment>()
        join assignment in db.Set<TeachingAssignment>() on exam.AssignmentId equals assignment.Id
        join roster in db.Set<SchoolTeacher>() on exam.SchoolTeacherId equals roster.Id
        join teacher in db.Set<TeacherRecord>() on roster.TeacherId equals teacher.Id
        where teacher.UserId == userId && roster.SchoolId == exam.SchoolId && roster.Status == "Active" &&
            assignment.SchoolId == exam.SchoolId && assignment.AcademicYearId == exam.AcademicYearId &&
            assignment.SectionId == exam.SectionId && assignment.SubjectId == exam.SubjectId &&
            assignment.SchoolTeacherId == exam.SchoolTeacherId && assignment.Status == "Active" &&
            exam.State != "Draft"
        select exam;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await grades.Ready(ct)) return StatusCode(503);
        var exams = await Mine(actor.Id).AsNoTracking().OrderByDescending(x => x.ScheduledAt).ToListAsync(ct);
        return View(exams);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await grades.Ready(ct)) return StatusCode(503);
        var exam = await Mine(actor.Id).AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (exam is null) return NotFound();
        var roster = await grades.Roster(exam).ToListAsync(ct);
        var marks = await db.Set<ExamMark>().AsNoTracking().Where(x => x.AssessmentId == id).ToListAsync(ct);
        return View(new MarkPage(exam, roster, marks));
    }

    [HttpPost("{id:guid}/marks/{enrollmentId:guid}")]
    public async Task<IActionResult> SaveMark(Guid id, Guid enrollmentId, string state,
        decimal? score, string? version, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await grades.Ready(ct)) return StatusCode(503);
        if (state is "Missing" or "Absent") score = null;
        if (!CheckMark(state, score)) return BadRequest(ServerText.Say("الدرجة أو الحالة غير صالحة.", "The mark or status is not valid."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var exam = await Mine(actor.Id).SingleOrDefaultAsync(x => x.Id == id && x.State == "Open", ct);
        if (exam is null) return NotFound();
        if (!await db.Set<AcademicYear>().AnyAsync(x => x.Id == exam.AcademicYearId &&
            x.SchoolId == exam.SchoolId && x.Status == "Active", ct)) return Conflict(Orbit.Web.ServerText.Say("السنة مؤرشفة.", "The year is archived."));
        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK,HOLDLOCK) WHERE Id={exam.SchoolId}
            """).AnyAsync(ct) || !await Mine(actor.Id).AnyAsync(x => x.Id == id && x.State == "Open", ct)) return NotFound();
        if (score > exam.MaximumScore) return this.FieldError(nameof(score), ServerText.Say("الدرجة تتجاوز الحد الأعلى.", "The mark is above the maximum."));
        var student = (await grades.Roster(exam).ToListAsync(ct)).SingleOrDefault(x => x.EnrollmentId == enrollmentId);
        if (student is null) return NotFound();
        var mark = await db.Set<ExamMark>().SingleOrDefaultAsync(x => x.AssessmentId == id && x.EnrollmentId == enrollmentId, ct);
        if ((mark is null ? "" : Convert.ToHexString(mark.Version)) != (version ?? "")) return Conflict(Orbit.Web.ServerText.Say("تغيّرت الدرجة. أعد تحميل الصفحة.", "The mark changed. Reload the page."));
        var now = DateTimeOffset.UtcNow;
        var audit = new ExamMarkAudit { Id = Guid.NewGuid(), ActorId = actor.Id, ChangedAt = now,
            Action = mark is null ? "Created" : "Edited", OldState = mark?.State, OldScore = mark?.Score,
            NewState = state, NewScore = score };
        if (mark is null)
        {
            mark = new ExamMark { Id = Guid.NewGuid(), SchoolId = exam.SchoolId,
                AcademicYearId = exam.AcademicYearId, AssessmentId = id, SectionId = exam.SectionId,
                EnrollmentId = enrollmentId, PlacementId = student.PlacementId };
            db.Add(mark);
        }
        mark.State = state; mark.Score = score; mark.UpdatedById = actor.Id; mark.UpdatedAt = now;
        audit.MarkId = mark.Id;
        audit.Revision = 1 + (await db.Set<ExamMarkAudit>().Where(x => x.MarkId == mark.Id)
            .MaxAsync(x => (int?)x.Revision, ct) ?? 0);
        db.Add(audit);
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Orbit.Web.ServerText.Say("تغيّرت الدرجة. أعد تحميل الصفحة.", "The mark changed. Reload the page.")); }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/submit")]
    public async Task<IActionResult> Submit(Guid id, string version, bool confirmed, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await grades.Ready(ct)) return StatusCode(503);
        if (!confirmed) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var exam = await Mine(actor.Id).SingleOrDefaultAsync(x => x.Id == id && x.State == "Open", ct);
        if (exam is null) return NotFound();
        if (!await db.Set<AcademicYear>().AnyAsync(x => x.Id == exam.AcademicYearId &&
            x.SchoolId == exam.SchoolId && x.Status == "Active", ct)) return Conflict(Orbit.Web.ServerText.Say("السنة مؤرشفة.", "The year is archived."));
        if (Convert.ToHexString(exam.Version) != version) return Conflict();
        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK,HOLDLOCK) WHERE Id={exam.SchoolId}
            """).AnyAsync(ct) || !await Mine(actor.Id).AnyAsync(x => x.Id == id && x.State == "Open", ct)) return NotFound();
        var roster = (await grades.Roster(exam).ToListAsync(ct)).Select(x => x.EnrollmentId).ToList();
        var marks = await db.Set<ExamMark>().Where(x => x.AssessmentId == id).Select(x => x.EnrollmentId).ToListAsync(ct);
        if (roster.Count == 0 || marks.Count != roster.Count || marks.Any(x => !roster.Contains(x)))
            return Conflict(Orbit.Web.ServerText.Say("سجّل حالة صريحة لكل طالب قبل التسليم.", "Record an explicit status for every student before submitting."));
        exam.State = "Submitted"; exam.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/marks/{markId:guid}/correction")]
    public async Task<IActionResult> RequestCorrection(Guid id, Guid markId, string state,
        decimal? score, string reason, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await grades.Ready(ct)) return StatusCode(503);
        if (state is "Missing" or "Absent") score = null;
        var validReason = FormValidation.CheckText(ModelState, nameof(reason), reason, 500);
        if (!CheckMark(state, score) || !validReason) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var exam = await Mine(actor.Id).SingleOrDefaultAsync(x => x.Id == id && x.State == "Published", ct);
        if (exam is null) return NotFound();
        if (!await db.Set<AcademicYear>().AnyAsync(x => x.Id == exam.AcademicYearId &&
            x.SchoolId == exam.SchoolId && x.Status == "Active", ct)) return Conflict(Orbit.Web.ServerText.Say("السنة مؤرشفة.", "The year is archived."));
        if (score > exam.MaximumScore) return this.FieldError(nameof(score), ServerText.Say("الدرجة تتجاوز الحد الأعلى.", "The mark is above the maximum."));
        var mark = await db.Set<ExamMark>().SingleOrDefaultAsync(x => x.Id == markId && x.AssessmentId == id, ct);
        if (mark is null) return NotFound();
        if (await db.Set<ExamMarkCorrection>().AnyAsync(x => x.MarkId == markId && x.State == "Pending", ct)) return Conflict();
        db.Add(new ExamMarkCorrection { Id = Guid.NewGuid(), MarkId = markId, RequestedById = actor.Id,
            RequestedAt = DateTimeOffset.UtcNow, ProposedState = state, ProposedScore = score, Reason = reason.Trim() });
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Details), new { id });
    }

    private bool CheckMark(string state, decimal? score)
    {
        if (ValidMark(state, score)) return true;
        if (state == "Recorded")
            ModelState.AddModelError(nameof(score), ServerText.Say("أدخل درجة غير سالبة بمنزلتين عشريتين على الأكثر.", "Enter a non-negative score with at most two decimal places."));
        else ModelState.AddModelError(nameof(state), FormValidation.Select);
        return false;
    }

    private static bool ValidMark(string state, decimal? score) => state switch
    {
        "Recorded" => score is >= 0 and <= 10000 && decimal.Round(score.Value, 2) == score.Value,
        "Missing" or "Absent" => score is null,
        _ => false
    };

    public sealed record MarkPage(ExamAssessment Assessment, IReadOnlyList<ExamGradeQueries.ExamStudent> Roster,
        IReadOnlyList<ExamMark> Marks);
}
