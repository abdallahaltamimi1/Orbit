using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class PromotionBatch
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid SourceYearId { get; set; }
    public Guid TargetYearId { get; set; }
    public Guid ExecutedById { get; set; }
    public DateTimeOffset ExecutedAt { get; set; }
}

public sealed class PromotionDecision
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public Guid SchoolId { get; set; }
    public Guid SourceYearId { get; set; }
    public Guid TargetYearId { get; set; }
    public Guid SourceEnrollmentId { get; set; }
    public Guid SourcePlacementId { get; set; }
    public Guid? TargetEnrollmentId { get; set; }
    public Guid? TargetPlacementId { get; set; }
    public string Outcome { get; set; } = "";
}

public sealed class PromotionCorrection
{
    public Guid Id { get; set; }
    public Guid DecisionId { get; set; }
    public Guid ActorId { get; set; }
    public string Reason { get; set; } = "";
    public DateTimeOffset CorrectedAt { get; set; }
}

internal static class StudentPromotionConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<PromotionBatch>(row =>
        {
            row.ToTable("PromotionBatches", table =>
                table.HasCheckConstraint("CK_PromotionBatches_Years", "[SourceYearId] <> [TargetYearId]"));
            row.HasAlternateKey(x => new { x.Id, x.SchoolId, x.SourceYearId, x.TargetYearId });
            row.HasIndex(x => new { x.SchoolId, x.ExecutedAt });
            row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SourceYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.TargetYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ExecutedById).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<PromotionDecision>(row =>
        {
            row.ToTable("PromotionDecisions", table => table.HasCheckConstraint("CK_PromotionDecisions_Outcome", """
                ([Outcome] IN ('Promote','Repeat') AND [TargetEnrollmentId] IS NOT NULL AND [TargetPlacementId] IS NOT NULL)
                OR ([Outcome] IN ('Graduate','Exclude') AND [TargetEnrollmentId] IS NULL AND [TargetPlacementId] IS NULL)
                """));
            row.Property(x => x.Outcome).HasMaxLength(8).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.HasIndex(x => x.SourceEnrollmentId).IsUnique();
            row.HasIndex(x => x.TargetEnrollmentId).IsUnique().HasFilter("[TargetEnrollmentId] IS NOT NULL");
            row.HasOne<PromotionBatch>().WithMany().HasForeignKey(x => new { x.BatchId, x.SchoolId, x.SourceYearId, x.TargetYearId })
                .HasPrincipalKey(x => new { x.Id, x.SchoolId, x.SourceYearId, x.TargetYearId }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<EnrollmentPlacement>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, AcademicYearId = x.SourceYearId, EnrollmentId = x.SourceEnrollmentId, Id = x.SourcePlacementId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<EnrollmentPlacement>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, AcademicYearId = x.TargetYearId, EnrollmentId = x.TargetEnrollmentId, Id = x.TargetPlacementId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<PromotionCorrection>(row =>
        {
            row.ToTable("PromotionCorrections", table =>
                table.HasCheckConstraint("CK_PromotionCorrections_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0"));
            row.Property(x => x.Reason).HasMaxLength(500);
            row.HasIndex(x => x.DecisionId).IsUnique();
            row.HasOne<PromotionDecision>().WithMany().HasForeignKey(x => x.DecisionId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}

public static class PromotionRules
{
    public static IQueryable<Guid> Graduates(OrbitIdentityContext db, Guid schoolId, DateOnly before) =>
        from decision in db.Set<PromotionDecision>()
        join enrollment in db.Set<StudentEnrollment>() on decision.SourceEnrollmentId equals enrollment.Id
        join year in db.Set<AcademicYear>() on decision.SourceYearId equals year.Id
        where decision.SchoolId == schoolId && decision.Outcome == "Graduate" && year.EndDate < before &&
            !db.Set<PromotionCorrection>().Any(correction => correction.DecisionId == decision.Id)
        select enrollment.StudentId;
}

