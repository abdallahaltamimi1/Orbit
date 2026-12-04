using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Admin;

/// <summary>Limits for admin uploads ("Orbit:Ai:Ingestion"). They protect the server from huge or endless uploads.</summary>
public sealed class AiIngestionOptions
{
    public const string SectionName = "Orbit:Ai:Ingestion";
    /// <summary>Largest accepted file. 25 MB is generous for a textbook PDF.</summary>
    public long MaxFileBytes { get; set; } = 25L * 1024 * 1024;
    /// <summary>Uploads waiting or running at the same time. A new upload is refused above this.</summary>
    public int MaxOpenJobs { get; set; } = 10;
    /// <summary>One job may run this long, then it is cancelled and marked failed.</summary>
    public TimeSpan MaxJobDuration { get; set; } = TimeSpan.FromMinutes(15);
    /// <summary>Folder for uploads while they wait. Empty means App_Data/ai-uploads. Must never be inside wwwroot.</summary>
    public string? UploadDirectory { get; set; }
}

/// <summary>
/// Keeps uploaded files on disk while they wait for ingestion. File names are the job's GUID only, never the name the user
/// chose, so a clever file name cannot escape the folder. The file is deleted as soon as the job ends.
/// </summary>
public sealed class AiUploadStorage(IWebHostEnvironment environment, IOptions<AiIngestionOptions> options)
{
    private string Directory => string.IsNullOrWhiteSpace(options.Value.UploadDirectory)
        ? Path.Combine(environment.ContentRootPath, "App_Data", "ai-uploads")
        : Path.GetFullPath(options.Value.UploadDirectory);

    private string PathFor(Guid jobId) => Path.Combine(Directory, jobId.ToString("N") + ".upload");

