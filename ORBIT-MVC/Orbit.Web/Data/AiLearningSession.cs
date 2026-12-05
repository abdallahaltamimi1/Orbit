using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>A student's persistent, formative AI lesson. It is separate from official school assessment.</summary>
public sealed class AiLearningSession
{
    public Guid Id { get; set; }
    public Guid StudentUserId { get; set; }
    public Guid? SchoolId { get; set; }
    public Guid CurriculumEditionId { get; set; }
    public Guid CurriculumNodeId { get; set; }
    public string GradeCode { get; set; } = "";
    public string SubjectCode { get; set; } = "";
    public string Topic { get; set; } = "";
    public string Mode { get; set; } = "Smart";
    public string Language { get; set; } = "ar";
    public string Stage { get; set; } = "Discover";
    /// <summary>Bounded JSON: generated content, practice answers, attempts and source/version stamps stay on the server.</summary>
    public string StateJson { get; set; } = "{}";
    public int CorrectCount { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastActivityAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

internal static class AiLearningSessionConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<AiLearningSession>(row =>
        {
            row.ToTable("LearningSessions", "ai", table =>
            {
                table.HasCheckConstraint("CK_LearningSessions_Mode", "[Mode] IN ('Smart','FromScratch','QuickReview','Examples')");
                table.HasCheckConstraint("CK_LearningSessions_Stage", "[Stage] IN ('Discover','Learn','Practice','Understand','Experiment','Master')");
                table.HasCheckConstraint("CK_LearningSessions_Counts", "[CorrectCount] >= 0 AND [AttemptCount] >= 0 AND [CorrectCount] <= [AttemptCount]");
                table.HasCheckConstraint("CK_LearningSessions_StateSize", "DATALENGTH([StateJson]) <= 131072");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.StudentUserId, x.LastActivityAt });
            row.Property(x => x.Topic).HasMaxLength(200);
            row.Property(x => x.GradeCode).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.SubjectCode).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.Mode).HasMaxLength(16).IsUnicode(false);
            row.Property(x => x.Language).HasMaxLength(2).IsUnicode(false);
            row.Property(x => x.Stage).HasMaxLength(12).IsUnicode(false);
            row.Property(x => x.StateJson).HasColumnType("nvarchar(max)");
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.LastActivityAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.CompletedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.StudentUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AiCurriculumNode>().WithMany().HasForeignKey(x => x.CurriculumEditionId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AiCurriculumNode>().WithMany().HasForeignKey(x => x.CurriculumNodeId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
