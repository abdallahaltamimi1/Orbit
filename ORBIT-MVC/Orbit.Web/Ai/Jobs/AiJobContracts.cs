using System.Security.Claims;
using System.Text.Json;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Jobs;

/// <summary>Limits for background AI jobs ("Orbit:Ai:Jobs"). Resource limits from the first step, like every AI feature.</summary>
public sealed class AiJobOptions
{
    public const string SectionName = "Orbit:Ai:Jobs";
    /// <summary>Jobs running at the same time on this server. 1 matches one local model on CPU.</summary>
    public int MaxConcurrentJobs { get; set; } = 1;
    /// <summary>Waiting or running jobs per person; one more is refused until one finishes.</summary>
    public int MaxOpenJobsPerUser { get; set; } = 3;
    /// <summary>Waiting or running jobs per school, so one busy school cannot fill the line for every other.</summary>
    public int MaxOpenJobsPerSchool { get; set; } = 10;
    /// <summary>One attempt may run this long; then it stops and fails with "Timeout" (it may be retried).</summary>
    public TimeSpan MaxDuration { get; set; } = TimeSpan.FromMinutes(15);
    /// <summary>How often a running job writes its heartbeat and looks for a cancel request.</summary>
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(15);
    /// <summary>A Running job without a heartbeat for this long belongs to a process that stopped; recovery takes it over.</summary>
    public TimeSpan StaleAfter { get; set; } = TimeSpan.FromMinutes(2);
    /// <summary>How often the worker looks for new jobs and runs recovery when nothing woke it up.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);
    /// <summary>Attempts per job (first run, recoveries and retries together).</summary>
    public int MaxAttempts { get; set; } = 3;
    /// <summary>Finished jobs are deleted after this many days (the result itself - a draft, a session - is not touched).</summary>
    public int RetentionDays { get; set; } = 30;
}

/// <summary>What a handler decided when a job was submitted: the cleaned input to store and the id of the result it will create.</summary>
public sealed record AiJobPlan(string? Error, string InputJson = "{}", Guid ResultId = default)
{
    public static AiJobPlan Refused(string error) => new(error);
}

/// <summary>The end of one attempt. <paramref name="Outcome"/> is the workflow's own status ("Ok", "Rejected", ...).</summary>
public sealed record AiJobRunResult(bool Succeeded, string Outcome);

/// <summary>Lets a handler move the job's progress bar (0-100 and a short stage code) while it works.</summary>
public interface IAiJobProgress
{
    Task ReportAsync(int percent, string stage, CancellationToken ct);
}

/// <summary>
/// Strategy pattern: one handler per kind of job. The job layer (queue, retries, cancellation, recovery, status) is the same for every
/// kind; a handler only knows its own workflow. Adding video later means adding one handler, not another job system.
///
/// Every handler REUSES the existing workflow service (TeacherStudioService, StudentAiLearningService), so grounding, scientific
/// verification, source checks, quotas and the "charge once after saving" rule are exactly the ones the pages already use.
/// </summary>
public interface IAiJobHandler
{
    /// <summary>The stored kind name, for example "TeacherLesson".</summary>
    string Kind { get; }
    /// <summary>The ORBIT role that may submit and own this kind ("Teacher", "Student").</summary>
    string OwnerRole { get; }
    /// <summary>The page that shows a finished result, for the status response.</summary>
    string ResultUrl(AiJob job);
    /// <summary>
    /// Run-time entry check with the owner's CURRENT identity (feature switch, role, account, school). Also used when submitting.
    /// Null means "not allowed now": the job fails closed.
    /// </summary>
    Task<AiPrincipal?> EnterAsync(ClaimsPrincipal owner, CancellationToken ct);
    /// <summary>Validates and cleans the submitted input for this person, and chooses the result id. Never runs a model.</summary>
    Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct);
    /// <summary>Runs the workflow once. Must create its result with <see cref="AiJob.ResultId"/> and charge only after saving it.</summary>
    Task<AiJobRunResult> RunAsync(AiPrincipal who, AiJob job, IAiJobProgress progress, CancellationToken ct);
    /// <summary>True when the result of this job already exists (an earlier attempt saved it before the process stopped).</summary>
    Task<bool> ResultExistsAsync(AiJob job, CancellationToken ct);
    /// <summary>
    /// True when nothing is missing from the saved result. A result that is saved in one step is complete as soon as it exists. An interrupted job
    /// whose result is not complete runs again and must only add what is missing, never create or charge a second result.
    /// </summary>
    Task<bool> ResultCompleteAsync(AiJob job, CancellationToken ct) => ResultExistsAsync(job, ct);
}

/// <summary>
/// For handlers whose result is a file kept only as long as its job (a video): called just before an expired job row is deleted, so no
/// orphan file stays behind. Results stored elsewhere (a draft, a session) belong to their owner and are never deleted with the job.
/// </summary>
public interface IAiJobResultCleanup
{
    Task DeleteResultAsync(AiJob job, CancellationToken ct);
}

/// <summary>Shared JSON settings for job input: camelCase, case-insensitive reading, nothing else.</summary>
internal static class AiJobJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
