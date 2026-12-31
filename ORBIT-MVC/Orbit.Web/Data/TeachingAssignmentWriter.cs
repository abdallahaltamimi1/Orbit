using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// Creates and ends teaching assignments together with what belongs to them: the history row and the school channel of the class. The teacher page
/// (one assignment by hand) and Smart Academic Scheduling (many at once) both write through here, so an assignment is the same wherever it was made.
/// The caller checks the permission and holds the transaction.
/// </summary>
public sealed class TeachingAssignmentWriter(OrbitIdentityContext db)
{
    /// <summary>Ends an assignment and archives its channel. Nothing happens when the assignment has changed since it was read (version).</summary>
    public async Task RetireAsync(Guid schoolId, Guid yearId, Guid assignmentId, byte[] version, string? reason, Guid actor, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.TeachingAssignments SET Status = 'Retired', UpdatedAt = SYSUTCDATETIME()
            WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND Id = {assignmentId} AND Version = {version};
            INSERT dbo.TeachingAssignmentHistory (SchoolId,AcademicYearId,AssignmentId,Action,Reason,ActorId)
            VALUES ({schoolId},{yearId},{assignmentId},'Retired',{reason},{actor});
            """, ct);
        var oldTarget = assignmentId.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.Channels SET Status = 'Archived', UpdatedAt = SYSUTCDATETIME()
            WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND Kind = 'School'
                AND SchoolTargetKey = {oldTarget} AND Status = 'Active';
            """, ct);
    }

    /// <summary>Creates an assignment and its channel. The channel is refused by the database when the class, subject or teacher is no longer active.</summary>
    public async Task<Guid> CreateAsync(Guid schoolId, Guid yearId, Guid sectionId, Guid subjectId, Guid teacherId, Guid? replaces, string? reason, Guid actor, CancellationToken ct)
    {
        var assignment = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.TeachingAssignments (Id,SchoolId,AcademicYearId,SectionId,SubjectId,SchoolTeacherId)
            VALUES ({assignment},{schoolId},{yearId},{sectionId},{subjectId},{teacherId});
            INSERT dbo.TeachingAssignmentHistory (SchoolId,AcademicYearId,AssignmentId,ReplacesAssignmentId,Action,Reason,ActorId)
            VALUES ({schoolId},{yearId},{assignment},{replaces},'Created',{(string.IsNullOrEmpty(reason) ? null : reason)},{actor});
            """, ct);
        var channel = Guid.NewGuid();
        var target = assignment.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.Channels (Id,SchoolId,AcademicYearId,SubjectId,OwnerUserId,Kind,NameEn,NameAr,
                SchoolTargetKey,IsPrivate,Status,CreatedAt,UpdatedAt)
            SELECT {channel},a.SchoolId,a.AcademicYearId,a.SubjectId,t.UserId,'School',
                LEFT(CONCAT(subject.Name,N' · ',grade.Name,N' / ',section.Name),160),
                LEFT(CONCAT(subject.Name,N' · ',grade.Name,N' / ',section.Name),160),
                {target},1,'Active',SYSUTCDATETIME(),SYSUTCDATETIME()
            FROM dbo.TeachingAssignments a
            JOIN dbo.SchoolTeachers roster ON roster.Id=a.SchoolTeacherId AND roster.SchoolId=a.SchoolId AND roster.Status='Active'
            JOIN dbo.Teachers t ON t.Id=roster.TeacherId AND t.UserId IS NOT NULL
            JOIN dbo.SchoolSubjects subject ON subject.Id=a.SubjectId AND subject.SchoolId=a.SchoolId AND subject.Status='Active'
            JOIN dbo.Sections section ON section.Id=a.SectionId AND section.SchoolId=a.SchoolId AND section.AcademicYearId=a.AcademicYearId AND section.Status='Active'
            JOIN dbo.Grades grade ON grade.Id=section.GradeId AND grade.SchoolId=a.SchoolId AND grade.Status='Active'
            WHERE a.Id={assignment} AND a.SchoolId={schoolId} AND a.AcademicYearId={yearId} AND a.Status='Active';
            IF @@ROWCOUNT <> 1 THROW 51003, 'Channel target changed during assignment.', 1;
            INSERT dbo.ChannelSections (ChannelId,SchoolId,AcademicYearId,SectionId,SubjectId)
            VALUES ({channel},{schoolId},{yearId},{sectionId},{subjectId});
            """, ct);
        return assignment;
    }
}
