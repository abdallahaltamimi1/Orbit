using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class AssignmentEvaluation
{
    public Guid Id { get; set; }
    public Guid SubmissionId { get; set; }
    public Guid EvaluatorId { get; set; }
    public decimal Score { get; set; }
    public string Feedback { get; set; } = "";
    public string State { get; set; } = "Draft";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class AssignmentEvaluationAudit
{
    public Guid Id { get; set; }
    public Guid EvaluationId { get; set; }
    public int Revision { get; set; }
    public Guid ActorId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string Action { get; set; } = "";
    public decimal? OldScore { get; set; }
    public string? OldFeedback { get; set; }
    public string? OldState { get; set; }
    public decimal NewScore { get; set; }
    public string NewFeedback { get; set; } = "";
    public string NewState { get; set; } = "";
}

internal static class AssignmentEvaluationConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<AssignmentEvaluation>(row =>
        {
            row.ToTable("AssignmentEvaluations", table =>
            {
                table.HasCheckConstraint("CK_AssignmentEvaluations_Score", "[Score] BETWEEN 0 AND 10000");
                table.HasCheckConstraint("CK_AssignmentEvaluations_State",
                    "[State] IN ('Draft', 'Published') AND ([State] = 'Draft' OR [ReleasedAt] IS NOT NULL)");
                table.HasCheckConstraint("CK_AssignmentEvaluations_Timestamps",
                    "[UpdatedAt] >= [CreatedAt] AND ([ReleasedAt] IS NULL OR [ReleasedAt] BETWEEN [CreatedAt] AND [UpdatedAt])");
            });
            row.HasIndex(x => x.SubmissionId).IsUnique();
            row.Property(x => x.Score).HasPrecision(7, 2);
            row.Property(x => x.Feedback).HasMaxLength(4000);
            row.Property(x => x.State).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<AssignmentSubmission>().WithMany().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.EvaluatorId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<AssignmentEvaluationAudit>(row =>
        {
            row.ToTable("AssignmentEvaluationAudits", table =>
            {
                table.HasCheckConstraint("CK_AssignmentEvaluationAudits_Revision", "[Revision] > 0");
                table.HasCheckConstraint("CK_AssignmentEvaluationAudits_Action",
                    "[Action] IN ('Created','Edited','Published','Corrected') AND " +
                    "(([Action] IN ('Published','Corrected') AND [NewState] = 'Published') OR " +
                    "([Action] IN ('Created','Edited') AND [NewState] = 'Draft'))");
            });
            row.HasIndex(x => new { x.EvaluationId, x.Revision }).IsUnique();
            row.Property(x => x.OldScore).HasPrecision(7, 2);
            row.Property(x => x.NewScore).HasPrecision(7, 2);
            row.Property(x => x.OldFeedback).HasMaxLength(4000);
            row.Property(x => x.NewFeedback).HasMaxLength(4000);
            row.Property(x => x.Action).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.OldState).HasMaxLength(12).IsUnicode(false);
            row.Property(x => x.NewState).HasMaxLength(12).IsUnicode(false);
            row.HasOne<AssignmentEvaluation>().WithMany().HasForeignKey(x => x.EvaluationId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}

