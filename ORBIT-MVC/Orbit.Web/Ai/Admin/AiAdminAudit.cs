using Orbit.Web.Data;

namespace Orbit.Web.Ai.Admin;

/// <summary>
/// Adds one audit row to the DbContext. It does NOT save: the caller saves it in the same SaveChanges (or transaction) as
/// the change itself, so a change and its audit record either both exist or both do not.
/// Rule: put names, ids and short reasons in <paramref name="detail"/>; never file contents or secrets.
/// </summary>
internal static class AiAdminAudit
{
    private const int MaxDetailLength = 500;

    public static void Record(OrbitIdentityContext db, Guid adminId, string action, string targetKind, string targetId, string? detail = null)
    {
        db.Set<AiAdminAuditEntry>().Add(new AiAdminAuditEntry
        {
            AdminUserId = adminId, Action = action, TargetKind = targetKind, TargetId = targetId,
            Detail = detail is { Length: > MaxDetailLength } ? detail[..MaxDetailLength] : detail,
            At = DateTimeOffset.UtcNow
        });
    }
}
