using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Web.Data;

namespace Orbit.Web.Ai;

/// <summary>What the approval of a source covers. External: its passages may also be sent to the hosted model (NVIDIA). Otherwise the source stays inside ORBIT.</summary>
/// <param name="Basis">The licence basis chosen at the approval. Null: the approval is older than this choice, or the source is not a curriculum textbook.</param>
public sealed record TextbookApproval(bool External, string? Basis = null, DateTimeOffset? At = null);

/// <summary>
/// Which textbooks the hosted model may read. There is no decision of its own for this: it follows from the one approval of a version in the knowledge base
/// (<see cref="Admin.AiSourceAdminService"/>), where the administrator states the licence basis. The basis is kept at the start of the audit row of that approval,
/// so who allowed what can never be lost. A new version, a withdrawn licence, a retired source or another scope ends it at once.
/// The engine reads the result from <see cref="AiProviderOptions.HostedApprovedSourceIds"/>. Only this class writes it; a list in the settings has no effect.
/// </summary>
public sealed partial class HostedTextbooks(IServiceScopeFactory scopes, IOptions<AiOptions> options)
{
    /// <summary>The permission covers ORBIT only. The textbook is never sent outside.</summary>
    public const string OrbitOnly = "OrbitOnly";
    /// <summary>What may allow external processing. Choosing one of these includes sending passages to the hosted model.</summary>
    public static readonly string[] ExternalBases = ["WrittenPermission", "Owned", "OpenLicence", "PublicDomain"];
    public static readonly string[] Bases = [.. ExternalBases, OrbitOnly];

    private const string Approved = "VersionApproved", Revoked = "AuthorizationRevoked";
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private long _revision = -1;

    /// <summary>The audit text of an approval. <see cref="ReadAsync"/> reads the version and the basis back from its start.</summary>
    public static string Describe(int version, string? basis, string note) => basis is null ? $"v{version}: {note}" : $"v{version} [{basis}]: {note}";

    [GeneratedRegex(@"\Av(\d+) \[([A-Za-z]+)\]: ")]
    private static partial Regex Description();

    /// <summary>What the approval of every source that is not retired covers, read from the database.</summary>
    public static async Task<Dictionary<string, TextbookApproval>> ReadAsync(OrbitIdentityContext db, CancellationToken ct)
    {
        var sources = await db.Set<AiKnowledgeSource>().AsNoTracking().Where(x => !x.IsRetired)
            .Select(x => new
            {
                x.Id, Textbook = x.Scope == "Curriculum" && x.Authorization == "Authorized",
                Active = db.Set<AiSourceVersion>().Where(v => v.SourceId == x.Id && v.IsActive && v.ApprovalStatus == "Approved").Select(v => (int?)v.Number).FirstOrDefault()
            }).ToListAsync(ct);
        var rows = await db.Set<AiAdminAuditEntry>().AsNoTracking().Where(x => x.TargetKind == "Source" && (x.Action == Approved || x.Action == Revoked))
            .Select(x => new { x.TargetId, x.Action, x.At, x.Detail }).ToListAsync(ct);
        // Two rows of the same moment: the one that does not allow counts.
        var newest = rows.GroupBy(x => x.TargetId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.OrderByDescending(row => row.At).ThenBy(row => row.Action == Approved).First(), StringComparer.OrdinalIgnoreCase);
        return sources.ToDictionary(x => x.Id, x =>
        {
            if (!x.Textbook || x.Active is not { } active || newest.GetValueOrDefault(x.Id) is not { Action: Approved } row) return new TextbookApproval(false);
            var basis = Description().Match(row.Detail ?? "") is { Success: true } match && match.Groups[1].Value == active.ToString() && Bases.Contains(match.Groups[2].Value) ? match.Groups[2].Value : null;
            return new TextbookApproval(basis is not null && basis != OrbitOnly, basis, row.At);
        }, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gives the engine the current list when anything in the knowledge base changed. The knowledge store calls it before every read, so an approval, and also its
    /// withdrawal, counts for the next request without a restart. If the database cannot be read the request fails; it never uses an old list.
    /// </summary>
    public async Task RefreshAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var revision = await db.Set<AiStoreRevision>().AsNoTracking().Select(x => x.Revision).SingleAsync(ct);
        if (revision == Interlocked.Read(ref _revision)) return;
        await _refresh.WaitAsync(ct);
        try
        {
            // The revision is read before the approvals: a change in between is picked up by the next request.
            revision = await db.Set<AiStoreRevision>().AsNoTracking().Select(x => x.Revision).SingleAsync(ct);
            options.Value.Providers.HostedApprovedSourceIds = [.. (await ReadAsync(db, ct)).Where(x => x.Value.External).Select(x => x.Key)];
            Interlocked.Exchange(ref _revision, revision);
        }
        finally { _refresh.Release(); }
    }
}
