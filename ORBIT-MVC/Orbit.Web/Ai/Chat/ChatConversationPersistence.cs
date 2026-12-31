using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Durable copy of the assistant conversations in ai.ChatConversations, used by <see cref="ChatConversationStore"/> as a write-through
/// store: memory stays the working copy, the database lets a conversation survive a restart or a new browser tab. A database error
/// never breaks the chat: it is logged and the conversation simply stays in memory, exactly as before.
/// </summary>
public sealed class ChatConversationPersistence(IServiceScopeFactory scopes, IOptions<ChatOptions> options, TimeProvider clock,
    ILogger<ChatConversationPersistence> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ChatOptions _options = options.Value;

    public bool Enabled => _options.PersistConversations;
    /// <summary>The oldest last-use still kept; null when no retention period is configured (kept until the owner deletes).</summary>
    private DateTimeOffset? Oldest => _options.PersistDays > 0 ? clock.GetUtcNow().AddDays(-_options.PersistDays) : null;

    public void Save(ChatConversation conversation, IReadOnlyList<ChatTurn> turns)
    {
        if (!Enabled) return;
        Run(db =>
        {
            var row = db.Set<ChatConversationRecord>().SingleOrDefault(x => x.Id == conversation.Id);
            if (row is null)
            {
                row = new ChatConversationRecord { Id = conversation.Id, OwnerUserId = conversation.OwnerUserId, Role = conversation.Role.ToString(),
                    SchoolId = conversation.SchoolId, KnowledgeRevision = conversation.KnowledgeRevision, CreatedAt = conversation.CreatedAt };
                db.Add(row);
            }
            else if (row.OwnerUserId != conversation.OwnerUserId) return;   // never overwrite another person's row
            row.LastUsedAt = conversation.LastUsedAt < row.CreatedAt ? row.CreatedAt : conversation.LastUsedAt;
            row.TurnsJson = JsonSerializer.Serialize(turns, Json);
            row.LastRecordQueryJson = conversation.LastRecordQuery is null ? null : JsonSerializer.Serialize(conversation.LastRecordQuery, Json);
            db.SaveChanges();
        });
    }

    /// <summary>The stored conversation, only if it belongs to this caller (same user, role and school) and is within retention.</summary>
    public ChatConversation? Load(string id, AiPrincipal caller, long sequence) =>
        Read(db => db.Set<ChatConversationRecord>().AsNoTracking().SingleOrDefault(x => x.Id == id), caller, sequence);

    /// <summary>The caller's most recently used conversation, for a new tab that has no conversation id yet.</summary>
    public ChatConversation? Latest(AiPrincipal caller, long sequence) =>
        Read(db => db.Set<ChatConversationRecord>().AsNoTracking()
            .Where(x => x.OwnerUserId == caller.UserId && x.Role == caller.Role.ToString() && x.SchoolId == caller.SchoolId)
            .OrderByDescending(x => x.LastUsedAt).FirstOrDefault(), caller, sequence);

    /// <summary>One entry of the person's conversation history.</summary>
    public sealed record HistoryItem(string Id, string Title, DateTimeOffset CreatedAt, DateTimeOffset LastUsedAt, int Messages);

    /// <summary>The caller's own stored conversations, newest first: a title from the first question, dates and message count.</summary>
    public IReadOnlyList<HistoryItem> History(AiPrincipal caller)
    {
        if (!Enabled || caller.Role == AiRole.Anonymous) return [];
        List<ChatConversationRecord> rows = [];
        Run(db => rows = db.Set<ChatConversationRecord>().AsNoTracking()
            .Where(x => x.OwnerUserId == caller.UserId && x.Role == caller.Role.ToString() && x.SchoolId == caller.SchoolId)
            .OrderByDescending(x => x.LastUsedAt).Take(Math.Max(1, _options.HistoryPageSize)).ToList());
        var items = new List<HistoryItem>();
        foreach (var row in rows.Where(r => Oldest is not { } oldest || r.LastUsedAt >= oldest))
        {
            List<ChatTurn> turns;
            try { turns = JsonSerializer.Deserialize<List<ChatTurn>>(row.TurnsJson, Json) ?? []; } catch (JsonException) { continue; }
            if (turns.Count == 0) continue;   // a conversation nobody wrote in is not history
            items.Add(new HistoryItem(row.Id, Title(turns.FirstOrDefault(t => t.FromUser)?.Text), row.CreatedAt, row.LastUsedAt, turns.Count));
        }
        return items;
    }

    /// <summary>A basic title: the first question, on one line, at most 60 characters.</summary>
    public static string Title(string? firstQuestion)
    {
        var line = string.Join(' ', (firstQuestion ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= 60 ? line : line[..57].TrimEnd() + "...";
    }

    public void Delete(string id, string ownerUserId)
    {
        if (!Enabled) return;
        Run(db => db.Set<ChatConversationRecord>().Where(x => x.Id == id && x.OwnerUserId == ownerUserId).ExecuteDelete());
    }

    /// <summary>Explicitly configured retention only: PersistDays (age) and MaxStoredConversationsPerUser (count). Both off by default.</summary>
    public void Trim(string ownerUserId, string? newest = null)
    {
        if (!Enabled) return;
        Run(db =>
        {
            if (Oldest is { } oldest) db.Set<ChatConversationRecord>().Where(x => x.LastUsedAt < oldest).ExecuteDelete();
            var keep = _options.MaxStoredConversationsPerUser;
            if (keep <= 0) return;
            var surplus = db.Set<ChatConversationRecord>().Where(x => x.OwnerUserId == ownerUserId)
                .OrderBy(x => x.Id == newest ? 0 : 1).ThenByDescending(x => x.LastUsedAt).ThenByDescending(x => x.CreatedAt)
                .Skip(Math.Max(0, keep)).Select(x => x.Id).ToList();
            if (surplus.Count > 0) db.Set<ChatConversationRecord>().Where(x => surplus.Contains(x.Id)).ExecuteDelete();
        });
    }

    private ChatConversation? Read(Func<OrbitIdentityContext, ChatConversationRecord?> query, AiPrincipal caller, long sequence)
    {
        if (!Enabled || caller.Role == AiRole.Anonymous) return null;
        ChatConversationRecord? row = null;
        Run(db => { row = query(db); });
        if (row is null || row.OwnerUserId != caller.UserId || row.Role != caller.Role.ToString() || row.SchoolId != caller.SchoolId ||
            (Oldest is { } oldest && row.LastUsedAt < oldest)) return null;
        try
        {
            var conversation = new ChatConversation
            {
                Id = row.Id, Sequence = sequence, OwnerUserId = row.OwnerUserId, Role = caller.Role, SchoolId = row.SchoolId,
                CreatedAt = row.CreatedAt, LastUsedAt = row.LastUsedAt, KnowledgeRevision = row.KnowledgeRevision,
                LastRecordQuery = row.LastRecordQueryJson is null ? null : JsonSerializer.Deserialize<Records.RecordQuery>(row.LastRecordQueryJson, Json)
            };
            conversation.Turns.AddRange(JsonSerializer.Deserialize<List<ChatTurn>>(row.TurnsJson, Json) ?? []);
            return conversation;
        }
        catch (JsonException ex)
        {
            log.LogWarning(ex, "A stored assistant conversation could not be read; it is ignored.");
            return null;
        }
    }

    private void Run(Action<OrbitIdentityContext> work)
    {
        try
        {
            using var scope = scopes.CreateScope();
            work(scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>());
        }
        catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.SqlClient.SqlException or InvalidOperationException)
        {
            // Missing table (migration not applied yet), a lost connection ...: the chat keeps working from memory.
            log.LogWarning(ex, "Assistant conversation storage is unavailable; the conversation stays in memory only.");
        }
    }
}
