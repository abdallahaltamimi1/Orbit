using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Routing;

namespace Orbit.Web.Controllers;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublishedTimetablesController(OrbitIdentityContext db, UserManager<OrbitUser> users) : Controller
{
    [Authorize(Roles = "Teacher")]
    [HttpGet(AppRoutes.TeacherTimetable)]
    public async Task<IActionResult> Teacher(Guid? schoolId, Guid? yearId, CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();

        var rows = await db.Database.SqlQuery<PublishedRow>($"""
            SELECT school.Id AS SchoolId, school.Name AS SchoolName, year.Id AS YearId, year.Name AS YearName,
                   year.Status AS YearStatus, grade.Name AS GradeName, section.Name AS SectionName,
                   cell.DayNumber, cell.PeriodNumber, cell.SubjectName, cell.TeacherName, revision.Id AS PublicationId
            FROM dbo.Teachers teacher
            JOIN dbo.SchoolTeachers roster ON roster.TeacherId = teacher.Id AND roster.Status = 'Active'
            JOIN dbo.Schools school ON school.Id = roster.SchoolId AND school.Status = 'Approved'
            JOIN dbo.TeachingAssignments assignment ON assignment.SchoolId = school.Id
                AND assignment.SchoolTeacherId = roster.Id AND assignment.Status = 'Active'
            JOIN dbo.AcademicYears year ON year.SchoolId = school.Id AND year.Id = assignment.AcademicYearId
                AND year.Status IN ('Active', 'Archived')
            JOIN dbo.Sections section ON section.SchoolId = school.Id AND section.AcademicYearId = year.Id
                AND section.Id = assignment.SectionId
            JOIN dbo.Grades grade ON grade.SchoolId = school.Id AND grade.Id = section.GradeId
            JOIN dbo.SchoolSubjects subject ON subject.SchoolId = school.Id AND subject.Id = assignment.SubjectId
            LEFT JOIN dbo.TimetableRevisions revision WITH (HOLDLOCK) ON revision.SchoolId = school.Id AND revision.AcademicYearId = year.Id
                AND revision.SectionId = section.Id AND revision.Published = 1 AND revision.[Current] = 1
            LEFT JOIN dbo.TimetableCells cell ON cell.SchoolId = school.Id AND cell.AcademicYearId = year.Id
                AND cell.SectionId = section.Id AND cell.RevisionId = revision.Id AND cell.AssignmentId = assignment.Id
                AND cell.SchoolTeacherId = roster.Id AND cell.SubjectId = assignment.SubjectId
            WHERE teacher.UserId = {user.Id}
                AND (year.Status = 'Archived' OR (section.Status = 'Active' AND grade.Status = 'Active' AND subject.Status = 'Active'))
            ORDER BY school.Name, year.StartDate DESC, school.Id, year.Id, cell.DayNumber, cell.PeriodNumber
            """).ToListAsync(ct);

        return Render(rows, true, schoolId, yearId);
    }

    [Authorize(Roles = "Student")]
    [HttpGet(AppRoutes.StudentTimetable)]
    public async Task<IActionResult> Student(Guid? schoolId, Guid? yearId, CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();

        var now = DateTime.UtcNow;
        var rows = await db.Database.SqlQuery<PublishedRow>($"""
            SELECT school.Id AS SchoolId, school.Name AS SchoolName, year.Id AS YearId, year.Name AS YearName,
                   year.Status AS YearStatus, placement.GradeNameSnapshot AS GradeName, placement.SectionNameSnapshot AS SectionName,
                   cell.DayNumber, cell.PeriodNumber, cell.SubjectName, cell.TeacherName, revision.Id AS PublicationId
            FROM dbo.Students student
            JOIN dbo.StudentEnrollments enrollment ON enrollment.StudentId = student.Id
            JOIN dbo.SchoolStudents member ON member.SchoolId = enrollment.SchoolId
                AND member.Id = enrollment.SchoolStudentId AND member.StudentId = student.Id AND member.Status = 'Enrolled'
            JOIN dbo.Schools school ON school.Id = enrollment.SchoolId AND school.Status = 'Approved'
            JOIN dbo.AcademicYears year ON year.SchoolId = school.Id AND year.Id = enrollment.AcademicYearId AND year.Status = 'Active'
            CROSS APPLY (
                SELECT p.SectionId, p.GradeNameSnapshot, p.SectionNameSnapshot, COUNT(*) OVER () AS PlacementCount
                FROM dbo.EnrollmentPlacements p
                WHERE p.SchoolId = school.Id AND p.AcademicYearId = year.Id AND p.EnrollmentId = enrollment.Id
                    AND p.EffectiveFrom <= {now} AND (p.EffectiveTo IS NULL OR p.EffectiveTo > {now})
            ) placement
            JOIN dbo.Sections section ON section.SchoolId = school.Id AND section.AcademicYearId = year.Id
                AND section.Id = placement.SectionId AND section.Status = 'Active'
            JOIN dbo.Grades grade ON grade.SchoolId = school.Id AND grade.Id = section.GradeId AND grade.Status = 'Active'
            LEFT JOIN dbo.TimetableRevisions revision WITH (HOLDLOCK) ON revision.SchoolId = school.Id AND revision.AcademicYearId = year.Id
                AND revision.SectionId = section.Id AND revision.Published = 1 AND revision.[Current] = 1
            LEFT JOIN dbo.TimetableCells cell ON cell.SchoolId = school.Id AND cell.AcademicYearId = year.Id
                AND cell.SectionId = section.Id AND cell.RevisionId = revision.Id
            WHERE student.UserId = {user.Id} AND placement.PlacementCount = 1
                AND enrollment.Status = 'Enrolled' AND enrollment.EndedAt IS NULL AND enrollment.EnrolledAt <= {now}
            ORDER BY school.Name, school.Id, year.Id, cell.DayNumber, cell.PeriodNumber
            """).ToListAsync(ct);

        return Render(rows, false, schoolId, yearId);
    }

    private IActionResult Render(List<PublishedRow> rows, bool teacher, Guid? schoolId, Guid? yearId)
    {
        if (!ModelState.IsValid || Request.Query.ContainsKey("sectionId")) return BadRequest();
        var contexts = rows.GroupBy(row => new { row.SchoolId, row.YearId })
            .OrderByDescending(group => group.First().YearStatus == "Active").ToList();
        var selected = contexts.FirstOrDefault(group =>
            (!schoolId.HasValue || group.Key.SchoolId == schoolId) && (!yearId.HasValue || group.Key.YearId == yearId));
        if (selected is null && (schoolId.HasValue || yearId.HasValue)) return NotFound();

        return View("Index", new TimetablePage(teacher,
            contexts.Select(group => group.First()).ToList(),
            selected?.First(), selected?.Where(row => row.DayNumber.HasValue).ToList() ?? [],
            selected?.Any(row => row.PublicationId.HasValue) == true));
    }

    public sealed record PublishedRow(Guid SchoolId, string SchoolName, Guid YearId, string YearName, string YearStatus,
        string GradeName, string SectionName, byte? DayNumber, byte? PeriodNumber, string? SubjectName, string? TeacherName,
        Guid? PublicationId);

    public sealed record TimetablePage(bool Teacher, IReadOnlyList<PublishedRow> Contexts, PublishedRow? Selected,
        IReadOnlyList<PublishedRow> Periods, bool Published);
}

