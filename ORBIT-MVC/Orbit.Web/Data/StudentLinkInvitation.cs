using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// History only: the student invitation feature was removed, so nothing creates or answers these rows any more.
/// The table stays so past records are kept and no database migration is needed.
/// </summary>
public sealed class StudentLinkInvitation
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid SectionId { get; set; }
    public Guid StudentId { get; set; }
    public Guid TargetUserId { get; set; }
    public Guid RequestedById { get; set; }
    public string Status { get; set; } = "Pending";
    public Guid? DecidedById { get; set; }
    public DateTime? DecidedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

internal static class StudentLinkInvitationConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<StudentLinkInvitation>(row =>
        {
            row.ToTable("StudentLinkInvitations", table =>
            {
                table.HasCheckConstraint("CK_StudentLinkInvitations_Status",
                    "[Status] IN ('Pending','Approved','Declined','Cancelled')");
                table.HasCheckConstraint("CK_StudentLinkInvitations_Decision",
                    "([Status]='Pending' AND [DecidedById] IS NULL AND [DecidedAt] IS NULL) OR " +
                    "([Status]<>'Pending' AND [DecidedById] IS NOT NULL AND [DecidedAt] IS NOT NULL)");
                table.HasCheckConstraint("CK_StudentLinkInvitations_Consent",
                    "[Status] NOT IN ('Approved','Declined') OR [DecidedById]=[TargetUserId]");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.SchoolId, x.TargetUserId }).IsUnique().HasFilter("[Status]='Pending'");
            row.HasIndex(x => new { x.TargetUserId, x.CreatedAt });
            row.Property(x => x.Status).HasMaxLength(16).IsUnicode(false)
                .UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<Section>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<StudentRecord>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.TargetUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.RequestedById).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.DecidedById).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
