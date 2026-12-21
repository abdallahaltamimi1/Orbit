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

    /// <summary>How long a stored conversation is kept after its last use, in days.</summary>
    public int PersistDays { get; set; } = 30;
    /// <summary>Chat requests being answered at the same moment on this server. More are told to wait.</summary>
    public int MaxActiveRequests { get; set; } = 8;
    /// <summary>Messages one person may send per minute (the rate limiter in Program.cs).</summary>
    public int MessagesPerMinute { get; set; } = 20;
}
