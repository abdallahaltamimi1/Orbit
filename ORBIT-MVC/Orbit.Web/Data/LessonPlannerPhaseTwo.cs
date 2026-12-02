using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class LessonPlanTemplate
{
    public Guid Id { get; set; }
    public Guid TeacherId { get; set; }
    public string Name { get; set; } = "";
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
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class LessonPlanResource
{
    public Guid Id { get; set; }
    public Guid LessonPlanId { get; set; }
    public string DisplayName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int Size { get; set; }
    public byte[] Content { get; set; } = [];
    public DateTimeOffset UploadedAt { get; set; }
}

internal static class LessonPlannerPhaseTwoConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<LessonPlanTemplate>(row =>
        {
            row.ToTable("LessonPlanTemplates", table => table.HasCheckConstraint(
                "CK_LessonPlanTemplates_Duration", "[DurationMinutes] BETWEEN 10 AND 240"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.TeacherId, x.UpdatedAt });
            row.Property(x => x.Name).HasMaxLength(160).IsRequired();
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
            row.ToTable("LessonPlanTemplates", table => table.HasCheckConstraint("CK_LessonPlanTemplates_SessionCount", "[SessionCount] BETWEEN 1 AND 4"));
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<LessonPlanResource>(row =>
        {
            row.ToTable("LessonPlanResources", table =>
            {
                table.HasCheckConstraint("CK_LessonPlanResources_Size", "[Size] > 0 AND [Size] = DATALENGTH([Content])");
                table.HasCheckConstraint("CK_LessonPlanResources_Type",
                    "[ContentType] IN ('application/pdf', 'image/jpeg', 'image/png', 'image/webp')");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.LessonPlanId);
            row.Property(x => x.DisplayName).HasMaxLength(160).IsRequired();
            row.Property(x => x.ContentType).HasMaxLength(32).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.HasOne<LessonPlan>().WithMany().HasForeignKey(x => x.LessonPlanId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
