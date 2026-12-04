using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class ExchangeListing
{
    public Guid Id { get; set; }
    public Guid? SchoolId { get; set; }
    public Guid OwnerId { get; set; }
    public string Type { get; set; } = "sale";
    public string Category { get; set; } = "book";
    public string Condition { get; set; } = "good";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Location { get; set; } = "";
    public string? Governorate { get; set; }
    public byte? GradeLevel { get; set; }
    public Guid? CatalogSubjectId { get; set; }
    public string Contact { get; set; } = "";
    public int Quantity { get; set; } = 1;
    public decimal? Price { get; set; }
    public int? LoanDays { get; set; }
    public string? ReturnTerms { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class ExchangeRequest
{
    public Guid Id { get; set; }
    public Guid ListingId { get; set; }
    public Guid RequesterId { get; set; }
    public string Contact { get; set; } = "";
    public string Message { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class ExchangeImage
{
    public Guid Id { get; set; }
    public Guid ListingId { get; set; }
    public string DisplayName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int Size { get; set; }
    public byte[] Content { get; set; } = [];
    public DateTimeOffset UploadedAt { get; set; }
}

public sealed class ExchangeReport
{
    public Guid Id { get; set; }
    public Guid ListingId { get; set; }
    public Guid ReporterId { get; set; }
    public string Reason { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? ResolvedById { get; set; }
    public string? Resolution { get; set; }
}

internal static class ExchangeConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<ExchangeListing>(row =>
        {
            row.ToTable("ExchangeListings", table =>
            {
                table.HasCheckConstraint("CK_ExchangeListings_Type", "[Type] IN ('sale','lend','donate','exchange')");
                table.HasCheckConstraint("CK_ExchangeListings_Category", "[Category] IN ('book','tool','equipment')");
                table.HasCheckConstraint("CK_ExchangeListings_Condition", "[Condition] IN ('new','good','used')");
                table.HasCheckConstraint("CK_ExchangeListings_Quantity", "[Quantity] BETWEEN 1 AND 100");
                table.HasCheckConstraint("CK_ExchangeListings_Terms", "([Type]='sale' AND [Price] IS NOT NULL AND [Price] BETWEEN 0 AND 10000 AND [LoanDays] IS NULL AND [ReturnTerms] IS NULL) OR ([Type]='lend' AND [Price] IS NULL AND [LoanDays] IS NOT NULL AND [LoanDays] BETWEEN 1 AND 365 AND [ReturnTerms] IS NOT NULL AND LEN(LTRIM(RTRIM([ReturnTerms])))>0) OR ([Type] IN ('donate','exchange') AND [Price] IS NULL AND [LoanDays] IS NULL AND [ReturnTerms] IS NULL)");
                table.HasCheckConstraint("CK_ExchangeListings_GradeLevel", "[GradeLevel] IS NULL OR [GradeLevel] BETWEEN 1 AND 12");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.SchoolId, x.DeletedAt, x.CreatedAt });
            row.HasIndex(x => new { x.OwnerId, x.DeletedAt });
            row.HasIndex(x => new { x.Governorate, x.GradeLevel, x.CatalogSubjectId });
            row.Property(x => x.Type).HasMaxLength(8).IsUnicode(false);
            row.Property(x => x.Category).HasMaxLength(12).IsUnicode(false);
            row.Property(x => x.Condition).HasMaxLength(8).IsUnicode(false);
            row.Property(x => x.Title).HasMaxLength(150).IsRequired();
            row.Property(x => x.Description).HasMaxLength(2000).IsRequired();
            row.Property(x => x.Location).HasMaxLength(200).IsRequired();
            row.Property(x => x.Contact).HasMaxLength(200).IsRequired();
            row.Property(x => x.Price).HasPrecision(12, 2);
            row.Property(x => x.ReturnTerms).HasMaxLength(1000);
            row.Property(x => x.Governorate).HasMaxLength(80);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SubjectCatalogEntry>().WithMany().HasForeignKey(x => x.CatalogSubjectId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ExchangeRequest>(row =>
        {
            row.ToTable("ExchangeRequests", table => table.HasCheckConstraint("CK_ExchangeRequests_Status", "[Status] IN ('Pending','Accepted','Rejected')"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.ListingId, x.RequesterId }).IsUnique();
            row.HasIndex(x => new { x.RequesterId, x.CreatedAt });
            row.Property(x => x.Contact).HasMaxLength(200).IsRequired();
            row.Property(x => x.Message).HasMaxLength(1000).IsRequired();
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<ExchangeListing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.RequesterId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ExchangeImage>(row =>
        {
            row.ToTable("ExchangeImages", table => table.HasCheckConstraint("CK_ExchangeImages_Size", "[Size] > 0 AND [Size] <= 5242880"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.ListingId);
            row.Property(x => x.DisplayName).HasMaxLength(160).IsRequired();
            row.Property(x => x.ContentType).HasMaxLength(64).IsUnicode(false).IsRequired();
            row.HasOne<ExchangeListing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ExchangeReport>(row =>
        {
            row.ToTable("ExchangeReports", table =>
                table.HasCheckConstraint("CK_ExchangeReports_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.ListingId, x.ReporterId }).IsUnique();
            row.HasIndex(x => new { x.ResolvedAt, x.CreatedAt });
            row.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            row.Property(x => x.Resolution).HasMaxLength(500);
            row.HasOne<ExchangeListing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ResolvedById).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
