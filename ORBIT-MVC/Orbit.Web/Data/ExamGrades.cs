using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class GradingPolicy
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public byte SemesterNumber { get; set; }
    public int VersionNumber { get; set; }
    public string State { get; set; } = "Draft";
    public Guid CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class GradingCategory
{
    public Guid Id { get; set; }
    public Guid PolicyId { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public decimal WeightPercent { get; set; }
}

public sealed class ExamAssessment
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public byte SemesterNumber { get; set; }
    public Guid SectionId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid AssignmentId { get; set; }
    public Guid SchoolTeacherId { get; set; }
    public Guid PolicyId { get; set; }
    public Guid CategoryId { get; set; }
    public string Title { get; set; } = "";
    public decimal MaximumScore { get; set; }
    public DateTime ScheduledAt { get; set; }
    public string State { get; set; } = "Draft";
    public Guid CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class ExamMark
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid AssessmentId { get; set; }
    public Guid SectionId { get; set; }
    public Guid EnrollmentId { get; set; }
    public Guid PlacementId { get; set; }
    public string State { get; set; } = "Missing";
    public decimal? Score { get; set; }
    public Guid UpdatedById { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class ExamMarkAudit
{
    public Guid Id { get; set; }
    public Guid MarkId { get; set; }
    public int Revision { get; set; }
    public Guid ActorId { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public string Action { get; set; } = "";
    public string? OldState { get; set; }
    public decimal? OldScore { get; set; }
    public string NewState { get; set; } = "";
    public decimal? NewScore { get; set; }
    public string? Reason { get; set; }
}

public sealed class ExamMarkCorrection
{
    public Guid Id { get; set; }
    public Guid MarkId { get; set; }
    public Guid RequestedById { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public string ProposedState { get; set; } = "";
    public decimal? ProposedScore { get; set; }
    public string Reason { get; set; } = "";
    public string State { get; set; } = "Pending";
    public Guid? ReviewedById { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class SemesterReportCard
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public byte SemesterNumber { get; set; }
    public Guid EnrollmentId { get; set; }
    public int VersionNumber { get; set; }
    public Guid? SupersedesId { get; set; }
    public Guid PublishedById { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
    public string? CorrectionReason { get; set; }
}

public sealed class SemesterReportSubject
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public byte SemesterNumber { get; set; }
    public Guid ReportCardId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid PolicyId { get; set; }
    public string SubjectName { get; set; } = "";
    public decimal Percentage { get; set; }
}

public sealed class AnnualReportCard
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid EnrollmentId { get; set; }
    public int VersionNumber { get; set; }
    public Guid Semester1CardId { get; set; }
    public Guid Semester2CardId { get; set; }
    public Guid? SupersedesId { get; set; }
    public Guid PublishedById { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
    public string? CorrectionReason { get; set; }
}

public sealed class AnnualReportSubject
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid ReportCardId { get; set; }
    public Guid SubjectId { get; set; }
    public string SubjectName { get; set; } = "";
    public decimal Semester1Percentage { get; set; }
    public decimal Semester2Percentage { get; set; }
    public decimal AnnualPercentage { get; set; }
}

internal static class ExamGradesConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<GradingPolicy>(row =>
        {
            row.ToTable("GradingPolicies", table =>
            {
                table.HasCheckConstraint("CK_GradingPolicies_Semester", "[SemesterNumber] IN (1,2)");
                table.HasCheckConstraint("CK_GradingPolicies_Version", "[VersionNumber] > 0");
                table.HasCheckConstraint("CK_GradingPolicies_State", "([State] = 'Draft' AND [ActivatedAt] IS NULL) OR ([State] = 'Active' AND [ActivatedAt] IS NOT NULL)");
            });
            row.HasKey(x => x.Id);
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.Id });
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.VersionNumber }).IsUnique();
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber }).IsUnique().HasFilter("[State] = 'Draft'");
            row.Property(x => x.State).HasMaxLength(8).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<GradingCategory>(row =>
        {
            row.ToTable("GradingCategories", table => table.HasCheckConstraint("CK_GradingCategories_Weight", "[WeightPercent] >= 0 AND [WeightPercent] <= 100"));
            row.HasKey(x => x.Id);
            row.HasAlternateKey(x => new { x.PolicyId, x.Id });
            row.HasIndex(x => new { x.PolicyId, x.NormalizedName }).IsUnique();
            row.Property(x => x.Name).HasMaxLength(100).IsRequired();
            row.Property(x => x.NormalizedName).HasMaxLength(100).IsRequired();
            row.Property(x => x.WeightPercent).HasPrecision(5, 2);
            row.HasOne<GradingPolicy>().WithMany().HasForeignKey(x => x.PolicyId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ExamAssessment>(row =>
        {
            row.ToTable("ExamAssessments", table =>
            {
                table.HasCheckConstraint("CK_ExamAssessments_Semester", "[SemesterNumber] IN (1,2)");
                table.HasCheckConstraint("CK_ExamAssessments_Maximum", "[MaximumScore] > 0 AND [MaximumScore] <= 10000");
                table.HasCheckConstraint("CK_ExamAssessments_State", "[State] IN ('Draft','Open','Submitted','Published')");
            });
            row.HasKey(x => x.Id);
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SectionId });
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.SectionId, x.SubjectId });
            row.Property(x => x.Title).HasMaxLength(160).IsRequired();
            row.Property(x => x.MaximumScore).HasPrecision(7, 2);
            row.Property(x => x.State).HasMaxLength(12).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<TeachingAssignment>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.AssignmentId, x.SectionId, x.SubjectId, x.SchoolTeacherId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SectionId, x.SubjectId, x.SchoolTeacherId })
                .OnDelete(DeleteBehavior.NoAction);
            row.HasOne<GradingPolicy>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.PolicyId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.Id })
                .OnDelete(DeleteBehavior.NoAction);
            row.HasOne<GradingCategory>().WithMany().HasForeignKey(x => new { x.PolicyId, x.CategoryId })
                .HasPrincipalKey(x => new { x.PolicyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ExamMark>(row =>
        {
            row.ToTable("ExamMarks", table => table.HasCheckConstraint("CK_ExamMarks_StateScore", "([State] = 'Recorded' AND [Score] IS NOT NULL AND [Score] >= 0) OR ([State] IN ('Missing','Absent') AND [Score] IS NULL)"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.AssessmentId, x.EnrollmentId }).IsUnique();
            row.Property(x => x.State).HasMaxLength(8).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Score).HasPrecision(7, 2);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<ExamAssessment>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.AssessmentId, x.SectionId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SectionId }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<EnrollmentPlacement>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.PlacementId, x.SectionId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.Id, x.SectionId }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<StudentEnrollment>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ExamMarkAudit>(row =>
        {
            row.ToTable("ExamMarkAudits", table => table.HasCheckConstraint("CK_ExamMarkAudits_Revision", "[Revision] > 0"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.MarkId, x.Revision }).IsUnique();
            row.Property(x => x.Action).HasMaxLength(20).IsUnicode(false);
            row.Property(x => x.OldState).HasMaxLength(8).IsUnicode(false);
            row.Property(x => x.NewState).HasMaxLength(8).IsUnicode(false);
            row.Property(x => x.OldScore).HasPrecision(7, 2);
            row.Property(x => x.NewScore).HasPrecision(7, 2);
            row.Property(x => x.Reason).HasMaxLength(500);
            row.HasOne<ExamMark>().WithMany().HasForeignKey(x => x.MarkId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ExamMarkCorrection>(row =>
        {
            row.ToTable("ExamMarkCorrections", table =>
            {
                table.HasCheckConstraint("CK_ExamMarkCorrections_State", "[State] IN ('Pending','Approved','Rejected')");
                table.HasCheckConstraint("CK_ExamMarkCorrections_Proposed", "([ProposedState] = 'Recorded' AND [ProposedScore] IS NOT NULL AND [ProposedScore] >= 0) OR ([ProposedState] IN ('Missing','Absent') AND [ProposedScore] IS NULL)");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.MarkId).IsUnique().HasFilter("[State] = 'Pending'");
            row.Property(x => x.ProposedState).HasMaxLength(8).IsUnicode(false);
            row.Property(x => x.ProposedScore).HasPrecision(7, 2);
            row.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            row.Property(x => x.State).HasMaxLength(8).IsUnicode(false);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<ExamMark>().WithMany().HasForeignKey(x => x.MarkId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.RequestedById).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<SemesterReportCard>(row =>
        {
            row.ToTable("SemesterReportCards", table =>
            {
                table.HasCheckConstraint("CK_SemesterReportCards_Semester", "[SemesterNumber] IN (1,2)");
                table.HasCheckConstraint("CK_SemesterReportCards_Version", "[VersionNumber] > 0");
            });
            row.HasKey(x => x.Id);
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.Id });
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.EnrollmentId, x.VersionNumber }).IsUnique();
            row.HasOne<StudentEnrollment>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SemesterReportCard>().WithMany().HasForeignKey(x => x.SupersedesId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.PublishedById).OnDelete(DeleteBehavior.NoAction);
            row.Property(x => x.CorrectionReason).HasMaxLength(500);
        });
        builder.Entity<SemesterReportSubject>(row =>
        {
            row.ToTable("SemesterReportSubjects", table =>
            {
                table.HasCheckConstraint("CK_SemesterReportSubjects_Percentage", "[Percentage] BETWEEN 0 AND 100");
                table.HasCheckConstraint("CK_SemesterReportSubjects_Semester", "[SemesterNumber] IN (1,2)");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.ReportCardId, x.SubjectId }).IsUnique();
            row.Property(x => x.SubjectName).HasMaxLength(160).IsRequired();
            row.Property(x => x.Percentage).HasPrecision(5, 2);
            row.HasOne<SemesterReportCard>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.ReportCardId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.Id })
                .OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchoolSubject>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SubjectId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<GradingPolicy>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.PolicyId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.Id })
                .OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<AnnualReportCard>(row =>
        {
            row.ToTable("AnnualReportCards", table => table.HasCheckConstraint("CK_AnnualReportCards_Version", "[VersionNumber] > 0"));
            row.HasKey(x => x.Id);
            row.HasAlternateKey(x => new { x.SchoolId, x.AcademicYearId, x.Id });
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.VersionNumber }).IsUnique();
            row.Property(x => x.CorrectionReason).HasMaxLength(500);
            row.HasOne<StudentEnrollment>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SemesterReportCard>().WithMany().HasForeignKey(x => x.Semester1CardId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SemesterReportCard>().WithMany().HasForeignKey(x => x.Semester2CardId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AnnualReportCard>().WithMany().HasForeignKey(x => x.SupersedesId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.PublishedById).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<AnnualReportSubject>(row =>
        {
            row.ToTable("AnnualReportSubjects", table =>
            {
                table.HasCheckConstraint("CK_AnnualReportSubjects_Semester1", "[Semester1Percentage] BETWEEN 0 AND 100");
                table.HasCheckConstraint("CK_AnnualReportSubjects_Semester2", "[Semester2Percentage] BETWEEN 0 AND 100");
                table.HasCheckConstraint("CK_AnnualReportSubjects_Annual", "[AnnualPercentage] BETWEEN 0 AND 100");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.ReportCardId, x.SubjectId }).IsUnique();
            row.Property(x => x.SubjectName).HasMaxLength(160).IsRequired();
            row.Property(x => x.Semester1Percentage).HasPrecision(5, 2);
            row.Property(x => x.Semester2Percentage).HasPrecision(5, 2);
            row.Property(x => x.AnnualPercentage).HasPrecision(5, 2);
            row.HasOne<AnnualReportCard>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.ReportCardId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchoolSubject>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SubjectId })
                .HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
