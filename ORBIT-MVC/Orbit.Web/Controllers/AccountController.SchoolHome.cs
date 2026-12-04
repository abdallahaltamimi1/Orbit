using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Controllers;

/// <summary>
/// Read-only summary for the School home. Every figure is counted from the school's own rows (the caller is already
/// authorized for this school by <c>SchoolManagement</c>); nothing here writes and nothing is simulated.
/// </summary>
public sealed partial class AccountController
{
    public sealed class SchoolHomeYear { public Guid Id { get; set; } public string Name { get; set; } = ""; }
    public sealed class SchoolHomeGrade { public string GradeName { get; set; } = ""; public int Sections { get; set; } public int Published { get; set; } }
    public sealed class SchoolHomeVacancy { public Guid Id { get; set; } public string Title { get; set; } = ""; public int Applicants { get; set; } }

    public sealed record SchoolHome(
        SchoolLink School, SchoolHomeYear? Year, int Students, int Teachers, int Sections, int Grades,
        IReadOnlyList<SchoolHomeGrade> Timetables, int TeachersWithoutAssignments,
        int NewApplications, int Shortlisted, int UpcomingInterviews, IReadOnlyList<SchoolHomeVacancy> Vacancies, bool HasLogo)
    {
        public int PublishedSections => Timetables.Sum(row => row.Published);
    }

    private bool HasSchoolLogo(Guid schoolId)
    {
        var logo = schoolLogos.Open(schoolId);
        logo?.Stream.Dispose();
        return logo is not null;
    }

    private async Task<SchoolHome> ReadSchoolHome(SchoolLink school, CancellationToken ct)
    {
        var id = school.Id;
        var now = DateTimeOffset.UtcNow;
        var year = await db.Database.SqlQuery<SchoolHomeYear>($"""
            SELECT TOP (1) Id, Name FROM dbo.AcademicYears WHERE SchoolId = {id} AND Status = 'Active' ORDER BY StartDate DESC
            """).FirstOrDefaultAsync(ct);
        var yearId = year?.Id ?? Guid.Empty;
        var students = await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.SchoolStudents WHERE SchoolId = {id} AND Status = 'Enrolled'").SingleAsync(ct);
        var teachers = await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.SchoolTeachers WHERE SchoolId = {id} AND Status = 'Active'").SingleAsync(ct);
        var sections = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value] FROM dbo.Sections WHERE SchoolId = {id} AND AcademicYearId = {yearId} AND Status = 'Active'
            """).SingleAsync(ct);
        var grades = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(DISTINCT GradeId) AS [Value] FROM dbo.Sections WHERE SchoolId = {id} AND AcademicYearId = {yearId} AND Status = 'Active'
            """).SingleAsync(ct);
        var timetables = await db.Database.SqlQuery<SchoolHomeGrade>($"""
            SELECT GradeName, COUNT(*) AS Sections, SUM(IsPublished) AS Published
            FROM (
                SELECT grade.Name AS GradeName, grade.NumericLevel AS GradeLevel,
                       CASE WHEN EXISTS (
                           SELECT 1 FROM dbo.TimetableRevisions revision
                           WHERE revision.SchoolId = section.SchoolId AND revision.AcademicYearId = section.AcademicYearId
                             AND revision.SectionId = section.Id AND revision.[Current] = 1 AND revision.Published = 1) THEN 1 ELSE 0 END AS IsPublished
                FROM dbo.Sections section
                JOIN dbo.Grades grade ON grade.SchoolId = section.SchoolId AND grade.Id = section.GradeId
                WHERE section.SchoolId = {id} AND section.AcademicYearId = {yearId} AND section.Status = 'Active' AND grade.Status = 'Active'
            ) rows
            GROUP BY GradeName, GradeLevel
            ORDER BY GradeLevel, GradeName
            """).ToListAsync(ct);
        var unassigned = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value] FROM dbo.SchoolTeachers teacher
            WHERE teacher.SchoolId = {id} AND teacher.Status = 'Active' AND NOT EXISTS (
                SELECT 1 FROM dbo.TeachingAssignments assignment
                WHERE assignment.SchoolId = teacher.SchoolId AND assignment.SchoolTeacherId = teacher.Id
                  AND assignment.AcademicYearId = {yearId} AND assignment.Status = 'Active')
            """).SingleAsync(ct);
        var pending = await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.Applications WHERE SchoolId = {id} AND Status = 'Pending'").SingleAsync(ct);
        var shortlisted = await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.Applications WHERE SchoolId = {id} AND Status = 'Shortlisted'").SingleAsync(ct);
        var interviews = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value] FROM dbo.RecruitmentInterviews WHERE SchoolId = {id} AND Status = 'Scheduled' AND StartAt >= {now}
            """).SingleAsync(ct);
        var vacancies = await db.Database.SqlQuery<SchoolHomeVacancy>($"""
            SELECT TOP (4) opportunity.Id, opportunity.Title,
                   (SELECT COUNT(*) FROM dbo.Applications application WHERE application.SchoolId = opportunity.SchoolId AND application.OpportunityId = opportunity.Id) AS Applicants
            FROM dbo.Opportunities opportunity
            WHERE opportunity.SchoolId = {id} AND opportunity.Status = 'Published'
            ORDER BY opportunity.CreatedAt DESC
            """).ToListAsync(ct);
        return new SchoolHome(school, year, students, teachers, sections, grades, timetables, unassigned, pending, shortlisted, interviews, vacancies, HasSchoolLogo(id));
    }
}
