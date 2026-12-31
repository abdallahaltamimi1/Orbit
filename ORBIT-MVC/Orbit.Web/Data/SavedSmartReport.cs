using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// One kept AI report (ai.SmartReports), as it was when it was made. It belongs to one manager and one school; both are part of every query, and the right to
/// open the reports of that school is checked again before a row is read. The names of students and teachers are not in it: the text holds a reference such as
/// "⟦S:id⟧", and the name is read again when the report is opened (SmartSnapshot). Old rows are deleted for good (Orbit:Reports:History:RetentionDays).
/// </summary>
public sealed class SavedSmartReport
{
    /// <summary>Snapshots larger than this are not kept. A report has at most 1,000 rows for each table, so ordinary reports are far smaller.</summary>
    public const int MaxSnapshotBytes = 8 * 1024 * 1024;

    public Guid Id { get; set; }
    public Guid OwnerUserId { get; set; }
    public Guid SchoolId { get; set; }
    public string Title { get; set; } = "";
    /// <summary>What the manager wrote, with later changes. Names of people in it are references too.</summary>
    public string RequestText { get; set; } = "";
    /// <summary>"ar" or "en": the language of the report, which can differ from the language of the page.</summary>
    public string Language { get; set; } = "ar";
    /// <summary>The checked specification (SmartSpec): closed lists and ids only. "Update data" and changes of the report start from it.</summary>
    public string SpecificationJson { get; set; } = "{}";
    /// <summary>The whole finished report (SmartReport) without names.</summary>
    public string SnapshotJson { get; set; } = "{}";
    /// <summary>SHA-256 of school, language, words and specification: the same request within minutes shows the same report.</summary>
    public string Fingerprint { get; set; } = "";
    public bool WrittenByAi { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

internal static class SavedSmartReportConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<SavedSmartReport>(row =>
        {
            row.ToTable("SmartReports", AiStorageConfiguration.Schema, table =>
            {
                table.HasCheckConstraint("CK_SmartReports_Language", "[Language] IN ('ar', 'en')");
                table.HasCheckConstraint("CK_SmartReports_Json", "ISJSON([SpecificationJson]) = 1 AND ISJSON([SnapshotJson]) = 1");
                table.HasCheckConstraint("CK_SmartReports_Size", $"DATALENGTH([SnapshotJson]) <= {SavedSmartReport.MaxSnapshotBytes}");
            });
            row.HasKey(x => x.Id);
            row.Property(x => x.Id).ValueGeneratedNever();
            row.Property(x => x.Title).HasMaxLength(400).IsRequired();
            row.Property(x => x.RequestText).HasMaxLength(4000).IsRequired();
            row.Property(x => x.Language).HasMaxLength(2).IsUnicode(false).IsFixedLength().IsRequired();
            row.Property(x => x.SpecificationJson).IsRequired();
            row.Property(x => x.SnapshotJson).IsRequired();
            row.Property(x => x.Fingerprint).HasMaxLength(64).IsUnicode(false).IsFixedLength().UseCollation("Latin1_General_100_BIN2").IsRequired();
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            // The history list of one manager, newest first.
            row.HasIndex(x => new { x.OwnerUserId, x.SchoolId, x.CreatedAt }).IsDescending(false, false, true).HasDatabaseName("IX_SmartReports_Owner_School_Created");
            // The daily deletion of old reports.
            row.HasIndex(x => x.CreatedAt).HasDatabaseName("IX_SmartReports_Created");
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}

/// <summary>Whether the table exists in this database. Until the migration is approved and applied, reports are kept in the memory of the server as before.</summary>
public static class SavedSmartReportAvailability
{
    private static readonly ConcurrentDictionary<string, bool> Ready = new();

    public static async Task<bool> IsReadyAsync(OrbitIdentityContext db, CancellationToken ct)
    {
        var database = db.Database.GetConnectionString() ?? "";
        if (Ready.ContainsKey(database)) return true;
        var found = await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] WHERE OBJECT_ID(N'ai.SmartReports', N'U') IS NOT NULL").AnyAsync(ct);
        if (found) Ready[database] = true;
        return found;
    }
}
