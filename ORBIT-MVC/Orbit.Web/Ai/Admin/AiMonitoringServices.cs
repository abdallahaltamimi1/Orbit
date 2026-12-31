using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Admin;

/// <summary>The effective AI settings, for display only. Secrets do not exist here, and the endpoint is shown without any user info or path.</summary>
public sealed record AiConfigurationView(bool MasterEnabled, string Endpoint, string ChatModel, string EmbeddingModel,
    int MaxConcurrentRequests, int ChatTimeoutSeconds, int MaxOutputTokens, int TopK, long MaxUploadBytes, int MaxOpenJobs);

/// <summary>The result of asking the AI service "are you there, and do you have the models I expect?".</summary>
public sealed record AiHealthReport(bool Reachable, string? Version, bool ChatModelInstalled, bool? EmbeddingModelInstalled,
    int InstalledModelCount, string? Error, DateTimeOffset CheckedAt);

/// <summary>Shows the current AI settings and checks the model service. Settings are changed in deployment configuration, never in the browser.</summary>
public sealed class AiHealthService(IChatModelProvider chat, IOptions<AiOptions> ai, IOptions<AiFeatureOptions> feature, IOptions<AiIngestionOptions> ingestion)
{
    public AiConfigurationView Describe()
    {
        var o = ai.Value;
        return new AiConfigurationView(feature.Value.Enabled, DescribeEndpoint(o.Ollama.BaseUrl), o.Ollama.ChatModel,
            o.Ollama.EmbeddingModel, o.Ollama.MaxConcurrentRequests, (int)o.Ollama.ChatTimeout.TotalSeconds, o.Ollama.MaxOutputTokens,
            o.Rag.TopK, ingestion.Value.MaxFileBytes, ingestion.Value.MaxOpenJobs);
    }

    /// <summary>One live call to the model service (it has its own short timeout). Called only when an admin asks for it.</summary>
    public async Task<AiHealthReport> CheckAsync(CancellationToken ct)
    {
        var o = ai.Value.Ollama;
        var health = await chat.CheckHealthAsync(ct);
        return new AiHealthReport(health.Reachable, health.Version, IsInstalled(health.Models, o.ChatModel),
            string.IsNullOrWhiteSpace(o.EmbeddingModel) ? null : IsInstalled(health.Models, o.EmbeddingModel),
            health.Models.Count, health.Error?.Truncate(200), DateTimeOffset.UtcNow);
    }

    /// <summary>"bge-m3" matches an installed "bge-m3:latest"; "gemma3:4b" must match exactly.</summary>
    private static bool IsInstalled(IReadOnlyList<string> installed, string model) =>
        installed.Any(name => name.Equals(model, StringComparison.OrdinalIgnoreCase) ||
                              (!model.Contains(':') && name.StartsWith(model + ":", StringComparison.OrdinalIgnoreCase)));

    private static string DescribeEndpoint(string baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ? $"{uri.Scheme}://{uri.Authority}" : "?";
}

public sealed record AuditRow(DateTimeOffset At, string AdminName, string Action, string TargetKind, string? Detail);
public sealed record CountRow(string Name, int Count);
public sealed record DayRow(DateOnly Day, int Count);
public sealed record AiUsageSummary(int Days, int Total, int Failures, int AverageMilliseconds,
    IReadOnlyList<CountRow> ByStatus, IReadOnlyList<CountRow> ByRole, IReadOnlyList<CountRow> ByTask, IReadOnlyList<DayRow> ByDay);

/// <summary>Counts from the usage log. It only ever reads numbers and codes; there is no prompt or answer text to leak.</summary>
public sealed class AiUsageReportService(OrbitIdentityContext db)
{
    // Statuses that mean "the AI service failed", as opposed to "answered" or "found nothing relevant".
    private static readonly string[] FailureStatuses = ["ProviderUnavailable", "Timeout", "ModelMissing", "Error"];

    public async Task<AiUsageSummary> SummaryAsync(int days, CancellationToken ct)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-days);
        var rows = db.Set<AiUsageRecord>().AsNoTracking().Where(x => x.At >= since);

        var total = await rows.CountAsync(ct);
        var failures = await rows.CountAsync(x => FailureStatuses.Contains(x.Status), ct);
        var average = total == 0 ? 0 : (int)await rows.AverageAsync(x => (double)x.ElapsedMilliseconds, ct);
        var byStatus = await CountByAsync(rows, x => x.Status, ct);
        var byRole = await CountByAsync(rows, x => x.Role, ct);
        var byTask = await CountByAsync(rows, x => x.Task, ct);

