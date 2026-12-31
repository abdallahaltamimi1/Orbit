using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class ExamGradesController
{
    [HttpPost("assessments")]
    public async Task<IActionResult> CreateAssessment(Guid schoolId, Guid yearId, byte semester,
        Guid assignmentId, Guid categoryId, string title, decimal maximumScore, DateOnly scheduledDate, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        if (semester is not (1 or 2) || string.IsNullOrWhiteSpace(title) || title.Trim().Length > 160 ||
            maximumScore <= 0 || maximumScore > 10000 || decimal.Round(maximumScore, 2) != maximumScore)
            return BadRequest(Orbit.Web.ServerText.Say("بيانات الامتحان غير صالحة.", "The exam details are not valid."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(schoolId, ct)) return Forbid();
        var year = await db.Set<AcademicYear>().SingleOrDefaultAsync(row => row.SchoolId == schoolId &&
            row.Id == yearId && row.Status == "Active", ct);
        if (year is null || scheduledDate < year.StartDate || scheduledDate > year.EndDate) return BadRequest(Orbit.Web.ServerText.Say("تاريخ الامتحان خارج السنة النشطة.", "The exam date is outside the active year."));
        var assignment = await (from row in db.Set<TeachingAssignment>()
                                join section in db.Set<Section>() on row.SectionId equals section.Id
                                join subject in db.Set<SchoolSubject>() on row.SubjectId equals subject.Id
                                join roster in db.Set<SchoolTeacher>() on row.SchoolTeacherId equals roster.Id
                                where row.Id == assignmentId && row.SchoolId == schoolId &&
                                    row.AcademicYearId == yearId && row.Status == "Active" &&
                                    section.SchoolId == schoolId && section.AcademicYearId == yearId &&
                                    section.Status == "Active" && subject.SchoolId == schoolId &&
                                    subject.Status == "Active" && roster.SchoolId == schoolId && roster.Status == "Active"
                                select row).SingleOrDefaultAsync(ct);
        if (assignment is null) return NotFound();
        var policy = await db.Set<GradingPolicy>().Where(row => row.SchoolId == schoolId &&
            row.AcademicYearId == yearId && row.SemesterNumber == semester && row.State == "Active")
            .OrderByDescending(row => row.VersionNumber).FirstOrDefaultAsync(ct);
        if (policy is null || !await db.Set<GradingCategory>().AnyAsync(row => row.Id == categoryId &&
            row.PolicyId == policy.Id, ct)) return BadRequest(Orbit.Web.ServerText.Say("اختر فئة من السياسة النشطة.", "Choose a category from the active policy."));
        var now = DateTimeOffset.UtcNow;
        var assessment = new ExamAssessment
        {
            Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId, SemesterNumber = semester,
            SectionId = assignment.SectionId, SubjectId = assignment.SubjectId, AssignmentId = assignment.Id,
            SchoolTeacherId = assignment.SchoolTeacherId, PolicyId = policy.Id, CategoryId = categoryId,
            Title = title.Trim(), MaximumScore = maximumScore,
            // Exam dates are stored as a fixed UTC noon instant for dated-placement checks.
            ScheduledAt = DateTime.SpecifyKind(scheduledDate.ToDateTime(new TimeOnly(12, 0)), DateTimeKind.Utc),
            CreatedById = Guid.Parse(users.GetUserId(User)!), CreatedAt = now, UpdatedAt = now
        };
        db.Add(assessment);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Assessment), new { schoolId, id = assessment.Id });
    }

    [HttpGet("assessments/{id:guid}")]
    public async Task<IActionResult> Assessment(Guid schoolId, Guid id, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        if (!await Ready(ct)) return Unavailable();
        var assessment = await db.Set<ExamAssessment>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == id && row.SchoolId == schoolId, ct);
        if (assessment is null) return NotFound();
        var roster = await grades.Roster(assessment).ToListAsync(ct);
        var marks = await db.Set<ExamMark>().AsNoTracking().Where(row => row.AssessmentId == id).ToListAsync(ct);
        var corrections = await (from request in db.Set<ExamMarkCorrection>().AsNoTracking()
                                 join mark in db.Set<ExamMark>().AsNoTracking() on request.MarkId equals mark.Id
                                 where mark.AssessmentId == id && request.State == "Pending"
                                 select request).ToListAsync(ct);
        return View(new AssessmentPage(assessment, roster, marks, corrections));
    }

    [HttpPost("assessments/{id:guid}/open")]
    public async Task<IActionResult> OpenAssessment(Guid schoolId, Guid id, string version, bool confirmed, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        if (!confirmed) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(schoolId, ct)) return Forbid();
        var row = await db.Set<ExamAssessment>().SingleOrDefaultAsync(x => x.Id == id && x.SchoolId == schoolId && x.State == "Draft", ct);
        if (row is null) return NotFound();
        if (Convert.ToHexString(row.Version) != version) return Conflict();
        if (!await db.Set<AcademicYear>().AnyAsync(y => y.Id == row.AcademicYearId && y.SchoolId == schoolId && y.Status == "Active", ct)) return Conflict();
        row.State = "Open"; row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Assessment), new { schoolId, id });
    }

    [HttpPost("assessments/{id:guid}/publish")]
    public async Task<IActionResult> PublishAssessment(Guid schoolId, Guid id, string version, bool confirmed, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        if (!confirmed) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(schoolId, ct)) return Forbid();
        var row = await db.Set<ExamAssessment>().SingleOrDefaultAsync(x => x.Id == id && x.SchoolId == schoolId && x.State == "Submitted", ct);
        if (row is null) return NotFound();
        if (Convert.ToHexString(row.Version) != version) return Conflict();
        if (!await db.Set<AcademicYear>().AnyAsync(y => y.Id == row.AcademicYearId && y.SchoolId == schoolId && y.Status == "Active", ct)) return Conflict();
        var roster = (await grades.Roster(row).ToListAsync(ct)).Select(x => x.EnrollmentId).ToList();
        var marks = await db.Set<ExamMark>().Where(mark => mark.AssessmentId == id).ToListAsync(ct);
        if (roster.Count == 0 || marks.Count != roster.Count || marks.Any(mark => !roster.Contains(mark.EnrollmentId) ||
            mark.State == "Recorded" && (mark.Score is null || mark.Score < 0 || mark.Score > row.MaximumScore)))
            return Conflict(Orbit.Web.ServerText.Say("راجع قائمة الطلبة والدرجات قبل النشر.", "Review the student list and marks before publishing."));
        row.State = "Published"; row.PublishedAt = DateTimeOffset.UtcNow; row.UpdatedAt = row.PublishedAt.Value;
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Assessment), new { schoolId, id });
    }

    [HttpPost("corrections/{id:guid}/approve")]
    public async Task<IActionResult> ApproveCorrection(Guid schoolId, Guid id, string version, bool confirmed, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        if (!confirmed) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(schoolId, ct)) return Forbid();
        var request = await db.Set<ExamMarkCorrection>().SingleOrDefaultAsync(x => x.Id == id && x.State == "Pending", ct);
        if (request is null || Convert.ToHexString(request.Version) != version) return NotFound();
        var mark = await db.Set<ExamMark>().SingleOrDefaultAsync(x => x.Id == request.MarkId && x.SchoolId == schoolId, ct);
        if (mark is null) return NotFound();
        var exam = await db.Set<ExamAssessment>().SingleOrDefaultAsync(x => x.Id == mark.AssessmentId &&
            x.SchoolId == schoolId && x.State == "Published", ct);
        if (exam is null) return NotFound();
        if (!await db.Set<AcademicYear>().AnyAsync(y => y.Id == exam.AcademicYearId && y.SchoolId == schoolId && y.Status == "Active", ct))
            return Conflict(Orbit.Web.ServerText.Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        if (request.ProposedState == "Recorded" && (request.ProposedScore is null || request.ProposedScore > exam.MaximumScore)) return BadRequest();
        var now = DateTimeOffset.UtcNow;
        var audit = new ExamMarkAudit { Id = Guid.NewGuid(), MarkId = mark.Id,
            Revision = 1 + (await db.Set<ExamMarkAudit>().Where(x => x.MarkId == mark.Id).MaxAsync(x => (int?)x.Revision, ct) ?? 0),
            ActorId = Guid.Parse(users.GetUserId(User)!), ChangedAt = now, Action = "CorrectionApproved",
            OldState = mark.State, OldScore = mark.Score, NewState = request.ProposedState,
            NewScore = request.ProposedScore, Reason = request.Reason };
        mark.State = request.ProposedState; mark.Score = request.ProposedScore;
        mark.UpdatedById = audit.ActorId; mark.UpdatedAt = now;
        request.State = "Approved"; request.ReviewedById = audit.ActorId; request.ReviewedAt = now;
        db.Add(audit);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Assessment), new { schoolId, id = exam.Id });
    }

    public sealed record AssessmentPage(ExamAssessment Assessment, IReadOnlyList<ExamGradeQueries.ExamStudent> Roster,
        IReadOnlyList<ExamMark> Marks, IReadOnlyList<ExamMarkCorrection> Corrections);
}
