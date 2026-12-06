using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

internal static class TeachingModelConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<SchoolSubject>(row =>
        {
            row.ToTable("SchoolSubjects", table =>
            {
                table.HasCheckConstraint("CK_SchoolSubjects_Status_Values", "[Status] IN ('Active', 'Archived')");
                table.HasCheckConstraint("CK_SchoolSubjects_Name_Nonblank", "LEN(LTRIM(RTRIM([Name]))) > 0");
                table.HasCheckConstraint("CK_SchoolSubjects_NormalizedName_Nonblank", "LEN(LTRIM(RTRIM([NormalizedName]))) > 0");
                table.HasCheckConstraint("CK_SchoolSubjects_Status_Nonblank", "LEN(LTRIM(RTRIM([Status]))) > 0");
            });
            row.HasKey(x => x.Id).IsClustered(false);
            row.HasAlternateKey(x => new { x.SchoolId, x.NormalizedName });
            row.HasAlternateKey(x => new { x.SchoolId, x.Id }).IsClustered();
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SubjectCatalogEntry>().WithMany().HasForeignKey(x => x.CatalogSubjectId).OnDelete(DeleteBehavior.NoAction);
            row.HasIndex(x => new { x.SchoolId, x.CatalogSubjectId }).IsUnique().HasFilter("[CatalogSubjectId] IS NOT NULL");
            row.HasIndex(x => x.CatalogSubjectId);
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.Property(x => x.Name).HasMaxLength(160);
            row.Property(x => x.NameAr).HasMaxLength(160);
            row.Property(x => x.NameEn).HasMaxLength(160);
            row.Property(x => x.Description).HasMaxLength(250);
            row.Property(x => x.NormalizedName).HasMaxLength(160);
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").HasDefaultValue("Active");
            row.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<SchoolTeacher>(row =>
        {
            row.ToTable("SchoolTeachers", table =>
            {
                table.HasCheckConstraint("CK_SchoolTeachers_Status_Values", "[Status] IN ('Active', 'Inactive')");
                table.HasCheckConstraint("CK_SchoolTeachers_Status_Nonblank", "LEN(LTRIM(RTRIM([Status]))) > 0");
            });
            row.HasKey(x => x.Id).IsClustered(false);
            row.HasAlternateKey(x => new { x.SchoolId, x.TeacherId });
            row.HasAlternateKey(x => new { x.SchoolId, x.Id, x.TeacherId });
            row.HasAlternateKey(x => new { x.SchoolId, x.Id }).IsClustered();
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<TeacherRecord>().WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.NoAction);
            row.HasIndex(x => x.TeacherId);
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").HasDefaultValue("Active");
            row.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<TeachingAssignment>(row =>
        {
            row.ToTable("TeachingAssignments", table =>
            {
                table.HasCheckConstraint("CK_TeachingAssignments_Status_Values", "[Status] IN ('Active', 'Retired')");
                table.HasCheckConstraint("CK_TeachingAssignments_Status_Nonblank", "LEN(LTRIM(RTRIM([Status]))) > 0");
            });
            row.HasKey(x => x.Id).IsClustered(false);
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SectionId, x.SubjectId, x.SchoolTeacherId });
            row.HasAlternateKey(x => new { x.SchoolId, x.Id });
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).IsClustered();
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<Section>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchoolSubject>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SubjectId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchoolTeacher>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SchoolTeacherId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SchoolTeacherId, x.Status });
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.SubjectId }).IsUnique().HasFilter("[Status] = 'Active'");
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SectionId });
            row.HasIndex(x => new { x.SchoolId, x.SubjectId });
            row.HasIndex(x => new { x.SchoolId, x.SchoolTeacherId });
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").HasDefaultValue("Active");
            row.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<TeachingAssignmentHistory>(row =>
        {
            row.ToTable("TeachingAssignmentHistory", table =>
            {
                table.HasCheckConstraint("CK_TeachingAssignmentHistory_Action_Values", "[Action] IN ('Created', 'Retired')");
                table.HasCheckConstraint("CK_TeachingAssignmentHistory_Action_Nonblank", "LEN(LTRIM(RTRIM([Action]))) > 0");
                table.HasCheckConstraint("CK_TeachingAssignmentHistory_Reason_Nonblank", "[Reason] IS NULL OR LEN(LTRIM(RTRIM([Reason]))) > 0");
                table.HasCheckConstraint("CK_TeachingAssignmentHistory_Reason", "([Action] <> 'Retired' AND [ReplacesAssignmentId] IS NULL) OR [Reason] IS NOT NULL");
            });
            row.HasKey(x => x.Id).IsClustered(false);
            row.HasAlternateKey(x => new { x.SchoolId, x.Id });
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id });
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<TeachingAssignment>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.AssignmentId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<TeachingAssignment>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.ReplacesAssignmentId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.AssignmentId, x.CreatedAt });
            row.HasIndex(x => x.ActorId);
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.ReplacesAssignmentId });
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.Property(x => x.Action).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Reason).HasMaxLength(500);
            row.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        });
    }
}
