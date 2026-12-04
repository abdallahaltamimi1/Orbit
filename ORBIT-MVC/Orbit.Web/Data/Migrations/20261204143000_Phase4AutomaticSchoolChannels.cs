using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Web.Data.Migrations;

[DbContext(typeof(OrbitIdentityContext))]
[Migration("20261204143000_Phase4AutomaticSchoolChannels")]
public sealed class Phase4AutomaticSchoolChannels : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            INSERT dbo.Channels (Id,SchoolId,AcademicYearId,SubjectId,OwnerUserId,Kind,NameEn,NameAr,
                SchoolTargetKey,IsPrivate,Status,CreatedAt,UpdatedAt)
            SELECT NEWID(),a.SchoolId,a.AcademicYearId,a.SubjectId,teacher.UserId,'School',
                LEFT(CONCAT(subject.Name,N' · ',grade.Name,N' / ',section.Name),160),
                LEFT(CONCAT(subject.Name,N' · ',grade.Name,N' / ',section.Name),160),
                REPLACE(CONVERT(varchar(36),a.Id),'-',''),1,'Active',SYSUTCDATETIME(),SYSUTCDATETIME()
            FROM dbo.TeachingAssignments a
            JOIN dbo.Schools school ON school.Id=a.SchoolId AND school.Status='Approved'
            JOIN dbo.AcademicYears year ON year.Id=a.AcademicYearId AND year.SchoolId=a.SchoolId AND year.Status IN ('Active','Upcoming')
            JOIN dbo.SchoolTeachers roster ON roster.Id=a.SchoolTeacherId AND roster.SchoolId=a.SchoolId AND roster.Status='Active'
            JOIN dbo.Teachers teacher ON teacher.Id=roster.TeacherId AND teacher.UserId IS NOT NULL
            JOIN dbo.SchoolSubjects subject ON subject.Id=a.SubjectId AND subject.SchoolId=a.SchoolId AND subject.Status='Active'
            JOIN dbo.Sections section ON section.Id=a.SectionId AND section.SchoolId=a.SchoolId AND section.AcademicYearId=a.AcademicYearId AND section.Status='Active'
            JOIN dbo.Grades grade ON grade.Id=section.GradeId AND grade.SchoolId=a.SchoolId AND grade.Status='Active'
            WHERE a.Status='Active' AND NOT EXISTS (
                SELECT 1 FROM dbo.Channels channel
                JOIN dbo.ChannelSections target ON target.ChannelId=channel.Id AND target.SectionId=a.SectionId
                WHERE channel.SchoolId=a.SchoolId AND channel.AcademicYearId=a.AcademicYearId
                    AND channel.SubjectId=a.SubjectId AND channel.Status='Active' AND channel.Kind='School');

            INSERT dbo.ChannelSections (ChannelId,SchoolId,AcademicYearId,SectionId,SubjectId)
            SELECT channel.Id,a.SchoolId,a.AcademicYearId,a.SectionId,a.SubjectId
            FROM dbo.Channels channel
            JOIN dbo.TeachingAssignments a ON channel.SchoolId=a.SchoolId AND channel.AcademicYearId=a.AcademicYearId
                AND channel.SubjectId=a.SubjectId AND channel.SchoolTargetKey=REPLACE(CONVERT(varchar(36),a.Id),'-','')
            WHERE channel.Kind='School' AND channel.Status='Active' AND a.Status='Active'
                AND NOT EXISTS (SELECT 1 FROM dbo.ChannelSections target
                    WHERE target.ChannelId=channel.Id AND target.SectionId=a.SectionId);
            """);
    }

    // Existing content may reference these channels after deployment. Rolling back code keeps the data.
    protected override void Down(MigrationBuilder migrationBuilder) { }
}
