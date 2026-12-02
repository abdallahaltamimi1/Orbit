using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class EducationalAssignment
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid ChannelId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid CreatedById { get; set; }
    public string Title { get; set; } = "";
    public string Instructions { get; set; } = "";
    public string Status { get; set; } = "Draft";
    public const decimal DefaultMaximumScore = 100m;
    public decimal MaximumScore { get; set; } = DefaultMaximumScore;
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class AssignmentSection
{
    public Guid AssignmentId { get; set; }
    public Guid ChannelId { get; set; }
    public Guid SectionId { get; set; }
}

internal static class EducationalAssignmentConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<EducationalAssignment>(row =>
        {
            row.ToTable("EducationalAssignments", table =>
            {
                table.HasCheckConstraint("CK_EducationalAssignments_State", """
                    ([Status] = 'Draft' AND [PublishedAt] IS NULL AND [ClosedAt] IS NULL)
                    OR ([Status] = 'Published' AND [PublishedAt] IS NOT NULL AND [ClosedAt] IS NULL)
                    OR ([Status] = 'Closed' AND [PublishedAt] IS NOT NULL AND [ClosedAt] >= [PublishedAt])
                    """);
                table.HasCheckConstraint("CK_EducationalAssignments_MaximumScore", "[MaximumScore] BETWEEN 0.01 AND 10000");
                table.HasCheckConstraint("CK_EducationalAssignments_Text",
                    "LEN(LTRIM(RTRIM([Title]))) > 0 AND LEN(LTRIM(RTRIM([Instructions]))) > 0");
            });
            row.HasAlternateKey(x => new { x.Id, x.ChannelId });
            row.HasIndex(x => new { x.ChannelId, x.CreatedAt });
            row.Property(x => x.Title).HasMaxLength(160);
            row.Property(x => x.Instructions).HasMaxLength(8000);
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.MaximumScore).HasPrecision(7, 2).HasDefaultValue(EducationalAssignment.DefaultMaximumScore);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.NoAction);
            // The migration adds the composite FK against the existing nullable channel scope key.
        });
        builder.Entity<AssignmentSection>(row =>
        {
            row.ToTable("AssignmentSections");
            row.HasKey(x => new { x.AssignmentId, x.SectionId });
            row.HasOne<EducationalAssignment>().WithMany().HasForeignKey(x => new { x.AssignmentId, x.ChannelId })
                .HasPrincipalKey(x => new { x.Id, x.ChannelId }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<ChannelSection>().WithMany().HasForeignKey(x => new { x.ChannelId, x.SectionId })
                .OnDelete(DeleteBehavior.NoAction);
        });
    }
}

