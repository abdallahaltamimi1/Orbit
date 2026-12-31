using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class ExamGradesController
{
    [HttpGet("reports/{yearId:guid}/{semester:int}/{enrollmentId:guid}")]
    public async Task<IActionResult> Report(Guid schoolId, Guid yearId, byte semester, Guid enrollmentId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        if (!await Ready(ct)) return Unavailable();
        if (semester is not (1 or 2)) return NotFound();
        var enrollment = await db.Set<StudentEnrollment>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == enrollmentId && x.SchoolId == schoolId && x.AcademicYearId == yearId, ct);
        if (enrollment is null) return NotFound();
        var preview = await grades.Calculate(schoolId, yearId, semester, enrollmentId, ct);
        var history = await db.Set<SemesterReportCard>().AsNoTracking().Where(x => x.SchoolId == schoolId &&
            x.AcademicYearId == yearId && x.SemesterNumber == semester && x.EnrollmentId == enrollmentId)
            .OrderByDescending(x => x.VersionNumber).ToListAsync(ct);
        var year = await db.Set<AcademicYear>().AsNoTracking().SingleAsync(x => x.Id == yearId && x.SchoolId == schoolId, ct);
        return View(new ReportPage(enrollment, year, semester, preview, history));
    }

    [HttpPost("reports/{yearId:guid}/{semester:int}/{enrollmentId:guid}/publish")]
    public async Task<IActionResult> PublishReport(Guid schoolId, Guid yearId, byte semester,
        Guid enrollmentId, Guid? previousId, string? reason, bool confirmed, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        if (semester is not (1 or 2) || !confirmed) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(schoolId, ct)) return Forbid();
        if (!await db.Set<AcademicYear>().AnyAsync(x => x.Id == yearId && x.SchoolId == schoolId && x.Status == "Active", ct))
            return Conflict(Orbit.Web.ServerText.Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        if (!await db.Set<StudentEnrollment>().AnyAsync(x => x.Id == enrollmentId && x.SchoolId == schoolId &&
            x.AcademicYearId == yearId, ct)) return NotFound();
        var previous = await db.Set<SemesterReportCard>().Where(x => x.SchoolId == schoolId &&
            x.AcademicYearId == yearId && x.SemesterNumber == semester && x.EnrollmentId == enrollmentId)
            .OrderByDescending(x => x.VersionNumber).FirstOrDefaultAsync(ct);
        if (previous?.Id != previousId) return Conflict(Orbit.Web.ServerText.Say("تغيّرت البطاقة. أعد تحميل الصفحة.", "The report card changed. Reload the page."));
        reason = reason?.Trim();
        if (previous is not null && (string.IsNullOrWhiteSpace(reason) || reason.Length > 500))
            return BadRequest(Orbit.Web.ServerText.Say("أدخل سببًا لإصدار نسخة مصححة.", "Enter a reason for issuing a corrected version."));
        var calculated = await grades.Calculate(schoolId, yearId, semester, enrollmentId, ct);
        if (calculated.Error is not null || calculated.PolicyId is null || calculated.Subjects.Count == 0)
            return Conflict(calculated.Error ?? "لا توجد نتائج قابلة للنشر.");
        var card = new SemesterReportCard { Id = Guid.NewGuid(), SchoolId = schoolId,
            AcademicYearId = yearId, SemesterNumber = semester, EnrollmentId = enrollmentId,
            VersionNumber = (previous?.VersionNumber ?? 0) + 1, SupersedesId = previous?.Id,
            PublishedById = Guid.Parse(users.GetUserId(User)!), PublishedAt = DateTimeOffset.UtcNow,
            CorrectionReason = previous is null ? null : reason };
        db.Add(card);
        db.AddRange(calculated.Subjects.Select(row => new SemesterReportSubject
        {
            Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId,
            SemesterNumber = semester, ReportCardId = card.Id, SubjectId = row.SubjectId,
            PolicyId = calculated.PolicyId.Value, SubjectName = row.SubjectName,
            Percentage = row.Percentage
        }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Report), new { schoolId, yearId, semester, enrollmentId });
    }

    public sealed record ReportPage(StudentEnrollment Enrollment, AcademicYear Year, byte Semester,
        ExamGradeQueries.ReportPreview Preview, IReadOnlyList<SemesterReportCard> History);
}
