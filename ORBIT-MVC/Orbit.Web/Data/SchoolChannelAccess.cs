using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class SchoolChannelAccess(OrbitIdentityContext db)
{
    public Task<List<ChannelAssignment>> Assignments(Guid userId, CancellationToken ct) =>
        db.Database.SqlQuery<ChannelAssignment>($"""
            SELECT a.Id, a.SchoolId, a.AcademicYearId, a.SectionId, a.SubjectId, school.Name AS School,
                   year.Name AS AcademicYear, subject.Name AS Subject, grade.Name AS Grade, section.Name AS Section
            FROM dbo.Teachers teacher
            JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId AND account.AccountStatus = 'Active'
                AND account.MustChangePassword = 0
            JOIN dbo.SchoolTeachers roster ON roster.TeacherId = teacher.Id AND roster.Status = 'Active'
            JOIN dbo.TeachingAssignments a ON a.SchoolId = roster.SchoolId AND a.SchoolTeacherId = roster.Id AND a.Status = 'Active'
            JOIN dbo.Schools school ON school.Id = a.SchoolId AND school.Status = 'Approved'
            JOIN dbo.AcademicYears year ON year.SchoolId = a.SchoolId AND year.Id = a.AcademicYearId AND year.Status = 'Active'
            JOIN dbo.SchoolSubjects subject ON subject.SchoolId = a.SchoolId AND subject.Id = a.SubjectId AND subject.Status = 'Active'
            JOIN dbo.Sections section ON section.SchoolId = a.SchoolId AND section.AcademicYearId = a.AcademicYearId
                AND section.Id = a.SectionId AND section.Status = 'Active'
            JOIN dbo.Grades grade ON grade.SchoolId = section.SchoolId AND grade.Id = section.GradeId AND grade.Status = 'Active'
            WHERE teacher.UserId = {userId}
            ORDER BY school.Name, year.Name, subject.Name, grade.Name, section.Name
            """).ToListAsync(ct);

    public IQueryable<Guid> TeacherChannels(Guid userId) => db.Database.SqlQuery<Guid>($"""
        SELECT c.Id AS [Value]
        FROM dbo.Channels c
        JOIN dbo.Schools school ON school.Id = c.SchoolId AND school.Status = 'Approved'
        JOIN dbo.AcademicYears year ON year.Id = c.AcademicYearId AND year.SchoolId = c.SchoolId
            AND year.Status IN ('Active','Archived')
        JOIN dbo.SchoolSubjects subject ON subject.SchoolId = c.SchoolId AND subject.Id = c.SubjectId
        JOIN dbo.Teachers teacher ON teacher.UserId = c.OwnerUserId
        JOIN dbo.SchoolTeachers roster ON roster.TeacherId = teacher.Id AND roster.SchoolId = c.SchoolId AND roster.Status = 'Active'
        WHERE c.Kind = 'School' AND c.OwnerUserId = {userId} AND (year.Status = 'Archived' OR subject.Status = 'Active')
          AND EXISTS (SELECT 1 FROM dbo.ChannelSections target WHERE target.ChannelId = c.Id)
          AND NOT EXISTS (
            SELECT 1 FROM dbo.ChannelSections target
            JOIN dbo.Sections section ON section.SchoolId = target.SchoolId AND section.AcademicYearId = target.AcademicYearId
                AND section.Id = target.SectionId
            JOIN dbo.Grades grade ON grade.SchoolId = section.SchoolId AND grade.Id = section.GradeId
            WHERE target.ChannelId = c.Id AND (
                (year.Status = 'Active' AND (section.Status <> 'Active' OR grade.Status <> 'Active'))
                OR NOT EXISTS (SELECT 1 FROM dbo.TeachingAssignments a
                    WHERE a.SchoolId = target.SchoolId AND a.AcademicYearId = target.AcademicYearId
                        AND a.SectionId = target.SectionId AND a.SubjectId = target.SubjectId
                        AND a.SchoolTeacherId = roster.Id AND a.Status = 'Active')
            )
          )
        """);

    public IQueryable<Guid> StudentChannels(Guid userId, DateTime now) =>
        StudentChannelSections(userId, now).Select(row => row.ChannelId).Distinct();

    public IQueryable<StudentChannelSection> StudentChannelSections(Guid? userId, DateTime now, Guid? channelId = null) =>
        db.Database.SqlQuery<StudentChannelSection>($"""
        SELECT DISTINCT target.ChannelId, target.SectionId, student.UserId
        FROM dbo.Students student
        JOIN dbo.StudentEnrollments e ON e.StudentId = student.Id AND e.Status = 'Enrolled'
            AND e.EndedAt IS NULL AND e.EnrolledAt <= {now}
        JOIN dbo.SchoolStudents member ON member.Id = e.SchoolStudentId AND member.SchoolId = e.SchoolId
            AND member.StudentId = student.Id
        JOIN dbo.Schools school ON school.Id = e.SchoolId AND school.Status = 'Approved'
        JOIN dbo.AcademicYears year ON year.Id = e.AcademicYearId AND year.SchoolId = e.SchoolId
            AND year.Status IN ('Active','Archived')
        CROSS APPLY (
            SELECT p.SectionId, COUNT(*) OVER () AS PlacementCount
            FROM dbo.EnrollmentPlacements p
            WHERE p.SchoolId = e.SchoolId AND p.AcademicYearId = e.AcademicYearId AND p.EnrollmentId = e.Id
                AND p.EffectiveFrom <= COALESCE(year.ArchivedAt, {now})
                AND (p.EffectiveTo IS NULL OR p.EffectiveTo > COALESCE(year.ArchivedAt, {now}))
        ) placement
        JOIN dbo.Sections section ON section.SchoolId = e.SchoolId AND section.AcademicYearId = e.AcademicYearId
            AND section.Id = placement.SectionId
        JOIN dbo.Grades grade ON grade.SchoolId = section.SchoolId AND grade.Id = section.GradeId
        JOIN dbo.ChannelSections target ON target.SchoolId = e.SchoolId AND target.AcademicYearId = e.AcademicYearId
            AND target.SectionId = section.Id
        WHERE student.UserId IS NOT NULL AND ({userId} IS NULL OR student.UserId = {userId})
            AND ({channelId} IS NULL OR target.ChannelId={channelId}) AND placement.PlacementCount = 1
            AND (year.Status = 'Archived' OR (member.Status = 'Enrolled' AND section.Status = 'Active' AND grade.Status = 'Active'))
        """);

    /// <summary>
    /// Teachers a school manager may hand the channel to: active roster teachers who teach every targeted section of the
    /// channel's subject. The School Channel settings page offers the transfer form only when this list is not empty.
    /// </summary>
    public Task<List<TransferCandidateRow>> TransferCandidates(Guid channelId, CancellationToken ct) =>
        db.Database.SqlQuery<TransferCandidateRow>($"""
            SELECT teacher.UserId AS Id, teacher.FullName AS Name
            FROM dbo.Channels c
            JOIN dbo.SchoolTeachers roster ON roster.SchoolId = c.SchoolId AND roster.Status = 'Active'
            JOIN dbo.Teachers teacher ON teacher.Id = roster.TeacherId
            JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId AND account.AccountStatus = 'Active'
                AND account.MustChangePassword = 0
            JOIN dbo.SchoolSubjects subject ON subject.SchoolId = c.SchoolId AND subject.Id = c.SubjectId AND subject.Status = 'Active'
            WHERE c.Id = {channelId} AND teacher.UserId <> c.OwnerUserId
                AND EXISTS (SELECT 1 FROM dbo.ChannelSections target WHERE target.ChannelId = c.Id)
                AND NOT EXISTS (
                    SELECT 1 FROM dbo.ChannelSections target
                    JOIN dbo.Sections section ON section.Id = target.SectionId
                    JOIN dbo.Grades grade ON grade.Id = section.GradeId
                    WHERE target.ChannelId = c.Id AND (
                        section.Status <> 'Active' OR grade.Status <> 'Active' OR NOT EXISTS (
                            SELECT 1 FROM dbo.TeachingAssignments a WHERE a.SchoolId = target.SchoolId
                                AND a.AcademicYearId = target.AcademicYearId AND a.SectionId = target.SectionId
                                AND a.SubjectId = target.SubjectId AND a.SchoolTeacherId = roster.Id AND a.Status = 'Active'
                        )
                    )
                )
            ORDER BY teacher.FullName, teacher.UserId
            """).ToListAsync(ct);

    public sealed record TransferCandidateRow(Guid Id, string Name);

    public sealed record StudentChannelSection(Guid ChannelId, Guid SectionId, Guid UserId);

    public sealed record ChannelAssignment(Guid Id, Guid SchoolId, Guid AcademicYearId, Guid SectionId, Guid SubjectId,
        string School, string AcademicYear, string Subject, string Grade, string Section);
}

