using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

internal static class SchoolRegistrationModelConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        const string statusCollation = "Latin1_General_100_BIN2";
        const string utcNow = "SYSUTCDATETIME()";
        const string sequentialId = "NEWSEQUENTIALID()";

        builder.Entity<School>(school =>
        {
            school.ToTable("Schools", table =>
            {
                table.HasCheckConstraint("CK_Schools_Type_Values", "[Type] IN ('Private', 'Public', 'International')");
                table.HasCheckConstraint("CK_Schools_Status_Values", "[Status] IN ('Pending', 'Approved', 'Rejected', 'Suspended', 'Archived')");
                foreach (var column in new[] { "Name", "NormalizedName", "Location", "Contact", "TimeZoneId" })
                    table.HasCheckConstraint($"CK_Schools_{column}_Nonblank", $"LEN(LTRIM(RTRIM([{column}]))) > 0");
                foreach (var column in new[] { "Address", "Phone", "Website", "Description" })
                    table.HasCheckConstraint($"CK_Schools_{column}_Nonblank", $"[{column}] IS NULL OR LEN(LTRIM(RTRIM([{column}]))) > 0");
            });
            school.Property(x => x.Id).HasDefaultValueSql(sequentialId);
            school.Property(x => x.Name).HasMaxLength(160);
            school.Property(x => x.NormalizedName).HasMaxLength(160);
            school.HasIndex(x => x.NormalizedName);
            school.Property(x => x.Type).HasMaxLength(16).IsUnicode(false).UseCollation(statusCollation);
            school.Property(x => x.Location).HasMaxLength(200);
            school.Property(x => x.Address).HasMaxLength(300);
            school.Property(x => x.Phone).HasMaxLength(40);
            school.Property(x => x.Contact).HasMaxLength(200);
            school.Property(x => x.Website).HasMaxLength(2000);
            school.Property(x => x.Description).HasMaxLength(4000);
            school.Property(x => x.Status).HasMaxLength(16).IsUnicode(false).UseCollation(statusCollation).HasDefaultValue("Pending");
            school.Property(x => x.TimeZoneId).HasMaxLength(100).HasDefaultValue("Asia/Amman");
            school.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql(utcNow);
            school.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql(utcNow);
            school.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<SchoolLevel>(level =>
        {
            level.ToTable("SchoolLevels", table =>
                table.HasCheckConstraint("CK_SchoolLevels_LevelCode_Nonblank", "LEN(LTRIM(RTRIM([LevelCode]))) > 0"));
            level.HasKey(x => new { x.SchoolId, x.LevelCode });
            level.Property(x => x.LevelCode).HasMaxLength(40);
            level.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SchoolMembership>(membership =>
        {
            membership.ToTable("SchoolMemberships", table =>
            {
                table.HasCheckConstraint("CK_SchoolMemberships_MembershipRole_Values", "[MembershipRole] IN ('Manager', 'Teacher', 'Student')");
                table.HasCheckConstraint("CK_SchoolMemberships_Status_Values", "[Status] IN ('Pending', 'Active', 'Removed')");
                table.HasCheckConstraint("CK_SchoolMemberships_EndedAt", "[EndedAt] IS NULL OR ([JoinedAt] IS NOT NULL AND [EndedAt] >= [JoinedAt])");
            });
            membership.HasKey(x => x.Id).IsClustered(false);
            membership.Property(x => x.Id).HasDefaultValueSql(sequentialId);
            membership.HasAlternateKey(x => new { x.SchoolId, x.Id }).IsClustered();
            membership.HasAlternateKey(x => new { x.SchoolId, x.Id, x.UserId });
            membership.HasIndex(x => new { x.SchoolId, x.UserId, x.MembershipRole }).IsUnique();
            membership.HasIndex(x => new { x.UserId, x.Status, x.SchoolId });
            membership.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            membership.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
            membership.Property(x => x.MembershipRole).HasMaxLength(16).IsUnicode(false).UseCollation(statusCollation);
            membership.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation(statusCollation).HasDefaultValue("Pending");
            membership.Property(x => x.JoinedAt).HasColumnType("datetime2(3)");
            membership.Property(x => x.EndedAt).HasColumnType("datetime2(3)");
            membership.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql(utcNow);
            membership.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql(utcNow);
            membership.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<SchoolRegistrationReview>(review =>
        {
            review.ToTable("SchoolRegistrationReviews", table =>
            {
                table.HasCheckConstraint("CK_SchoolRegistrationReviews_Status_Values", "[Status] IN ('Pending', 'Approved', 'Rejected')");
                table.HasCheckConstraint("CK_SchoolRegistrationReviews_Reason_Nonblank", "[Reason] IS NULL OR LEN(LTRIM(RTRIM([Reason]))) > 0");
                table.HasCheckConstraint("CK_SchoolRegistrationReviews_DecisionMetadata",
                    "([Status] = 'Pending' AND [DecidedById] IS NULL AND [DecidedAt] IS NULL) OR ([Status] <> 'Pending' AND [DecidedById] IS NOT NULL AND [DecidedAt] IS NOT NULL)");
            });
            review.Property(x => x.Id).HasDefaultValueSql(sequentialId);
            review.HasAlternateKey(x => new { x.SchoolId, x.Id });
            review.HasIndex(x => x.SchoolId).IsUnique().HasFilter("[Status] = 'Pending'");
            review.HasIndex(x => new { x.Status, x.CreatedAt });
            review.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            review.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.RequestedById).OnDelete(DeleteBehavior.NoAction);
            review.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.DecidedById).OnDelete(DeleteBehavior.NoAction);
            review.Property(x => x.Status).HasMaxLength(12).IsUnicode(false).UseCollation(statusCollation).HasDefaultValue("Pending");
            review.Property(x => x.Reason).HasMaxLength(1000);
            review.Property(x => x.DecidedAt).HasColumnType("datetime2(3)");
            review.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql(utcNow);
            review.Property(x => x.Version).IsRowVersion();
        });
    }
}
