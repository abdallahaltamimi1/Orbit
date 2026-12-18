using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

// ------------------------------------------------------------------------------------------------------------------
// Phase 5.2.2 - SQL Server storage for the ORBIT AI engine (Orbit.Ai).
//
// These classes are the database shape ("entities") of what Orbit.Ai calls KnowledgeSource, SourceVersion and Chunk.
// They are kept separate from the Orbit.Ai types on purpose: Orbit.Ai knows nothing about EF Core or SQL Server,
// and SqlServerKnowledgeStore (Orbit.Web/Ai) translates between the two shapes.
//
// All tables live in their own "ai" schema so they are easy to find, back up and grant permissions on.
// ------------------------------------------------------------------------------------------------------------------

/// <summary>One logical document, for example one textbook. Its content lives in versions.</summary>
public sealed class AiKnowledgeSource
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subject { get; set; } = "";
    public string GradeLevel { get; set; } = "";
    public string Language { get; set; } = "ar";
    public string? Publisher { get; set; }
    public string? Edition { get; set; }
    /// <summary>Optional textbook metadata. Null for older sources and general knowledge.</summary>
    public string? Semester { get; set; }
    public string? BookType { get; set; }
    /// <summary>Curriculum, TeacherOnly, School or TeacherPrivate (same names as Orbit.Ai SourceScope).</summary>
    public string Scope { get; set; } = "Curriculum";
    /// <summary>Set only for School scope (and optionally TeacherPrivate). A real foreign key, so a source can never point at a school that does not exist.</summary>
    public Guid? OwnerSchoolId { get; set; }
    public Guid? OwnerUserId { get; set; }
    /// <summary>
    /// Phase 5.2.4: what a School source IS - Policy, Instruction, CurriculumResource or EducationalMaterial (its classification).
    /// It does NOT decide who may read it; <see cref="Audience"/> does. Null for every other scope.
    /// </summary>
    public string? SchoolKind { get; set; }
    /// <summary>
    /// Who inside the owning school may use this source: a combination of School management (1), Teachers (2) and Students (4),
    /// chosen by the school manager. 0 for every other scope. A School source always has at least one audience (database rule),
    /// so an unknown audience can never widen access. Read by AccessPolicy before anything is ranked.
    /// </summary>
    public Orbit.Ai.Knowledge.SourceAudience Audience { get; set; }
    /// <summary>Unverified or Authorized. Only Authorized sources are ever served to users.</summary>
    public string Authorization { get; set; } = "Unverified";
    public string? LicenseNote { get; set; }
    /// <summary>Retired sources are hidden but never deleted, so history and citations stay explainable.</summary>
    public bool IsRetired { get; set; }
    /// <summary>Where this source sits in the global curriculum tree (Phase 5.2.3). Null for sources that predate the tree.</summary>
    public Guid? CurriculumNodeId { get; set; }
    /// <summary>The edition ancestor of CurriculumNodeId; keeps identically named grades and subjects separate.</summary>
    public Guid? CurriculumEditionId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One ingested edition of a source. Exactly one version per source is active, and a version only becomes active after
/// an administrator has approved it (<see cref="ApprovalStatus"/>), so new uploads never reach users unreviewed.
/// </summary>
public sealed class AiSourceVersion
{
    public string SourceId { get; set; } = "";
    public int Number { get; set; }
    public string ContentHash { get; set; } = "";
    public DateTimeOffset IngestedAt { get; set; }
    public bool IsActive { get; set; }
    public int PageCount { get; set; }
    public string? EmbeddingModel { get; set; }
    public string? Notes { get; set; }
    /// <summary>Pending (just uploaded), Approved (may be active) or Rejected (kept for audit, never served).</summary>
    public string ApprovalStatus { get; set; } = "Pending";
    public Guid? UploadedByUserId { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    /// <summary>The reviewer's reason when rejecting.</summary>
    public string? ReviewNote { get; set; }
}

/// <summary>A searchable piece of text (about a paragraph) with its page range and optional embedding vector.</summary>
public sealed class AiKnowledgeChunk
{
    public string Id { get; set; } = "";
    public string SourceId { get; set; } = "";
    public int Version { get; set; }
    public int Ordinal { get; set; }
    public int PageStart { get; set; }
    public int PageEnd { get; set; }
    public string? Heading { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Nullable JSON page-region references; older chunks remain readable without it.</summary>
    public string? RegionMetadata { get; set; }
    /// <summary>float32 numbers packed into bytes. Null when the version was stored without embeddings.</summary>
    public byte[]? Embedding { get; set; }
}

/// <summary>
/// A single-row counter that goes up whenever readable AI content changes. In-memory search indexes compare it to know
/// when to rebuild. It also serialises writers: every write transaction updates this row first, so two uploads can never
/// interleave.
/// </summary>
public sealed class AiStoreRevision
{
    public int Id { get; set; } = 1;
    public long Revision { get; set; }
}

/// <summary>
/// One AI request, recorded for admin review and quotas. It deliberately has NO column for the question or the answer,
/// so prompt text cannot be stored by mistake. The table is append-only (see OrbitIdentityContext).
/// </summary>
public sealed class AiUsageRecord
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? SchoolId { get; set; }
    public string Role { get; set; } = "";
    public string Task { get; set; } = "";
    public string Status { get; set; } = "";
    public string? Model { get; set; }
    public int ElapsedMilliseconds { get; set; }
    public int SourceCount { get; set; }
    public DateTimeOffset At { get; set; }
}

internal static class AiStorageConfiguration
{
    public const string Schema = "ai";

