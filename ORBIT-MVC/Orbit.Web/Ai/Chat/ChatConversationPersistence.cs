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
    private DateTimeOffset Oldest => clock.GetUtcNow().AddDays(-Math.Max(1, _options.PersistDays));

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

    public void Delete(string id, string ownerUserId)
    {
        if (!Enabled) return;
        Run(db => db.Set<ChatConversationRecord>().Where(x => x.Id == id && x.OwnerUserId == ownerUserId).ExecuteDelete());
    }

    /// <summary>Retention: drops everything older than PersistDays, and the owner's conversations beyond the newest <paramref name="keep"/>.</summary>
    public void Trim(string ownerUserId, int keep, string? newest = null)
    {
        if (!Enabled) return;
        Run(db =>
        {
            var oldest = Oldest;
            db.Set<ChatConversationRecord>().Where(x => x.LastUsedAt < oldest).ExecuteDelete();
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
            row.LastUsedAt < Oldest) return null;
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
