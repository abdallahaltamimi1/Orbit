using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class LessonPlan
{
    public Guid Id { get; set; }
    public Guid TeacherId { get; set; }
    public Guid? TeachingAssignmentId { get; set; }
    public string Title { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Topic { get; set; } = "";
    public string GradeLevel { get; set; } = "";
    public int DurationMinutes { get; set; }
    public string Objectives { get; set; } = "";
    public string Strategies { get; set; } = "";
    public string Activities { get; set; } = "";
    public string? Materials { get; set; }
    public string? Assessment { get; set; }
    public string? Worksheet { get; set; }
    public string? AnswerKey { get; set; }
    public string? VideoLinks { get; set; }
    public string? UnitTitle { get; set; }
    public string? Curriculum { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string? Equipment { get; set; }
    public string? StudentNeeds { get; set; }
    public string? PriorLearning { get; set; }
    public string? VerticalIntegration { get; set; }
    public string? HorizontalIntegration { get; set; }
    public string? ReflectionSatisfied { get; set; }
    public string? ReflectionChallenges { get; set; }
    public string? ReflectionImprovements { get; set; }
    public string? StrategyCode { get; set; }
    public int SessionCount { get; set; } = 1;
    public string? StageRowsJson { get; set; }
    public string? FollowUpsJson { get; set; }
    public string Status { get; set; } = "Draft";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class LessonPlanShare
{
    public Guid Id { get; set; }
    public Guid LessonPlanId { get; set; }
    public Guid ChannelId { get; set; }
    public Guid SharedById { get; set; }
    public DateTimeOffset SharedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

internal static class LessonPlanConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<LessonPlan>(row =>
        {
            row.ToTable("LessonPlans", table =>
            {
                table.HasCheckConstraint("CK_LessonPlans_Status", "[Status] IN ('Draft','Ready')");
                table.HasCheckConstraint("CK_LessonPlans_Duration", "[DurationMinutes] BETWEEN 10 AND 240");
            });
            row.HasKey(x => x.Id);
            row.Property(x => x.Title).HasMaxLength(160).IsRequired();
            row.Property(x => x.Subject).HasMaxLength(160).IsRequired();
            row.Property(x => x.Topic).HasMaxLength(160).IsRequired();
            row.Property(x => x.GradeLevel).HasMaxLength(80).IsRequired();
            row.Property(x => x.Objectives).HasMaxLength(4000).IsRequired();
            row.Property(x => x.Strategies).HasMaxLength(4000).IsRequired();
            row.Property(x => x.Activities).HasMaxLength(8000).IsRequired();
            row.Property(x => x.Materials).HasMaxLength(4000);
            row.Property(x => x.Assessment).HasMaxLength(4000);
            row.Property(x => x.Worksheet).HasMaxLength(8000);
            row.Property(x => x.AnswerKey).HasMaxLength(8000);
            row.Property(x => x.VideoLinks).HasMaxLength(4000);
            row.Property(x => x.UnitTitle).HasMaxLength(100);
            row.Property(x => x.Curriculum).HasMaxLength(160);
            row.Property(x => x.Equipment).HasMaxLength(1000);
            row.Property(x => x.StudentNeeds).HasMaxLength(4000);
            row.Property(x => x.PriorLearning).HasMaxLength(4000);
            row.Property(x => x.VerticalIntegration).HasMaxLength(4000);
            row.Property(x => x.HorizontalIntegration).HasMaxLength(4000);
            row.Property(x => x.ReflectionSatisfied).HasMaxLength(4000);
            row.Property(x => x.ReflectionChallenges).HasMaxLength(4000);
            row.Property(x => x.ReflectionImprovements).HasMaxLength(4000);
            row.Property(x => x.StrategyCode).HasMaxLength(20).IsUnicode(false);
            row.Property(x => x.SessionCount).HasDefaultValue(1);
            row.ToTable("LessonPlans", table => table.HasCheckConstraint("CK_LessonPlans_SessionCount", "[SessionCount] BETWEEN 1 AND 4"));
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasIndex(x => new { x.TeacherId, x.UpdatedAt });
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<TeachingAssignment>().WithMany().HasForeignKey(x => x.TeachingAssignmentId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<LessonPlanShare>(row =>
        {
            row.ToTable("LessonPlanShares", table => table.HasCheckConstraint("CK_LessonPlanShares_RevokedAt", "[RevokedAt] IS NULL OR [RevokedAt] >= [SharedAt]"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.LessonPlanId, x.ChannelId }).IsUnique()
                .HasFilter("[RevokedAt] IS NULL");
            row.HasIndex(x => new { x.ChannelId, x.RevokedAt });
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<LessonPlan>().WithMany().HasForeignKey(x => x.LessonPlanId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<EducationalChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.SharedById).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
