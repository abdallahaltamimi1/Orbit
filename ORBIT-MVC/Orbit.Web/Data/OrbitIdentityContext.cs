using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class OrbitUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = "";
    public string AccountStatus { get; set; } = "Active";
    public DateTimeOffset? LastRecoveryMailAt { get; set; }
    public bool MustChangePassword { get; set; }
    public DateTime? PasswordChangedAt { get; set; }
    public Guid? ProvisionedById { get; set; }
    public Guid? ProvisionedSchoolId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class OrbitIdentityContext(DbContextOptions<OrbitIdentityContext> options)
    : IdentityDbContext<OrbitUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<StudentLearningProgress> StudentLearningProgress => Set<StudentLearningProgress>();
    public DbSet<StudentQuizAttempt> StudentQuizAttempts => Set<StudentQuizAttempt>();
    public DbSet<StudentAchievement> StudentAchievements => Set<StudentAchievement>();
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureAppendOnlyAudit();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureAppendOnlyAudit();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnsureAppendOnlyAudit()
    {
        if (ChangeTracker.Entries<AssignmentEvaluationAudit>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<MonitoringAudit>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<PromotionBatch>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<PromotionDecision>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<PromotionCorrection>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<RecruitmentAudit>().Any(row => row.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Audit history is append-only.");
        if (ChangeTracker.Entries<AdminAccountAudit>().Any(row => row.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Admin account audit history is append-only.");
        if (ChangeTracker.Entries<AiUsageRecord>().Any(row => row.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("AI usage history is append-only.");
        if (ChangeTracker.Entries<AiAdminAuditEntry>().Any(row => row.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("AI administration audit history is append-only.");
        if (ChangeTracker.Entries<AdminModerationAudit>().Any(row => row.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Admin moderation audit history is append-only.");
        if (ChangeTracker.Entries<SubscriptionAdminAudit>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<SubscriptionUsageEvent>().Any(row => row.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Subscription history is append-only.");
        if (ChangeTracker.Entries<CommercialAdminAudit>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<CommercialInvoice>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<CommercialInvoiceLine>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<AiCreditTransaction>().Any(row => row.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Commercial invoice and audit history is append-only.");
        if (ChangeTracker.Entries<ExamMarkAudit>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<GradingPolicy>().Any(row => row.State == EntityState.Deleted ||
                row.State == EntityState.Modified && (string?)row.OriginalValues[nameof(GradingPolicy.State)] == "Active") ||
            ChangeTracker.Entries<GradingCategory>().Any(row => (row.State is EntityState.Modified or EntityState.Deleted) &&
                ChangeTracker.Entries<GradingPolicy>().Any(policy => policy.Entity.Id == row.Entity.PolicyId && policy.Entity.State == "Active")) ||
            ChangeTracker.Entries<SemesterReportCard>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<SemesterReportSubject>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<AnnualReportCard>().Any(row => row.State is EntityState.Modified or EntityState.Deleted) ||
            ChangeTracker.Entries<AnnualReportSubject>().Any(row => row.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Published grades and policies are immutable.");
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema("dbo");
        RegistrationModelConfiguration.Configure(builder);
        SchoolRegistrationModelConfiguration.Configure(builder);
        builder.ApplyConfiguration(new AcademicYearConfiguration());
        ClassModelConfiguration.Configure(builder);
        EnrollmentModelConfiguration.Configure(builder);
        TeachingModelConfiguration.Configure(builder);
        TeacherLinkInvitationConfiguration.Configure(builder);
        StudentLinkInvitationConfiguration.Configure(builder);
        TeacherCvConfiguration.Configure(builder);
        UserPhotoConfiguration.Configure(builder);
        TimetableModelConfiguration.Configure(builder);
        ChannelModelConfiguration.Configure(builder);
        ChannelContentConfiguration.Configure(builder);
        ExchangeConfiguration.Configure(builder);
        EducationalAssignmentConfiguration.Configure(builder);
        AssignmentSubmissionConfiguration.Configure(builder);
        AssignmentEvaluationConfiguration.Configure(builder);
        AcademicMonitoringConfiguration.Configure(builder);
        StudentPromotionConfiguration.Configure(builder);
        RecruitmentConfiguration.Configure(builder);
        AccountActivityConfiguration.Configure(builder);
        AdminAccountAuditConfiguration.Configure(builder);
        AdminModerationConfiguration.Configure(builder);
        SubscriptionModelConfiguration.Configure(builder);
        CommercialModelConfiguration.Configure(builder);
        CommercialAiCreditConfiguration.Configure(builder);
        LessonPlanConfiguration.Configure(builder);
        LessonPlannerPhaseTwoConfiguration.Configure(builder);
        ExamGradesConfiguration.Configure(builder);
        StudentLearningConfiguration.Configure(builder);
        SchoolAnnouncementConfiguration.Configure(builder);
        LearningMeetingConfiguration.Configure(builder);
        AiStorageConfiguration.Configure(builder);
        AiAdminConfiguration.Configure(builder);
        AiLearningSessionConfiguration.Configure(builder);
        LearningQuizAttemptConfiguration.Configure(builder);
        TeacherAiDraftConfiguration.Configure(builder);
        AiJobConfiguration.Configure(builder);
        ChatConversationConfiguration.Configure(builder);
        SchoolApplicationConfiguration.Configure(builder);
        ClassroomConfiguration.Configure(builder);
        LabConfiguration.Configure(builder);
        SchoolMaterialConfiguration.Configure(builder);
        SavedSmartReportConfiguration.Configure(builder);
        SchedulingConfiguration.Configure(builder);
        builder.Entity<OrbitUser>(user =>
        {
            user.Property(x => x.DisplayName).HasMaxLength(160).IsRequired();
            user.Property(x => x.AccountStatus).HasMaxLength(16).IsUnicode(false)
                .UseCollation("Latin1_General_100_BIN2").HasDefaultValue("Active").IsRequired();
            user.Property(x => x.MustChangePassword).HasDefaultValue(false);
            user.Property(x => x.PasswordChangedAt).HasColumnType("datetime2(3)");
            user.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            user.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            user.Property(x => x.Version).IsRowVersion();
        });
        builder.Entity<IdentityUserLogin<Guid>>(login =>
        {
            login.Property(x => x.LoginProvider).HasMaxLength(128);
            login.Property(x => x.ProviderKey).HasMaxLength(128);
        });
        builder.Entity<IdentityUserToken<Guid>>(token =>
        {
            token.Property(x => x.LoginProvider).HasMaxLength(128);
            token.Property(x => x.Name).HasMaxLength(128);
        });
    }
}
