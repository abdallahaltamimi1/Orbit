using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class AdminAccountAudit
{
    public Guid Id { get; set; }
    public Guid ActorId { get; set; }
    public Guid TargetId { get; set; }
    public string Action { get; set; } = "";
    public string PreviousStatus { get; set; } = "";
    public string NewStatus { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public string? Reason { get; set; }
}

internal static class AdminAccountAuditConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<AdminAccountAudit>(row =>
        {
            row.ToTable("AdminAccountAudits", table =>
            {
                table.HasCheckConstraint("CK_AdminAccountAudits_Action", "[Action] IN ('Suspend','Reactivate','ProfileEdit','Archive')");
                table.HasCheckConstraint("CK_AdminAccountAudits_Transition",
                    "([Action]='Suspend' AND [PreviousStatus]='Active' AND [NewStatus]='Suspended') OR ([Action]='Reactivate' AND [PreviousStatus]='Suspended' AND [NewStatus]='Active') OR ([Action]='ProfileEdit' AND [PreviousStatus]=[NewStatus]) OR ([Action]='Archive' AND [PreviousStatus] IN ('Active','Suspended') AND [NewStatus]='Archived')");
                table.HasCheckConstraint("CK_AdminAccountAudits_DistinctUsers", "[ActorId] <> [TargetId] OR [Action]='ProfileEdit'");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.TargetId, x.OccurredAt });
            row.HasIndex(x => new { x.ActorId, x.OccurredAt });
            row.Property(x => x.Action).HasMaxLength(12).IsUnicode(false);
            row.Property(x => x.PreviousStatus).HasMaxLength(16).IsUnicode(false);
            row.Property(x => x.NewStatus).HasMaxLength(16).IsUnicode(false);
            row.Property(x => x.Reason).HasMaxLength(500);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.TargetId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
