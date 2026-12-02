using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

internal static class ClassModelConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Grade>(grade =>
        {
            grade.ToTable("Grades", table =>
            {
                table.HasCheckConstraint("CK_Grades_Status_Values", "[Status] IN ('Active', 'Archived')");
                table.HasCheckConstraint("CK_Grades_Name_Nonblank", "LEN(LTRIM(RTRIM([Name]))) > 0");
                table.HasCheckConstraint("CK_Grades_NormalizedName_Nonblank", "LEN(LTRIM(RTRIM([NormalizedName]))) > 0");
                table.HasCheckConstraint("CK_Grades_NumericLevel", "[NumericLevel] BETWEEN 1 AND 12");
            });
            grade.HasKey(x => x.Id).IsClustered(false);
            grade.HasAlternateKey(x => new { x.SchoolId, x.Id }).IsClustered();
            grade.HasAlternateKey(x => new { x.SchoolId, x.NormalizedName });
            grade.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            grade.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            grade.Property(x => x.Name).HasMaxLength(40);
            grade.Property(x => x.NormalizedName).HasMaxLength(40);
            grade.Property(x => x.Status).HasMaxLength(12).IsUnicode(false)
                .UseCollation("Latin1_General_100_BIN2").HasDefaultValue("Active");
            grade.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            grade.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            grade.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<Section>(section =>
        {
            section.ToTable("Sections", table =>
            {
                table.HasCheckConstraint("CK_Sections_Status_Values", "[Status] IN ('Active', 'Archived')");
                table.HasCheckConstraint("CK_Sections_Name_Nonblank", "LEN(LTRIM(RTRIM([Name]))) > 0");
                table.HasCheckConstraint("CK_Sections_NormalizedName_Nonblank", "LEN(LTRIM(RTRIM([NormalizedName]))) > 0");
            });
            section.HasKey(x => x.Id).IsClustered(false);
            section.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).IsClustered();
            section.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id, x.GradeId });
            section.HasAlternateKey(x => new { x.SchoolId, x.Id });
            section.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.GradeId, x.NormalizedName });
            section.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            section.HasOne<AcademicYear>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            section.HasOne<Grade>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.GradeId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            section.HasIndex(x => new { x.SchoolId, x.GradeId });
            section.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            section.Property(x => x.Name).HasMaxLength(40);
            section.Property(x => x.NormalizedName).HasMaxLength(40);
            section.Property(x => x.Status).HasMaxLength(12).IsUnicode(false)
                .UseCollation("Latin1_General_100_BIN2").HasDefaultValue("Active");
            section.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            section.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            section.Property(x => x.Version).IsRowVersion();
        });
    }
}
