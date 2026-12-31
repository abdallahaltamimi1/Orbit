using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Records;

namespace Orbit.Web.Ai.Actions;

/// <summary>
/// The assistant can carry out actions. The shape of the design, in one place:
/// <code>
/// words of the person  -> the hosted model (or the words alone) names an action of the list      ActionReader
///                      -> the action looks up what the words mean in the person's OWN records     AssistantAction.FormAsync
///                      -> a card shows exactly what will happen; nothing is saved                 ActionCard
/// button "confirm"     -> the same look-up runs again, then the ordinary page action is called    AssistantAction.RunAsync, NativePages
/// </code>
/// The model never sees a record, never writes a query and never runs anything: it returns the id of an action and words of the question.
/// To add an action, write one class and add one line to <c>AddActions</c>.
/// </summary>
public abstract class AssistantAction
{
    /// <summary>Stable name, for example "school.student". It is also what the audit trail stores.</summary>
    public abstract string Id { get; }
    public abstract AiRole Role { get; }
    /// <summary>One English sentence for the model.</summary>
    public abstract string Meaning { get; }
    public abstract IReadOnlyList<RecordParameter> Inputs { get; }
    /// <summary>The name of the action in the language of the reader, for the card and the buttons.</summary>
    public abstract string Title { get; }
    /// <summary>What the confirm button says.</summary>
    public abstract string Confirm { get; }
    /// <summary>Words that name this action when no model can be asked: every group needs one word in the question.</summary>
    public abstract string[][] Cues { get; }
    /// <summary>The sidebar entry whose page offers this action by hand. The assistant suggests the action on that page.</summary>
    public virtual string? Page => null;
    /// <summary>True when the action starts with a file. Only such an action can receive one.</summary>
    public virtual bool TakesFile => false;
    /// <summary>True when it changes something that exists. Every other action makes something new, so a wish to edit must not open it.</summary>
    public virtual bool ChangesExisting => false;

    /// <summary>Declares the fields, finds their values in the person's own records and says what will happen. Changes nothing.</summary>
    public abstract Task FormAsync(ActionForm form, CancellationToken ct);
    /// <summary>Carries the action out. Runs only after a confirmation, with a form that was built again a moment before.</summary>
    public abstract Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct);
    /// <summary>Receives a file. Null when it was accepted, otherwise the reason.</summary>
    public virtual Task<string?> AttachAsync(ActionForm form, IFormFile file, CancellationToken ct) => Task.FromResult<string?>(Orbit.Web.ServerText.Say("هذا الإجراء لا يستقبل ملفات.", "This action takes no files."));
}

/// <summary>Which actions a role has. The only place where that is decided.</summary>
public sealed class ActionRegistry(IEnumerable<AssistantAction> actions)
{
    private readonly IReadOnlyList<AssistantAction> _actions = actions.ToList();
    public IReadOnlyList<AssistantAction> For(AiRole role) => _actions.Where(a => a.Role == role).ToList();
    public AssistantAction? Find(AiRole role, string? id) => _actions.FirstOrDefault(a => a.Role == role && a.Id == id);
}

/// <summary>Who acts. Built on the server from the signed-in account; nothing here comes from the browser.</summary>
public sealed record ActionPerson(AiPrincipal Who, Guid UserId, Guid? SchoolId);

/// <param name="Also">Other names of the option, separated by "|". They help to find it and are never shown.</param>
public sealed record ActionOption(string Value, string Label, string? Also = null)
{
    public ActionOption(Guid value, string label, string? also = null) : this(value.ToString(), label, also) { }
}

public static class ActionFieldKind
{
    public const string Choice = "choice", Choices = "choices", Text = "text", Long = "long", Email = "email", Link = "url", Number = "number", Time = "time", File = "file";
}

/// <summary>One detail of an action. <see cref="Shown"/> is the value as the person reads it; empty means that it is still needed.</summary>
public sealed record ActionField(string Name, string Label, string Kind, bool Required, string Value, string Shown, IReadOnlyList<ActionOption> Options, string? Hint, string? Problem, int Max);
public sealed record ActionFact(string Label, string Value);

/// <summary>How an action ended.</summary>
/// <param name="Links">Pages with the result. They are kept in the conversation.</param>
/// <param name="Once">A link or text that is shown on the card only and never stored with the conversation, such as the download of a temporary password.</param>
/// <param name="Job">A background job that still has to finish.</param>
public sealed record ActionOutcome(bool Ok, string Message, IReadOnlyList<ChatLink> Links, ActionOnce? Once = null, Guid? Job = null)
{
    public static ActionOutcome Done(string message, params ChatLink?[] links) => new(true, message, links.OfType<ChatLink>().ToList());
    public static ActionOutcome Failed(string message, params ChatLink?[] links) => new(false, message, links.OfType<ChatLink>().ToList());
}

public sealed record ActionOnce(string Label, string? Href, string? Text = null);
