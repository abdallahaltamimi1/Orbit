using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// A person's profile photo (dbo.UserPhotos), one per account, kept in the database like teacher CVs so it is covered by the same
/// backups. The image type is decided from the file's own bytes (PNG, JPEG or WebP), never from the uploaded name or header.
/// Who may see it is decided by <see cref="Orbit.Web.Controllers.ProfileDetailsController"/> at every request.
/// </summary>
public sealed class UserPhoto
{
    public const int MaxBytes = 2_097_152;
    public Guid UserId { get; set; }
    public byte[] Content { get; set; } = [];
    public string ContentType { get; set; } = "";
    public int Size { get; set; }
    public DateTime UploadedAt { get; set; }
}

internal static class UserPhotoConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<UserPhoto>(row =>
        {
            row.ToTable("UserPhotos", table =>
            {
                table.HasCheckConstraint("CK_UserPhotos_Size", "[Size] BETWEEN 1 AND 2097152");
                table.HasCheckConstraint("CK_UserPhotos_ContentType", "[ContentType] IN ('image/png', 'image/jpeg', 'image/webp')");
            });
            row.HasKey(x => x.UserId);
            row.Property(x => x.ContentType).HasMaxLength(16).IsUnicode(false);
            row.Property(x => x.UploadedAt).HasColumnType("datetime2(3)");
            row.HasOne<OrbitUser>().WithOne().HasForeignKey<UserPhoto>(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
