using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// A persisted AI assistant conversation (ai.ChatConversations). Owned by exactly one person in one role and one school: the owner,
/// role and school are compared again on every read, and anybody else is told it does not exist. The messages are stored as JSON
/// (plain text, citations, links and the records table the person already saw). Retention: Orbit:Ai:Chat:PersistDays, at most
/// MaxConversationsPerUser per person; "new conversation", a knowledge-permission change, or the retention limit delete the row.
/// </summary>
public sealed class ChatConversationRecord
{
    public string Id { get; set; } = "";
    public string OwnerUserId { get; set; } = "";
    public string Role { get; set; } = "";
    public string? SchoolId { get; set; }
    public long KnowledgeRevision { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastUsedAt { get; set; }
    public string TurnsJson { get; set; } = "[]";
    public string? LastRecordQueryJson { get; set; }
}

internal static class ChatConversationConfiguration
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<ChatConversationRecord>(row =>
        {
            row.ToTable("ChatConversations", AiStorageConfiguration.Schema, table =>
            {
                table.HasCheckConstraint("CK_ChatConversations_TurnsSize", "DATALENGTH([TurnsJson]) <= 4194304");
                table.HasCheckConstraint("CK_ChatConversations_Dates", "[LastUsedAt] >= [CreatedAt]");
            });
            row.HasKey(x => x.Id);
            row.Property(x => x.Id).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            row.Property(x => x.OwnerUserId).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation).IsRequired();
            row.Property(x => x.Role).HasMaxLength(20).IsUnicode(false).IsRequired();
            row.Property(x => x.SchoolId).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.LastUsedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.TurnsJson).IsRequired();
            row.HasIndex(x => new { x.OwnerUserId, x.LastUsedAt }).HasDatabaseName("IX_ChatConversations_Owner_LastUsed");
            row.HasIndex(x => x.LastUsedAt).HasDatabaseName("IX_ChatConversations_LastUsed");
        });
    }
}
