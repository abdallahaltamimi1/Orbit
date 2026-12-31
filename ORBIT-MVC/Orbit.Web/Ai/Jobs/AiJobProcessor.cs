using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Jobs;

/// <summary>
/// Wakes the worker when a job is queued. Only a signal travels here, never a job: the job table is the real queue, so a lost signal
/// costs at most one poll interval and nothing is lost when the application restarts.
/// </summary>
public sealed class AiJobSignal
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    public void Notify() => _channel.Writer.TryWrite(true);

    /// <summary>Waits until notified or until <paramref name="timeout"/> passes.</summary>
    public async Task WaitAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try { await _channel.Reader.ReadAsync(limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }
}

/// <summary>
/// Runs jobs and repairs the job table. Used by <see cref="AiJobWorker"/>; the integration checks call it directly.
///
/// The rules that keep a job's result exactly-once:
///   1. A job is CLAIMED with one conditional UPDATE (Queued -> Running). Two workers, or two servers, can never run the same job.
///   2. Before running, the handler is asked whether the result already exists (an earlier attempt saved it and the process stopped
///      before the job row was updated). Then the job is simply Completed: nothing runs and nothing is charged again.
///   3. The workflow creates its result with the id chosen at submission, so even a repeated run cannot create a second one.
///   4. Credits are charged by the workflow itself, after its result is saved (the existing rule). The job layer never charges.
///
/// Why a job stopped decides its next state (DatabaseErrors tells a cancelled query from a failed one):
///   the application shuts down -> Queued, the owner cancels -> Cancelled, MaxDuration is over -> Failed "Timeout",
///   the database is too slow or fails -> Failed "DatabaseTimeout" or "DatabaseError", anything else -> Failed "Error".
/// </summary>
public sealed class AiJobProcessor(IServiceScopeFactory scopes, AiFeatureGate gate, IOptions<AiJobOptions> options, TimeProvider clock,
    ILogger<AiJobProcessor> log)
{
    /// <summary>The oldest job waiting to run (not cancelled), or null.</summary>
    public async Task<Guid?> NextQueuedAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        return await db.Set<AiJob>().AsNoTracking().Where(x => x.Status == AiJobStatus.Queued && !x.CancelRequested && x.Attempt < x.MaxAttempts)
            .OrderBy(x => x.CreatedAt).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Claims and runs one job. Returns false when the job was not claimed (already taken, no longer queued, or AI switched off:
    /// then it simply stays Queued until AI is on again).
    /// </summary>
    public async Task<bool> RunAsync(Guid jobId, CancellationToken stoppingToken)
    {
        if (!gate.IsEnabled || stoppingToken.IsCancellationRequested) return false;
        if (!await ClaimAsync(jobId, clock.GetUtcNow())) return false;
        try
        {
            await RunClaimedAsync(jobId, stoppingToken);
        }
        // Only the reads before the workflow use the stopping token directly. The attempt did no work yet, so it is given back.
        catch (Exception ex) when (DatabaseErrors.IsCancellation(ex, stoppingToken))
        {
            await RequeueAsync(jobId, "Interrupted", giveAttemptBack: true);
        }
        return true;
    }

    private async Task RunClaimedAsync(Guid jobId, CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OrbitIdentityContext>();
        var job = await db.Set<AiJob>().AsNoTracking().SingleAsync(x => x.Id == jobId, stoppingToken);
        var handler = services.GetServices<IAiJobHandler>().FirstOrDefault(h => h.Kind == job.Kind);
        if (handler is null) { await FinishAsync(jobId, AiJobStatus.Failed, "Failed", null, "UnknownKind"); return; }

        // Rule 2: an earlier attempt may already have saved the result.
        if (await handler.ResultCompleteAsync(job, stoppingToken)) { await FinishAsync(jobId, AiJobStatus.Completed, "Done", "Ok", null); return; }

        // The owner's CURRENT identity and access, never what the row remembers. School isolation: a changed school fails closed.
        var owner = await services.GetRequiredService<AiJobIdentity>().CurrentAsync(job.OwnerUserId, stoppingToken);
        var who = owner is null ? null : await handler.EnterAsync(owner, stoppingToken);
        if (who is null || who.SchoolId != job.SchoolId?.ToString())
        {
            log.LogWarning("AI job {JobId} refused: the owner's access changed after submission.", jobId);
            await FinishAsync(jobId, AiJobStatus.Failed, "Failed", null, "AccessChanged");
            return;
        }

        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        attempt.CancelAfter(options.Value.MaxDuration);
        var cancelledByOwner = false;
        using var heartbeatStop = new CancellationTokenSource();
        var heartbeat = HeartbeatAsync(jobId, () => { cancelledByOwner = true; attempt.Cancel(); }, heartbeatStop.Token);

        string status, stage;
        string? outcome = null, error = null;
        try
        {
            var result = await handler.RunAsync(who, job, new Progress(this, jobId), attempt.Token);
            outcome = result.Outcome;
            (status, stage, error) = result.Succeeded ? (AiJobStatus.Completed, "Done", null) : (AiJobStatus.Failed, "Failed", result.Outcome);
            // The workflow may itself report a cancellation or timeout (the engine stops on the token instead of throwing).
            if (!result.Succeeded && attempt.IsCancellationRequested) (status, stage, error) = Stopped(cancelledByOwner, stoppingToken);
        }
        catch (Exception ex) when (DatabaseErrors.IsCancellation(ex, attempt.Token))
        {
            (status, stage, error) = Stopped(cancelledByOwner, stoppingToken);
        }
        catch (Exception ex)
        {
            // The reason goes to the server log only; the owner sees a short code.
            log.LogError(ex, "AI job {JobId} ({Kind}) failed.", jobId, job.Kind);
            (status, stage, error) = (AiJobStatus.Failed, "Failed", DatabaseErrors.FailureCode(ex) ?? "Error");
        }
        finally
        {
            heartbeatStop.Cancel();
            try { await heartbeat; } catch (Exception) { /* stopping the heartbeat never decides the job's outcome */ }
        }

        // A result saved just before a cancel, a timeout or an error still counts: it exists, and it was charged once.
        // Only a shutdown leaves a saved result that still misses a part in line, so that the next start adds it (without a second charge).
        if (status != AiJobStatus.Completed)
        {
            var (exists, complete) = await ResultStateAsync(handler, job);
            if (complete || exists && (status != AiJobStatus.Queued || job.Attempt >= job.MaxAttempts))
                (status, stage, outcome, error) = (AiJobStatus.Completed, "Done", "Ok", null);
        }

        if (status == AiJobStatus.Queued)
        {
            // The application is shutting down: the job goes back in line and recovery or the next start runs it again.
            await RequeueAsync(jobId, "Interrupted");
            return;
        }
        await FinishAsync(jobId, status, stage, outcome, error);
    }

    /// <summary>
    /// Repairs the job table. A Running job whose heartbeat stopped (its process died) is Completed when its result exists, queued
    /// again while attempts remain (nothing was saved and charged, or only a part is missing), or failed as Interrupted. Finished jobs older than the
    /// retention period are deleted. Safe to run at any time and on several servers: each change is a conditional UPDATE.
    /// </summary>
    public async Task RecoverAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OrbitIdentityContext>();
        var now = clock.GetUtcNow();
        var staleBefore = now - options.Value.StaleAfter;
        var stale = await db.Set<AiJob>().AsNoTracking()
            .Where(x => x.Status == AiJobStatus.Running && (x.HeartbeatAt == null || x.HeartbeatAt < staleBefore)).ToListAsync(ct);
        foreach (var job in stale)
        {
            var handler = services.GetServices<IAiJobHandler>().FirstOrDefault(h => h.Kind == job.Kind);
            var mayRunAgain = job.Attempt < job.MaxAttempts && !job.CancelRequested;
            var saved = handler is not null && (await handler.ResultCompleteAsync(job, ct) || !mayRunAgain && await handler.ResultExistsAsync(job, ct));
            var (status, stage, outcome, error) = saved ? (AiJobStatus.Completed, "Done", "Ok", (string?)null)
                : mayRunAgain ? (AiJobStatus.Queued, "Queued", (string?)null, "Interrupted")
                : job.CancelRequested ? (AiJobStatus.Cancelled, "Cancelled", (string?)null, "Cancelled")
                : (AiJobStatus.Failed, "Failed", (string?)null, "Interrupted");
            var heartbeat = job.HeartbeatAt;
            DateTimeOffset? finished = status == AiJobStatus.Queued ? null : now;
            // Only if nobody touched the row since it was read (a live worker would have moved its heartbeat).
            var changed = await db.Set<AiJob>().Where(x => x.Id == job.Id && x.Status == AiJobStatus.Running && x.HeartbeatAt == heartbeat)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, status).SetProperty(x => x.Stage, stage)
                    .SetProperty(x => x.Outcome, outcome).SetProperty(x => x.ErrorCode, error)
                    .SetProperty(x => x.Progress, status == AiJobStatus.Completed ? 100 : 0)
                    .SetProperty(x => x.FinishedAt, finished), ct);
            if (changed == 1) log.LogWarning("AI job {JobId} was interrupted; recovered as {Status}.", job.Id, status);
        }
        // A queued job with no attempts left can never be claimed: it is failed instead of waiting forever.
        await db.Set<AiJob>().Where(x => x.Status == AiJobStatus.Queued && x.Attempt >= x.MaxAttempts).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.Status, AiJobStatus.Failed).SetProperty(x => x.Stage, "Failed")
            .SetProperty(x => x.ErrorCode, "Interrupted").SetProperty(x => x.FinishedAt, now), ct);
        // A queued job whose owner asked to cancel (the worker never claims those) is closed.
        await db.Set<AiJob>().Where(x => x.Status == AiJobStatus.Queued && x.CancelRequested).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.Status, AiJobStatus.Cancelled).SetProperty(x => x.Stage, "Cancelled")
            .SetProperty(x => x.ErrorCode, "Cancelled").SetProperty(x => x.FinishedAt, now), ct);
        var expired = now.AddDays(-options.Value.RetentionDays);
        var old = db.Set<AiJob>().Where(x => x.FinishedAt != null && x.FinishedAt < expired &&
            (x.Status == AiJobStatus.Completed || x.Status == AiJobStatus.Failed || x.Status == AiJobStatus.Cancelled));
        // A result that lives only as long as its job (a video file) is removed first, so nothing is left without an owner record.
        foreach (var job in await old.AsNoTracking().ToListAsync(ct))
            if (services.GetServices<IAiJobHandler>().FirstOrDefault(h => h.Kind == job.Kind) is IAiJobResultCleanup cleanup)
            {
                try { await cleanup.DeleteResultAsync(job, ct); }
                catch (Exception ex) { log.LogWarning(ex, "AI job {JobId}: its result could not be removed; the job is kept for the next pass.", job.Id); continue; }
                await db.Set<AiJob>().Where(x => x.Id == job.Id).ExecuteDeleteAsync(ct);
            }
        var fileKinds = services.GetServices<IAiJobHandler>().Where(h => h is IAiJobResultCleanup).Select(h => h.Kind).ToList();
        await old.Where(x => !fileKinds.Contains(x.Kind)).ExecuteDeleteAsync(ct);
    }

    private (string Status, string Stage, string? Error) Stopped(bool cancelledByOwner, CancellationToken stoppingToken) =>
        cancelledByOwner ? (AiJobStatus.Cancelled, "Cancelled", "Cancelled")
        : stoppingToken.IsCancellationRequested ? (AiJobStatus.Queued, "Queued", "Interrupted")
        : (AiJobStatus.Failed, "Failed", "Timeout");

    private async Task<bool> ClaimAsync(Guid jobId, DateTimeOffset now)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        // Rule 1: one conditional UPDATE; exactly one caller sees "1 row changed". A job out of attempts is never claimed.
        // CancellationToken.None: a cancelled UPDATE may still have been done, and then the job would be Running without anybody running it.
        return await db.Set<AiJob>().Where(x => x.Id == jobId && x.Status == AiJobStatus.Queued && !x.CancelRequested && x.Attempt < x.MaxAttempts)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, AiJobStatus.Running).SetProperty(x => x.Attempt, x => x.Attempt + 1)
                .SetProperty(x => x.StartedAt, now).SetProperty(x => x.HeartbeatAt, now).SetProperty(x => x.Progress, 5)
                .SetProperty(x => x.Stage, "Starting").SetProperty(x => x.ErrorCode, (string?)null), CancellationToken.None) == 1;
    }

    /// <summary>Every heartbeat interval: proves the job is alive and reads the owner's cancel request.</summary>
    private async Task HeartbeatAsync(Guid jobId, Action cancel, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(options.Value.HeartbeatInterval, clock, ct);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
                var now = clock.GetUtcNow();
                await db.Set<AiJob>().Where(x => x.Id == jobId && x.Status == AiJobStatus.Running)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.HeartbeatAt, now), ct);
                if (await db.Set<AiJob>().AsNoTracking().AnyAsync(x => x.Id == jobId && x.CancelRequested, ct)) cancel();
            }
            catch (Exception ex) when (ex is not OperationCanceledException && !DatabaseErrors.IsCancellation(ex, ct))
            {
                // One missed heartbeat is harmless; the next one tries again.
                log.LogWarning(ex, "AI job {JobId}: heartbeat failed.", jobId);
            }
        }
    }

    private async Task FinishAsync(Guid jobId, string status, string stage, string? outcome, string? error)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var now = clock.GetUtcNow();
        // CancellationToken.None: the final state must be written even while the application shuts down.
        await db.Set<AiJob>().Where(x => x.Id == jobId && x.Status == AiJobStatus.Running).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.Status, status).SetProperty(x => x.Stage, stage).SetProperty(x => x.Outcome, outcome)
            .SetProperty(x => x.ErrorCode, error).SetProperty(x => x.Progress, x => status == AiJobStatus.Completed ? 100 : x.Progress)
            .SetProperty(x => x.FinishedAt, now).SetProperty(x => x.HeartbeatAt, now), CancellationToken.None);
        log.LogInformation("AI job {JobId} finished: {Status} ({Error}).", jobId, status, error ?? outcome);
    }

    private async Task RequeueAsync(Guid jobId, string error, bool giveAttemptBack = false)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var back = giveAttemptBack ? 1 : 0;
        await db.Set<AiJob>().Where(x => x.Id == jobId && x.Status == AiJobStatus.Running).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.Attempt, x => x.Attempt - back).SetProperty(x => x.Status, AiJobStatus.Queued).SetProperty(x => x.Stage, "Queued").SetProperty(x => x.Progress, 0)
            .SetProperty(x => x.ErrorCode, error), CancellationToken.None);
    }

    private async Task<(bool Exists, bool Complete)> ResultStateAsync(IAiJobHandler handler, AiJob job)
    {
        try { return await handler.ResultExistsAsync(job, CancellationToken.None) ? (true, await handler.ResultCompleteAsync(job, CancellationToken.None)) : (false, false); }
        catch (Exception ex) { log.LogWarning(ex, "AI job {JobId}: the result check failed.", job.Id); return (false, false); }
    }

    internal async Task ReportAsync(Guid jobId, int percent, string stage, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var value = Math.Clamp(percent, 0, 99);   // 100 only when the job is really Completed
        var now = clock.GetUtcNow();
        await db.Set<AiJob>().Where(x => x.Id == jobId && x.Status == AiJobStatus.Running).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.Progress, value).SetProperty(x => x.Stage, stage.Length > 20 ? stage[..20] : stage)
            .SetProperty(x => x.HeartbeatAt, now), ct);
    }

    private sealed class Progress(AiJobProcessor processor, Guid jobId) : IAiJobProgress
    {
        public Task ReportAsync(int percent, string stage, CancellationToken ct) => processor.ReportAsync(jobId, percent, stage, ct);
    }
}

