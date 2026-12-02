using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

internal static class EnrollmentModelConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<SchoolStudent>(row =>
        {
            row.ToTable("SchoolStudents", table =>
            {
                table.HasCheckConstraint("CK_SchoolStudents_Status_Values", "[Status] IN ('Enrolled', 'Inactive', 'TransferredOut')");
                table.HasCheckConstraint("CK_SchoolStudents_StudentCode_Nonblank", "LEN(LTRIM(RTRIM([StudentCode]))) > 0");
                table.HasCheckConstraint("CK_SchoolStudents_NormalizedCode_Nonblank", "LEN(LTRIM(RTRIM([NormalizedCode]))) > 0");
            });
            row.HasKey(x => x.Id).IsClustered(false);
            row.HasAlternateKey(x => new { x.SchoolId, x.Id }).IsClustered();
            row.HasAlternateKey(x => new { x.SchoolId, x.Id, x.StudentId });
            row.HasAlternateKey(x => new { x.SchoolId, x.StudentId });
            row.HasAlternateKey(x => new { x.SchoolId, x.NormalizedCode });
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<StudentRecord>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.NoAction);
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.Property(x => x.StudentCode).HasMaxLength(40);
            row.Property(x => x.NormalizedCode).HasMaxLength(40);
            row.Property(x => x.Status).HasMaxLength(16).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").HasDefaultValue("Enrolled");
            row.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<StudentEnrollment>(row =>
        {
            row.ToTable("StudentEnrollments", table =>
            {
                table.HasCheckConstraint("CK_StudentEnrollments_Status_Values", "[Status] IN ('Enrolled', 'Withdrawn', 'TransferredOut', 'Completed')");
                table.HasCheckConstraint("CK_StudentEnrollments_EndedAt", "[EndedAt] IS NULL OR [EndedAt] >= [EnrolledAt]");
            });
            row.HasKey(x => x.Id).IsClustered(false);
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).IsClustered();
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SchoolStudentId });
            row.HasAlternateKey(x => new { x.SchoolId, x.Id });
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.SchoolStudentId });
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.StudentId });
            row.HasIndex(x => new { x.StudentId, x.AcademicYearId });
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.Status });
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchoolStudent>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SchoolStudentId, x.StudentId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id, x.StudentId }).OnDelete(DeleteBehavior.NoAction);
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.Property(x => x.Status).HasMaxLength(16).IsUnicode(false).UseCollation("Latin1_General_100_BIN2").HasDefaultValue("Enrolled");
            row.Property(x => x.EnrolledAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.EndedAt).HasColumnType("datetime2(3)");
            row.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<EnrollmentPlacement>(row =>
        {
            row.ToTable("EnrollmentPlacements", table =>
            {
                table.HasCheckConstraint("CK_EnrollmentPlacements_EffectiveTo", "[EffectiveTo] IS NULL OR [EffectiveTo] > [EffectiveFrom]");
                table.HasCheckConstraint("CK_EnrollmentPlacements_Previous", "[PreviousPlacementId] IS NULL OR ([PreviousPlacementId] <> [Id] AND [Reason] IS NOT NULL)");
                table.HasCheckConstraint("CK_EnrollmentPlacements_Reason_Nonblank", "[Reason] IS NULL OR LEN(LTRIM(RTRIM([Reason]))) > 0");
                table.HasCheckConstraint("CK_EnrollmentPlacements_GradeNameSnapshot_Nonblank", "LEN(LTRIM(RTRIM([GradeNameSnapshot]))) > 0");
                table.HasCheckConstraint("CK_EnrollmentPlacements_SectionNameSnapshot_Nonblank", "LEN(LTRIM(RTRIM([SectionNameSnapshot]))) > 0");
            });
            row.HasKey(x => x.Id).IsClustered(false);
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.Id });
            row.HasAlternateKey(x => new { x.SchoolId, x.Id });
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id });
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SectionId });
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId }).IsUnique().HasFilter("[EffectiveTo] IS NULL");
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.EffectiveFrom, x.EffectiveTo });
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<StudentEnrollment>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<Section>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<EnrollmentPlacement>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.PreviousPlacementId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.Property(x => x.GradeNameSnapshot).HasMaxLength(40);
            row.Property(x => x.SectionNameSnapshot).HasMaxLength(40);
            row.Property(x => x.Reason).HasMaxLength(500);
            row.Property(x => x.EffectiveFrom).HasColumnType("datetime2(3)");
            row.Property(x => x.EffectiveTo).HasColumnType("datetime2(3)");
            row.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        });
    }
}
