using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class MonitoringRecord
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid EnrollmentId { get; set; }
    public Guid PlacementId { get; set; }
    public Guid SectionId { get; set; }
    public Guid? SubjectId { get; set; }
    public Guid CreatedById { get; set; }
    public string Kind { get; set; } = "";
    public string? Classification { get; set; }
    public string Notes { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class MonitoringAudit
{
    public Guid Id { get; set; }
    public Guid RecordId { get; set; }
    public Guid ActorId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string Action { get; set; } = "";
    public string? OldClassification { get; set; }
    public string? OldNotes { get; set; }
    public string? NewClassification { get; set; }
    public string NewNotes { get; set; } = "";
}

internal static class AcademicMonitoringConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<MonitoringRecord>(row =>
        {
            row.ToTable("MonitoringRecords", table =>
            {
                table.HasCheckConstraint("CK_MonitoringRecords_Timestamps", "[UpdatedAt] >= [CreatedAt]");
                table.HasCheckConstraint("CK_MonitoringRecords_Classification", """
                    ([Kind] = 'Attendance' AND [Classification] IS NOT NULL AND [Classification] IN ('Present','Absent','Late'))
                    OR ([Kind] = 'Behavior' AND [Classification] IS NOT NULL AND [Classification] IN ('Positive','Concern','Neutral'))
                    OR ([Kind] IN ('Performance','Note') AND [Classification] IS NULL AND LEN(LTRIM(RTRIM([Notes]))) > 0)
                    """);
            });
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.CreatedAt });
            row.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Classification).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Notes).HasMaxLength(2000);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<EnrollmentPlacement>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.PlacementId, x.SectionId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.Id, x.SectionId }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchoolSubject>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SubjectId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<MonitoringAudit>(row =>
        {
            row.ToTable("MonitoringAudits", table => table.HasCheckConstraint("CK_MonitoringAudits_Action", "[Action] IN ('Created','Edited')"));
            row.HasIndex(x => new { x.RecordId, x.OccurredAt });
            row.Property(x => x.Action).HasMaxLength(8).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.OldClassification).HasMaxLength(12);
            row.Property(x => x.NewClassification).HasMaxLength(12);
            row.Property(x => x.OldNotes).HasMaxLength(2000);
            row.Property(x => x.NewNotes).HasMaxLength(2000);
            row.HasOne<MonitoringRecord>().WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}

