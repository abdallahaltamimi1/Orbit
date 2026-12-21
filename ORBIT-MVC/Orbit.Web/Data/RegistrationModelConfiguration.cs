using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

internal static class RegistrationModelConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<SubjectCatalogEntry>(subject =>
        {
            subject.ToTable("SubjectCatalog", table =>
            {
                table.HasCheckConstraint("CK_SubjectCatalog_Code_Nonblank", "LEN(LTRIM(RTRIM([Code]))) > 0");
                table.HasCheckConstraint("CK_SubjectCatalog_NormalizedCode_Nonblank", "LEN(LTRIM(RTRIM([NormalizedCode]))) > 0");
                table.HasCheckConstraint("CK_SubjectCatalog_NameEn_Nonblank", "LEN(LTRIM(RTRIM([NameEn]))) > 0");
                table.HasCheckConstraint("CK_SubjectCatalog_NameAr_Nonblank", "[NameAr] IS NULL OR LEN(LTRIM(RTRIM([NameAr]))) > 0");
            });
            subject.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            subject.Property(x => x.Code).HasMaxLength(40);
            subject.Property(x => x.NormalizedCode).HasMaxLength(40);
            subject.Property(x => x.NameEn).HasMaxLength(100);
            subject.Property(x => x.NameAr).HasMaxLength(100);
            subject.Property(x => x.IsActive).HasDefaultValue(true);
            subject.HasAlternateKey(x => x.NormalizedCode);
        });

        builder.Entity<UserProfile>(profile =>
        {
            profile.ToTable("UserProfiles", table =>
            {
                table.HasCheckConstraint("CK_UserProfiles_Address_Nonblank", "[Address] IS NULL OR LEN(LTRIM(RTRIM([Address]))) > 0");
                table.HasCheckConstraint("CK_UserProfiles_Contact_Nonblank", "[Contact] IS NULL OR LEN(LTRIM(RTRIM([Contact]))) > 0");
                table.HasCheckConstraint("CK_UserProfiles_Location_Nonblank", "[Location] IS NULL OR LEN(LTRIM(RTRIM([Location]))) > 0");
                table.HasCheckConstraint("CK_UserProfiles_ProfessionalTitle_Nonblank", "[ProfessionalTitle] IS NULL OR LEN(LTRIM(RTRIM([ProfessionalTitle]))) > 0");
            });
            profile.HasKey(x => x.UserId);
            profile.HasOne<OrbitUser>().WithOne().HasForeignKey<UserProfile>(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
            profile.Property(x => x.Address).HasMaxLength(300);
            profile.Property(x => x.Contact).HasMaxLength(200);
            profile.Property(x => x.Location).HasMaxLength(200);
            profile.Property(x => x.ProfessionalTitle).HasMaxLength(120);
            profile.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            profile.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            profile.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<StudentRecord>(student =>
        {
            student.ToTable("Students", table =>
            {
                table.HasCheckConstraint("CK_Students_FullName_Nonblank", "LEN(LTRIM(RTRIM([FullName]))) > 0");
                table.HasCheckConstraint("CK_Students_EducationLevel_Nonblank", "[EducationLevel] IS NULL OR LEN(LTRIM(RTRIM([EducationLevel]))) > 0");
            });
            student.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            student.HasOne<OrbitUser>().WithOne().HasForeignKey<StudentRecord>(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
            student.HasIndex(x => x.UserId).IsUnique().HasFilter("[UserId] IS NOT NULL");
            student.Property(x => x.FullName).HasMaxLength(160);
            student.Property(x => x.EducationLevel).HasMaxLength(40);
            student.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            student.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            student.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<TeacherRecord>(teacher =>
        {
            teacher.ToTable("Teachers", table =>
            {
                table.HasCheckConstraint("CK_Teachers_FullName_Nonblank", "LEN(LTRIM(RTRIM([FullName]))) > 0");
                table.HasCheckConstraint("CK_Teachers_Qualification_Nonblank", "[Qualification] IS NULL OR LEN(LTRIM(RTRIM([Qualification]))) > 0");
                table.HasCheckConstraint("CK_Teachers_Bio_Nonblank", "[Bio] IS NULL OR LEN(LTRIM(RTRIM([Bio]))) > 0");
                table.HasCheckConstraint("CK_Teachers_Positions_Nonblank", "[Positions] IS NULL OR LEN(LTRIM(RTRIM([Positions]))) > 0");
                table.HasCheckConstraint("CK_Teachers_ExperienceYears", "[ExperienceYears] BETWEEN 0 AND 60");
            });
            teacher.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            teacher.HasOne<OrbitUser>().WithOne().HasForeignKey<TeacherRecord>(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
            teacher.HasOne<SubjectCatalogEntry>().WithMany().HasForeignKey(x => x.PrimarySubjectId).OnDelete(DeleteBehavior.NoAction);
            teacher.HasIndex(x => x.UserId).IsUnique().HasFilter("[UserId] IS NOT NULL");
            teacher.HasIndex(x => new { x.Available, x.ShareWithSchools, x.PrimarySubjectId });
            teacher.Property(x => x.FullName).HasMaxLength(160);
            teacher.Property(x => x.Qualification).HasMaxLength(800);
            teacher.Property(x => x.Bio).HasMaxLength(3000);
            teacher.Property(x => x.Positions).HasMaxLength(1000);
            teacher.Property(x => x.Education).HasMaxLength(1000);
            teacher.Property(x => x.Certifications).HasMaxLength(2000);
            teacher.Property(x => x.Skills).HasMaxLength(1000);
            teacher.Property(x => x.Available).HasDefaultValue(false);
            teacher.Property(x => x.ShareWithSchools).HasDefaultValue(false);
            teacher.Property(x => x.ShareCV).HasDefaultValue(false);
            teacher.Property(x => x.NotifyInterest).HasDefaultValue(false);
            teacher.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            teacher.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            teacher.Property(x => x.Version).IsRowVersion();
        });
    }
}
