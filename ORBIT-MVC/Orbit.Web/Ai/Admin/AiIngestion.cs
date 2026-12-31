using System.Threading.Channels;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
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
    /// <summary>The same limit for ONE school, so a single busy school cannot fill every slot and block the others.</summary>
    public int MaxOpenJobsPerSchool { get; set; } = 3;
    /// <summary>One job may run this long, then it is cancelled and marked failed.</summary>
    public TimeSpan MaxJobDuration { get; set; } = TimeSpan.FromMinutes(15);
    /// <summary>Folder for uploads while they wait. Empty means App_Data/ai-uploads. Must never be inside wwwroot.</summary>
    public string? UploadDirectory { get; set; }
    /// <summary>Private original files for later re-embedding. Empty means App_Data/ai-originals.</summary>
    public string? OriginalDirectory { get; set; }
}

/// <summary>
/// Which failed jobs may be retried. A job can only be retried when it failed for a TEMPORARY reason (the application
/// restarted, or the time limit was reached) - the uploaded file is then kept so the same file can be queued again. Every
/// other failure (unreadable file, no extractable text, lost permission) would simply fail again, so its upload is deleted
/// and the file must be uploaded again after fixing the cause.
/// </summary>
public static class AiIngestionFailure
{
    /// <summary>How long a kept upload can be retried. Older ones are cleaned up when the worker starts.</summary>
    public static readonly TimeSpan RetryWindow = TimeSpan.FromDays(7);

    public static bool IsRetryableError(string? errorMessage) =>
        errorMessage is "Error.Ingestion.TooLong" or "Error.Ingestion.Interrupted";

    public static bool CanRetry(AiIngestionJob job, DateTimeOffset now) =>
        job.Status == "Failed" && IsRetryableError(job.ErrorMessage) && job.FinishedAt is { } finished && now - finished <= RetryWindow;
}

/// <summary>
/// Keeps uploaded files on disk while they wait for ingestion. File names are the job's GUID only, never the name the user
/// chose, so a clever file name cannot escape the folder. Successful originals are kept separately for re-embedding.
/// </summary>
public sealed class AiUploadStorage(IWebHostEnvironment environment, IOptions<AiIngestionOptions> options)
{
    private string Directory => SafeDirectory(string.IsNullOrWhiteSpace(options.Value.UploadDirectory)
        ? Path.Combine(environment.ContentRootPath, "App_Data", "ai-uploads")
        : options.Value.UploadDirectory);

    private string Originals => SafeDirectory(string.IsNullOrWhiteSpace(options.Value.OriginalDirectory)
        ? Path.Combine(environment.ContentRootPath, "App_Data", "ai-originals")
        : options.Value.OriginalDirectory);

