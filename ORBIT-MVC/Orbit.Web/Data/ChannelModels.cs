using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class EducationalChannel
{
    public Guid Id { get; set; }
    public Guid? SchoolId { get; set; }
    public Guid? AcademicYearId { get; set; }
    public Guid? SubjectId { get; set; }
    public Guid OwnerUserId { get; set; }
    public string Kind { get; set; } = "School";
    public string NameEn { get; set; } = "";
    public string? NameAr { get; set; }
    public string? DescriptionEn { get; set; }
    public string? DescriptionAr { get; set; }
    public Guid? StandaloneSubjectId { get; set; }
    public string? SchoolTargetKey { get; set; }
    public string? JoinCodeHash { get; set; }
    public DateTimeOffset? JoinCodeExpiresAt { get; set; }
    public bool IsPrivate { get; set; } = true;
    public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class ChannelSection
{
    public Guid ChannelId { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid SectionId { get; set; }
    public Guid SubjectId { get; set; }
}

public sealed class ChannelOwnershipChange
{
    public Guid Id { get; set; }
    public Guid ChannelId { get; set; }
    public Guid FromUserId { get; set; }
    public Guid ToUserId { get; set; }
    public Guid ActorId { get; set; }
    public string Reason { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class ChannelMembership
{
    public Guid ChannelId { get; set; }
    public Guid UserId { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime JoinedAt { get; set; }
    public DateTime? LeftAt { get; set; }
}

internal static class ChannelModelConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<EducationalChannel>(row =>
        {
            row.ToTable("Channels", table =>
            {
                table.HasCheckConstraint("CK_Channels_Status", "[Status] IN ('Active','Archived')");
                table.HasCheckConstraint("CK_Channels_Name", "LEN(LTRIM(RTRIM([NameEn]))) > 0");
                table.HasCheckConstraint("CK_Channels_Scope", """
                    ([Kind] = 'School' AND [SchoolId] IS NOT NULL AND [AcademicYearId] IS NOT NULL AND [SubjectId] IS NOT NULL
                        AND [IsPrivate] = 1 AND [StandaloneSubjectId] IS NULL AND [SchoolTargetKey] IS NOT NULL)
                    OR ([Kind] = 'Independent' AND [SchoolId] IS NULL AND [AcademicYearId] IS NULL
                        AND [SubjectId] IS NULL AND [SchoolTargetKey] IS NULL)
                    """);
            });
            row.Property(x => x.Kind).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.NameEn).HasMaxLength(160);
            row.Property(x => x.NameAr).HasMaxLength(160);
            row.Property(x => x.DescriptionEn).HasMaxLength(4000);
            row.Property(x => x.DescriptionAr).HasMaxLength(4000);
            row.Property(x => x.SchoolTargetKey).HasMaxLength(64).IsUnicode(false);
            row.Property(x => x.JoinCodeHash).HasMaxLength(64).IsUnicode(false);
            row.Property(x => x.Version).IsRowVersion();
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SubjectId }).IsUnique().HasFilter(null);
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SubjectId, x.SchoolTargetKey })
                .IsUnique().HasFilter("[Kind] = 'School' AND [Status] = 'Active'");
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchoolSubject>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SubjectId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SubjectCatalogEntry>().WithMany().HasForeignKey(x => x.StandaloneSubjectId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ChannelSection>(row =>
        {
            row.ToTable("ChannelSections");
            row.HasKey(x => new { x.ChannelId, x.SectionId });
            // The migration adds the scoped Channels FK against its nullable SQL unique index.
            row.HasOne<Section>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.ChannelId });
        });
        builder.Entity<ChannelOwnershipChange>(row =>
        {
            row.ToTable("ChannelOwnershipHistory", table =>
            {
                table.HasCheckConstraint("CK_ChannelOwnershipHistory_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
                table.HasCheckConstraint("CK_ChannelOwnershipHistory_DistinctOwners", "[FromUserId] <> [ToUserId]");
            });
            row.Property(x => x.Reason).HasMaxLength(500);
            row.HasOne<EducationalChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.FromUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ToUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ChannelMembership>(row =>
        {
            row.ToTable("ChannelMemberships", table =>
            {
                table.HasCheckConstraint("CK_ChannelMemberships_Status", "[Status] IN ('Active','Left','Removed')");
                table.HasCheckConstraint("CK_ChannelMemberships_LeftAt", "[LeftAt] IS NULL OR [LeftAt] >= [JoinedAt]");
            });
            row.HasKey(x => new { x.ChannelId, x.UserId });
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.HasOne<EducationalChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}