    public async Task SaveAsync(Guid jobId, Stream content, CancellationToken ct)
    {
        System.IO.Directory.CreateDirectory(Directory);
        await using var target = new FileStream(PathFor(jobId), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await content.CopyToAsync(target, ct);
    }

    public bool Exists(Guid jobId) => File.Exists(PathFor(jobId));
    public Stream OpenRead(Guid jobId) => new FileStream(PathFor(jobId), FileMode.Open, FileAccess.Read, FileShare.Read);
    public void Delete(Guid jobId) { if (File.Exists(PathFor(jobId))) File.Delete(PathFor(jobId)); }
}

/// <summary>
/// The waiting line between the web request (which only stores the file and a job row) and the background worker (which
/// does the slow work). A Channel is .NET's built-in thread-safe queue. Only job ids travel through it; the job row in
/// the database is the real record, so nothing is lost if the application restarts (the worker re-reads the table).
/// </summary>
public sealed class AiIngestionQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>();
    public void Enqueue(Guid jobId) => _channel.Writer.TryWrite(jobId);
    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

/// <summary>
/// Runs ONE ingestion job: extract text, split into chunks, optionally embed, store as a PENDING version, and record the
/// outcome on the job row. It never throws for an ordinary failure; it writes a short, safe message instead.
/// </summary>
public sealed class AiIngestionRunner(OrbitIdentityContext db, IKnowledgeStore store, IngestionService ingestion, AiUploadStorage storage,
    AiAdminAccess access, IOptions<AiIngestionOptions> options, ILogger<AiIngestionRunner> log)
{
    public async Task RunAsync(Guid jobId, CancellationToken ct)
    {
        var job = await db.Set<AiIngestionJob>().SingleOrDefaultAsync(x => x.Id == jobId, ct);
        if (job is null || job.Status != "Queued") return;

        job.Status = "Running";
        job.StartedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        try
        {
            await IngestAsync(job, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Fail(job, "Error.Ingestion.TooLong");           // our own time limit fired
        }
        catch (AiProviderException ex) when (ex.Kind == AiErrorKind.Rejected)
        {
            Fail(job, ex.Message);                          // messages written by Orbit.Ai itself ("no extractable text", ...)
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The real reason goes to the server log. The admin sees a generic text: exception messages can contain paths.
            log.LogError(ex, "AI ingestion job {JobId} failed.", jobId);
            Fail(job, "Error.Ingestion.Failed");
        }
        finally
        {
            storage.Delete(jobId);
            job.FinishedAt = DateTimeOffset.UtcNow;
            if (job.Status == "Running") job.Status = "Failed";   // e.g. application shutting down
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    private async Task IngestAsync(AiIngestionJob job, CancellationToken ct)
    {
        // The admin might have lost the role since the upload; check again right before doing the work.
        if (!await access.IsActiveAdminAsync(job.RequestedByUserId, ct)) { Fail(job, "Error.Ingestion.NotAdmin"); return; }
        var source = await store.GetSourceAsync(job.SourceId, ct);
        if (source is null) { Fail(job, "Error.NotFound"); return; }
        if (!storage.Exists(job.Id)) { Fail(job, "Error.Ingestion.FileMissing"); return; }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(options.Value.MaxJobDuration);

        await using var file = storage.OpenRead(job.Id);
        var result = await ingestion.IngestAsync(AiAdminAccess.PrincipalFor(job.RequestedByUserId), source, file, job.FileName, ct: limit.Token);

        job.VersionNumber = result.Version.Number;
        job.ChunkCount = result.ChunkCount;
        job.EmbeddedCount = result.EmbeddedCount;
        var warnings = result.Warnings.ToList();
        if (result.Unchanged) warnings.Add("The file is identical to the active version, so no new version was created.");
        else await db.Set<AiSourceVersion>().Where(v => v.SourceId == job.SourceId && v.Number == result.Version.Number)
                .ExecuteUpdateAsync(set => set.SetProperty(v => v.UploadedByUserId, job.RequestedByUserId), ct);
        if (warnings.Count > 0) job.Warnings = string.Join(" | ", warnings).Truncate(2000);
        job.Status = "Succeeded";
    }

    /// <summary>Stores a failure. <paramref name="messageOrKey"/> is a resource key ("Error.…") or a plain safe message.</summary>
    private static void Fail(AiIngestionJob job, string messageOrKey)
    {
        job.Status = "Failed";
        job.ErrorMessage = messageOrKey.Truncate(1000);
    }
}

internal static class StringExtensions
{
    public static string Truncate(this string text, int maxLength) => text.Length <= maxLength ? text : text[..maxLength];
}

/// <summary>
/// The background worker. On start it repairs the job table (a job that was "Running" when the application stopped can
/// never finish, and "Queued" jobs are put back in line); then it processes one job at a time, which is the resource limit:
/// at most one PDF is being extracted at any moment.
/// </summary>
public sealed class AiIngestionWorker(IServiceScopeFactory scopes, AiIngestionQueue queue, AiUploadStorage storage, ILogger<AiIngestionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await RecoverAsync(stoppingToken); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "AI ingestion recovery failed."); }

        await foreach (var jobId in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AiIngestionRunner>().RunAsync(jobId, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "AI ingestion worker could not run job {JobId}.", jobId);
            }
        }
    }

    private async Task RecoverAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var now = DateTimeOffset.UtcNow;
        await db.Set<AiIngestionJob>().Where(x => x.Status == "Running").ExecuteUpdateAsync(set => set
            .SetProperty(x => x.Status, "Failed").SetProperty(x => x.ErrorMessage, "Error.Ingestion.Interrupted")
            .SetProperty(x => x.FinishedAt, now), ct);

        foreach (var job in await db.Set<AiIngestionJob>().Where(x => x.Status == "Queued").OrderBy(x => x.CreatedAt).ToListAsync(ct))
        {
            if (storage.Exists(job.Id)) { queue.Enqueue(job.Id); continue; }
            job.Status = "Failed";
            job.ErrorMessage = "Error.Ingestion.FileMissing";
            job.FinishedAt = now;
        }
        await db.SaveChangesAsync(ct);
    }
}
