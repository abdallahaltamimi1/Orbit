using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class StudentLearningProgress
{
    public Guid UserId { get; set; }
    public string TopicKey { get; set; } = "";
    public bool Understood { get; set; }
    public string CorrectQuestions { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class StudentQuizAttempt
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Answers { get; set; } = "";
    public int Correct { get; set; }
    public int Score { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
}

public sealed class StudentAchievement
{
    public Guid UserId { get; set; }
    public string Key { get; set; } = "";
    public int Xp { get; set; }
    public DateTimeOffset AwardedAt { get; set; }
}

internal static class StudentLearningConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<StudentLearningProgress>(row =>
        {
            row.ToTable("StudentLearningProgress");
            row.HasKey(x => new { x.UserId, x.TopicKey });
            row.Property(x => x.TopicKey).HasMaxLength(100).IsUnicode(false);
            row.Property(x => x.CorrectQuestions).HasMaxLength(100).IsUnicode(false);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<StudentQuizAttempt>(row =>
        {
            row.ToTable("StudentQuizAttempts", table => table.HasCheckConstraint("CK_StudentQuizAttempts_Score", "[Score] BETWEEN 0 AND 100 AND [Correct] BETWEEN 0 AND 3"));
            row.HasKey(x => x.Id);
            row.Property(x => x.Answers).HasMaxLength(16).IsUnicode(false);
            row.HasIndex(x => new { x.UserId, x.SubmittedAt });
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<StudentAchievement>(row =>
        {
            row.ToTable("StudentAchievements", table => table.HasCheckConstraint("CK_StudentAchievements_Xp", "[Xp] IN (15,20,30,50)"));
            row.HasKey(x => new { x.UserId, x.Key });
            row.Property(x => x.Key).HasMaxLength(24).IsUnicode(false);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
