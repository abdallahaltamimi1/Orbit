using Orbit.Web.Ai.Chat;

namespace Orbit.Web.Ai.Actions;

/// <summary>One action of a request on the card. A finished one keeps its result.</summary>
public sealed record ActionCardStep(string Title, string State, string? Message, IReadOnlyList<ChatLink> Links, ActionOnce? Once);
public sealed record ActionChoice(string Id, string Title, bool File);

/// <summary>
/// What the browser shows of a plan: the details, what will happen and the buttons that are possible now. It goes only to the owner of the plan. The words are ready
/// to read in the language of the request. Nothing in it says how the request was understood.
/// </summary>
public sealed record ActionCard(string Id, int Revision, string State, string Title, string Confirm, int Step, IReadOnlyList<ActionCardStep> Steps, IReadOnlyList<ActionField> Fields,
    IReadOnlyList<ActionFact> Facts, IReadOnlyList<string> Problems, IReadOnlyList<string> Notices, IReadOnlyList<ChatLink> Links, string? Message, int? Progress)
{
    private const int MaxOptions = 300;

    public static ActionCard From(ActionPlan plan, ActionRegistry registry, Orbit.Ai.Security.AiRole role, string? notice, int? progress)
    {
        var action = registry.Find(role, plan.Step.ActionId)!;
        var open = plan.Step.State is ActionState.Asking or ActionState.Ready or ActionState.Failed;
        var form = plan.Step.Form;
        return new(plan.Id, plan.Revision, plan.Step.State, action.Title, action.Confirm, plan.Current,
            plan.Steps.Select(s => new ActionCardStep(registry.Find(role, s.ActionId)!.Title, s.State, s.Outcome?.Message, s.Outcome?.Links ?? [], s.Outcome?.Once)).ToList(),
            // Once it is carried out the card keeps what was done, without the lists to choose from.
            form?.Fields.Select(f => open ? f with { Options = f.Options.Take(MaxOptions).Select(o => new ActionOption(o.Value, o.Label)).ToList() } : f with { Options = [], Hint = null, Problem = null }).ToList() ?? [],
            open || plan.Step.State == ActionState.Running ? form?.Facts ?? [] : [], open ? form?.Problems ?? [] : [], [.. notice is null ? [] : new[] { notice }, .. open ? form?.Notices ?? [] : []], open ? form?.Links ?? [] : [], plan.Step.Outcome?.Message, progress);
    }
}

/// <summary>What the assistant says about an action, with the card when there is one and the actions to choose from when it did not understand which one is meant.</summary>
public sealed record ActionReply(string Text, ActionCard? Card, IReadOnlyList<ChatLink> Links, IReadOnlyList<ActionChoice>? Choices = null)
{
    /// <summary>Set when an action has just ended: the sentence for the conversation, without anything that is shown only once.</summary>
    public string? Finished { get; init; }
}
