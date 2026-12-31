using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// What a school submitted so ORBIT can verify it, and the three checks the platform admin recorded. One per school.
/// Schools approved before this workflow existed have no row and keep working. This is ORBIT verification, not government licensing.
/// </summary>
public sealed class SchoolApplication
{
    public Guid SchoolId { get; set; }
    public string Governorate { get; set; } = "";
    public string EducationDirectorate { get; set; } = "";
    public string OfficialEmail { get; set; } = "";
    public string ApplicantName { get; set; } = "";
    public string ApplicantJobTitle { get; set; } = "";
    /// <summary>Private and foreign schools only.</summary>
    public string? LicenseNumber { get; set; }
    public string? NationalNumber { get; set; }
    /// <summary>Normalized name, governorate and directorate. Unique, like the two numbers, among applications that are not rejected.</summary>
    public string IdentityKey { get; set; } = "";
    /// <summary>False once rejected, so the same school can apply again.</summary>
    public bool IsActive { get; set; } = true;
    public Guid? LegitimacyVerifiedById { get; set; }
    public Guid? InformationVerifiedById { get; set; }
    public Guid? AuthorizationVerifiedById { get; set; }
    /// <summary>How the applicant's authority was established. Required when there is no authorization letter.</summary>
    public string? AuthorizationNote { get; set; }
    public DateTime SubmittedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

/// <summary>A private document of an application, kept in the database like teacher CVs. Only platform admins and the applicant can open it.</summary>
public sealed class SchoolApplicationDocument
{
    public const string Evidence = "Evidence";                 // the Ministry license, or institutional evidence for a government school
    public const string Authorization = "Authorization";       // the applicant's authorization letter

    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public string Kind { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int Size { get; set; }
    public byte[] Content { get; set; } = [];
    public DateTime UploadedAt { get; set; }
}

/// <summary>The admin asked for missing information. While one is unanswered the applicant may resubmit and no approval is possible.</summary>
public sealed class SchoolInformationRequest
{
    public Guid Id { get; set; }
    public Guid ReviewId { get; set; }
    public string Message { get; set; } = "";
    public Guid RequestedById { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime? AnsweredAt { get; set; }
}

internal static class SchoolApplicationConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<SchoolApplication>(row =>
        {
            row.ToTable("SchoolApplications", table =>
            {
                table.HasCheckConstraint("CK_SchoolApplications_Governorate",
                    $"[Governorate] IN ({string.Join(", ", SchoolApplicationRules.Governorates.Select(code => $"'{code}'"))})");
                foreach (var column in new[] { "EducationDirectorate", "OfficialEmail", "ApplicantName", "ApplicantJobTitle", "IdentityKey" })
                    table.HasCheckConstraint($"CK_SchoolApplications_{column}_Nonblank", $"LEN(LTRIM(RTRIM([{column}]))) > 0");
            });
            row.HasKey(x => x.SchoolId);
            row.Property(x => x.Governorate).HasMaxLength(16).IsUnicode(false);
            row.Property(x => x.EducationDirectorate).HasMaxLength(120);
            row.Property(x => x.OfficialEmail).HasMaxLength(256);
            row.Property(x => x.ApplicantName).HasMaxLength(160);
            row.Property(x => x.ApplicantJobTitle).HasMaxLength(120);
            row.Property(x => x.LicenseNumber).HasMaxLength(40);
            row.Property(x => x.NationalNumber).HasMaxLength(20).IsUnicode(false);
            row.Property(x => x.IdentityKey).HasMaxLength(400);
            row.Property(x => x.AuthorizationNote).HasMaxLength(500);
            row.Property(x => x.SubmittedAt).HasColumnType("datetime2(3)");
            row.Property(x => x.Version).IsRowVersion();
            row.HasIndex(x => x.IdentityKey).IsUnique().HasFilter("[IsActive] = 1");
            row.HasIndex(x => x.LicenseNumber).IsUnique().HasFilter("[IsActive] = 1 AND [LicenseNumber] IS NOT NULL");
            row.HasIndex(x => x.NationalNumber).IsUnique().HasFilter("[IsActive] = 1 AND [NationalNumber] IS NOT NULL");
            row.HasOne<School>().WithOne().HasForeignKey<SchoolApplication>(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.LegitimacyVerifiedById).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.InformationVerifiedById).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.AuthorizationVerifiedById).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SchoolApplicationDocument>(row =>
        {
            row.ToTable("SchoolApplicationDocuments", table =>
            {
                table.HasCheckConstraint("CK_SchoolApplicationDocuments_Kind", "[Kind] IN ('Evidence', 'Authorization')");
                table.HasCheckConstraint("CK_SchoolApplicationDocuments_ContentType",
                    "[ContentType] IN ('application/pdf', 'image/png', 'image/jpeg', 'image/webp')");
                table.HasCheckConstraint("CK_SchoolApplicationDocuments_Size", "[Size] BETWEEN 1 AND 5242880");
            });
            row.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false);
            row.Property(x => x.DisplayName).HasMaxLength(180);
            row.Property(x => x.ContentType).HasMaxLength(20).IsUnicode(false);
            row.Property(x => x.UploadedAt).HasColumnType("datetime2(3)");
            row.HasIndex(x => new { x.SchoolId, x.Kind }).IsUnique();
            row.HasOne<SchoolApplication>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SchoolInformationRequest>(row =>
        {
            row.ToTable("SchoolInformationRequests", table =>
                table.HasCheckConstraint("CK_SchoolInformationRequests_Message_Nonblank", "LEN(LTRIM(RTRIM([Message]))) > 0"));
            row.Property(x => x.Message).HasMaxLength(1000);
            row.Property(x => x.RequestedAt).HasColumnType("datetime2(3)");
            row.Property(x => x.AnsweredAt).HasColumnType("datetime2(3)");
            row.HasIndex(x => x.ReviewId).IsUnique().HasFilter("[AnsweredAt] IS NULL");
            row.HasOne<SchoolRegistrationReview>().WithMany().HasForeignKey(x => x.ReviewId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.RequestedById).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
