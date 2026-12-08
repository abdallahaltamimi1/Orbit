using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

// ------------------------------------------------------------------------------------------------------------------
// Phase 5.2.3 - tables behind the Admin AI Management pages. Same "ai" schema as the knowledge store (AiStorageModels).
// ------------------------------------------------------------------------------------------------------------------

/// <summary>One node in Country > Curriculum > Edition > Grade > Subject > Unit > Lesson.</summary>
public sealed class AiCurriculumNode
{
    public Guid Id { get; set; }
    public Guid? ParentId { get; set; }
    /// <summary>Country, Curriculum, Edition, Grade, Subject, Unit or Lesson.</summary>
    public string Kind { get; set; } = "";
    /// <summary>Short ASCII code. For Grade and Subject nodes it is the value the AI engine filters by (for example "9" or "Physics").</summary>
    public string Code { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public int SortOrder { get; set; }
    /// <summary>Inactive nodes are hidden from pickers but never deleted, because sources may point at them.</summary>
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    /// <summary>The reviewed extraction that created this Unit or Lesson. Null for nodes an admin typed in by hand.</summary>
    public Guid? ExtractionId { get; set; }
    /// <summary>Printed page numbers of the textbook where this Unit or Lesson starts and ends (from its table of contents), when known.</summary>
    public int? SourcePageStart { get; set; }
    public int? SourcePageEnd { get; set; }
}

/// <summary>
/// One run of "read the textbook's table of contents and propose its units and lessons". It stays a Draft (the proposal lives in
/// <see cref="DraftJson"/> and the real curriculum tree is NOT touched) until an admin reviews and publishes it. Publishing only
/// ADDS missing Unit and Lesson nodes, so approved curriculum is never overwritten. A published or discarded run is kept as history.
/// </summary>
public sealed class AiCurriculumExtraction
{
    public Guid Id { get; set; }
    public string SourceId { get; set; } = "";
    public int SourceVersion { get; set; }
    /// <summary>The Subject node the proposed units would be added under.</summary>
    public Guid SubjectNodeId { get; set; }
    /// <summary>Draft, Published or Discarded.</summary>
    public string Status { get; set; } = "Draft";
    /// <summary>Model (the AI read the table of contents) or Parser (the AI was unavailable, so a fixed pattern read it).</summary>
    public string Method { get; set; } = "Model";
    public string? ModelName { get; set; }
    /// <summary>The proposed hierarchy as JSON (units, lessons, titles, pages, order). Bounded by a database rule.</summary>
    public string DraftJson { get; set; } = "{}";
    /// <summary>Short, safe notes for the reviewer (for example how many entries were left out because they were not in the book).</summary>
    public string? Warnings { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? PublishedByUserId { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

/// <summary>One file upload waiting to be (or already) turned into a source version. Gives the admin a status and an error message.</summary>
public sealed class AiIngestionJob
{
    public Guid Id { get; set; }
    public string SourceId { get; set; } = "";
    public string FileName { get; set; } = "";
    public long FileSizeBytes { get; set; }
    /// <summary>Queued, Running, Succeeded or Failed.</summary>
    public string Status { get; set; } = "Queued";
    public int? VersionNumber { get; set; }
    public int? ChunkCount { get; set; }
    public int? EmbeddedCount { get; set; }
    public string? Warnings { get; set; }
    /// <summary>A short, safe message (never a stack trace or a file path).</summary>
    public string? ErrorMessage { get; set; }
    public Guid RequestedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

/// <summary>Private original file for one source version. The file name is derived only from Id.</summary>
public sealed class AiOriginalDocument
{
    public Guid Id { get; set; }
    public string SourceId { get; set; } = "";
    public int VersionNumber { get; set; }
    public string Sha256 { get; set; } = "";
    public long ByteLength { get; set; }
    public string FileExtension { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>The admin's on/off switch for one AI feature. Everything starts switched off.</summary>
public sealed class AiFeatureSwitch
{
    public string Feature { get; set; } = "";
    public bool IsEnabled { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// "This role, on this plan, may use this feature this many times per period." No rule means no access (safe default).
/// Rules are only stored here; enforcing them is Step 5.2.8.
/// </summary>
public sealed class AiQuotaRule
{
    public Guid Id { get; set; }
    public string Role { get; set; } = "";
    /// <summary>Any, Free or Pro.</summary>
    public string Plan { get; set; } = "Any";
    public string Feature { get; set; } = "";
    /// <summary>Day or Month.</summary>
    public string Period { get; set; } = "Day";
    public int MaxRequests { get; set; }
    public Guid UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Who changed what in AI administration. Append-only (see OrbitIdentityContext). Never holds file contents or secrets.</summary>
public sealed class AiAdminAuditEntry
{
    public Guid Id { get; set; }
    public Guid AdminUserId { get; set; }
    public string Action { get; set; } = "";
    public string TargetKind { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string? Detail { get; set; }
    public DateTimeOffset At { get; set; }
}

internal static class AiAdminConfiguration
{
    private const string Schema = AiStorageConfiguration.Schema;
    private const string CodeCollation = "Latin1_General_100_BIN2";

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<AiCurriculumNode>(row =>
        {
            row.ToTable("CurriculumNodes", Schema, table =>
            {
                table.HasCheckConstraint("CK_CurriculumNodes_Kind", "[Kind] IN ('Country', 'Curriculum', 'Edition', 'Grade', 'Subject', 'Unit', 'Lesson')");
                // Countries are roots; the service checks the exact parent kind for each child.
                table.HasCheckConstraint("CK_CurriculumNodes_Parent", "([Kind] = 'Country' AND [ParentId] IS NULL) OR ([Kind] <> 'Country' AND [ParentId] IS NOT NULL)");
                table.HasCheckConstraint("CK_CurriculumNodes_Code_Nonblank", "LEN(LTRIM(RTRIM([Code]))) > 0");
                table.HasCheckConstraint("CK_CurriculumNodes_Names_Nonblank", "LEN(LTRIM(RTRIM([NameAr]))) > 0 AND LEN(LTRIM(RTRIM([NameEn]))) > 0");
                table.HasCheckConstraint("CK_CurriculumNodes_SourcePages", "[SourcePageStart] IS NULL OR ([SourcePageStart] >= 1 AND ([SourcePageEnd] IS NULL OR [SourcePageEnd] >= [SourcePageStart]))");
            });
            row.HasKey(x => x.Id);
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.HasIndex(x => new { x.ParentId, x.Code }).IsUnique();
            row.Property(x => x.Kind).HasMaxLength(10).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.Code).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.NameAr).HasMaxLength(160);
            row.Property(x => x.NameEn).HasMaxLength(160);
            row.Property(x => x.IsActive).HasDefaultValue(true);
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.UpdatedAt).HasColumnType("datetimeoffset(3)");
            row.HasOne<AiCurriculumNode>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.NoAction);
            row.HasIndex(x => x.ExtractionId);
            row.HasOne<AiCurriculumExtraction>().WithMany().HasForeignKey(x => x.ExtractionId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<AiCurriculumExtraction>(row =>
        {
            row.ToTable("CurriculumExtractions", Schema, table =>
            {
                table.HasCheckConstraint("CK_CurriculumExtractions_Status", "[Status] IN ('Draft', 'Published', 'Discarded')");
                table.HasCheckConstraint("CK_CurriculumExtractions_Method", "[Method] IN ('Model', 'Parser')");
                table.HasCheckConstraint("CK_CurriculumExtractions_JsonSize", "DATALENGTH([DraftJson]) <= 262144");
            });
            row.HasKey(x => x.Id);
            // At most ONE open draft per book version, so repeating the extraction replaces the draft instead of piling up copies.
            row.HasIndex(x => new { x.SourceId, x.SourceVersion }).IsUnique().HasFilter("[Status] = 'Draft'");
            row.HasIndex(x => new { x.SubjectNodeId, x.Status });
            row.Property(x => x.SourceId).HasMaxLength(64).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.Status).HasMaxLength(10).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.Method).HasMaxLength(8).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.ModelName).HasMaxLength(80);
            row.Property(x => x.DraftJson).HasColumnType("nvarchar(max)");
            row.Property(x => x.Warnings).HasMaxLength(1000);
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.UpdatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.PublishedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<AiKnowledgeSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AiCurriculumNode>().WithMany().HasForeignKey(x => x.SubjectNodeId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.PublishedByUserId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<AiIngestionJob>(row =>
        {
            row.ToTable("IngestionJobs", Schema, table =>
            {
                table.HasCheckConstraint("CK_IngestionJobs_Status", "[Status] IN ('Queued', 'Running', 'Succeeded', 'Failed')");
                table.HasCheckConstraint("CK_IngestionJobs_FileSize", "[FileSizeBytes] >= 0");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.Status, x.CreatedAt });
            row.HasIndex(x => new { x.SourceId, x.CreatedAt });
            row.Property(x => x.SourceId).HasMaxLength(64).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.FileName).HasMaxLength(260);
            row.Property(x => x.Status).HasMaxLength(10).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.Warnings).HasMaxLength(2000);
            row.Property(x => x.ErrorMessage).HasMaxLength(1000);
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.StartedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.FinishedAt).HasColumnType("datetimeoffset(3)");
            row.HasOne<AiKnowledgeSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<AiOriginalDocument>(row =>
        {
            row.ToTable("OriginalDocuments", Schema, table =>
            {
                table.HasCheckConstraint("CK_OriginalDocuments_Length", "[ByteLength] > 0");
                table.HasCheckConstraint("CK_OriginalDocuments_Extension", "[FileExtension] IN ('.pdf', '.txt')");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.SourceId, x.VersionNumber }).IsUnique();
            row.Property(x => x.SourceId).HasMaxLength(64).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.Sha256).HasMaxLength(64).IsUnicode(false);
            row.Property(x => x.FileExtension).HasMaxLength(4).IsUnicode(false);
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.HasOne<AiSourceVersion>().WithOne().HasForeignKey<AiOriginalDocument>(x => new { x.SourceId, x.VersionNumber })
                .OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<AiFeatureSwitch>(row =>
        {
            row.ToTable("FeatureSwitches", Schema, table => table.HasCheckConstraint("CK_FeatureSwitches_Feature",
                "[Feature] IN ('Chatbot', 'StudentLearning', 'TeacherLessonStudio', 'SchoolWorkspace')"));
            row.HasKey(x => x.Feature);
            row.Property(x => x.Feature).HasMaxLength(24).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.UpdatedAt).HasColumnType("datetimeoffset(3)");
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.NoAction);
            // Every feature exists from the start and starts switched OFF.
            var created = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
            row.HasData(
                new AiFeatureSwitch { Feature = "Chatbot", IsEnabled = false, UpdatedAt = created },
                new AiFeatureSwitch { Feature = "StudentLearning", IsEnabled = false, UpdatedAt = created },
                new AiFeatureSwitch { Feature = "TeacherLessonStudio", IsEnabled = false, UpdatedAt = created },
                new AiFeatureSwitch { Feature = "SchoolWorkspace", IsEnabled = false, UpdatedAt = created });
        });

        builder.Entity<AiQuotaRule>(row =>
        {
            row.ToTable("QuotaRules", Schema, table =>
            {
                table.HasCheckConstraint("CK_QuotaRules_Role", "[Role] IN ('Student', 'Teacher', 'SchoolAdmin', 'PlatformAdmin')");
                table.HasCheckConstraint("CK_QuotaRules_Plan", "[Plan] IN ('Any', 'Free', 'Pro')");
                table.HasCheckConstraint("CK_QuotaRules_Feature", "[Feature] IN ('Chatbot', 'StudentLearning', 'TeacherLessonStudio', 'SchoolWorkspace')");
                table.HasCheckConstraint("CK_QuotaRules_Period", "[Period] IN ('Day', 'Month')");
                table.HasCheckConstraint("CK_QuotaRules_MaxRequests", "[MaxRequests] BETWEEN 0 AND 1000000");
            });
            row.HasKey(x => x.Id);
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.HasIndex(x => new { x.Role, x.Plan, x.Feature, x.Period }).IsUnique();
            row.Property(x => x.Role).HasMaxLength(16).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.Plan).HasMaxLength(8).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.Feature).HasMaxLength(24).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.Period).HasMaxLength(8).IsUnicode(false).UseCollation(CodeCollation);
            row.Property(x => x.UpdatedAt).HasColumnType("datetimeoffset(3)");
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<AiAdminAuditEntry>(row =>
        {
            row.ToTable("AdminAudit", Schema);
            row.HasKey(x => x.Id);
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.HasIndex(x => x.At);
            row.Property(x => x.Action).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.TargetKind).HasMaxLength(24).IsUnicode(false);
            row.Property(x => x.TargetId).HasMaxLength(64).IsUnicode(false);
            row.Property(x => x.Detail).HasMaxLength(500);
            row.Property(x => x.At).HasColumnType("datetimeoffset(3)");
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.AdminUserId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
