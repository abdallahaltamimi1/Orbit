using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class LearningMeeting
{
    public Guid Id { get; set; }
    public Guid? SchoolId { get; set; }
    public Guid? ChannelId { get; set; }
    public Guid OrganizerId { get; set; }
    public string Kind { get; set; } = "TeacherStudent";
    public string Title { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Description { get; set; } = "";
    public string ExternalUrl { get; set; } = "";
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public string Status { get; set; } = "Scheduled";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class MeetingRecipient
{
    public Guid MeetingId { get; set; }
    public Guid UserId { get; set; }
}

internal static class LearningMeetingConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<LearningMeeting>(row =>
        {
            row.ToTable("LearningMeetings", table =>
            {
                table.HasCheckConstraint("CK_LearningMeetings_Status", "[Status] IN ('Scheduled','Cancelled')");
                table.HasCheckConstraint("CK_LearningMeetings_Kind",
                    "([Kind]='TeacherStudent' AND [ChannelId] IS NOT NULL) OR " +
                    "([Kind]='Classroom' AND [SchoolId] IS NOT NULL AND [ChannelId] IS NOT NULL) OR " +
                    "([Kind]='Staff' AND [SchoolId] IS NOT NULL AND [ChannelId] IS NULL)");
                table.HasCheckConstraint("CK_LearningMeetings_Time", "[EndAt] > [StartAt] AND [EndAt] <= DATEADD(hour,24,[StartAt])");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.OrganizerId, x.StartAt });
            row.HasIndex(x => new { x.SchoolId, x.StartAt });
            row.HasIndex(x => new { x.ChannelId, x.StartAt });
            row.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Status).HasMaxLength(16).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Title).HasMaxLength(150).IsRequired();
            row.Property(x => x.Subject).HasMaxLength(100).IsRequired();
            row.Property(x => x.Description).HasMaxLength(3000).IsRequired();
            row.Property(x => x.ExternalUrl).HasMaxLength(1000).IsUnicode(false).IsRequired();
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<EducationalChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.OrganizerId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<MeetingRecipient>(row =>
        {
            row.ToTable("MeetingRecipients");
            row.HasKey(x => new { x.MeetingId, x.UserId });
            row.HasIndex(x => new { x.UserId, x.MeetingId });
            row.HasOne<LearningMeeting>().WithMany().HasForeignKey(x => x.MeetingId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
