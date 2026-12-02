using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class OrbitNotification
{
    public Guid Id { get; set; }
    public Guid RecipientId { get; set; }
    public Guid? SchoolId { get; set; }
    public string Category { get; set; } = "";
    public string EventKey { get; set; } = "";
    public string Message { get; set; } = "";
    public string? Destination { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

public sealed class NotificationPreference
{
    public Guid UserId { get; set; }
    public bool Academic { get; set; } = true;
    public bool Recruitment { get; set; } = true;
    public bool Interviews { get; set; } = true;
    public byte[] Version { get; set; } = [];
}

public sealed class PendingEmailChange
{
    public Guid UserId { get; set; }
    public Guid RequestId { get; set; }
    public byte[] TokenDigest { get; set; } = [];
    public string NewEmail { get; set; } = "";
    public DateTimeOffset RequestedAt { get; set; }
}

internal static class AccountActivityConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<OrbitNotification>(row =>
        {
            row.ToTable("Notifications", table => table.HasCheckConstraint("CK_Notifications_Category",
                "[Category] IN ('Security','Academic','Recruitment','Interviews')"));
            row.HasIndex(x => new { x.RecipientId, x.EventKey }).IsUnique();
            row.HasIndex(x => new { x.RecipientId, x.CreatedAt, x.Id });
            row.HasIndex(x => new { x.RecipientId, x.ReadAt, x.CreatedAt });
            row.Property(x => x.Category).HasMaxLength(16).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.EventKey).HasMaxLength(120).IsUnicode(false);
            row.Property(x => x.Message).HasMaxLength(240);
            row.Property(x => x.Destination).HasMaxLength(240);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.RecipientId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<NotificationPreference>(row =>
        {
            row.ToTable("NotificationPreferences");
            row.HasKey(x => x.UserId);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<PendingEmailChange>(row =>
        {
            row.ToTable("PendingEmailChanges");
            row.HasKey(x => x.UserId);
            row.Property(x => x.TokenDigest).HasMaxLength(32).IsFixedLength();
            row.Property(x => x.NewEmail).HasMaxLength(256);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}

