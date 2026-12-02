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

    public IQueryable<AssignmentOpportunity> Opportunities(Guid schoolId) =>
        db.Database.SqlQuery<AssignmentOpportunity>($"""
            SELECT a.AcademicYearId, target.SectionId, section.GradeId, a.SubjectId,
                   CAST(CASE WHEN submission.Id IS NULL THEN 0 ELSE 1 END AS bit) AS Submitted,
                   COALESCE(submission.Late, CAST(0 AS bit)) AS Late,
                   CAST(100.0 * released.NewScore / a.MaximumScore AS decimal(12,6)) AS Percentage
            FROM dbo.EducationalAssignments a
            JOIN dbo.AssignmentSections target ON target.AssignmentId=a.Id AND target.ChannelId=a.ChannelId
            JOIN dbo.Sections section ON section.Id=target.SectionId AND section.SchoolId=a.SchoolId
                AND section.AcademicYearId=a.AcademicYearId
            JOIN dbo.StudentEnrollments e ON e.SchoolId=a.SchoolId AND e.AcademicYearId=a.AcademicYearId
                AND e.EnrolledAt <= CONVERT(datetime2, SWITCHOFFSET(a.PublishedAt, '+00:00'))
                AND (e.EndedAt IS NULL OR e.EndedAt > CONVERT(datetime2, SWITCHOFFSET(a.PublishedAt, '+00:00')))
            CROSS APPLY (
                SELECT p.SectionId, COUNT(*) OVER () AS PlacementCount
                FROM dbo.EnrollmentPlacements p
                WHERE p.EnrollmentId=e.Id AND p.SchoolId=e.SchoolId AND p.AcademicYearId=e.AcademicYearId
                  AND p.EffectiveFrom <= CONVERT(datetime2, SWITCHOFFSET(a.PublishedAt, '+00:00'))
                  AND (p.EffectiveTo IS NULL OR p.EffectiveTo > CONVERT(datetime2, SWITCHOFFSET(a.PublishedAt, '+00:00')))
            ) placement
            LEFT JOIN dbo.AssignmentSubmissions submission ON submission.AssignmentId=a.Id AND submission.StudentId=e.StudentId
            LEFT JOIN dbo.AssignmentEvaluations evaluation ON evaluation.SubmissionId=submission.Id
            OUTER APPLY (
                SELECT TOP (1) audit.NewScore
                FROM dbo.AssignmentEvaluationAudits audit
                WHERE audit.EvaluationId=evaluation.Id AND audit.Action IN ('Published','Corrected')
                ORDER BY audit.Revision DESC
            ) released
            WHERE a.SchoolId={schoolId} AND a.Status IN ('Published','Closed')
              AND placement.PlacementCount=1 AND placement.SectionId=target.SectionId
            """);

    public sealed record TeachingScope(Guid Id, Guid AcademicYearId, Guid SectionId, Guid SubjectId,
        Guid SchoolTeacherId, string Teacher, string Subject, string YearStatus);
    public sealed record PlacementOption(Guid Id, Guid AcademicYearId, Guid EnrollmentId, Guid SectionId, string Student, string Context);
    public sealed record AssignmentOpportunity(Guid AcademicYearId, Guid SectionId, Guid GradeId, Guid SubjectId,
        bool Submitted, bool Late, decimal? Percentage);
}

