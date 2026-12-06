using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Areas.School.Controllers;

/// <summary>
/// Read-only fragments for the dialogs of the Grades and Sections page (grade details, section details, section students,
/// student details). Each action returns a partial view that orbit-ui.js loads into an empty dialog when it is opened.
/// Every query is filtered by the school in the route, and the caller must manage that school.
/// </summary>
public sealed partial class AcademicYearsController
{
    [HttpGet("{yearId:guid}/sections/grades/{gradeId:guid}/details")]
    public async Task<IActionResult> GradeDetailsDialog(Guid schoolId, Guid yearId, Guid gradeId, CancellationToken ct)
    {
        var page = await ReadPageForDialog(schoolId, yearId, ct);
        if (page is null) return Forbid();
        var grade = page.Grades.SingleOrDefault(row => row.Id == gradeId);
        return grade is null ? NotFound() : PartialView("_GradeDetails", new GradeDetails(page.Year, grade));
    }

    [HttpGet("{yearId:guid}/sections/{sectionId:guid}/details")]
    public async Task<IActionResult> SectionDetailsDialog(Guid schoolId, Guid yearId, Guid sectionId, CancellationToken ct)
    {
        var page = await ReadPageForDialog(schoolId, yearId, ct);
        if (page is null) return Forbid();
        var grade = page.Grades.SingleOrDefault(row => row.Sections.Any(section => section.Id == sectionId));
        if (grade is null) return NotFound();
        return PartialView("_SectionDetails", new SectionDetails(page.Year, grade, grade.Sections.Single(section => section.Id == sectionId)));
    }

    [HttpGet("{yearId:guid}/sections/{sectionId:guid}/students")]
    public async Task<IActionResult> SectionStudentsDialog(Guid schoolId, Guid yearId, Guid sectionId, CancellationToken ct)
    {
        var page = await ReadPageForDialog(schoolId, yearId, ct);
        if (page is null) return Forbid();
        var grade = page.Grades.SingleOrDefault(row => row.Sections.Any(section => section.Id == sectionId));
        if (grade is null) return NotFound();

        // Students currently placed in this section (the same "current placement" rule the counts on the page use).
        var now = DateTime.UtcNow;
        var students = await db.Database.SqlQuery<SectionStudent>($"""
            SELECT enrollment.Id AS EnrollmentId, student.FullName, schoolStudent.StudentCode
            FROM dbo.EnrollmentPlacements placement
            JOIN dbo.StudentEnrollments enrollment ON enrollment.SchoolId = placement.SchoolId
                AND enrollment.AcademicYearId = placement.AcademicYearId AND enrollment.Id = placement.EnrollmentId
            JOIN dbo.SchoolStudents schoolStudent ON schoolStudent.SchoolId = enrollment.SchoolId
                AND schoolStudent.Id = enrollment.SchoolStudentId AND schoolStudent.StudentId = enrollment.StudentId
            JOIN dbo.Students student ON student.Id = enrollment.StudentId
            WHERE placement.SchoolId = {schoolId} AND placement.AcademicYearId = {yearId} AND placement.SectionId = {sectionId}
                AND placement.EffectiveFrom <= {now} AND (placement.EffectiveTo IS NULL OR placement.EffectiveTo > {now})
                AND enrollment.Status = 'Enrolled' AND enrollment.EnrolledAt <= {now}
                AND (enrollment.EndedAt IS NULL OR enrollment.EndedAt > {now})
            ORDER BY student.FullName, enrollment.Id
            """).ToListAsync(ct);
        var section = grade.Sections.Single(row => row.Id == sectionId);
        return PartialView("_SectionStudents", new SectionStudents(page.Year, grade, section, students));
    }

    [HttpGet("{yearId:guid}/sections/{sectionId:guid}/students/{enrollmentId:guid}")]
    public async Task<IActionResult> SectionStudentDialog(Guid schoolId, Guid yearId, Guid sectionId, Guid enrollmentId, CancellationToken ct)
    {
        var page = await ReadPageForDialog(schoolId, yearId, ct);
        if (page is null) return Forbid();
        var grade = page.Grades.SingleOrDefault(row => row.Sections.Any(section => section.Id == sectionId));
        if (grade is null) return NotFound();

        var now = DateTime.UtcNow;
        var student = await db.Database.SqlQuery<PlacedStudent>($"""
            SELECT enrollment.StudentId, student.FullName, schoolStudent.StudentCode
            FROM dbo.EnrollmentPlacements placement
            JOIN dbo.StudentEnrollments enrollment ON enrollment.SchoolId = placement.SchoolId
                AND enrollment.AcademicYearId = placement.AcademicYearId AND enrollment.Id = placement.EnrollmentId
            JOIN dbo.SchoolStudents schoolStudent ON schoolStudent.SchoolId = enrollment.SchoolId
                AND schoolStudent.Id = enrollment.SchoolStudentId AND schoolStudent.StudentId = enrollment.StudentId
            JOIN dbo.Students student ON student.Id = enrollment.StudentId
            WHERE placement.SchoolId = {schoolId} AND placement.AcademicYearId = {yearId} AND placement.SectionId = {sectionId}
                AND enrollment.Id = {enrollmentId}
                AND placement.EffectiveFrom <= {now} AND (placement.EffectiveTo IS NULL OR placement.EffectiveTo > {now})
            """).FirstOrDefaultAsync(ct);
        if (student is null) return NotFound();

        // Only the school-facing facts: name, code and enrollment history. No contact data of the student or family.
        var years = await (
            from enrollment in db.Set<StudentEnrollment>().AsNoTracking()
            join year in db.Set<AcademicYear>().AsNoTracking() on enrollment.AcademicYearId equals year.Id
            where enrollment.SchoolId == schoolId && enrollment.StudentId == student.StudentId
            orderby year.StartDate descending, enrollment.Id descending
            select new StudentYear(year.Name, enrollment.Status, enrollment.EnrolledAt))
            .ToListAsync(ct);
        var section = grade.Sections.Single(row => row.Id == sectionId);
        return PartialView("_SectionStudent", new SectionStudentDetails(student.FullName, student.StudentCode, grade.Name, section.Name, years));
    }

    /// <summary>Authorizes the manager and reads the page data the dialog needs; null means "not allowed", an unknown year gives an empty page.</summary>
    private async Task<GradesPage?> ReadPageForDialog(Guid schoolId, Guid yearId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return null;
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        return year is null ? new GradesPage(new YearRow(yearId, "", "", default, default, "", []), [], new HashSet<int>(), false)
            : await ReadGradesPage(schoolId, year, ct);
    }

    private sealed record PlacedStudent(Guid StudentId, string FullName, string StudentCode);
}
