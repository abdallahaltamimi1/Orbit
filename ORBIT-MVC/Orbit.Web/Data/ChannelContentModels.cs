using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class ChannelPost
{
    public Guid Id { get; set; }
    public Guid ChannelId { get; set; }
    public Guid AuthorId { get; set; }
    public string Kind { get; set; } = "Post";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public bool IsHidden { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class ChannelComment
{
    public Guid Id { get; set; }
    public Guid PostId { get; set; }
    public Guid AuthorId { get; set; }
    public Guid? ParentId { get; set; }
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class ChannelPostLike
{
    public Guid PostId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ChannelPostFile
{
    public Guid Id { get; set; }
    public Guid PostId { get; set; }
    public string DisplayName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int Size { get; set; }
    public byte[] Content { get; set; } = [];
    public DateTimeOffset UploadedAt { get; set; }
}

internal static class ChannelContentConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<ChannelPost>(row =>
        {
            row.ToTable("ChannelPosts", table => table.HasCheckConstraint("CK_ChannelPosts_Kind", "[Kind] IN ('Post','Announcement','Lesson')"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.ChannelId, x.CreatedAt });
            row.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false);
            row.Property(x => x.Title).HasMaxLength(160).IsRequired();
            row.Property(x => x.Body).HasMaxLength(10000).IsRequired();
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<EducationalChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ChannelComment>(row =>
        {
            row.ToTable("ChannelComments");
            row.HasKey(x => x.Id);
            row.HasAlternateKey(x => new { x.PostId, x.Id });
            row.HasIndex(x => new { x.PostId, x.CreatedAt });
            row.Property(x => x.Body).HasMaxLength(2000).IsRequired();
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<ChannelPost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<ChannelComment>().WithMany().HasForeignKey(x => new { x.PostId, x.ParentId })
                .HasPrincipalKey(x => new { x.PostId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ChannelPostLike>(row =>
        {
            row.ToTable("ChannelPostLikes");
            row.HasKey(x => new { x.PostId, x.UserId });
            row.HasIndex(x => x.UserId);
            row.HasOne<ChannelPost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ChannelPostFile>(row =>
        {
            row.ToTable("ChannelPostFiles", table => table.HasCheckConstraint("CK_ChannelPostFiles_Size", "[Size] > 0 AND [Size] <= 5242880"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.PostId);
            row.Property(x => x.DisplayName).HasMaxLength(160).IsRequired();
            row.Property(x => x.ContentType).HasMaxLength(64).IsUnicode(false).IsRequired();
            row.HasOne<ChannelPost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
