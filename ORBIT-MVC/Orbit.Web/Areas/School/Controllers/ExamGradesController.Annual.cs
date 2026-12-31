using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class ExamGradesController
{
    [HttpGet("annual-reports/{yearId:guid}/{enrollmentId:guid}")]
    public async Task<IActionResult> AnnualReport(Guid schoolId, Guid yearId, Guid enrollmentId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        if (!await Ready(ct) || !await grades.AnnualReady(ct)) return Unavailable();
        var enrollment = await db.Set<StudentEnrollment>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == enrollmentId && x.SchoolId == schoolId && x.AcademicYearId == yearId, ct);
        if (enrollment is null) return NotFound();
        var year = await db.Set<AcademicYear>().AsNoTracking().SingleAsync(x => x.Id == yearId && x.SchoolId == schoolId, ct);
        var preview = await grades.CalculateAnnual(schoolId, yearId, enrollmentId, ct);
        var history = await db.Set<AnnualReportCard>().AsNoTracking().Where(x => x.SchoolId == schoolId &&
            x.AcademicYearId == yearId && x.EnrollmentId == enrollmentId)
            .OrderByDescending(x => x.VersionNumber).ToListAsync(ct);
        return View(new AnnualPage(enrollment, year, preview, history));
    }

    [HttpPost("annual-reports/{yearId:guid}/{enrollmentId:guid}/publish")]
    public async Task<IActionResult> PublishAnnualReport(Guid schoolId, Guid yearId, Guid enrollmentId,
        Guid semester1Id, Guid semester2Id, Guid? previousId, string? reason, bool confirmed, CancellationToken ct)
    {
        if (!await Ready(ct) || !await grades.AnnualReady(ct)) return Unavailable();
        if (!confirmed || semester1Id == Guid.Empty || semester2Id == Guid.Empty) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(schoolId, ct)) return Forbid();
        if (!await db.Set<AcademicYear>().AnyAsync(x => x.Id == yearId && x.SchoolId == schoolId && x.Status == "Active", ct))
            return Conflict(Orbit.Web.ServerText.Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        if (!await db.Set<StudentEnrollment>().AnyAsync(x => x.Id == enrollmentId && x.SchoolId == schoolId &&
            x.AcademicYearId == yearId, ct)) return NotFound();
        var previous = await db.Set<AnnualReportCard>().Where(x => x.SchoolId == schoolId &&
            x.AcademicYearId == yearId && x.EnrollmentId == enrollmentId)
            .OrderByDescending(x => x.VersionNumber).FirstOrDefaultAsync(ct);
        if (previous?.Id != previousId) return Conflict(Orbit.Web.ServerText.Say("تغيّرت البطاقة السنوية. أعد تحميل الصفحة.", "The annual report card changed. Reload the page."));
        reason = reason?.Trim();
        if (previous is not null && (string.IsNullOrWhiteSpace(reason) || reason.Length > 500))
            return BadRequest(Orbit.Web.ServerText.Say("أدخل سببًا للإصدار المصحح.", "Enter a reason for the corrected version."));
        var preview = await grades.CalculateAnnual(schoolId, yearId, enrollmentId, ct);
        if (preview.Semester1?.Id != semester1Id || preview.Semester2?.Id != semester2Id)
            return Conflict(Orbit.Web.ServerText.Say("تغيّرت نسخة أحد الفصلين. أعد مراجعة المعاينة.", "A semester version changed. Review the preview again."));
        if (preview.Error is not null || preview.Subjects.Count == 0) return Conflict(preview.Error);
        if (previous is not null && previous.Semester1CardId == semester1Id && previous.Semester2CardId == semester2Id)
            return Conflict(Orbit.Web.ServerText.Say("هذه النسخة السنوية منشورة بالفعل.", "This annual version is already published."));
        var card = new AnnualReportCard { Id = Guid.NewGuid(), SchoolId = schoolId,
            AcademicYearId = yearId, EnrollmentId = enrollmentId, VersionNumber = (previous?.VersionNumber ?? 0) + 1,
            Semester1CardId = semester1Id, Semester2CardId = semester2Id, SupersedesId = previous?.Id,
            PublishedById = Guid.Parse(users.GetUserId(User)!), PublishedAt = DateTimeOffset.UtcNow,
            CorrectionReason = previous is null ? null : reason };
        db.Add(card);
        db.AddRange(preview.Subjects.Select(x => new AnnualReportSubject
        {
            Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId, ReportCardId = card.Id,
            SubjectId = x.SubjectId, SubjectName = x.SubjectName,
            Semester1Percentage = x.Semester1, Semester2Percentage = x.Semester2, AnnualPercentage = x.Annual
        }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(AnnualReport), new { schoolId, yearId, enrollmentId });
    }

    public sealed record AnnualPage(StudentEnrollment Enrollment, AcademicYear Year,
        ExamGradeQueries.AnnualPreview Preview, IReadOnlyList<AnnualReportCard> History);
}
