using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class TeacherLinkInvitation
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid TeacherId { get; set; }
    public Guid TargetUserId { get; set; }
    public Guid RequestedById { get; set; }
    public string Status { get; set; } = "Pending";
    public Guid? DecidedById { get; set; }
    public DateTime? DecidedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

internal static class TeacherLinkInvitationConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<TeacherLinkInvitation>(row =>
        {
            row.ToTable("TeacherLinkInvitations", table =>
            {
                table.HasCheckConstraint("CK_TeacherLinkInvitations_Status",
                    "[Status] IN ('Pending', 'Approved', 'Declined', 'Cancelled')");
                table.HasCheckConstraint("CK_TeacherLinkInvitations_Decision",
                    "([Status] = 'Pending' AND [DecidedById] IS NULL AND [DecidedAt] IS NULL) OR ([Status] <> 'Pending' AND [DecidedById] IS NOT NULL AND [DecidedAt] IS NOT NULL)");
                table.HasCheckConstraint("CK_TeacherLinkInvitations_RecipientDecision",
                    "[Status] NOT IN ('Approved', 'Declined') OR [DecidedById] = [TargetUserId]");
            });
            row.HasOne<AcademicYear>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<TeacherRecord>().WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.TargetUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.RequestedById).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.DecidedById).OnDelete(DeleteBehavior.NoAction);
            row.HasIndex(x => new { x.SchoolId, x.TargetUserId }).IsUnique().HasFilter("[Status] = 'Pending'");
            row.HasIndex(x => new { x.TargetUserId, x.CreatedAt });
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.Property(x => x.Status).HasMaxLength(16).IsUnicode(false)
                .UseCollation("Latin1_General_100_BIN2").HasDefaultValue("Pending");
            row.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            row.Property(x => x.DecidedAt).HasColumnType("datetime2(3)");
            row.Property(x => x.Version).IsRowVersion();
        });
    }
}
