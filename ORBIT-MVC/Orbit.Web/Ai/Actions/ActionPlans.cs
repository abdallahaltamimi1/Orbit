using System.Security.Cryptography;
using System.Text;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;

namespace Orbit.Web.Ai.Actions;

public static class ActionState
{
    /// <summary>Asking: a detail is missing. Ready: waits for the confirmation. Waiting: a later step of the same request.</summary>
    public const string Waiting = "waiting", Asking = "asking", Ready = "ready", Running = "running", Done = "done", Failed = "failed", Cancelled = "cancelled";
}

/// <summary>One action of a request with what is known about it so far.</summary>
public sealed class ActionStep(string actionId, IDictionary<string, string> values, string? question)
{
    public Guid Key { get; private set; } = Guid.NewGuid();
    public string ActionId => actionId;
    public IDictionary<string, string> Values { get; } = values;
    public IDictionary<string, string> Kept { get; } = new Dictionary<string, string>();
    public string? Question { get; set; } = question;
    public string State { get; set; } = ActionState.Waiting;
    public ActionForm? Form { get; set; }
    public ActionOutcome? Outcome { get; set; }
    /// <summary>
    /// A failed action may be confirmed again. It keeps its number, so a page that already saved it answers with what it saved. Only a background job that ended
    /// gets a new number, because the old one would return the ended job.
    /// </summary>
    public void Retry() => (Key, State, Outcome) = (Outcome?.Job is null ? Key : Guid.NewGuid(), ActionState.Asking, null);
}

/// <summary>What one person asked for in one conversation: up to five actions, carried out one after the other, each with its own confirmation.</summary>
public sealed class ActionPlan(AiPrincipal owner, string conversationId, string language, string? pagePath, IReadOnlyList<ActionStep> steps, DateTimeOffset now)
{
    public string Id { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
    public string ConversationId => conversationId;
    public string Language => language;
    public string? PagePath => pagePath;
    public IReadOnlyList<ActionStep> Steps => steps;
    public int Current { get; set; }
    public ActionStep Step => Steps[Current];
    /// <summary>Grows with every change of what the card shows. A confirmation names the revision the person saw.</summary>
    public int Revision { get; set; } = 1;
    public DateTimeOffset UsedAt { get; set; } = now;
    /// <summary>Only one request at a time may change or carry out a plan.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public bool IsOpen => Step.State is ActionState.Asking or ActionState.Ready or ActionState.Running or ActionState.Failed;
    /// <summary>A plan belongs to the person, the role and the school it was made with.</summary>
    public bool IsOf(AiPrincipal who) => owner.UserId == who.UserId && owner.Role == who.Role && owner.SchoolId == who.SchoolId;
}

/// <summary>
/// The open plans, in the memory of the server. A plan that nobody confirmed is worth nothing after a while, so it is dropped after 20 minutes; after a restart
/// the person simply asks again. What was carried out is in the audit trail and in the records themselves.
/// </summary>
public sealed class ActionPlanStore(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(20), Recently = TimeSpan.FromMinutes(10);
    private const int MaxPerPerson = 5;
    private readonly object _gate = new();
    private readonly Dictionary<string, ActionPlan> _plans = [];
    private readonly Dictionary<string, DateTimeOffset> _done = [];

    public ActionPlan Start(AiPrincipal who, string conversationId, string language, string? pagePath, IReadOnlyList<ActionStep> steps)
    {
        var plan = new ActionPlan(who, conversationId, language, pagePath, steps, clock.GetUtcNow());
        lock (_gate)
        {
            Sweep();
            // One conversation has one plan. A plan that is being carried out stays until it ends.
            var mine = _plans.Values.Where(p => p.IsOf(who) && p.Step.State != ActionState.Running).OrderByDescending(p => p.UsedAt).ToList();
            foreach (var old in mine.Where((p, i) => p.ConversationId == conversationId || i >= MaxPerPerson - 1)) _plans.Remove(old.Id);
            _plans[plan.Id] = plan;
        }
        return plan;
    }

    /// <summary>Somebody else's plan looks exactly like one that does not exist.</summary>
    public ActionPlan? Find(string? id, AiPrincipal who)
    {
        lock (_gate)
        {
            Sweep();
            if (id is null || !_plans.TryGetValue(id, out var plan) || !plan.IsOf(who)) return null;
            plan.UsedAt = clock.GetUtcNow();
            return plan;
        }
    }

    public ActionPlan? Of(string conversationId, AiPrincipal who)
    {
        lock (_gate)
        {
            Sweep();
            return _plans.Values.Where(p => p.ConversationId == conversationId && p.IsOf(who)).MaxBy(p => p.UsedAt);
        }
    }

    /// <summary>Remembers what was carried out, as a hash without readable values, to warn about the same action sent again.</summary>
    public void Remember(AiPrincipal who, ActionStep step) { lock (_gate) _done[Print(who, step)] = clock.GetUtcNow(); }
    public DateTimeOffset? DoneAt(AiPrincipal who, ActionStep step) { lock (_gate) { Sweep(); return _done.TryGetValue(Print(who, step), out var at) ? at : null; } }

    private static string Print(AiPrincipal who, ActionStep step) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\u001f', [who.UserId, step.ActionId, .. step.Form?.Fields.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => f.Name + "=" + f.Value) ?? []]))));

    private void Sweep()
    {
        var now = clock.GetUtcNow();
        foreach (var old in _plans.Values.Where(p => now - p.UsedAt > Lifetime && p.Step.State != ActionState.Running || now - p.UsedAt > TimeSpan.FromHours(2)).ToList()) _plans.Remove(old.Id);
        foreach (var old in _done.Where(d => now - d.Value > Recently).ToList()) _done.Remove(old.Key);
    }
}
