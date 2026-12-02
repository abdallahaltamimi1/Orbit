using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class ChannelPostReport
{
    public Guid Id { get; set; }
    public Guid PostId { get; set; }
    public Guid ReporterId { get; set; }
    public string Reason { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
}

public sealed class AdminModerationAudit
{
    public Guid Id { get; set; }
    public Guid AdminId { get; set; }
    public Guid PostId { get; set; }
    public Guid ChannelId { get; set; }
    public Guid? SchoolId { get; set; }
    public string Action { get; set; } = "";
    public string Reason { get; set; } = "";
    public string PreviousState { get; set; } = "";
    public string NewState { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
}

internal static class AdminModerationConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<ChannelPostReport>(row =>
        {
            row.ToTable("ChannelPostReports");
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.PostId, x.ReporterId }).IsUnique();
            row.HasIndex(x => new { x.PostId, x.ResolvedAt });
            row.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            row.HasOne<ChannelPost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<AdminModerationAudit>(row =>
        {
            row.ToTable("AdminModerationAudits", table => table.HasCheckConstraint("CK_AdminModerationAudits_Action",
                "[Action] IN ('Dismiss','Hide','Restore')"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.PostId, x.OccurredAt });
            row.Property(x => x.Action).HasMaxLength(12).IsUnicode(false);
            row.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            row.Property(x => x.PreviousState).HasMaxLength(12).IsUnicode(false);
            row.Property(x => x.NewState).HasMaxLength(12).IsUnicode(false);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.AdminId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<ChannelPost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<EducationalChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
