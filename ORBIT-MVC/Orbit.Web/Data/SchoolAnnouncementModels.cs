using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class SchoolAnnouncement
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid CreatedById { get; set; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string Status { get; set; } = "Draft";
    public DateTimeOffset? ScheduledAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public bool Pinned { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class SchoolAnnouncementTarget
{
    public Guid Id { get; set; }
    public Guid AnnouncementId { get; set; }
    public string Kind { get; set; } = "";
    public Guid? TargetId { get; set; }
}

public sealed class SchoolAnnouncementRecipient
{
    public Guid AnnouncementId { get; set; }
    public Guid UserId { get; set; }
}

public sealed class SchoolAnnouncementAttachment
{
    public Guid Id { get; set; }
    public Guid AnnouncementId { get; set; }
    public string Name { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int Size { get; set; }
    public byte[] Content { get; set; } = [];
}

internal static class SchoolAnnouncementConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<SchoolAnnouncement>(row =>
        {
            row.ToTable("SchoolAnnouncements", table => table.HasCheckConstraint("CK_SchoolAnnouncements_Status",
                "[Status] IN ('Draft','Scheduled','Published','Archived')"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.SchoolId, x.Status, x.ScheduledAt });
            row.HasIndex(x => new { x.SchoolId, x.Pinned, x.PublishedAt });
            row.Property(x => x.Title).HasMaxLength(160).IsRequired();
            row.Property(x => x.Content).HasMaxLength(10000).IsRequired();
            row.Property(x => x.Status).HasMaxLength(16).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<SchoolAnnouncementTarget>(row =>
        {
            row.ToTable("SchoolAnnouncementTargets", table => table.HasCheckConstraint("CK_SchoolAnnouncementTargets_Kind",
                "([Kind] IN ('Teacher','Student') AND [TargetId] IS NULL) OR ([Kind] IN ('Grade','Section','Person') AND [TargetId] IS NOT NULL)"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.AnnouncementId, x.Kind, x.TargetId }).IsUnique();
            row.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.HasOne<SchoolAnnouncement>().WithMany().HasForeignKey(x => x.AnnouncementId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<SchoolAnnouncementRecipient>(row =>
        {
            row.ToTable("SchoolAnnouncementRecipients");
            row.HasKey(x => new { x.AnnouncementId, x.UserId });
            row.HasIndex(x => new { x.UserId, x.AnnouncementId });
            row.HasOne<SchoolAnnouncement>().WithMany().HasForeignKey(x => x.AnnouncementId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<SchoolAnnouncementAttachment>(row =>
        {
            row.ToTable("SchoolAnnouncementAttachments", table => table.HasCheckConstraint("CK_SchoolAnnouncementAttachments_Size",
                "[Size] > 0 AND [Size] <= 5242880"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.AnnouncementId);
            row.Property(x => x.Name).HasMaxLength(160).IsRequired();
            row.Property(x => x.ContentType).HasMaxLength(64).IsUnicode(false).IsRequired();
            row.HasOne<SchoolAnnouncement>().WithMany().HasForeignKey(x => x.AnnouncementId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
