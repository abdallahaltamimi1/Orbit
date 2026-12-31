namespace Orbit.Web.Ai.Chat;

/// <summary>
/// How one chat message ended. The browser shows a ready-made, localized text for each (the text is chosen on the server),
/// so a failure never shows a raw error message.
/// </summary>
public enum ChatStatus
{
    /// <summary>A source-grounded answer with citations.</summary>
    Answered,
    /// <summary>The approved sources do not contain an answer (links to matching pages may still be shown).</summary>
    NoSources,
    /// <summary>The AI service could not be reached or the model is missing.</summary>
    Unavailable,
    /// <summary>The AI service took longer than allowed.</summary>
    Timeout,
    /// <summary>The user stopped the request.</summary>
    Cancelled,
    /// <summary>Another message of the same conversation is still being answered, or the server is at capacity.</summary>
    Busy,
    /// <summary>The quota policy refused the request (it is closed until the quota step).</summary>
    QuotaClosed,
    /// <summary>The message was empty, too long or otherwise not accepted.</summary>
    Rejected,
    /// <summary>Anything unexpected.</summary>
    Error
}

/// <summary>A verified source shown under an answer. Only what the person may already read is ever in here.</summary>
public sealed record ChatCitation(string Marker, string Title, int Version, int PageStart, int PageEnd, string Excerpt, bool Cited);

/// <summary>A link to an existing page of the person's own workspace, taken from the sidebar navigation (never invented).</summary>
public sealed record ChatLink(string Label, string Href);

/// <summary>One message as stored and shown. <see cref="Text"/> is plain text: the browser never treats it as HTML.</summary>
/// <para><see cref="Kind"/> tells the kinds of answer apart (see <see cref="ChatKinds"/>), for example "knowledge" (from approved learning sources, with citations) and "records"
/// (from the person's own ORBIT records, with a table). <see cref="Records"/> is set only for a records answer.</para>
public sealed record ChatTurn(bool FromUser, string Text, ChatStatus Status, IReadOnlyList<ChatCitation> Citations, IReadOnlyList<ChatLink> Links,
    string Kind = ChatKinds.Knowledge, Records.RecordView? Records = null, SchoolView? School = null);

/// <summary>A row of a schedule, for example "Morning line-up" and "7:45".</summary>
public sealed record SchoolFact(string Label, string Value);

/// <summary>The part of one school document that is about the question: a schedule (<see cref="Rows"/>) and/or short lines (<see cref="Points"/>).</summary>
public sealed record SchoolSection(string Title, string Source, string Marker, IReadOnlyList<SchoolFact> Rows, IReadOnlyList<string> Points);

/// <summary>
/// An answer quoted from the school's documents, in pieces the chat window can lay out. Every piece is plain text: the browser never treats it
/// as HTML. <see cref="ChatReply.Text"/> carries the same content as one plain string.
/// </summary>
public sealed record SchoolView(bool Rtl, IReadOnlyList<string> Answer, string? Warning, IReadOnlyList<SchoolSection> Sections);

public static class ChatKinds
{
    public const string Knowledge = "knowledge";
    public const string Records = "records";
    /// <summary>Guidance and facts of the person's own account. No model is involved and nothing is charged.</summary>
    public const string Platform = "platform";
    public const string Navigation = "navigation";
    /// <summary>Figures of an ORBIT report, as calculated.</summary>
    public const string Report = "report";
    /// <summary>A text a model wrote about figures of an ORBIT report, after it passed the checks of the report assistant.</summary>
    public const string ReportWritten = "report-ai";
    /// <summary>About an action the person asked for. Its details are on the card, never in the text.</summary>
    public const string Action = "action";
}

/// <summary>
/// The page the person is on. It comes from the browser, so it only helps to understand the question: the path chooses among the person's own sidebar
/// entries, and the report and its filters are checked by the report service exactly as if they had been typed in the address bar.
/// </summary>
public sealed record ChatPage(string? Path, string? Key, string? Report, Reports.ReportQuery? Filters);

/// <summary>What the browser receives after sending a message.</summary>
public sealed record ChatReply(string ConversationId, ChatStatus Status, string Text,
    IReadOnlyList<ChatCitation> Citations, IReadOnlyList<ChatLink> Links, string Kind = ChatKinds.Knowledge, Records.RecordView? Records = null)
{
    // Only the live response can request navigation. Stored turns never replay this flag.
    public bool OpenPage { get; init; }

    /// <summary>Inside the server only: the words were not certain, so a model is asked first and this reply is used when it does not know either.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Tentative { get; init; }

    /// <summary>The layout of an answer quoted from school documents; null for every other answer.</summary>
    public SchoolView? School { get; init; }

    /// <summary>The card of an action. It is read anew each time and is not stored with the conversation.</summary>
    public Actions.ActionCard? Card { get; init; }
    /// <summary>Actions to choose from, when the person asked for a change without saying which one.</summary>
    public IReadOnlyList<Actions.ActionChoice>? Choices { get; init; }
}
