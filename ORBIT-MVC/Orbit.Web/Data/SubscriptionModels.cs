using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class OrbitSubscription
{
    public Guid Id { get; set; }
    public string OwnerKind { get; set; } = "";
    public Guid? TeacherUserId { get; set; }
    public Guid? SchoolId { get; set; }
    public string PlanId { get; set; } = "";
    public DateTimeOffset? ProActivatedAt { get; set; }
    public DateTimeOffset? ProExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class SubscriptionUsageEvent
{
    public Guid Id { get; set; }
    public Guid SubscriptionId { get; set; }
    public Guid ActorUserId { get; set; }
    public string ResourceKind { get; set; } = "";
    public Guid? ResourceId { get; set; }
    public Guid? LabSessionId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateTimeOffset CountedAt { get; set; }
}

public sealed class SubscriptionLabSession
{
    public Guid Id { get; set; }
    public Guid SubscriptionId { get; set; }
    public Guid ActorUserId { get; set; }
    public byte[] TokenHash { get; set; } = [];
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class SchoolTeacherSubscriptionPermission
{
    public Guid SchoolTeacherId { get; set; }
    public bool Publishing { get; set; } = true;
    public bool Assignments { get; set; } = true;
    public bool LessonPublishing { get; set; } = true;
    public bool Planning { get; set; } = true;
    public bool Labs { get; set; } = true;
    public bool Classes { get; set; } = true;
    public bool BasicReports { get; set; } = true;
    public bool AdvancedReports { get; set; } = true;
    public bool Productivity { get; set; } = true;
    public Guid UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class SubscriptionAdminAudit
{
    public Guid Id { get; set; }
    public Guid SubscriptionId { get; set; }
    public Guid AdminId { get; set; }
    public string Action { get; set; } = "";
    public string Reason { get; set; } = "";
    public string PreviousPlanId { get; set; } = "";
    public string NewPlanId { get; set; } = "";
    public DateTimeOffset? PreviousProExpiresAt { get; set; }
    public DateTimeOffset? NewProExpiresAt { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

internal static class SubscriptionModelConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<OrbitSubscription>(row =>
        {
            row.ToTable("Subscriptions", table =>
            {
                table.HasCheckConstraint("CK_Subscriptions_Owner", "([OwnerKind]='Teacher' AND [TeacherUserId] IS NOT NULL AND [SchoolId] IS NULL AND [PlanId] IN ('teacher-free','teacher-pro')) OR ([OwnerKind]='School' AND [TeacherUserId] IS NULL AND [SchoolId] IS NOT NULL AND [PlanId] IN ('school-starter','school-pro'))");
                table.HasCheckConstraint("CK_Subscriptions_ProDates", "([PlanId] IN ('teacher-free','school-starter') AND [ProActivatedAt] IS NULL AND [ProExpiresAt] IS NULL) OR ([PlanId] IN ('teacher-pro','school-pro') AND [ProActivatedAt] IS NOT NULL AND ([ProExpiresAt] IS NULL OR [ProExpiresAt] > [ProActivatedAt]))");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.TeacherUserId).IsUnique().HasFilter("[TeacherUserId] IS NOT NULL");
            row.HasIndex(x => x.SchoolId).IsUnique().HasFilter("[SchoolId] IS NOT NULL");
            row.Property(x => x.OwnerKind).HasMaxLength(7).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.PlanId).HasMaxLength(20).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.TeacherUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SubscriptionLabSession>(row =>
        {
            row.ToTable("SubscriptionLabSessions", table =>
                table.HasCheckConstraint("CK_SubscriptionLabSessions_Duration", "[ExpiresAt] = DATEADD(minute, 30, [StartedAt])"));
            row.HasKey(x => x.Id);
            row.HasAlternateKey(x => new { x.Id, x.SubscriptionId, x.ActorUserId });
            row.HasIndex(x => x.TokenHash).IsUnique();
            row.HasIndex(x => new { x.SubscriptionId, x.ActorUserId, x.ExpiresAt });
            row.Property(x => x.TokenHash).HasColumnType("binary(32)").IsRequired();
            row.HasOne<OrbitSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SubscriptionUsageEvent>(row =>
        {
            row.ToTable("SubscriptionUsageEvents", table =>
            {
                table.HasCheckConstraint("CK_SubscriptionUsageEvents_Resource", "([ResourceKind]='Lab' AND [ResourceId] IS NULL AND [LabSessionId] IS NOT NULL) OR ([ResourceKind] IN ('Lesson','Assignment','Job') AND [ResourceId] IS NOT NULL AND [LabSessionId] IS NULL)");
                table.HasCheckConstraint("CK_SubscriptionUsageEvents_Period", "[PeriodStart] = DATEFROMPARTS(YEAR(SWITCHOFFSET([CountedAt], '+00:00')), MONTH(SWITCHOFFSET([CountedAt], '+00:00')), 1)");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.SubscriptionId, x.ResourceKind, x.PeriodStart });
            row.HasIndex(x => new { x.ResourceKind, x.ResourceId }).IsUnique().HasFilter("[ResourceId] IS NOT NULL");
            row.HasIndex(x => x.LabSessionId).IsUnique().HasFilter("[LabSessionId] IS NOT NULL");
            row.Property(x => x.ResourceKind).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.PeriodStart).HasColumnType("date");
            row.HasOne<OrbitSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SubscriptionLabSession>().WithMany()
                .HasForeignKey(x => new { x.LabSessionId, x.SubscriptionId, x.ActorUserId })
                .HasPrincipalKey(x => new { x.Id, x.SubscriptionId, x.ActorUserId })
                .OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SchoolTeacherSubscriptionPermission>(row =>
        {
            row.ToTable("SchoolTeacherSubscriptionPermissions");
            row.HasKey(x => x.SchoolTeacherId);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<SchoolTeacher>().WithOne().HasForeignKey<SchoolTeacherSubscriptionPermission>(x => x.SchoolTeacherId)
                .OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SubscriptionAdminAudit>(row =>
        {
            row.ToTable("SubscriptionAdminAudits", table =>
            {
                table.HasCheckConstraint("CK_SubscriptionAdminAudits_Action", "[Action] IN ('Activate','Extend','Reactivate','Downgrade')");
                table.HasCheckConstraint("CK_SubscriptionAdminAudits_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.SubscriptionId, x.OccurredAt, x.Id });
            row.Property(x => x.Action).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            row.Property(x => x.PreviousPlanId).HasMaxLength(20).IsUnicode(false);
            row.Property(x => x.NewPlanId).HasMaxLength(20).IsUnicode(false);
            row.HasOne<OrbitSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.AdminId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