/// <summary>
/// The background worker: runs recovery regularly and processes waiting jobs, at most <see cref="AiJobOptions.MaxConcurrentJobs"/> at a
/// time (each loop claims its own job). While AI is switched off, nothing is claimed: waiting jobs stay Queued and are not lost.
/// </summary>
public sealed class AiJobWorker(AiJobProcessor processor, AiJobSignal signal, AiFeatureGate gate, IOptions<AiJobOptions> options,
    ILogger<AiJobWorker> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, options.Value.MaxConcurrentJobs).Select(lane => LaneAsync(lane, stoppingToken)));

    private async Task LaneAsync(int lane, CancellationToken stoppingToken)
    {
        var lastRecovery = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Lane 0 also repairs the table: at start-up, then once per stale period.
                if (lane == 0 && DateTimeOffset.UtcNow - lastRecovery >= options.Value.StaleAfter)
                {
                    await processor.RecoverAsync(stoppingToken);
                    lastRecovery = DateTimeOffset.UtcNow;
                }
                var next = gate.IsEnabled ? await processor.NextQueuedAsync(stoppingToken) : null;
                if (next is { } id) await processor.RunAsync(id, stoppingToken);
                else await signal.WaitAsync(options.Value.PollInterval, stoppingToken);
            }
            catch (Exception ex) when (DatabaseErrors.IsCancellation(ex, stoppingToken)) { return; }
            catch (Exception ex)
            {
                log.LogError(ex, "AI job worker lane {Lane} failed; it continues after a pause.", lane);
                try { await Task.Delay(options.Value.PollInterval, stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }
    }
}
