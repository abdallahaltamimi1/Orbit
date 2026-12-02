using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Orbit.Web.Data;

internal sealed class AcademicYearConfiguration : IEntityTypeConfiguration<AcademicYear>
{
    public void Configure(EntityTypeBuilder<AcademicYear> year)
    {
        year.ToTable("AcademicYears", table =>
        {
            table.HasCheckConstraint("CK_AcademicYears_Status_Values", "[Status] IN ('Upcoming', 'Active', 'Archived')");
            table.HasCheckConstraint("CK_AcademicYears_Name_Nonblank", "LEN(LTRIM(RTRIM([Name]))) > 0");
            table.HasCheckConstraint("CK_AcademicYears_NormalizedName_Nonblank", "LEN(LTRIM(RTRIM([NormalizedName]))) > 0");
            table.HasCheckConstraint("CK_AcademicYears_Dates", "[EndDate] > [StartDate]");
        });

        year.HasKey(x => x.Id).IsClustered(false);
        year.HasAlternateKey(x => new { x.SchoolId, x.Id }).IsClustered();
        year.HasAlternateKey(x => new { x.SchoolId, x.NormalizedName });
        year.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
        year.HasIndex(x => new { x.SchoolId, x.StartDate, x.EndDate });
        year.HasIndex(x => x.SchoolId).IsUnique().HasFilter("[Status] = 'Active'");

        year.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        year.Property(x => x.Name).HasMaxLength(100);
        year.Property(x => x.NormalizedName).HasMaxLength(100);
        year.Property(x => x.StartDate).HasColumnType("date");
        year.Property(x => x.EndDate).HasColumnType("date");
        year.Property(x => x.Status).HasMaxLength(12).IsUnicode(false)
            .UseCollation("Latin1_General_100_BIN2").HasDefaultValue("Upcoming");
        year.Property(x => x.ActivatedAt).HasColumnType("datetime2(3)");
        year.Property(x => x.ArchivedAt).HasColumnType("datetime2(3)");
        year.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        year.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        year.Property(x => x.Version).IsRowVersion();
    }
}
