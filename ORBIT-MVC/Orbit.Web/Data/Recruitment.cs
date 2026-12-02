using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class RecruitmentOpportunity
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid SubjectId { get; set; }
    public string Title { get; set; } = "";
    public string Location { get; set; } = "";
    public string Employment { get; set; } = "";
    public int Experience { get; set; }
    public string Grades { get; set; } = "";
    public string Skills { get; set; } = "";
    public string Qualifications { get; set; } = "";
    public string Description { get; set; } = "";
    public string Status { get; set; } = "Draft";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class RecruitmentApplication
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid OpportunityId { get; set; }
    public Guid TeacherId { get; set; }
    public string TeacherName { get; set; } = "";
    public string Qualification { get; set; } = "";
    public byte? ExperienceYears { get; set; }
    public string? SubjectName { get; set; }
    public string Message { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class RecruitmentInterview
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid OpportunityId { get; set; }
    public Guid ApplicationId { get; set; }
    public string Status { get; set; } = "Scheduled";
    public string Mode { get; set; } = "";
    public string Location { get; set; } = "";
    public string ExternalUrl { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class RecruitmentAudit
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid OpportunityId { get; set; }
    public Guid? ApplicationId { get; set; }
    public Guid? InterviewId { get; set; }
    public Guid ActorId { get; set; }
    public string Action { get; set; } = "";
    public string? Before { get; set; }
    public string After { get; set; } = "";
    public string? Reason { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

internal static class RecruitmentConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<RecruitmentOpportunity>(row =>
        {
            row.ToTable("Opportunities", table =>
            {
                table.HasCheckConstraint("CK_Opportunities_Status", "[Status] IN ('Draft','Published','Closed')");
                table.HasCheckConstraint("CK_Opportunities_Employment", "[Employment] IN ('FullTime','PartTime')");
                table.HasCheckConstraint("CK_Opportunities_Experience", "[Experience] BETWEEN 0 AND 60");
            });
            row.HasAlternateKey(x => new { x.SchoolId, x.Id });
            row.HasIndex(x => new { x.SchoolId, x.CreatedAt });
            row.HasIndex(x => new { x.Status, x.CreatedAt });
            row.Property(x => x.Title).HasMaxLength(150);
            row.Property(x => x.Location).HasMaxLength(100);
            row.Property(x => x.Grades).HasMaxLength(400);
            row.Property(x => x.Skills).HasMaxLength(800);
            row.Property(x => x.Qualifications).HasMaxLength(800);
            row.Property(x => x.Description).HasMaxLength(3000);
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Employment).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SubjectCatalogEntry>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<RecruitmentApplication>(row =>
        {
            row.ToTable("Applications", table => table.HasCheckConstraint("CK_Applications_Status",
                "[Status] IN ('Pending','Review','Shortlisted','Accepted','Rejected')"));
            row.HasAlternateKey(x => new { x.SchoolId, x.OpportunityId, x.Id });
            row.HasIndex(x => new { x.OpportunityId, x.TeacherId }).IsUnique();
            row.HasIndex(x => new { x.TeacherId, x.CreatedAt });
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.TeacherName).HasMaxLength(160);
            row.Property(x => x.Qualification).HasMaxLength(1000);
            row.Property(x => x.SubjectName).HasMaxLength(160);
            row.Property(x => x.Message).HasMaxLength(2000);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<RecruitmentOpportunity>().WithMany().HasForeignKey(x => new { x.SchoolId, x.OpportunityId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<TeacherRecord>().WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<RecruitmentInterview>(row =>
        {
            row.ToTable("RecruitmentInterviews", table =>
            {
                table.HasCheckConstraint("CK_RecruitmentInterviews_Status", "[Status] IN ('Scheduled','Completed','Cancelled')");
                table.HasCheckConstraint("CK_RecruitmentInterviews_Time", "[EndAt] >= DATEADD(minute,15,[StartAt]) AND [EndAt] <= DATEADD(minute,180,[StartAt])");
                table.HasCheckConstraint("CK_RecruitmentInterviews_Mode", """
                    ([Mode]='Online' AND LEN([ExternalUrl])>0 AND [Location]='')
                    OR ([Mode]='InPerson' AND LEN([Location])>0 AND [ExternalUrl]='')
                    """);
            });
            row.HasAlternateKey(x => new { x.SchoolId, x.OpportunityId, x.ApplicationId, x.Id });
            row.HasIndex(x => new { x.ApplicationId, x.Status, x.StartAt });
            row.HasIndex(x => new { x.SchoolId, x.StartAt });
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Mode).HasMaxLength(8).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Location).HasMaxLength(500);
            row.Property(x => x.ExternalUrl).HasMaxLength(1000);
            row.Property(x => x.Notes).HasMaxLength(1500);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<RecruitmentApplication>().WithMany().HasForeignKey(x => new { x.SchoolId, x.OpportunityId, x.ApplicationId })
                .HasPrincipalKey(x => new { x.SchoolId, x.OpportunityId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<RecruitmentAudit>(row =>
        {
            row.ToTable("RecruitmentAudits", table =>
            {
                table.HasCheckConstraint("CK_RecruitmentAudits_Scope", "[InterviewId] IS NULL OR [ApplicationId] IS NOT NULL");
                table.HasCheckConstraint("CK_RecruitmentAudits_Snapshots", "ISJSON([After])=1 AND ([Before] IS NULL OR ISJSON([Before])=1)");
            });
            row.HasIndex(x => new { x.SchoolId, x.OpportunityId, x.OccurredAt });
            row.Property(x => x.Action).HasMaxLength(24).IsUnicode(false);
            row.Property(x => x.Reason).HasMaxLength(500);
            row.HasOne<RecruitmentOpportunity>().WithMany().HasForeignKey(x => new { x.SchoolId, x.OpportunityId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<RecruitmentApplication>().WithMany().HasForeignKey(x => new { x.SchoolId, x.OpportunityId, x.ApplicationId })
                .HasPrincipalKey(x => new { x.SchoolId, x.OpportunityId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<RecruitmentInterview>().WithMany().HasForeignKey(x => new { x.SchoolId, x.OpportunityId, x.ApplicationId, x.InterviewId })
                .HasPrincipalKey(x => new { x.SchoolId, x.OpportunityId, x.ApplicationId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}

