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
/// <para><see cref="Kind"/> tells the two kinds of answer apart: "knowledge" (from approved learning sources, with citations) and "records"
/// (from the person's own ORBIT records, with a table). <see cref="Records"/> is set only for a records answer.</para>
public sealed record ChatTurn(bool FromUser, string Text, ChatStatus Status, IReadOnlyList<ChatCitation> Citations, IReadOnlyList<ChatLink> Links,
    string Kind = ChatKinds.Knowledge, Records.RecordView? Records = null);

public static class ChatKinds
{
    public const string Knowledge = "knowledge";
    public const string Records = "records";
}

/// <summary>What the browser receives after sending a message.</summary>
public sealed record ChatReply(string ConversationId, ChatStatus Status, string Text,
    IReadOnlyList<ChatCitation> Citations, IReadOnlyList<ChatLink> Links, string Kind = ChatKinds.Knowledge, Records.RecordView? Records = null);
