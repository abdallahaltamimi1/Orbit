using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Recruitment;

/// <summary>
/// Writes the requests of the recruitment assistant into ORBIT's AI usage log, under a name of their own. The task list of the AI engine is frozen and has no
/// entry for recruitment, so without this the requests would be counted as report analysis. A row says who, when, how long and with what result. It never says
/// about whom, and it holds no text.
/// </summary>
public sealed class RecruitmentUsageLog(OrbitIdentityContext db) : IAiUsageLog
{
    public const string TaskName = "Recruitment";

    /// <summary>How the last request ended. The shared service reports a timeout and a missing provider as one result, and only the log can tell them apart.</summary>
    public AnswerStatus? Last { get; private set; }

    public async Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default)
    {
        Last = entry.Status;
        if (entry.Role == AiRole.Anonymous || !Guid.TryParse(entry.UserId, out var user)) throw new ArgumentException("Only signed-in users are recorded.", nameof(entry));
        db.Set<AiUsageRecord>().Add(new AiUsageRecord
        {
            UserId = user,
            SchoolId = Guid.TryParse(entry.SchoolId, out var school) ? school : null,
            Role = entry.Role.ToString(),
            Task = TaskName,
            Status = entry.Status.ToString(),
            Model = entry.Model is { Length: > 100 } model ? model[..100] : entry.Model,
            ElapsedMilliseconds = (int)Math.Min(entry.Elapsed.TotalMilliseconds, int.MaxValue),
            SourceCount = entry.SourceCount,
            At = entry.At
        });
        await db.SaveChangesAsync(ct);
    }
}
