using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Jobs;

/// <summary>What the owner may see about a job. Never its input, a prompt or a model answer.</summary>
public sealed record AiJobView(Guid Id, string Kind, string Status, int Progress, string Stage, string? Outcome, string? ErrorCode,
    int Attempt, int MaxAttempts, bool CanCancel, bool CanRetry, string? ResultUrl, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt);

/// <summary>The answer to a submission: a status code and, when a job exists, its view.</summary>
public sealed record AiJobSubmitResult(string Status, AiJobView? Job = null);

/// <summary>
/// The web side of background AI jobs: submit (with idempotency), read status, cancel, retry. Every method acts only on the CALLER's
/// own jobs; another person's job is "not found", never "forbidden" (it does not reveal that the job exists).
/// </summary>
public sealed partial class AiJobService(OrbitIdentityContext db, IEnumerable<IAiJobHandler> handlers, AiFeatureGate gate,
    AiJobSignal signal, IOptions<AiJobOptions> options, TimeProvider clock, ILogger<AiJobService> log)
{
    [GeneratedRegex("^[A-Za-z0-9_-]{8,64}$")] private static partial Regex KeyFormat();

    /// <summary>Failures that would fail again in the same way: retrying them is refused (submit a new request instead).</summary>
    private static readonly HashSet<string> FinalErrors = ["AccessChanged", "Invalid", "InvalidCurriculum", "NotFound", "UnknownKind",
        "PersonalDetails", "SchoolMaterialPrivate", "ExternalNotAllowed", "SchoolMaterialsOnly", "SchoolSourcesChanged"];

    public IAiJobHandler? HandlerFor(string kind) => handlers.FirstOrDefault(h => h.Kind == kind);

    /// <summary>
    /// Submits one job. The same idempotency key with the same input returns the SAME job ("Existing"), so a double click, a resent
    /// form or a network retry never starts a second generation or a second charge. The same key with different input is refused
    /// ("KeyReused"). The database's unique index decides when two submissions arrive at the same moment.
    /// </summary>
    public async Task<AiJobSubmitResult> SubmitAsync(ClaimsPrincipal user, string kind, string? idempotencyKey, JsonElement input, CancellationToken ct)
    {
        if (!gate.IsEnabled) return new("NotFound");
        if (HandlerFor(kind) is not { } handler) return new("UnknownKind");
        if (idempotencyKey is null || !KeyFormat().IsMatch(idempotencyKey)) return new("InvalidKey");
        // The role and school come only from the server-side identity (the same entry check the handler's pages use).
        if (await handler.EnterAsync(user, ct) is not { } who || !Guid.TryParse(who.UserId, out var owner)) return new("NotFound");
        var plan = await handler.PlanAsync(who, input, ct);
        if (plan.Error is { } error) return new(error);
        var hash = Hash(kind, plan.InputJson);

        if (await FindByKeyAsync(owner, idempotencyKey, ct) is { } earlier)
            return earlier.InputHash == hash && earlier.Kind == kind ? new("Existing", View(earlier)) : new("KeyReused");

        var schoolId = Guid.TryParse(who.SchoolId, out var school) ? school : (Guid?)null;
        var open = db.Set<AiJob>().Where(x => x.Status == AiJobStatus.Queued || x.Status == AiJobStatus.Running);
        if (await open.CountAsync(x => x.OwnerUserId == owner, ct) >= options.Value.MaxOpenJobsPerUser) return new("Limit");
        if (schoolId is not null && await open.CountAsync(x => x.SchoolId == schoolId, ct) >= options.Value.MaxOpenJobsPerSchool) return new("Limit");

        var job = new AiJob
        {
            Id = Guid.NewGuid(), Kind = kind, Status = AiJobStatus.Queued, OwnerUserId = owner, OwnerRole = handler.OwnerRole, SchoolId = schoolId,
            IdempotencyKey = idempotencyKey, InputHash = hash, InputJson = plan.InputJson, ResultId = plan.ResultId,
            Stage = "Queued", MaxAttempts = options.Value.MaxAttempts, CreatedAt = clock.GetUtcNow()
        };
        db.Add(job);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another request won the race (same key), or this result already has an open job (same session). Report what exists.
            db.Entry(job).State = EntityState.Detached;
            if (await FindByKeyAsync(owner, idempotencyKey, ct) is { } winner)
                return winner.InputHash == hash && winner.Kind == kind ? new("Existing", View(winner)) : new("KeyReused");
            var running = await db.Set<AiJob>().AsNoTracking().FirstOrDefaultAsync(x => x.Kind == kind && x.ResultId == plan.ResultId &&
                x.OwnerUserId == owner && (x.Status == AiJobStatus.Queued || x.Status == AiJobStatus.Running), ct);
            if (running is not null) return new("AlreadyRunning", View(running));
            throw;
        }
        log.LogInformation("AI job {JobId} ({Kind}) queued.", job.Id, kind);
        signal.Notify();
        return new("Queued", View(job));
    }

    /// <summary>The caller's own job, or null. The caller must still have the role that owns this kind of job.</summary>
    public async Task<AiJobView?> GetAsync(ClaimsPrincipal user, Guid id, CancellationToken ct) =>
        await OwnJobAsync(user, id, ct) is { } job ? View(job) : null;

    /// <summary>The caller's most recent jobs (newest first, at most 20).</summary>
    public async Task<IReadOnlyList<AiJobView>> ListAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var owner)) return [];
        var roles = Roles(user);
        var jobs = await db.Set<AiJob>().AsNoTracking().Where(x => x.OwnerUserId == owner).OrderByDescending(x => x.CreatedAt).Take(20).ToListAsync(ct);
        return jobs.Where(x => roles.Contains(x.OwnerRole)).Select(View).ToList();
    }

    /// <summary>
    /// A waiting job is cancelled at once. A running job gets a cancel request; it stops at its next heartbeat. If its result was saved
    /// before it could stop, it ends Completed (the saved result is kept and was charged once, exactly like a finished request).
    /// </summary>
    public async Task<AiJobSubmitResult> CancelAsync(ClaimsPrincipal user, Guid id, CancellationToken ct)
    {
        if (await OwnJobAsync(user, id, ct) is not { } job) return new("NotFound");
        var now = clock.GetUtcNow();
        var queued = await db.Set<AiJob>().Where(x => x.Id == id && x.Status == AiJobStatus.Queued).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.Status, AiJobStatus.Cancelled).SetProperty(x => x.Stage, "Cancelled").SetProperty(x => x.ErrorCode, "Cancelled")
            .SetProperty(x => x.FinishedAt, now), ct);
        if (queued == 0)
            await db.Set<AiJob>().Where(x => x.Id == id && x.Status == AiJobStatus.Running)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.CancelRequested, true), ct);
        return new("Ok", await OwnJobAsync(user, id, ct) is { } after ? View(after) : View(job));
    }

    /// <summary>Queues a failed or cancelled job again, when its failure was temporary and attempts remain. Same job, same result id.</summary>
    public async Task<AiJobSubmitResult> RetryAsync(ClaimsPrincipal user, Guid id, CancellationToken ct)
    {
        if (await OwnJobAsync(user, id, ct) is not { } job) return new("NotFound");
        if (!CanRetry(job)) return new("NotRetryable", View(job));
        if (HandlerFor(job.Kind) is not { } handler || await handler.EnterAsync(user, ct) is null) return new("NotFound");
        try
        {
            var changed = await db.Set<AiJob>().Where(x => x.Id == id && (x.Status == AiJobStatus.Failed || x.Status == AiJobStatus.Cancelled))
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, AiJobStatus.Queued).SetProperty(x => x.Stage, "Queued")
                    .SetProperty(x => x.Progress, 0).SetProperty(x => x.ErrorCode, (string?)null).SetProperty(x => x.Outcome, (string?)null)
                    .SetProperty(x => x.CancelRequested, false).SetProperty(x => x.FinishedAt, (DateTimeOffset?)null), ct);
            if (changed == 0) return new("Busy");
        }
        catch (DbUpdateException) { return new("AlreadyRunning"); }   // another job for the same result is open
        signal.Notify();
        return new("Queued", await OwnJobAsync(user, id, ct) is { } after ? View(after) : null);
    }

    internal bool CanRetry(AiJob job) =>
        job.Status is AiJobStatus.Failed or AiJobStatus.Cancelled && job.Attempt < job.MaxAttempts &&
        (job.ErrorCode is null || !FinalErrors.Contains(job.ErrorCode));

    private AiJobView View(AiJob job) => new(job.Id, job.Kind, job.Status, job.Progress, job.Stage, job.Outcome, job.ErrorCode,
        job.Attempt, job.MaxAttempts, job.Status is AiJobStatus.Queued or AiJobStatus.Running && !job.CancelRequested, CanRetry(job),
        job.Status == AiJobStatus.Completed ? HandlerFor(job.Kind)?.ResultUrl(job) : null, job.CreatedAt, job.FinishedAt);

    private async Task<AiJob?> OwnJobAsync(ClaimsPrincipal user, Guid id, CancellationToken ct)
    {
        if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var owner)) return null;
        var job = await db.Set<AiJob>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.OwnerUserId == owner, ct);
        return job is not null && Roles(user).Contains(job.OwnerRole) ? job : null;
    }

    private Task<AiJob?> FindByKeyAsync(Guid owner, string key, CancellationToken ct) =>
        db.Set<AiJob>().AsNoTracking().SingleOrDefaultAsync(x => x.OwnerUserId == owner && x.IdempotencyKey == key, ct);

    private static HashSet<string> Roles(ClaimsPrincipal user) => user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToHashSet();

    internal static string Hash(string kind, string inputJson) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(kind + "\n" + inputJson)));
}
