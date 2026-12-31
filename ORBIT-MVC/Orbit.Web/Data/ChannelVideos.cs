using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Text;
using Orbit.Web.Models;

namespace Orbit.Web.Data;

/// <summary>
/// The video of a post or a lesson. It is an ordinary <see cref="EducationalVideo"/> that has the Id of its post, as the announcement of a meeting has
/// the Id of the meeting. So a post has one video at most, and no other table is needed. The post decides who sees the video and from when.
/// </summary>
public sealed class ChannelVideos(OrbitIdentityContext db, VideoFiles films, SubscriptionEntitlements entitlements, PublicationClock clock)
{
    /// <summary>
    /// Checks the video of a form and puts an uploaded film on the disk under a temporary id. Call it before the channel is locked, so that nobody waits
    /// for a large file, and dispose the result: that deletes the temporary film when the post was not saved.
    /// </summary>
    public async Task<(PostFilm? Film, string? Refusal)> ReadAsync(PostVideoInput input, EducationalChannel channel, CancellationToken ct)
    {
        var (subject, grade) = await CurriculumPlaces.OfChannelAsync(db, channel, ct);
        // What the channel says is never taken from the form. The form answers only what the channel leaves open.
        subject ??= await db.Set<SubjectCatalogEntry>().Where(row => row.Id == input.VideoSubjectId && row.IsActive).Select(row => (Guid?)row.Id).SingleOrDefaultAsync(ct);
        grade ??= input.VideoGrade;
        if (subject is null || grade is not (>= 1 and <= 12)) return (null, ServerText.Say("اختر مادة الفيديو وصفه.", "Choose the subject and grade of the video."));

        if (input.Source == "YouTube")
            return VideoFormat.YouTubeId(input.YouTubeUrl) is { } youTube ? (new PostFilm(films) { YouTubeId = youTube, SubjectId = subject.Value, Grade = (byte)grade }, null)
                : (null, ServerText.Say("هذا ليس رابط فيديو من YouTube.", "This is not a link to a YouTube video."));
        if (input.Video is null) return (null, ServerText.Say("اختر ملف الفيديو أو ألصق رابط YouTube.", "Choose a video file or paste a YouTube link."));
        var check = await films.CheckAsync(input.Video, ct);
        if (check.Type is null) return (null, check.Refusal);

        var film = new PostFilm(films) { ContentType = check.Type, Size = input.Video.Length, SubjectId = subject.Value, Grade = (byte)grade, Seconds = input.Seconds is > 0 and < 86400 ? input.Seconds : null };
        try
        {
            await films.SaveAsync(film.TemporaryId, check.Type, input.Video, ct);
            film.HasThumbnail = await films.SaveThumbnailAsync(film.TemporaryId, input.Thumbnail, ct);
            return (film, null);
        }
        catch { film.Dispose(); throw; }
    }

    /// <summary>
    /// Gives a post its video, or another one. Runs inside the caller's transaction, which already holds the lock of the channel. Returns null, or the
    /// reason it was refused. The caller saves, commits and then calls <see cref="PostFilm.Keep"/>.
    /// </summary>
    public async Task<string?> AttachAsync(PostFilm film, ChannelPost post, CancellationToken ct)
    {
        var (teacher, now) = (post.AuthorId, clock.UtcNow);
        // One upload of a teacher at a time, so two together cannot pass the storage limit.
        await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id={teacher}").AnyAsync(ct);
        if (await entitlements.PersonalTeacher(teacher, now, ct) is null) return ServerText.Say("اشتراكك لا يسمح بإضافة فيديوهات الآن.", "Your plan does not allow videos right now.");
        // A removed video keeps its row for the assignments that name it, so the row may already be there.
        var video = await db.Set<EducationalVideo>().SingleOrDefaultAsync(row => row.Id == post.Id, ct);
        var replaced = video is null or { Status: "Removed" } ? 0 : video.Size;
        if (!await entitlements.CanUploadFile("Teacher", teacher, film.Size - replaced, now, ct))
            return ServerText.Say("لا توجد مساحة كافية في باقتك لهذا الفيديو.", "Your plan does not have enough storage for this video.");

        if (video is null) db.Add(video = new EducationalVideo { Id = post.Id, OwnerUserId = teacher, CreatedAt = now });
        (video.Source, video.YouTubeId, video.ContentType, video.Size) = (film.YouTubeId is null ? "Upload" : "YouTube", film.YouTubeId, film.ContentType, film.Size);
        (video.Seconds, video.HasThumbnail, video.SubjectId, video.GradeLevel) = (film.Seconds, film.HasThumbnail, film.SubjectId, film.Grade);
        (video.Title, video.Language) = (post.Title, ArabicText.ContainsArabic(post.Title + post.Body) ? "ar" : "en");
        // It counts as published at once. While its post waits or is hidden, ChannelReadAccess keeps it closed.
        (video.Status, video.PublishAt, video.PublishedAt, video.UpdatedAt) = ("Published", null, now, now);
        if (!await db.Set<EducationalVideoChannel>().AnyAsync(link => link.VideoId == post.Id && link.ChannelId == post.ChannelId, ct))
            db.Add(new EducationalVideoChannel { VideoId = post.Id, ChannelId = post.ChannelId });
        return null;
    }

    /// <summary>
    /// Takes a video away from everyone. The row stays for the assignments that name it. True when there was one: the caller commits and then deletes
    /// its film with <see cref="VideoFiles.Delete"/>, which frees the storage.
    /// </summary>
    public async Task<bool> RemoveAsync(Guid id, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var removed = await db.Set<EducationalVideo>().Where(row => row.Id == id && row.Status != "Removed").ExecuteUpdateAsync(row => row
            .SetProperty(x => x.Status, "Removed").SetProperty(x => x.PublishAt, (DateTimeOffset?)null).SetProperty(x => x.HasThumbnail, false).SetProperty(x => x.UpdatedAt, now), ct);
        if (removed == 0) return false;
        await db.Set<EducationalVideoFile>().Where(file => file.VideoId == id).ExecuteDeleteAsync(ct);
        await db.Set<EducationalVideoChannel>().Where(link => link.VideoId == id).ExecuteDeleteAsync(ct);
        await db.Set<ContentEmbedding>().Where(row => row.Kind == "Video" && row.ContentId == id).ExecuteDeleteAsync(ct);
        return true;
    }
}

/// <summary>A checked video on its way into a post. Its film waits under a temporary id until the post is saved.</summary>
public sealed class PostFilm(VideoFiles films) : IDisposable
{
    public Guid TemporaryId { get; } = Guid.NewGuid();
    public string? YouTubeId { get; init; }
    public string? ContentType { get; init; }
    public long Size { get; init; }
    public int? Seconds { get; init; }
    public bool HasThumbnail { get; set; }
    public Guid SubjectId { get; init; }
    public byte Grade { get; init; }

    /// <summary>Called after the commit: the film takes its place under the Id of the post.</summary>
    public void Keep(Guid postId) => films.Promote(TemporaryId, postId);

    /// <summary>Deletes the temporary film. After <see cref="Keep"/> there is nothing left to delete.</summary>
    public void Dispose() => films.Delete(TemporaryId);
}
