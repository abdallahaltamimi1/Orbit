namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Limits of the floating chatbot ("Orbit:Ai:Chat"). Every limit exists from the first version: a chat message costs real
/// AI time, so nothing is unlimited (message size, history, number of conversations, how long they live, parallel requests).
/// </summary>
public sealed class ChatOptions
{
    public const string SectionName = "Orbit:Ai:Chat";

    /// <summary>Longest message a person may send.</summary>
    public int MaxMessageChars { get; set; } = 1000;
    /// <summary>Messages kept in a conversation (older ones are dropped).</summary>
    public int MaxStoredTurns { get; set; } = 24;
    /// <summary>Earlier messages sent to the model with a new question (the model also trims them again).</summary>
    public int MaxHistoryMessagesForModel { get; set; } = 6;
    /// <summary>A conversation nobody has written to for this long is forgotten.</summary>
    public int IdleMinutes { get; set; } = 30;
    /// <summary>A conversation never lives longer than this, however active it is.</summary>
    public int MaxAgeMinutes { get; set; } = 240;
    /// <summary>Conversations one person may keep at once (the oldest is dropped).</summary>
    public int MaxConversationsPerUser { get; set; } = 3;

    /// <summary>Keep a durable copy of each conversation in ai.ChatConversations (owner-only), so it survives a restart or a new tab.</summary>
    public bool PersistConversations { get; set; } = true;

    /// <summary>
    /// Retention of stored conversations, in days after last use. 0 (the default) = kept until the owner deletes them: no automatic
    /// deletion unless an explicitly approved policy sets a number here.
    /// </summary>
    public int PersistDays { get; set; }

    /// <summary>Most stored conversations kept per person (oldest beyond it are deleted). 0 (the default) = no limit.</summary>
    public int MaxStoredConversationsPerUser { get; set; }

    /// <summary>Most conversations listed in the history (newest first).</summary>
    public int HistoryPageSize { get; set; } = 50;
    /// <summary>Chat requests being answered at the same moment on this server. More are told to wait.</summary>
    public int MaxActiveRequests { get; set; } = 8;
    /// <summary>Messages one person may send per minute (the rate limiter in Program.cs).</summary>
    public int MessagesPerMinute { get; set; } = 20;
    /// <summary>Longest one answer may take. After it the person gets a friendly "took too long" message.</summary>
    public int AnswerTimeoutSeconds { get; set; } = 60;
    /// <summary>
    /// Longest the model may take to word an answer from school documents; after it the matching passages are quoted instead.
    /// 0: never ask the model, quote at once (for a server whose local model is too slow).
    /// </summary>
    public int SchoolModelSeconds { get; set; } = 30;
}
