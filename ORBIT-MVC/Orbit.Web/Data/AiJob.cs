using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// One piece of slow AI work (a lesson preparation, a created lesson, a student's personal lesson; later a video) that runs in the
/// background instead of inside a web request. The row is the real record: the in-memory queue only carries ids, so nothing is lost
/// when the application restarts (see AiJobProcessor.RecoverAsync).
///
/// Life cycle: Queued -> Running -> Completed | Failed | Cancelled. A Failed or Cancelled job may be queued again (Retry) while its
/// failure was temporary and attempts remain.
///
/// Exactly-once result: <see cref="ResultId"/> is chosen when the job is CREATED and passed to the workflow as the id of what it will
/// save (for example the teacher draft's primary key). A repeated or recovered run therefore cannot create a second result, and the
/// processor can tell after a crash whether the first run already saved it (then the job is simply marked Completed, never re-run,
/// never charged again).
/// </summary>
public sealed class AiJob
{
    public Guid Id { get; set; }
    /// <summary>Which handler runs it ("TeacherLesson", "StudentLesson"; later "Video"). Unknown kinds are refused when submitted.</summary>
    public string Kind { get; set; } = "";
    /// <summary>Queued, Running, Completed, Failed or Cancelled.</summary>
    public string Status { get; set; } = AiJobStatus.Queued;
    public Guid OwnerUserId { get; set; }
    /// <summary>The owner's role when submitting ("Teacher", "Student"). The job runs only while the owner still has this role.</summary>
    public string OwnerRole { get; set; } = "";
    /// <summary>The owner's school when submitting (null: none). If it changes before the job runs, the job fails closed.</summary>
    public Guid? SchoolId { get; set; }
    /// <summary>Chosen by the client for one user action; the same key twice returns the same job (no duplicate work or charge).</summary>
    public string IdempotencyKey { get; set; } = "";
    /// <summary>SHA-256 of kind + input: reusing a key with DIFFERENT input is refused instead of silently returning another job.</summary>
    public string InputHash { get; set; } = "";
    /// <summary>The workflow's own form values (topic, options, session id). Never a prompt, a model answer or a student's message.</summary>
    public string InputJson { get; set; } = "{}";
    /// <summary>The id of the result this job creates or completes (a teacher draft, a learning session). Chosen at submission.</summary>
    public Guid ResultId { get; set; }
    /// <summary>The workflow's own status code of the last attempt ("Ok", "Rejected", "NoSources", ...), for the page to explain.</summary>
    public string? Outcome { get; set; }
    /// <summary>A short safe code for a failure ("Timeout", "Interrupted", "AccessChanged", ...). Never a message, path or stack trace.</summary>
    public string? ErrorCode { get; set; }
    /// <summary>0-100, and a short stage code ("Queued", "Generating", "Saving", "Done") for a progress bar.</summary>
    public int Progress { get; set; }
    public string Stage { get; set; } = "Queued";
    public int Attempt { get; set; }
    public int MaxAttempts { get; set; } = 3;
    /// <summary>Set by the owner; a running job notices it at its next heartbeat and stops.</summary>
    public bool CancelRequested { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    /// <summary>Written regularly while the job runs. A Running job whose heartbeat stopped belongs to a process that died.</summary>
    public DateTimeOffset? HeartbeatAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

/// <summary>The five job states, written once here so code never spells them differently.</summary>
public static class AiJobStatus
{
    public const string Queued = "Queued", Running = "Running", Completed = "Completed", Failed = "Failed", Cancelled = "Cancelled";
    public static bool IsFinished(string status) => status is Completed or Failed or Cancelled;
}

internal static class AiJobConfiguration
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<AiJob>(row =>
        {
            row.ToTable("AiJobs", AiStorageConfiguration.Schema, table =>
            {
                table.HasCheckConstraint("CK_AiJobs_Status", "[Status] IN ('Queued','Running','Completed','Failed','Cancelled')");
                table.HasCheckConstraint("CK_AiJobs_Progress", "[Progress] BETWEEN 0 AND 100");
                table.HasCheckConstraint("CK_AiJobs_Attempts", "[Attempt] >= 0 AND [MaxAttempts] BETWEEN 1 AND 10 AND [Attempt] <= [MaxAttempts]");
                table.HasCheckConstraint("CK_AiJobs_InputSize", "DATALENGTH([InputJson]) <= 32768");
                table.HasCheckConstraint("CK_AiJobs_Key", "LEN([IdempotencyKey]) BETWEEN 8 AND 64");
            });
            row.HasKey(x => x.Id);
            // The idempotency guarantee lives in the database: two simultaneous submissions with the same key cannot both be stored.
            row.HasIndex(x => new { x.OwnerUserId, x.IdempotencyKey }).IsUnique();
            // One job per result: a second job can never write the same draft or session.
            row.HasIndex(x => new { x.Kind, x.ResultId }).IsUnique().HasFilter("[Status] IN ('Queued','Running')");
            row.HasIndex(x => new { x.Status, x.CreatedAt });
            row.HasIndex(x => new { x.OwnerUserId, x.CreatedAt });
            row.Property(x => x.Kind).HasMaxLength(40).IsUnicode(false).UseCollation(BinaryCollation);
            row.Property(x => x.Status).HasMaxLength(10).IsUnicode(false).UseCollation(BinaryCollation);
            row.Property(x => x.OwnerRole).HasMaxLength(20).IsUnicode(false);
            row.Property(x => x.IdempotencyKey).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            row.Property(x => x.InputHash).HasMaxLength(64).IsUnicode(false);
            row.Property(x => x.InputJson).HasColumnType("nvarchar(max)");
            row.Property(x => x.Outcome).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.ErrorCode).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.Stage).HasMaxLength(20).IsUnicode(false);
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.StartedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.HeartbeatAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.FinishedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