    private string SafeDirectory(string path)
    {
        var full = Path.GetFullPath(path);
        var publicRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
            environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot")));
        if (full.Equals(publicRoot, StringComparison.OrdinalIgnoreCase) ||
            full.StartsWith(publicRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("AI documents must be stored outside wwwroot.");
        return full;
    }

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

    private string OriginalPath(Guid id) => Path.Combine(Originals, id.ToString("N") + ".original");

    public async Task<(Guid Id, long Length)> RetainAsync(Guid jobId, string expectedHash, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        System.IO.Directory.CreateDirectory(Originals);
        await using var input = OpenRead(jobId);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(input, ct));
        if (!hash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The original file changed during ingestion.");
        input.Position = 0;
        await using var output = new FileStream(OriginalPath(id), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await input.CopyToAsync(output, ct);
        return (id, output.Length);
    }

    public Stream OpenOriginal(Guid id) => new FileStream(OriginalPath(id), FileMode.Open, FileAccess.Read, FileShare.Read);
    public void DeleteOriginal(Guid id) { if (File.Exists(OriginalPath(id))) File.Delete(OriginalPath(id)); }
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
    AiAdminAccess access, SchoolAiAccess schoolAccess, IOptions<AiIngestionOptions> options, AiFeatureGate gate, ILogger<AiIngestionRunner> log)
{
    public async Task RunAsync(Guid jobId, CancellationToken ct)
    {
        // Ingestion calls the embedding model, so it is AI work: while AI is switched off (Orbit:Ai:Enabled=false) nothing may
        // start. The job is left exactly as it is (still Queued, upload kept) so it is not lost and runs once AI is on again.
        if (!gate.IsEnabled)
        {
            log.LogInformation("AI is disabled: ingestion job {JobId} was not started and stays queued.", jobId);
            return;
        }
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
            job.FinishedAt = DateTimeOffset.UtcNow;
            if (job.Status == "Running") Fail(job, "Error.Ingestion.Interrupted");   // e.g. application shutting down
            // A job that failed for a temporary reason keeps its upload so it can be retried; every other ending removes it.
            if (!(job.Status == "Failed" && AiIngestionFailure.IsRetryableError(job.ErrorMessage))) storage.Delete(jobId);
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    private async Task IngestAsync(AiIngestionJob job, CancellationToken ct)
    {
        var source = await store.GetSourceAsync(job.SourceId, ct);
        if (source is null) { Fail(job, "Error.NotFound"); return; }
        // The person might have lost their role (or left the school) since the upload; check again right before doing the work.
        var actor = await ResolveActorAsync(job.RequestedByUserId, source, ct);
        if (actor is null) { Fail(job, source.Scope == SourceScope.School ? "Error.Ingestion.NotAllowed" : "Error.Ingestion.NotAdmin"); return; }
        if (!storage.Exists(job.Id)) { Fail(job, "Error.Ingestion.FileMissing"); return; }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(options.Value.MaxJobDuration);

        IngestionResult result;
        await using (var file = storage.OpenRead(job.Id))
            result = await ingestion.IngestAsync(actor, source, file, job.FileName, ct: limit.Token);

        job.VersionNumber = result.Version.Number;
        job.ChunkCount = result.ChunkCount;
        job.EmbeddedCount = result.EmbeddedCount;
        var warnings = result.Warnings.ToList();
        if (result.Unchanged) warnings.Add("The file is identical to the active version, so no new version was created.");
        else await db.Set<AiSourceVersion>().Where(v => v.SourceId == job.SourceId && v.Number == result.Version.Number)
                .ExecuteUpdateAsync(set => set.SetProperty(v => v.UploadedByUserId, job.RequestedByUserId), ct);
        if (!result.Unchanged && !await db.Set<AiOriginalDocument>().AnyAsync(x =>
            x.SourceId == job.SourceId && x.VersionNumber == result.Version.Number, ct))
        {
            var retained = await storage.RetainAsync(job.Id, result.Version.ContentHash, ct);
            try
            {
                db.Add(new AiOriginalDocument { Id = retained.Id, SourceId = job.SourceId,
                    VersionNumber = result.Version.Number, Sha256 = result.Version.ContentHash,
                    ByteLength = retained.Length, FileExtension = Path.GetExtension(job.FileName).ToLowerInvariant(),
                    CreatedAt = DateTimeOffset.UtcNow });
                await db.SaveChangesAsync(ct);
            }
            catch { storage.DeleteOriginal(retained.Id); throw; }
        }
        if (warnings.Count > 0) job.Warnings = string.Join(" | ", warnings).Truncate(2000);
        job.Status = "Succeeded";
    }

    /// <summary>
    /// The engine-side identity of the person who started the job, or null when they may no longer manage this source.
    /// A school source needs a school manager of the OWNING school; a global source needs an active platform admin.
    /// </summary>
    private async Task<AiPrincipal?> ResolveActorAsync(Guid userId, KnowledgeSource source, CancellationToken ct)
    {
        if (source.Scope == SourceScope.School && Guid.TryParse(source.OwnerSchoolId, out var schoolId))
            return await schoolAccess.IsActiveManagerAsync(userId, schoolId, ct)
                ? new AiPrincipal(userId.ToString(), AiRole.SchoolAdmin, schoolId.ToString()) : null;
        return await access.IsActiveAdminAsync(userId, ct) ? AiAdminAccess.PrincipalFor(userId) : null;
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
/// <para>AI switched off (<see cref="AiFeatureGate"/>): the repair and clean-up still run (they only touch the job table and
/// the upload folder, never a model), but no job is put back in line or processed. Waiting jobs stay "Queued" with their
/// upload, so nothing is lost, and they continue after a restart with AI on.</para>
/// </summary>
public sealed class AiIngestionWorker(IServiceScopeFactory scopes, AiIngestionQueue queue, AiUploadStorage storage, AiFeatureGate gate,
    ILogger<AiIngestionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Maintenance is safe with AI on or off; only putting jobs back in line depends on the switch.
        try { await RecoverAsync(requeueWaitingJobs: gate.IsEnabled, stoppingToken); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "AI ingestion recovery failed."); }

        if (!gate.IsEnabled)
        {
            log.LogInformation("AI is disabled: the ingestion worker only repaired the job table. Queued jobs stay queued and no model is called.");
            return;
        }

        await foreach (var jobId in queue.ReadAllAsync(stoppingToken))
        {
            // Defensive re-check: the job row stays Queued in the database, so it is picked up again when AI is on.
            if (!gate.IsEnabled) continue;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AiIngestionRunner>().RunAsync(jobId, stoppingToken);
                // A stored textbook gets its first curriculum draft (units and lessons) for an admin to review. It never publishes
                // and never fails the upload: a problem is only logged inside the service.
                await scope.ServiceProvider.GetRequiredService<AiCurriculumExtractionService>().DraftAfterIngestionAsync(jobId, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "AI ingestion worker could not run job {JobId}.", jobId);
            }
        }
    }

    private async Task RecoverAsync(bool requeueWaitingJobs, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var now = DateTimeOffset.UtcNow;
        await db.Set<AiIngestionJob>().Where(x => x.Status == "Running").ExecuteUpdateAsync(set => set
            .SetProperty(x => x.Status, "Failed").SetProperty(x => x.ErrorMessage, "Error.Ingestion.Interrupted")
            .SetProperty(x => x.FinishedAt, now), ct);

        foreach (var job in await db.Set<AiIngestionJob>().Where(x => x.Status == "Queued").OrderBy(x => x.CreatedAt).ToListAsync(ct))
        {
            // A waiting job whose upload exists is left alone while AI is off (still Queued), and put back in line when it is on.
            if (storage.Exists(job.Id)) { if (requeueWaitingJobs) queue.Enqueue(job.Id); continue; }
            job.Status = "Failed";
            job.ErrorMessage = "Error.Ingestion.FileMissing";
            job.FinishedAt = now;
        }
        await db.SaveChangesAsync(ct);

        // Uploads kept for a retry are only kept for a while; remove the ones nobody retried in time.
        var retryDeadline = now - AiIngestionFailure.RetryWindow;
        foreach (var old in await db.Set<AiIngestionJob>().Where(x => x.Status == "Failed" && x.FinishedAt < retryDeadline).ToListAsync(ct))
            storage.Delete(old.Id);
    }
}
