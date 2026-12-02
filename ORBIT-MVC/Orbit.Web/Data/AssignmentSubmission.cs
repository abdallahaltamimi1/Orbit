using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class AssignmentSubmission
{
    public Guid Id { get; set; }
    public Guid AssignmentId { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid StudentId { get; set; }
    public string Text { get; set; } = "";
    public DateTimeOffset SubmittedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public bool Late { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class SubmissionAttachment
{
    public Guid Id { get; set; }
    public Guid SubmissionId { get; set; }
    public Guid StudentId { get; set; }
    public string DisplayName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int Size { get; set; }
    public byte[] Content { get; set; } = [];
}

internal static class AssignmentSubmissionConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<AssignmentSubmission>(row =>
        {
            row.ToTable("AssignmentSubmissions", table =>
            {
                table.HasCheckConstraint("CK_AssignmentSubmissions_Timestamps", "[UpdatedAt] >= [SubmittedAt]");
                table.HasCheckConstraint("CK_AssignmentSubmissions_Text", "LEN(LTRIM(RTRIM([Text]))) > 0");
            });
            row.HasIndex(x => new { x.AssignmentId, x.StudentId }).IsUnique();
            row.HasAlternateKey(x => new { x.Id, x.StudentId });
            row.Property(x => x.Text).HasMaxLength(8000);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<EducationalAssignment>().WithMany()
                .HasForeignKey(x => new { x.AssignmentId, x.SchoolId, x.AcademicYearId })
                .HasPrincipalKey(x => new { x.Id, x.SchoolId, x.AcademicYearId }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<StudentEnrollment>().WithMany()
                .HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.StudentId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.StudentId }).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<SubmissionAttachment>(row =>
        {
            row.ToTable("SubmissionAttachments", table =>
            {
                table.HasCheckConstraint("CK_SubmissionAttachments_Size", "[Size] > 0 AND [Size] = DATALENGTH([Content])");
                table.HasCheckConstraint("CK_SubmissionAttachments_Type",
                    "[ContentType] IN ('application/pdf', 'image/jpeg', 'image/png', 'image/webp')");
            });
            row.Property(x => x.DisplayName).HasMaxLength(160);
            row.Property(x => x.ContentType).HasMaxLength(32).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.HasOne<AssignmentSubmission>().WithMany()
                .HasForeignKey(x => new { x.SubmissionId, x.StudentId })
                .HasPrincipalKey(x => new { x.Id, x.StudentId }).OnDelete(DeleteBehavior.NoAction);
        });
    }
}

