using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai;

/// <summary>
/// Saves one row per AI request so administrators can review usage and, later, quotas can be enforced.
/// Privacy rule: only WHO / WHEN / WHAT KIND / HOW LONG is stored. The question and the answer are never stored; the
/// table has no column for them (see AiUsageRecord).
/// </summary>
public sealed class SqlServerAiUsageLog(OrbitIdentityContext db) : IAiUsageLog
{
    private const int MaxModelNameLength = 100;

    public async Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default)
    {
        if (entry.Role == AiRole.Anonymous || !Guid.TryParse(entry.UserId, out var userId))
            throw new ArgumentException("Only signed-in ORBIT users can be recorded in the AI usage log.", nameof(entry));

        Guid? schoolId = null;
        if (entry.SchoolId is not null)
        {
            if (!Guid.TryParse(entry.SchoolId, out var parsedSchoolId))
                throw new ArgumentException("The school id must be a GUID.", nameof(entry));
            schoolId = parsedSchoolId;
        }

        var model = entry.Model is { Length: > MaxModelNameLength } ? entry.Model[..MaxModelNameLength] : entry.Model;
        db.Set<AiUsageRecord>().Add(new AiUsageRecord
        {
            UserId = userId,
            SchoolId = schoolId,
            Role = entry.Role.ToString(),
            Task = entry.Task.ToString(),
            Status = entry.Status.ToString(),
            Model = model,
            ElapsedMilliseconds = (int)Math.Min(entry.Elapsed.TotalMilliseconds, int.MaxValue),
            SourceCount = entry.SourceCount,
            At = entry.At
        });
        await db.SaveChangesAsync(ct);
    }
}
