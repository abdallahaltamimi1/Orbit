using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class TeacherCv
{
    public Guid TeacherId { get; set; }
    public byte[] Content { get; set; } = [];
    public int Size { get; set; }
    public DateTime UploadedAt { get; set; }
}

internal static class TeacherCvConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<TeacherCv>(row =>
        {
            row.ToTable("TeacherCvs", table =>
                table.HasCheckConstraint("CK_TeacherCvs_Size", "[Size] BETWEEN 1 AND 5242880"));
            row.HasKey(x => x.TeacherId);
            row.HasOne<TeacherRecord>().WithOne().HasForeignKey<TeacherCv>(x => x.TeacherId)
                .OnDelete(DeleteBehavior.NoAction);
        });
    }
}
