using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;

namespace Orbit.Web.Data;

/// <summary>
/// A school's own learning material: for which subject, grade and academic year it is. The document itself (file, versions, approval, audience) is an ordinary
/// <see cref="AiKnowledgeSource"/> of the school; this row makes it a "material". A school document without this row stays a Knowledge Base document.
/// </summary>
public sealed class SchoolMaterial
{
    public string SourceId { get; set; } = "";
    public Guid SchoolId { get; set; }
    public Guid SchoolSubjectId { get; set; }
    public Guid GradeId { get; set; }
    public Guid AcademicYearId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One class a material is limited to. A material without such rows is for every class of its grade.</summary>
public sealed class SchoolMaterialSection
{
    public string SourceId { get; set; } = "";
    public Guid SectionId { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid GradeId { get; set; }
}

/// <summary>What one school decided about its materials. A school without a row has the defaults: ORBIT may help out, and nothing leaves ORBIT.</summary>
public sealed class SchoolMaterialSettings
{
    public const string SchoolOnly = "SchoolOnly", SchoolThenOrbit = "SchoolThenOrbit";

    public Guid SchoolId { get; set; }
    public string SourceMode { get; set; } = SchoolThenOrbit;
    /// <summary>The school allows an external AI provider to process its materials. Always off until a manager turns it on.</summary>
    public bool HostedAllowed { get; set; }
    public Guid UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

internal static class SchoolMaterialConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        const string codeCollation = "Latin1_General_100_BIN2";
        builder.Entity<SchoolMaterial>(row =>
        {
            row.ToTable("SchoolMaterials", AiStorageConfiguration.Schema);
            row.HasKey(x => x.SourceId);
            row.Property(x => x.SourceId).HasMaxLength(64).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.UpdatedAt).HasColumnType("datetimeoffset(3)");
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.GradeId, x.SchoolSubjectId });
            row.HasOne<AiKnowledgeSource>().WithOne().HasForeignKey<SchoolMaterial>(x => x.SourceId).OnDelete(DeleteBehavior.NoAction);
            // Every key contains the school, so the database itself refuses a subject, grade or year of another school.
            row.HasOne<SchoolSubject>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SchoolSubjectId }).HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<Grade>().WithMany().HasForeignKey(x => new { x.SchoolId, x.GradeId }).HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId }).HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<SchoolMaterialSection>(row =>
        {
            row.ToTable("SchoolMaterialSections", AiStorageConfiguration.Schema);
            row.HasKey(x => new { x.SourceId, x.SectionId });
            row.Property(x => x.SourceId).HasMaxLength(64).IsUnicode(false).UseCollation(codeCollation);
            row.HasOne<SchoolMaterial>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Cascade);
            row.HasOne<Section>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.GradeId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id, x.GradeId }).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<SchoolMaterialSettings>(row =>
        {
            row.ToTable("SchoolMaterialSettings", AiStorageConfiguration.Schema, table =>
                table.HasCheckConstraint("CK_SchoolMaterialSettings_SourceMode", "[SourceMode] IN ('SchoolOnly', 'SchoolThenOrbit')"));
            row.HasKey(x => x.SchoolId);
            row.Property(x => x.SchoolId).ValueGeneratedNever();
            row.Property(x => x.SourceMode).HasMaxLength(16).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.UpdatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}

/// <summary>
/// Reads where a material belongs and which classes a person belongs to. Both only collect facts from the database;
/// <see cref="AccessPolicy"/> compares them and decides.
/// </summary>
public static class SchoolMaterialScope
{
    private static readonly ConcurrentDictionary<string, bool> Ready = new();

    /// <summary>Whether the tables exist in this database. Until the migration is approved and applied, everything works as before and no material exists.</summary>
    public static async Task<bool> IsReadyAsync(OrbitIdentityContext db, CancellationToken ct)
    {
        var database = db.Database.GetConnectionString() ?? "";
        if (Ready.ContainsKey(database)) return true;
        // The migration runs in one transaction, so its last table stands for all of them.
        var found = await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] WHERE OBJECT_ID(N'ai.SchoolMaterialSettings', N'U') IS NOT NULL").AnyAsync(ct);
        if (found) Ready[database] = true;
        return found;
    }

    /// <summary>The places of those sources that are materials, by source id.</summary>
    public static async Task<Dictionary<string, MaterialPlace>> PlacesAsync(OrbitIdentityContext db, IReadOnlyCollection<string> sourceIds, CancellationToken ct)
    {
        if (sourceIds.Count == 0 || !await IsReadyAsync(db, ct)) return [];
        var ids = sourceIds.ToList();
        var rows = await db.Set<SchoolMaterial>().AsNoTracking().Where(x => ids.Contains(x.SourceId)).ToListAsync(ct);
        var sections = (await db.Set<SchoolMaterialSection>().AsNoTracking().Where(x => ids.Contains(x.SourceId)).ToListAsync(ct)).ToLookup(x => x.SourceId, x => x.SectionId.ToString());
        return rows.ToDictionary(x => x.SourceId, x => new MaterialPlace(x.SchoolSubjectId.ToString(), x.GradeId.ToString(), x.AcademicYearId.ToString(), [.. sections[x.SourceId]]));
    }

    /// <summary>The settings of a school, or the defaults when the school has not decided anything.</summary>
    public static async Task<SchoolMaterialSettings> SettingsAsync(OrbitIdentityContext db, Guid schoolId, CancellationToken ct) =>
        await IsReadyAsync(db, ct) && await db.Set<SchoolMaterialSettings>().AsNoTracking().SingleOrDefaultAsync(x => x.SchoolId == schoolId, ct) is { } saved
            ? saved : new SchoolMaterialSettings { SchoolId = schoolId };

    /// <summary>
    /// The classes of the active academic year a student is placed in, or a teacher is assigned to, in their own school. Read again for every request, so
    /// a moved student or a changed assignment counts at once. A student placed in two classes at the same time has no clear class and gets none.
    /// </summary>
    public static async Task<IReadOnlyList<ClassMembership>> ClassesAsync(OrbitIdentityContext db, AiPrincipal who, CancellationToken ct)
    {
        if (!Guid.TryParse(who.SchoolId, out var schoolId) || !Guid.TryParse(who.UserId, out var userId)) return [];
        var rows = who.Role switch
        {
            AiRole.Student => await StudentClasses(db, schoolId, userId).ToListAsync(ct),
            AiRole.Teacher => await TeacherClasses(db, schoolId, userId).ToListAsync(ct),
            _ => []
        };
        if (who.Role == AiRole.Student && rows.Count != 1) return [];
        return rows.Select(x => new ClassMembership(x.AcademicYearId.ToString(), x.GradeId.ToString(), x.SectionId.ToString(), x.SubjectId?.ToString())).ToList();
    }

    private sealed record ClassRow(Guid AcademicYearId, Guid GradeId, Guid SectionId, Guid? SubjectId);

    private static IQueryable<ClassRow> StudentClasses(OrbitIdentityContext db, Guid schoolId, Guid userId)
    {
        var now = DateTime.UtcNow;
        return db.Database.SqlQuery<ClassRow>($"""
            SELECT DISTINCT section.AcademicYearId, section.GradeId, section.Id AS SectionId, CAST(NULL AS uniqueidentifier) AS SubjectId
            FROM dbo.Students student
            JOIN dbo.StudentEnrollments enrollment ON enrollment.StudentId = student.Id AND enrollment.SchoolId = {schoolId}
                AND enrollment.Status = 'Enrolled' AND enrollment.EndedAt IS NULL AND enrollment.EnrolledAt <= {now}
            JOIN dbo.Schools school ON school.Id = enrollment.SchoolId AND school.Status = 'Approved'
            JOIN dbo.SchoolStudents member ON member.Id = enrollment.SchoolStudentId AND member.StudentId = student.Id AND member.SchoolId = {schoolId}
                AND member.Status = 'Enrolled'
            JOIN dbo.AcademicYears year ON year.Id = enrollment.AcademicYearId AND year.SchoolId = {schoolId} AND year.Status = 'Active'
            JOIN dbo.EnrollmentPlacements placement ON placement.EnrollmentId = enrollment.Id AND placement.SchoolId = {schoolId}
                AND placement.AcademicYearId = enrollment.AcademicYearId AND placement.EffectiveFrom <= {now}
                AND (placement.EffectiveTo IS NULL OR placement.EffectiveTo > {now})
            JOIN dbo.Sections section ON section.Id = placement.SectionId AND section.SchoolId = {schoolId}
                AND section.AcademicYearId = enrollment.AcademicYearId AND section.Status = 'Active'
            JOIN dbo.Grades grade ON grade.Id = section.GradeId AND grade.SchoolId = {schoolId} AND grade.Status = 'Active'
            WHERE student.UserId = {userId}
            """);
    }

    private static IQueryable<ClassRow> TeacherClasses(OrbitIdentityContext db, Guid schoolId, Guid userId) => db.Database.SqlQuery<ClassRow>($"""
        SELECT DISTINCT section.AcademicYearId, section.GradeId, section.Id AS SectionId, assignment.SubjectId
        FROM dbo.Teachers teacher
        JOIN dbo.SchoolTeachers roster ON roster.TeacherId = teacher.Id AND roster.SchoolId = {schoolId} AND roster.Status = 'Active'
        JOIN dbo.Schools school ON school.Id = roster.SchoolId AND school.Status = 'Approved'
        JOIN dbo.TeachingAssignments assignment ON assignment.SchoolId = {schoolId} AND assignment.SchoolTeacherId = roster.Id AND assignment.Status = 'Active'
        JOIN dbo.AcademicYears year ON year.Id = assignment.AcademicYearId AND year.SchoolId = {schoolId} AND year.Status = 'Active'
        JOIN dbo.SchoolSubjects subject ON subject.Id = assignment.SubjectId AND subject.SchoolId = {schoolId} AND subject.Status = 'Active'
        JOIN dbo.Sections section ON section.Id = assignment.SectionId AND section.SchoolId = {schoolId}
            AND section.AcademicYearId = assignment.AcademicYearId AND section.Status = 'Active'
        JOIN dbo.Grades grade ON grade.Id = section.GradeId AND grade.SchoolId = {schoolId} AND grade.Status = 'Active'
        WHERE teacher.UserId = {userId}
        """);
}
