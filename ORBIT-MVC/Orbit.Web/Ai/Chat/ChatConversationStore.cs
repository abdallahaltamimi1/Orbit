using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Security;

namespace Orbit.Web.Ai.Chat;

/// <summary>One conversation. Only <see cref="ChatConversationStore"/> creates and changes these.</summary>
public sealed class ChatConversation
{
    public required string Id { get; init; }
    /// <summary>1, 2, 3 ... in creation order. Breaks ties when two conversations were used at the same instant.</summary>
    public required long Sequence { get; init; }
    /// <summary>Who owns it. The identity the conversation was started with is kept, and compared again on every use.</summary>
    public required string OwnerUserId { get; init; }
    public required AiRole Role { get; init; }
    public required string? SchoolId { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset LastUsedAt { get; set; }
    /// <summary>
    /// The AI knowledge revision this conversation was started under. Every change of who may read what (audience, approval,
    /// revocation ...) moves the revision, and a conversation from an older revision is forgotten: its earlier answers were built
    /// from sources the person may no longer be allowed to read, and must not be shown again or sent to the model as context.
    /// </summary>
    public long KnowledgeRevision { get; init; }
    public List<ChatTurn> Turns { get; } = [];
    /// <summary>The last records query of this conversation (tool, words, page), so "show more" re-runs it for the next page. Re-checked on every run.</summary>
    public Records.RecordQuery? LastRecordQuery { get; set; }
    /// <summary>What the last question about ORBIT meant, so that a follow-up can be understood. Kept in memory only.</summary>
    public ReadIntent? LastIntent { get; set; }
    /// <summary>The last list, also when it was complete, for "which of them ...". In memory only.</summary>
    public Records.RecordQuery? LastList { get; set; }
    /// <summary>The last analysis, for "only Grade 7" and for the answer to a question back. In memory only.</summary>
    public AnalysisMemory? LastAnalysis { get; set; }
    public bool Busy { get; set; }
}

/// <summary>
/// Keeps chat conversations in the server's memory, with a durable copy in ai.ChatConversations when persistence is on
/// (<see cref="ChatOptions.PersistConversations"/>, default on; see <see cref="ChatConversationPersistence"/>).
///
/// Retention rules (the answer to "what happens to my chat?"):
///  * a conversation belongs to the person (and role, and school) it was started with; anybody or anything else gets "not found";
///  * in memory it is dropped after 30 idle minutes or 4 hours, and reloaded from the database for its owner when needed;
///    the stored copy stays until its owner deletes it (or a knowledge-permission change makes its answers unshowable);
///    an automatic retention period exists only when explicitly configured (ChatOptions.PersistDays);
///  * at most a few conversations per person and a bounded number of messages per conversation are kept;
///  * the browser only remembers an opaque conversation id (never the messages), so signing in as someone else in the same
///    tab shows nothing of the previous person.
/// Because it is memory, this is correct for ONE web server. Several servers would need a shared store - see the AI docs.
/// </summary>
public sealed class ChatConversationStore(IOptions<ChatOptions> options, TimeProvider clock, ChatConversationPersistence? persistence = null)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, ChatConversation> _conversations = new();
    private readonly ChatOptions _options = options.Value;
    private long _nextSequence;

    /// <summary>How many conversations are held right now (expired ones are swept away by every start or lookup). Used by checks and monitoring.</summary>
    public int Count { get { lock (_gate) { return _conversations.Count; } } }

