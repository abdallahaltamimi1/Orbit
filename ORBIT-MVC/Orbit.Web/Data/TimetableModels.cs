using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class TimetableRevision
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid SectionId { get; set; }
    public Guid SavedById { get; set; }
    public DateTime SavedAt { get; set; }
    public bool Published { get; set; }
    public bool Current { get; set; }
}

public sealed class TimetableCell
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid SectionId { get; set; }
    public Guid RevisionId { get; set; }
    public Guid AssignmentId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid SchoolTeacherId { get; set; }
    public byte DayNumber { get; set; }
    public byte PeriodNumber { get; set; }
    public string SubjectName { get; set; } = "";
    public string TeacherName { get; set; } = "";
}

public sealed class PublishedTimetableOccupancy
{
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid SectionId { get; set; }
    public Guid CellId { get; set; }
    public Guid SchoolTeacherId { get; set; }
    public byte DayNumber { get; set; }
    public byte PeriodNumber { get; set; }
}

internal static class TimetableModelConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<TimetableRevision>(row =>
        {
            row.ToTable("TimetableRevisions");
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.Id });
            row.HasOne<Section>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id })
                .OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.SavedById).OnDelete(DeleteBehavior.NoAction);
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.Published })
                .IsUnique().HasFilter("[Current] = 1");
        });

        builder.Entity<TimetableCell>(row =>
        {
            row.ToTable("TimetableCells", table =>
            {
                table.HasCheckConstraint("CK_TimetableCells_Day", "[DayNumber] BETWEEN 0 AND 4");
                table.HasCheckConstraint("CK_TimetableCells_Period", "[PeriodNumber] BETWEEN 1 AND 7");
            });
            row.Property(x => x.SubjectName).HasMaxLength(160);
            row.Property(x => x.TeacherName).HasMaxLength(160);
            row.HasIndex(x => new { x.RevisionId, x.DayNumber, x.PeriodNumber }).IsUnique();
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.Id, x.SchoolTeacherId, x.DayNumber, x.PeriodNumber });
            row.HasOne<TimetableRevision>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.RevisionId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.Id })
                .OnDelete(DeleteBehavior.NoAction);
            row.HasOne<TeachingAssignment>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.AssignmentId, x.SectionId, x.SubjectId, x.SchoolTeacherId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SectionId, x.SubjectId, x.SchoolTeacherId })
                .OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<PublishedTimetableOccupancy>(row =>
        {
            row.ToTable("PublishedTimetableOccupancy");
            row.HasKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.DayNumber, x.PeriodNumber });
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SchoolTeacherId, x.DayNumber, x.PeriodNumber }).IsUnique();
            row.HasOne<TimetableCell>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.CellId, x.SchoolTeacherId, x.DayNumber, x.PeriodNumber })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.Id, x.SchoolTeacherId, x.DayNumber, x.PeriodNumber })
                .OnDelete(DeleteBehavior.NoAction);
        });
    }
}

