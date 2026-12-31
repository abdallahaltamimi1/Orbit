using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Actions;

/// <summary>
/// The audit trail of the assistant, in the append-only table that already records the changes of the AI administration. An action that a person confirmed gets one row
/// before it runs and one row with its end. The rows name the person, the action and the time. They hold no names, addresses or texts of the action itself:
/// those are in the records it changed, which keep their own history.
/// </summary>
public sealed class ActionAudit(IServiceScopeFactory scopes, ILogger<ActionAudit> log)
{
    public const string Kind = "AssistantAction", Confirmed = "Confirmed", Completed = "Completed", Refused = "Refused", Queued = "Queued";

    /// <returns>False when the row could not be saved. An action whose confirmation cannot be recorded is not carried out.</returns>
    public async Task<bool> SaveAsync(Guid userId, string what, Guid key, string actionId)
    {
        try
        {
            // A database context of its own: the row must survive when the action itself is rolled back. A person who closes the page does not cancel it.
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            AiAdminAudit.Record(db, userId, what, Kind, key.ToString("N"), actionId);
            await db.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Assistant: the audit row {What} of {Action} could not be saved.", what, actionId);
            return false;
        }
    }
}
