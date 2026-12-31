using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

// The tables behind the digital classrooms. They only ADD information: the existing channel, assignment and submission tables
// stay exactly as they were, so a channel, post or assignment without a row here simply has no unit, pin, schedule or questions.

/// <summary>A unit of a channel (no parent) or a topic inside a unit (with a parent).</summary>
public sealed class ChannelTopic
{
    public Guid Id { get; set; }
    public Guid ChannelId { get; set; }
    public Guid? ParentId { get; set; }
    public string Title { get; set; } = "";
    public int Position { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>What the classroom adds to a post. While PublishAt has a value the post is still waiting and is hidden from everyone but its teacher.</summary>
public sealed class ChannelPostSetting
{
    public Guid PostId { get; set; }
    public Guid ChannelId { get; set; }
    public Guid? TopicId { get; set; }
    public DateTimeOffset? PinnedAt { get; set; }
    public DateTimeOffset? PublishAt { get; set; }
}

/// <summary>What the classroom adds to an assignment. QuestionsJson holds the correct answers, so it never leaves the server as it is.</summary>
public sealed class AssignmentSetting
{
    public Guid AssignmentId { get; set; }
    public Guid? TopicId { get; set; }
    public DateTimeOffset? PublishAt { get; set; }
    public bool AcceptsText { get; set; } = true;
    public bool AcceptsFiles { get; set; } = true;
    public string QuestionsJson { get; set; } = "[]";
    /// <summary>How the teacher will mark the work. Shown to the teacher only.</summary>
    public string? Rubric { get; set; }
    public Guid? VideoId { get; set; }
    /// <summary>The lesson post this assignment belongs to.</summary>
    public Guid? LessonPostId { get; set; }
}

/// <summary>The answers a student gave to the questions of an assignment: question id and answer.</summary>
public sealed class SubmissionAnswerSet
{
    public Guid SubmissionId { get; set; }
    public string AnswersJson { get; set; } = "{}";
}

/// <summary>A teacher's video: a file kept outside wwwroot, or a YouTube video known only by its id.</summary>
public sealed class EducationalVideo
{
    public Guid Id { get; set; }
    public Guid OwnerUserId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string Source { get; set; } = "Upload";
    public string? YouTubeId { get; set; }
    public string? ContentType { get; set; }
    public long Size { get; set; }
    public int? Seconds { get; set; }
    public bool HasThumbnail { get; set; }
    /// <summary>"Channels": only people of the linked channels. "Platform": every signed-in student and teacher.</summary>
    public string Visibility { get; set; } = "Channels";
    public string Status { get; set; } = "Draft";
    public DateTimeOffset? PublishAt { get; set; }
    public Guid SubjectId { get; set; }
    public byte GradeLevel { get; set; }
    public string? Unit { get; set; }
    public string? Lesson { get; set; }
    public string Language { get; set; } = "ar";
    public string TagsJson { get; set; } = "[]";
    public string QuestionsJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class EducationalVideoChannel
{
    public Guid VideoId { get; set; }
    public Guid ChannelId { get; set; }
    public Guid? TopicId { get; set; }
}

public sealed class EducationalVideoFile
{
    public Guid Id { get; set; }
    public Guid VideoId { get; set; }
    public string DisplayName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public byte[] Content { get; set; } = [];
    public DateTimeOffset UploadedAt { get; set; }
}

/// <summary>The meaning of one published item as numbers, made by the local embedding model. TextHash tells when the item changed.</summary>
public sealed class ContentEmbedding
{
    public string Kind { get; set; } = "";
    public Guid ContentId { get; set; }
    public string TextHash { get; set; } = "";
    public string Model { get; set; } = "";
    public byte[] Vector { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Something the AI prepared for a teacher: questions for an assignment, details of a video, or how close written answers are to the key. It is
/// only a suggestion. It becomes part of an assignment, a video or a mark when the teacher takes it over in the form and saves that form.
/// The id is the result id of the background job that made it.
/// </summary>
public sealed class ContentSuggestion
{
    public Guid Id { get; set; }
    public Guid OwnerUserId { get; set; }
    /// <summary>The kind of the job: "AssignmentDraft", "VideoDetails" or "AnswerReview".</summary>
    public string Kind { get; set; } = "";
    public string ResultJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
}

internal static class ClassroomConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<ChannelTopic>(row =>
        {
            row.ToTable("ChannelTopics", "dbo", table =>
            {
                table.HasCheckConstraint("CK_ChannelTopics_Title", "LEN(LTRIM(RTRIM([Title]))) > 0");
                table.HasCheckConstraint("CK_ChannelTopics_Parent", "[ParentId] IS NULL OR [ParentId] <> [Id]");
            });
            row.HasKey(x => x.Id);
            row.Property(x => x.Title).HasMaxLength(120);
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.HasIndex(x => new { x.ChannelId, x.ParentId, x.Position });
            row.HasOne<EducationalChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<ChannelTopic>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ChannelPostSetting>(row =>
        {
            row.ToTable("ChannelPostSettings", "dbo");
            row.HasKey(x => x.PostId);
            row.Property(x => x.PinnedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.PublishAt).HasColumnType("datetimeoffset(3)");
            row.HasIndex(x => x.ChannelId);
            row.HasIndex(x => x.PublishAt).HasFilter("[PublishAt] IS NOT NULL");
            row.HasOne<ChannelPost>().WithOne().HasForeignKey<ChannelPostSetting>(x => x.PostId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<EducationalChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<ChannelTopic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<AssignmentSetting>(row =>
        {
            row.ToTable("AssignmentSettings", "dbo", table =>
                table.HasCheckConstraint("CK_AssignmentSettings_Questions", "DATALENGTH([QuestionsJson]) <= 262144"));
            row.HasKey(x => x.AssignmentId);
            row.Property(x => x.PublishAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.QuestionsJson).HasColumnType("nvarchar(max)");
            row.Property(x => x.Rubric).HasMaxLength(4000);
            row.HasIndex(x => x.PublishAt).HasFilter("[PublishAt] IS NOT NULL");
            row.HasOne<EducationalAssignment>().WithOne().HasForeignKey<AssignmentSetting>(x => x.AssignmentId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<ChannelTopic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<EducationalVideo>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<ChannelPost>().WithMany().HasForeignKey(x => x.LessonPostId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<SubmissionAnswerSet>(row =>
        {
            row.ToTable("SubmissionAnswerSets", "dbo", table =>
                table.HasCheckConstraint("CK_SubmissionAnswerSets_Size", "DATALENGTH([AnswersJson]) <= 131072"));
            row.HasKey(x => x.SubmissionId);
            row.Property(x => x.AnswersJson).HasColumnType("nvarchar(max)");
            row.HasOne<AssignmentSubmission>().WithOne().HasForeignKey<SubmissionAnswerSet>(x => x.SubmissionId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<EducationalVideo>(row =>
        {
            row.ToTable("EducationalVideos", "dbo", table =>
            {
                table.HasCheckConstraint("CK_EducationalVideos_Title", "LEN(LTRIM(RTRIM([Title]))) > 0");
                table.HasCheckConstraint("CK_EducationalVideos_Status", "[Status] IN ('Draft','Published','Removed')");
                table.HasCheckConstraint("CK_EducationalVideos_Visibility", "[Visibility] IN ('Channels','Platform')");
                table.HasCheckConstraint("CK_EducationalVideos_Language", "[Language] IN ('ar','en')");
                table.HasCheckConstraint("CK_EducationalVideos_Grade", "[GradeLevel] BETWEEN 1 AND 12");
                table.HasCheckConstraint("CK_EducationalVideos_Source", """
                    ([Source] = 'Upload' AND [YouTubeId] IS NULL AND [ContentType] IS NOT NULL AND [Size] > 0)
                    OR ([Source] = 'YouTube' AND LEN([YouTubeId]) = 11 AND [ContentType] IS NULL AND [Size] = 0)
                    """);
                table.HasCheckConstraint("CK_EducationalVideos_Json", "DATALENGTH([QuestionsJson]) <= 262144 AND DATALENGTH([TagsJson]) <= 4000");
            });
            row.HasKey(x => x.Id);
            row.Property(x => x.Title).HasMaxLength(160);
            row.Property(x => x.Description).HasMaxLength(2000);
            row.Property(x => x.Source).HasMaxLength(8).IsUnicode(false);
            row.Property(x => x.YouTubeId).HasMaxLength(11).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.ContentType).HasMaxLength(64).IsUnicode(false);
            row.Property(x => x.Visibility).HasMaxLength(10).IsUnicode(false);
            row.Property(x => x.Status).HasMaxLength(12).IsUnicode(false);
            row.Property(x => x.Unit).HasMaxLength(160);
            row.Property(x => x.Lesson).HasMaxLength(160);
            row.Property(x => x.Language).HasMaxLength(2).IsUnicode(false);
            row.Property(x => x.TagsJson).HasMaxLength(2000);
            row.Property(x => x.QuestionsJson).HasColumnType("nvarchar(max)");
            row.Property(x => x.PublishAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.UpdatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.PublishedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.Version).IsRowVersion();
            row.HasIndex(x => new { x.OwnerUserId, x.CreatedAt });
            row.HasIndex(x => new { x.Status, x.Visibility, x.GradeLevel, x.SubjectId });
            row.HasIndex(x => x.PublishAt).HasFilter("[PublishAt] IS NOT NULL");
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SubjectCatalogEntry>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<EducationalVideoChannel>(row =>
        {
            row.ToTable("EducationalVideoChannels", "dbo");
            row.HasKey(x => new { x.VideoId, x.ChannelId });
            row.HasIndex(x => x.ChannelId);
            row.HasOne<EducationalVideo>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<EducationalChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<ChannelTopic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<EducationalVideoFile>(row =>
        {
            row.ToTable("EducationalVideoFiles", "dbo", table =>
                table.HasCheckConstraint("CK_EducationalVideoFiles_Size", "[Size] BETWEEN 1 AND 5242880 AND DATALENGTH([Content]) = [Size]"));
            row.HasKey(x => x.Id);
            row.Property(x => x.DisplayName).HasMaxLength(160);
            row.Property(x => x.ContentType).HasMaxLength(64).IsUnicode(false);
            row.Property(x => x.Content).HasColumnType("varbinary(max)");
            row.Property(x => x.UploadedAt).HasColumnType("datetimeoffset(3)");
            row.HasIndex(x => x.VideoId);
            row.HasOne<EducationalVideo>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ContentSuggestion>(row =>
        {
            row.ToTable("ContentSuggestions", "ai", table =>
            {
                table.HasCheckConstraint("CK_ContentSuggestions_Kind", "[Kind] IN ('AssignmentDraft','VideoDetails','AnswerReview')");
                table.HasCheckConstraint("CK_ContentSuggestions_Size", "DATALENGTH([ResultJson]) <= 262144");
            });
            row.HasKey(x => x.Id);
            row.Property(x => x.Kind).HasMaxLength(20).IsUnicode(false);
            row.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.HasIndex(x => new { x.OwnerUserId, x.CreatedAt });
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<ContentEmbedding>(row =>
        {
            row.ToTable("ContentEmbeddings", "ai", table =>
                table.HasCheckConstraint("CK_ContentEmbeddings_Kind", "[Kind] IN ('Post','Video','LessonPlan')"));
            row.HasKey(x => new { x.Kind, x.ContentId });
            row.Property(x => x.Kind).HasMaxLength(12).IsUnicode(false);
            row.Property(x => x.TextHash).HasMaxLength(64).IsUnicode(false);
            row.Property(x => x.Model).HasMaxLength(80).IsUnicode(false);
            row.Property(x => x.Vector).HasColumnType("varbinary(max)");
            row.Property(x => x.UpdatedAt).HasColumnType("datetimeoffset(3)");
        });
    }
}