        // Group by day in memory: the log for a few weeks is small, and this avoids time-zone SQL tricks.
        var times = await rows.Select(x => x.At).ToListAsync(ct);
        var byDay = times.GroupBy(t => DateOnly.FromDateTime(t.UtcDateTime)).OrderBy(g => g.Key)
            .Select(g => new DayRow(g.Key, g.Count())).ToList();
        return new AiUsageSummary(days, total, failures, average, byStatus, byRole, byTask, byDay);
    }

    private static async Task<List<CountRow>> CountByAsync(IQueryable<AiUsageRecord> rows, System.Linq.Expressions.Expression<Func<AiUsageRecord, string>> key, CancellationToken ct)
    {
        // Count in SQL, sort and name in memory (EF cannot translate a constructor call after GroupBy).
        var groups = await rows.GroupBy(key).Select(g => new { Name = g.Key, Count = g.Count() }).ToListAsync(ct);
        return groups.OrderByDescending(g => g.Count).Select(g => new CountRow(g.Name, g.Count)).ToList();
    }

    /// <summary>The latest AI administration changes with the admin's display name, newest first.</summary>
    public async Task<IReadOnlyList<AuditRow>> RecentAuditAsync(int count, CancellationToken ct) =>
        await (from entry in db.Set<AiAdminAuditEntry>().AsNoTracking()
               join admin in db.Users.AsNoTracking() on entry.AdminUserId equals admin.Id
               where entry.TargetKind != Actions.ActionAudit.Kind   // what people confirm in the assistant has its own place in the audit page
               orderby entry.At descending
               select new AuditRow(entry.At, admin.DisplayName, entry.Action, entry.TargetKind, entry.Detail)).Take(count).ToListAsync(ct);
}

public sealed record QuotaInput(Guid? Id, string Role, string Plan, string Feature, string Period, int MaxRequests);

/// <summary>
/// Quota rules: "role + plan + feature + period = at most N requests". The admin chooses every number; ORBIT ships none.
/// SAFE DEFAULT: no rule means no access. These rules are only stored for now; enforcing them is Step 5.2.8, and until then
/// ClosedAiQuotaPolicy refuses every request anyway.
/// </summary>
public sealed class AiQuotaService(OrbitIdentityContext db)
{
    private static readonly string[] Roles = ["Student", "Teacher", "SchoolAdmin", "PlatformAdmin"];
    private static readonly string[] Plans = ["Any", "Free", "Pro"];
    private static readonly string[] Periods = ["Day", "Month"];

    public Task<List<AiQuotaRule>> ListAsync(CancellationToken ct) =>
        db.Set<AiQuotaRule>().AsNoTracking().OrderBy(x => x.Feature).ThenBy(x => x.Role).ThenBy(x => x.Plan).ThenBy(x => x.Period).ToListAsync(ct);

    public async Task<AiAdminResult> SaveAsync(Guid adminId, QuotaInput input, CancellationToken ct)
    {
        if (!Roles.Contains(input.Role) || !Plans.Contains(input.Plan) || !Periods.Contains(input.Period) ||
            !Enum.TryParse<AiFeature>(input.Feature, out var feature) || !Enum.IsDefined(feature))
            return AiAdminResult.Fail("Error.Quota.Values");
        if (input.MaxRequests is < 0 or > 1_000_000) return AiAdminResult.Fail("Error.Quota.Limit");

        // One rule per role + plan + feature + period (also guaranteed by a unique index).
        var existing = await db.Set<AiQuotaRule>().SingleOrDefaultAsync(x => x.Role == input.Role && x.Plan == input.Plan &&
            x.Feature == input.Feature && x.Period == input.Period, ct);
        if (input.Id is null && existing is not null) return AiAdminResult.Fail("Error.Quota.Duplicate");

        var rule = input.Id is null ? new AiQuotaRule { Id = Guid.NewGuid(), Role = input.Role, Plan = input.Plan, Feature = input.Feature, Period = input.Period }
            : await db.Set<AiQuotaRule>().SingleOrDefaultAsync(x => x.Id == input.Id, ct);
        if (rule is null) return AiAdminResult.Fail("Error.NotFound");
        // When editing, only the number may change; the four identifying fields define the rule.
        if (input.Id is not null && (rule.Role != input.Role || rule.Plan != input.Plan || rule.Feature != input.Feature || rule.Period != input.Period))
            return AiAdminResult.Fail("Error.Quota.Values");

        if (input.Id is null) db.Add(rule);
        rule.MaxRequests = input.MaxRequests;
        rule.UpdatedByUserId = adminId;
        rule.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, adminId, "QuotaSaved", "Quota", rule.Id.ToString(), $"{input.Feature}/{input.Role}/{input.Plan}/{input.Period} = {input.MaxRequests}");
        await db.SaveChangesAsync(ct);
        return AiAdminResult.Success();
    }

    public async Task<AiAdminResult> DeleteAsync(Guid adminId, Guid id, CancellationToken ct)
    {
        var rule = await db.Set<AiQuotaRule>().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (rule is null) return AiAdminResult.Fail("Error.NotFound");
        db.Remove(rule);
        AiAdminAudit.Record(db, adminId, "QuotaDeleted", "Quota", id.ToString(), $"{rule.Feature}/{rule.Role}/{rule.Plan}/{rule.Period}");
        await db.SaveChangesAsync(ct);
        return AiAdminResult.Success();
    }
}
