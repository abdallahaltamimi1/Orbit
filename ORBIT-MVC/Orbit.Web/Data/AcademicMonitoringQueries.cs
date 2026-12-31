using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class AcademicMonitoringQueries(OrbitIdentityContext db)
{
    public IQueryable<TeachingScope> Teaching(Guid schoolId, Guid actor, bool manager) =>
        db.Database.SqlQuery<TeachingScope>($"""
            SELECT a.Id, a.AcademicYearId, a.SectionId, a.SubjectId, a.SchoolTeacherId,
                   t.FullName AS Teacher, subject.Name AS Subject, year.Status AS YearStatus
            FROM dbo.TeachingAssignments a
            JOIN dbo.Schools school ON school.Id=a.SchoolId AND school.Status='Approved'
            JOIN dbo.AcademicYears year ON year.Id=a.AcademicYearId AND year.SchoolId=a.SchoolId
            JOIN dbo.SchoolTeachers r ON r.Id=a.SchoolTeacherId AND r.SchoolId=a.SchoolId AND r.Status='Active'
            JOIN dbo.Teachers t ON t.Id=r.TeacherId
            JOIN dbo.AspNetUsers u ON u.Id=t.UserId AND u.AccountStatus='Active' AND u.MustChangePassword=0
            JOIN dbo.Sections s ON s.Id=a.SectionId AND s.SchoolId=a.SchoolId AND s.AcademicYearId=a.AcademicYearId
            JOIN dbo.Grades g ON g.Id=s.GradeId AND g.SchoolId=s.SchoolId
            JOIN dbo.SchoolSubjects subject ON subject.Id=a.SubjectId AND subject.SchoolId=a.SchoolId
            WHERE a.SchoolId={schoolId} AND ({manager}=1 OR t.UserId={actor}) AND a.Status='Active'
              AND (year.Status='Archived' OR (year.Status='Active' AND s.Status='Active'
                   AND g.Status='Active' AND subject.Status='Active'))
            """);

    public IQueryable<PlacementOption> CurrentPlacements(Guid schoolId, DateTime now) =>
        db.Database.SqlQuery<PlacementOption>($"""
            SELECT p.Id, p.AcademicYearId, p.EnrollmentId, p.SectionId, student.FullName AS Student,
                   CONCAT(year.Name,N' · ',g.Name,N' · ',s.Name) AS Context
            FROM dbo.EnrollmentPlacements p
            JOIN dbo.StudentEnrollments e ON e.Id=p.EnrollmentId AND e.SchoolId=p.SchoolId AND e.AcademicYearId=p.AcademicYearId
            JOIN dbo.SchoolStudents member ON member.Id=e.SchoolStudentId AND member.SchoolId=e.SchoolId
                AND member.StudentId=e.StudentId AND member.Status='Enrolled'
            JOIN dbo.Students student ON student.Id=e.StudentId
            JOIN dbo.AcademicYears year ON year.Id=p.AcademicYearId AND year.SchoolId=p.SchoolId AND year.Status='Active'
            JOIN dbo.Sections s ON s.Id=p.SectionId AND s.SchoolId=p.SchoolId AND s.AcademicYearId=p.AcademicYearId AND s.Status='Active'
            JOIN dbo.Grades g ON g.Id=s.GradeId AND g.SchoolId=s.SchoolId AND g.Status='Active'
            WHERE p.SchoolId={schoolId} AND e.Status='Enrolled' AND e.EndedAt IS NULL AND e.EnrolledAt <= {now}
              AND p.EffectiveFrom <= {now} AND (p.EffectiveTo IS NULL OR p.EffectiveTo > {now})
              AND 1=(SELECT COUNT(*) FROM dbo.EnrollmentPlacements effective
                     WHERE effective.SchoolId=p.SchoolId AND effective.AcademicYearId=p.AcademicYearId AND effective.EnrollmentId=p.EnrollmentId
                       AND effective.EffectiveFrom <= {now} AND (effective.EffectiveTo IS NULL OR effective.EffectiveTo > {now}))
            """);

    public sealed record TeachingScope(Guid Id, Guid AcademicYearId, Guid SectionId, Guid SubjectId,
        Guid SchoolTeacherId, string Teacher, string Subject, string YearStatus);
    public sealed record PlacementOption(Guid Id, Guid AcademicYearId, Guid EnrollmentId, Guid SectionId, string Student, string Context);
}
