using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// One submitted attempt at an AI quiz of a student's personal lesson: who, which lesson and curriculum topic, which quiz, when, the score,
/// and a per-question snapshot (type, prompt, answer given, correct or not). Kept for the student's own history and, later, for learning-progress
/// and weakness analysis. It is formative, private to the student, and separate from official school assessment.
/// </summary>
public sealed class LearningQuizAttempt
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public Guid StudentUserId { get; set; }
    /// <summary>The school the lesson belongs to; null for an independent student.</summary>
    public Guid? SchoolId { get; set; }
    public Guid CurriculumEditionId { get; set; }
    public Guid CurriculumNodeId { get; set; }
    public string SubjectCode { get; set; } = "";
    public string GradeCode { get; set; } = "";
    public string Topic { get; set; } = "";
    public string Language { get; set; } = "ar";
    /// <summary>The quiz (32 hex characters) and its number within the lesson (1 for the first quiz, 2 for a new quiz, ...).</summary>
    public string QuizId { get; set; } = "";
    public int QuizNumber { get; set; }
    /// <summary>1 for the first try of this quiz, 2 for the first retake, ...</summary>
    public int AttemptNumber { get; set; }
    public int Score { get; set; }
    public int Total { get; set; }
    /// <summary>Bounded JSON: per question its id, type (mcq, tf, num), prompt, the answer given, the correct answer and whether it was right.</summary>
    public string QuestionsJson { get; set; } = "[]";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
}

internal static class LearningQuizAttemptConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<LearningQuizAttempt>(row =>
        {
            row.ToTable("LearningQuizAttempts", "ai", table =>
            {
                table.HasCheckConstraint("CK_LearningQuizAttempts_Score", "[Total] BETWEEN 1 AND 10 AND [Score] BETWEEN 0 AND [Total]");
                table.HasCheckConstraint("CK_LearningQuizAttempts_Numbers", "[QuizNumber] >= 1 AND [AttemptNumber] >= 1");
                table.HasCheckConstraint("CK_LearningQuizAttempts_Language", "[Language] IN ('ar','en')");
                table.HasCheckConstraint("CK_LearningQuizAttempts_QuestionsSize", "DATALENGTH([QuestionsJson]) <= 65536");
                table.HasCheckConstraint("CK_LearningQuizAttempts_Times", "[SubmittedAt] >= [StartedAt]");
            });
            row.HasKey(x => x.Id);
            // The student's history per subject (progress and weakness analysis) and per lesson/quiz (retakes).
            row.HasIndex(x => new { x.StudentUserId, x.SubjectCode, x.SubmittedAt });
            row.HasIndex(x => new { x.SessionId, x.QuizId, x.AttemptNumber }).IsUnique();
            row.Property(x => x.SubjectCode).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.GradeCode).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.Topic).HasMaxLength(200);
            row.Property(x => x.Language).HasMaxLength(2).IsUnicode(false);
            row.Property(x => x.QuizId).HasMaxLength(32).IsUnicode(false);
            row.Property(x => x.QuestionsJson).HasColumnType("nvarchar(max)");
            row.Property(x => x.StartedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.SubmittedAt).HasColumnType("datetimeoffset(3)");
            // Deleting a personal lesson deletes its quiz history with it (the student's own data).
            row.HasOne<AiLearningSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.StudentUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AiCurriculumNode>().WithMany().HasForeignKey(x => x.CurriculumNodeId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