    public static void Configure(ModelBuilder builder)
    {
        // Same text rules as the rest of ORBIT: ASCII columns that hold codes use a binary collation, so comparisons are
        // exact and case-sensitive ("Authorized" is never equal to "authorized").
        const string codeCollation = "Latin1_General_100_BIN2";

        builder.Entity<AiKnowledgeSource>(row =>
        {
            row.ToTable("KnowledgeSources", Schema, table =>
            {
                table.HasCheckConstraint("CK_KnowledgeSources_Id_Nonblank", "LEN(LTRIM(RTRIM([Id]))) > 0");
                table.HasCheckConstraint("CK_KnowledgeSources_Title_Nonblank", "LEN(LTRIM(RTRIM([Title]))) > 0");
                table.HasCheckConstraint("CK_KnowledgeSources_Scope_Values", "[Scope] IN ('Curriculum', 'TeacherOnly', 'School', 'TeacherPrivate')");
                table.HasCheckConstraint("CK_KnowledgeSources_Authorization_Values", "[Authorization] IN ('Unverified', 'Authorized')");
                table.HasCheckConstraint("CK_KnowledgeSources_Semester_Values", "[Semester] IS NULL OR [Semester] IN ('First', 'Second', 'FullYear')");
                table.HasCheckConstraint("CK_KnowledgeSources_BookType_Values", "[BookType] IS NULL OR [BookType] IN ('StudentBook', 'Workbook', 'TeacherGuide')");
                // Phase 5.2.4: only School sources are classified, and only with one of the four known kinds.
                table.HasCheckConstraint("CK_KnowledgeSources_SchoolKind_Values",
                    "[SchoolKind] IS NULL OR [SchoolKind] IN ('Policy', 'Instruction', 'CurriculumResource', 'EducationalMaterial')");
                table.HasCheckConstraint("CK_KnowledgeSources_SchoolKind_Scope", "[SchoolKind] IS NULL OR [Scope] = 'School'");
                // Audience: a School source names at least one of the three audiences (1 = management, 2 = teachers, 4 = students);
                // every other scope has none, because national and private sources follow their own scope rules.
                table.HasCheckConstraint("CK_KnowledgeSources_Audience_Values", "[Audience] BETWEEN 0 AND 7");
                table.HasCheckConstraint("CK_KnowledgeSources_Audience_Scope",
                    "([Scope] = 'School' AND [Audience] BETWEEN 1 AND 7) OR ([Scope] <> 'School' AND [Audience] = 0)");
                // Tenant isolation at database level: a School source must name its school, a TeacherPrivate source its
                // teacher, and national material (Curriculum / TeacherOnly) belongs to nobody.
                table.HasCheckConstraint("CK_KnowledgeSources_Owner",
                    "([Scope] IN ('Curriculum', 'TeacherOnly') AND [OwnerSchoolId] IS NULL AND [OwnerUserId] IS NULL) OR " +
                    "([Scope] = 'School' AND [OwnerSchoolId] IS NOT NULL) OR " +
                    "([Scope] = 'TeacherPrivate' AND [OwnerUserId] IS NOT NULL)");
                // A source can only be marked Authorized together with a written licence / permission note.
                table.HasCheckConstraint("CK_KnowledgeSources_LicenseNote",
                    "[Authorization] = 'Unverified' OR LEN(LTRIM(RTRIM(ISNULL([LicenseNote], '')))) > 0");
            });
            row.HasKey(x => x.Id);
            // EF also creates indexes on the two owner columns (they are foreign keys), which serve the "my school's / my own sources" lookups.
            row.Property(x => x.Id).HasMaxLength(64).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.Title).HasMaxLength(300);
            row.Property(x => x.Subject).HasMaxLength(100);
            row.Property(x => x.GradeLevel).HasMaxLength(50);
            row.Property(x => x.Language).HasMaxLength(8).IsUnicode(false);
            row.Property(x => x.Publisher).HasMaxLength(200);
            row.Property(x => x.Edition).HasMaxLength(100);
            row.Property(x => x.Semester).HasMaxLength(12).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.BookType).HasMaxLength(16).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.Scope).HasMaxLength(16).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.SchoolKind).HasMaxLength(20).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.Authorization).HasMaxLength(16).IsUnicode(false).UseCollation(codeCollation)
                .HasDefaultValue("Unverified");
            row.Property(x => x.LicenseNote).HasMaxLength(1000);
            row.Property(x => x.IsRetired).HasDefaultValue(false);
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.UpdatedAt).HasColumnType("datetimeoffset(3)");
            row.HasOne<School>().WithMany().HasForeignKey(x => x.OwnerSchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AiCurriculumNode>().WithMany().HasForeignKey(x => x.CurriculumNodeId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AiCurriculumNode>().WithMany().HasForeignKey(x => x.CurriculumEditionId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<AiSourceVersion>(row =>
        {
            row.ToTable("SourceVersions", Schema, table =>
            {
                table.HasCheckConstraint("CK_SourceVersions_Number", "[Number] >= 1");
                table.HasCheckConstraint("CK_SourceVersions_PageCount", "[PageCount] >= 0");
                table.HasCheckConstraint("CK_SourceVersions_ApprovalStatus", "[ApprovalStatus] IN ('Pending', 'Approved', 'Rejected')");
                // Fresh authorization for every version: only an approved version may be the one served to users.
                table.HasCheckConstraint("CK_SourceVersions_ActiveIsApproved", "[IsActive] = 0 OR [ApprovalStatus] = 'Approved'");
                table.HasCheckConstraint("CK_SourceVersions_ReviewedAt", "[ApprovalStatus] = 'Pending' OR [ReviewedAt] IS NOT NULL");
            });
            row.HasKey(x => new { x.SourceId, x.Number });
            // The database itself guarantees "exactly one active version per source" (at most one here; the store
            // always activates the newest version in the same transaction).
            row.HasIndex(x => x.SourceId).IsUnique().HasFilter("[IsActive] = 1").HasDatabaseName("UX_SourceVersions_OneActive");
            row.Property(x => x.SourceId).HasMaxLength(64).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.ContentHash).HasMaxLength(128).IsUnicode(false);
            row.Property(x => x.IngestedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.EmbeddingModel).HasMaxLength(100).IsUnicode(false);
            row.Property(x => x.Notes).HasMaxLength(1000);
            row.Property(x => x.ApprovalStatus).HasMaxLength(10).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.ReviewedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.ReviewNote).HasMaxLength(1000);
            row.HasOne<AiKnowledgeSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.ReviewedByUserId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<AiKnowledgeChunk>(row =>
        {
            row.ToTable("KnowledgeChunks", Schema, table =>
            {
                table.HasCheckConstraint("CK_KnowledgeChunks_Ordinal", "[Ordinal] >= 0");
                table.HasCheckConstraint("CK_KnowledgeChunks_Pages", "[PageStart] >= 0 AND [PageEnd] >= [PageStart]");
                table.HasCheckConstraint("CK_KnowledgeChunks_Text_Nonblank", "LEN(LTRIM(RTRIM([Text]))) > 0");
            });
            row.HasKey(x => x.Id);
            // Also serves the "all chunks of this source version" lookup used by retrieval.
            row.HasIndex(x => new { x.SourceId, x.Version, x.Ordinal }).IsUnique();
            row.Property(x => x.Id).HasMaxLength(120).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.SourceId).HasMaxLength(64).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.Heading).HasMaxLength(400);
            row.Property(x => x.Text).HasColumnType("nvarchar(max)");
            row.Property(x => x.RegionMetadata).HasColumnType("nvarchar(max)");
            row.Property(x => x.Embedding).HasColumnType("varbinary(max)");
            row.HasOne<AiSourceVersion>().WithMany().HasForeignKey(x => new { x.SourceId, x.Version }).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<AiStoreRevision>(row =>
        {
            row.ToTable("StoreRevision", Schema, table => table.HasCheckConstraint("CK_StoreRevision_SingleRow", "[Id] = 1"));
            row.HasKey(x => x.Id);
            row.Property(x => x.Id).ValueGeneratedNever();
            row.HasData(new AiStoreRevision { Id = 1, Revision = 0 });
        });

        builder.Entity<AiUsageRecord>(row =>
        {
            row.ToTable("UsageLog", Schema, table =>
            {
                table.HasCheckConstraint("CK_UsageLog_Role_Values", "[Role] IN ('Student', 'Teacher', 'SchoolAdmin', 'PlatformAdmin')");
                table.HasCheckConstraint("CK_UsageLog_Counts", "[ElapsedMilliseconds] >= 0 AND [SourceCount] >= 0");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.UserId, x.At });
            row.HasIndex(x => new { x.SchoolId, x.At });
            row.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            row.Property(x => x.Role).HasMaxLength(16).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.Task).HasMaxLength(32).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.Status).HasMaxLength(32).IsUnicode(false).UseCollation(codeCollation);
            row.Property(x => x.Model).HasMaxLength(100).IsUnicode(false);
            row.Property(x => x.At).HasColumnType("datetimeoffset(3)");
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