    /// <summary>Starts a new, empty conversation for this person. Old or surplus conversations of theirs are dropped first.</summary>
    public ChatConversation Start(AiPrincipal owner, long knowledgeRevision = 0)
    {
        ChatConversation started;
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            RemoveExpired(now);
            var mine = _conversations.Values.Where(c => c.OwnerUserId == owner.UserId).OrderBy(c => c.LastUsedAt).ThenBy(c => c.Sequence).ToList();
            foreach (var surplus in mine.Take(Math.Max(0, mine.Count - _options.MaxConversationsPerUser + 1)))
                _conversations.Remove(surplus.Id);

            var conversation = new ChatConversation
            {
                // A random id nobody can guess; the ownership check below is what really protects it.
                Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), Sequence = ++_nextSequence,
                OwnerUserId = owner.UserId, Role = owner.Role, SchoolId = owner.SchoolId, CreatedAt = now, LastUsedAt = now,
                KnowledgeRevision = knowledgeRevision
            };
            _conversations[conversation.Id] = conversation;
            started = conversation;
        }
        // Conversations dropped from MEMORY stay saved: memory is only a working copy. Stored ones are deleted only by their owner
        // (or an explicitly configured retention policy, see ChatOptions.PersistDays / MaxStoredConversationsPerUser).
        persistence?.Save(started, []);
        persistence?.Trim(owner.UserId, started.Id);
        return started;
    }

    /// <summary>The caller's saved conversations, newest first (titles, dates, message counts). Empty without persistence.</summary>
    public IReadOnlyList<ChatConversationPersistence.HistoryItem> History(AiPrincipal caller) => persistence?.History(caller) ?? [];

    /// <summary>The caller's most recent conversation (memory first, then the stored copy), for a new tab with no conversation id.</summary>
    public ChatConversation? Latest(AiPrincipal caller)
    {
        lock (_gate)
        {
            RemoveExpired(clock.GetUtcNow());
            var inMemory = _conversations.Values.Where(c => IsOwnedBy(c, caller)).OrderByDescending(c => c.LastUsedAt).ThenByDescending(c => c.Sequence).FirstOrDefault();
            if (inMemory is not null) return inMemory;
        }
        return Remember(persistence?.Latest(caller, Interlocked.Increment(ref _nextSequence)));
    }

    private ChatConversation? Remember(ChatConversation? loaded)
    {
        if (loaded is null) return null;
        lock (_gate) { return _conversations.TryGetValue(loaded.Id, out var existing) ? existing : _conversations[loaded.Id] = loaded; }
    }

    /// <summary>
    /// The conversation, but only for the person who owns it right now: same user, same role, same school. A conversation
    /// started as a teacher of school A is invisible to the same account after the role or school changed.
    /// </summary>
    public ChatConversation? Find(string? id, AiPrincipal caller)
    {
        if (string.IsNullOrEmpty(id)) return null;
        lock (_gate)
        {
            RemoveExpired(clock.GetUtcNow());
            if (_conversations.TryGetValue(id, out var found)) return IsOwnedBy(found, caller) ? found : null;
        }
        // Not in memory (restart, idle eviction, another tab): the stored copy, again only for its owner.
        var loaded = Remember(persistence?.Load(id, caller, Interlocked.Increment(ref _nextSequence)));
        return loaded is not null && IsOwnedBy(loaded, caller) ? loaded : null;
    }

    public void Remove(string? id, AiPrincipal caller)
    {
        lock (_gate)
        {
            if (id is not null && _conversations.TryGetValue(id, out var found) && IsOwnedBy(found, caller)) _conversations.Remove(id);
        }
        if (id is not null && caller.Role != AiRole.Anonymous) persistence?.Delete(id, caller.UserId);
    }

    /// <summary>Marks the conversation as "being answered". False when it already is, which stops duplicate submissions.</summary>
    public bool TryBeginTurn(ChatConversation conversation)
    {
        lock (_gate)
        {
            if (conversation.Busy) return false;
            conversation.Busy = true;
            return true;
        }
    }

    public void EndTurn(ChatConversation conversation)
    {
        lock (_gate) { conversation.Busy = false; }
    }

    public void Add(ChatConversation conversation, params ChatTurn[] turns)
    {
        lock (_gate)
        {
            conversation.Turns.AddRange(turns);
            var surplus = conversation.Turns.Count - _options.MaxStoredTurns;
            if (surplus > 0) conversation.Turns.RemoveRange(0, surplus);
            conversation.LastUsedAt = clock.GetUtcNow();
        }
        persistence?.Save(conversation, Snapshot(conversation));
    }

    /// <summary>A copy of the messages, safe to read while another request changes the conversation.</summary>
    public IReadOnlyList<ChatTurn> Snapshot(ChatConversation conversation)
    {
        lock (_gate) { return conversation.Turns.ToList(); }
    }

    /// <summary>
    /// The earlier messages that go to the model with a follow-up question: only complete pairs (question + real answer),
    /// newest last, and never more than the configured number. Failed or refused messages give the model nothing.
    /// Only answers from learning sources count: figures, records and account facts stay on the server.
    /// </summary>
    public IReadOnlyList<ChatMessage> HistoryForModel(ChatConversation conversation)
    {
        var turns = Snapshot(conversation);
        var history = new List<ChatMessage>();
        for (var i = 0; i + 1 < turns.Count; i++)
        {
            if (turns[i].FromUser && !turns[i + 1].FromUser && turns[i + 1] is { Status: ChatStatus.Answered, Kind: ChatKinds.Knowledge })
            {
                history.Add(new ChatMessage(ChatRole.User, turns[i].Text));
                history.Add(new ChatMessage(ChatRole.Assistant, turns[i + 1].Text));
            }
        }
        return history.TakeLast(_options.MaxHistoryMessagesForModel).ToList();
    }

    private static bool IsOwnedBy(ChatConversation conversation, AiPrincipal caller) =>
        caller.Role != AiRole.Anonymous && conversation.OwnerUserId == caller.UserId &&
        conversation.Role == caller.Role && conversation.SchoolId == caller.SchoolId;

    private void RemoveExpired(DateTimeOffset now)
    {
        var idle = TimeSpan.FromMinutes(_options.IdleMinutes);
        var maxAge = TimeSpan.FromMinutes(_options.MaxAgeMinutes);
        foreach (var id in _conversations.Where(c => now - c.Value.LastUsedAt > idle || now - c.Value.CreatedAt > maxAge).Select(c => c.Key).ToList())
            _conversations.Remove(id);
    }
}

/// <summary>How many chat requests this server answers at the same time. A request that finds no free place is told to wait.</summary>
public sealed class ChatCapacity(IOptions<ChatOptions> options)
{
    private readonly SemaphoreSlim _slots = new(options.Value.MaxActiveRequests, options.Value.MaxActiveRequests);

    public bool TryEnter() => _slots.Wait(0);
    public void Leave() => _slots.Release();
}
