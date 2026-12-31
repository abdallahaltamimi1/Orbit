using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>One student doing one experiment once. "Repeat" makes a new row, so the history keeps every attempt.</summary>
public sealed class LabExperimentSession
{
    public Guid Id { get; set; }
    public Guid StudentUserId { get; set; }
    /// <summary>The id of a <c>LabExperiment</c>, for example "ohm". Experiments live in code, so there is no table for them.</summary>
    public string ExperimentId { get; set; } = "";
    public string Subject { get; set; } = "physics";
    public string Status { get; set; } = LabSessionStatus.Active;
    /// <summary>How the equipment was left, so the student can go on from there.</summary>
    public string SettingsJson { get; set; } = "{}";
    public string? Prediction { get; set; }
    public string? Observation { get; set; }
    public string? Conclusion { get; set; }
    /// <summary>The checked personal feedback of the report. The conversation with the tutor itself is not stored.</summary>
    public string? Feedback { get; set; }
    /// <summary>The student agreed that the figures of this session go to the external AI service.</summary>
    public bool TutorAgreed { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastActivityAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public byte[] Version { get; set; } = [];
    public List<LabMeasurement> Measurements { get; set; } = [];
}

public static class LabSessionStatus
{
    public const string Active = "Active", Completed = "Completed";
}

/// <summary>
/// One reading: the settings, and the time on the student's own stopwatch if there was one. What the instruments showed is not stored, because it follows
/// exactly from the settings (<c>LabExperiment.Measure</c>); a stored copy could only disagree with it.
/// </summary>
public sealed class LabMeasurement
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public int Number { get; set; }
    public string SettingsJson { get; set; } = "{}";
    public double? HandTime { get; set; }
    public DateTimeOffset TakenAt { get; set; }
}

internal static class LabConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<LabExperimentSession>(row =>
        {
            row.ToTable("LabExperimentSessions", "dbo", table =>
            {
                table.HasCheckConstraint("CK_LabExperimentSessions_Status", "[Status] IN ('Active','Completed')");
                table.HasCheckConstraint("CK_LabExperimentSessions_Completed", "([Status] = 'Completed' AND [CompletedAt] IS NOT NULL) OR ([Status] = 'Active' AND [CompletedAt] IS NULL)");
            });
            row.HasKey(x => x.Id);
            row.Property(x => x.ExperimentId).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.Subject).HasMaxLength(20).IsUnicode(false);
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false);
            row.Property(x => x.SettingsJson).HasMaxLength(1000);
            row.Property(x => x.Prediction).HasMaxLength(20).IsUnicode(false);
            row.Property(x => x.Observation).HasMaxLength(1000);
            row.Property(x => x.Conclusion).HasMaxLength(1000);
            row.Property(x => x.Feedback).HasMaxLength(4000);
            foreach (var time in new[] { nameof(LabExperimentSession.CreatedAt), nameof(LabExperimentSession.LastActivityAt), nameof(LabExperimentSession.CompletedAt) }) row.Property(time).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.Version).IsRowVersion();
            row.HasIndex(x => new { x.StudentUserId, x.LastActivityAt });
            // At most one open attempt for each experiment. Two tabs that start at the same moment end in the same session.
            row.HasIndex(x => new { x.StudentUserId, x.ExperimentId }).IsUnique().HasFilter("[Status] = 'Active'");
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.StudentUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasMany(x => x.Measurements).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<LabMeasurement>(row =>
        {
            row.ToTable("LabMeasurements", "dbo", table => table.HasCheckConstraint("CK_LabMeasurements_Number", "[Number] > 0"));
            row.HasKey(x => x.Id);
            row.Property(x => x.Id).ValueGeneratedNever();
            row.Property(x => x.SettingsJson).HasMaxLength(1000);
            row.Property(x => x.TakenAt).HasColumnType("datetimeoffset(3)");
            row.HasIndex(x => new { x.SessionId, x.Number }).IsUnique();
        });
    }
}

/// <summary>Whether the tables of the laboratory exist in this database. Until the migration is approved, every experiment works and nothing is saved.</summary>
public static class LabAvailability
{
    private static readonly ConcurrentDictionary<string, bool> Ready = new();

    public static async Task<bool> IsReadyAsync(OrbitIdentityContext db, CancellationToken ct)
    {
        var database = db.Database.GetConnectionString() ?? "";
        if (Ready.ContainsKey(database)) return true;
        var found = await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] WHERE OBJECT_ID(N'dbo.LabExperimentSessions', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.LabMeasurements', N'U') IS NOT NULL").AnyAsync(ct);
        if (found) Ready[database] = true;
        return found;
    }
}
