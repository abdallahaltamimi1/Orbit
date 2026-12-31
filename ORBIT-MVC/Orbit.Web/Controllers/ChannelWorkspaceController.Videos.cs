using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

/// <summary>Videos inside the feed of a channel: the one a post or a lesson brings, and the older ones that were added without a post.</summary>
public sealed partial class ChannelWorkspaceController
{
    /// <summary>The Videos tab is gone: its videos stand in the feed. Old links and bookmarks come here and are sent on.</summary>
    [HttpGet("{id:guid}/videos")]
    public IActionResult Videos(Guid id) => RedirectToAction(nameof(Details), new { id });

    /// <summary>A teacher attaches videos in the own channel. The film counts toward the storage of the teacher, as every video does.</summary>
    private bool MayAttachVideo(ChannelGrant grant, OrbitUser actor) =>
        grant is { CanPost: true, Writable: true } && User.IsInRole("Teacher") && grant.Channel.OwnerUserId == actor.Id;

    /// <summary>
    /// The videos of this channel. With is the video of each shown post, Alone are the videos without a post here. A video whose post is hidden, waits or
    /// is deleted belongs to neither, unless that post itself is among the shown ones (its teacher sees a waiting post).
    /// </summary>
    private async Task<(IReadOnlyDictionary<Guid, EducationalVideo> With, IReadOnlyList<VideoCard> Alone)> LoadVideos(Guid channelId, Guid[] shownPosts, OrbitUser actor, CancellationToken ct)
    {
        var rows = await (from link in db.Set<EducationalVideoChannel>().AsNoTracking()
                          join video in db.Set<EducationalVideo>().AsNoTracking() on link.VideoId equals video.Id
                          join subject in db.Set<SubjectCatalogEntry>().AsNoTracking() on video.SubjectId equals subject.Id
                          join teacher in db.Users.AsNoTracking() on video.OwnerUserId equals teacher.Id
                          where link.ChannelId == channelId && (video.Status == "Published" || video.Status == "Draft" && video.OwnerUserId == actor.Id)
                          select new
                          {
                              video, link.TopicId, subject, teacher.DisplayName,
                              // A video of a post in another channel can be shown here as well, while that post is open.
                              OfPost = db.Set<ChannelPost>().Any(post => post.Id == video.Id && (post.ChannelId == channelId || post.IsHidden || post.DeletedAt != null))
                          }).ToListAsync(ct);
        var arabic = OrbitCulture.Code == "ar";
        return (rows.Where(row => shownPosts.Contains(row.video.Id)).ToDictionary(row => row.video.Id, row => row.video),
            [.. rows.Where(row => !row.OfPost).Select(row => new VideoCard(row.video, arabic ? row.subject.NameAr ?? row.subject.NameEn : row.subject.NameEn, row.DisplayName)
                { TopicId = row.TopicId, IsOwn = row.video.OwnerUserId == actor.Id })]);
    }

    /// <summary>What the dialogs need to offer a video. Null for a reader who cannot attach one.</summary>
    private async Task<PostVideoForm?> VideoForm(ChannelGrant grant, OrbitUser actor, CancellationToken ct)
    {
        if (!MayAttachVideo(grant, actor)) return null;
        var (subject, grade) = await CurriculumPlaces.OfChannelAsync(db, grant.Channel, ct);
        // What the channel leaves open is filled in from its latest video.
        var latest = subject is not null && grade is not null ? null : await (from link in db.Set<EducationalVideoChannel>()
            join video in db.Set<EducationalVideo>() on link.VideoId equals video.Id
            where link.ChannelId == grant.Channel.Id && video.OwnerUserId == actor.Id
            orderby video.CreatedAt descending
            select new { video.SubjectId, video.GradeLevel }).FirstOrDefaultAsync(ct);
        var arabic = OrbitCulture.Code == "ar";
        List<VideoSubject> subjects = subject is not null ? [] : [.. (await db.Set<SubjectCatalogEntry>().AsNoTracking().Where(row => row.IsActive).ToListAsync(ct))
            .Select(row => new VideoSubject(row.Id, arabic ? row.NameAr ?? row.NameEn : row.NameEn)).OrderBy(row => row.Name, StringComparer.CurrentCulture)];
        var storage = await entitlements.StorageStatusAsync("Teacher", actor.Id, DateTimeOffset.UtcNow, ct);
        return new(new(videoLimits.Value.FileBytes, Math.Max(0, storage.LimitBytes - storage.UsedBytes)), subject is null, grade is null, subjects, subject ?? latest?.SubjectId, grade ?? latest?.GradeLevel);
    }

    /// <summary>
    /// Reads the video of a form before the channel is locked. The grant is checked here already, so a stranger cannot fill the disk, and once more by the
    /// caller under the lock. A result without a film and without a refusal means that the form has no video.
    /// </summary>
    private async Task<(PostFilm? Film, IActionResult? Refused)> ReadVideo(Guid channelId, PostVideoInput? input, OrbitUser actor, CancellationToken ct)
    {
        if (input is not { IsGiven: true }) return (null, null);
        if (!await ClassroomReady(ct)) return (null, StatusCode(503));
        if (await Grant(channelId, actor, ct) is not { } grant || !MayAttachVideo(grant, actor)) return (null, NotFound());
        var (film, refusal) = await channelVideos.ReadAsync(input, grant.Channel, ct);
        return film is null ? (null, BadRequest(refusal)) : (film, null);
    }

    /// <summary>Gives an existing post or lesson a video, or another one instead of the one it has.</summary>
    [HttpPost("{id:guid}/posts/{postId:guid}/video")]
    [ServiceFilter(typeof(PostRequestLimit), Order = 900)]
    public async Task<IActionResult> SetVideo(Guid id, Guid postId, [FromForm] PostVideoInput input, CancellationToken ct)
    {
        if (!User.IsInRole("Teacher")) return Forbid();
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!input.IsGiven) return BadRequest(ServerText.Say("اختر ملف الفيديو أو ألصق رابط YouTube.", "Choose a video file or paste a YouTube link."));
        var (film, refused) = await ReadVideo(id, input, actor, ct);
        if (film is null) return refused!;
        using (film)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (!await Lock(id, ct)) return NotFound();
            if (await Grant(id, actor, ct) is not { } grant || !MayAttachVideo(grant, actor)) return NotFound();
            var post = await (await EditablePost(id, postId, ct)).AsNoTracking().SingleOrDefaultAsync(ct);
            if (post is null || post.AuthorId != actor.Id) return NotFound();
            if (await channelVideos.AttachAsync(film, post, ct) is { } refusal) return BadRequest(refusal);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            film.Keep(postId);
        }
        return Back(id);
    }

    /// <summary>Takes the video out of a post and deletes its film. The post itself stays.</summary>
    [HttpPost("{id:guid}/posts/{postId:guid}/video/remove")]
    public async Task<IActionResult> RemoveVideo(Guid id, Guid postId, bool confirmed, CancellationToken ct)
    {
        if (!confirmed) return BadRequest();
        var removed = false;
        var result = await Manage(id, async (grant, actor) =>
        {
            var post = await (await EditablePost(id, postId, ct)).AsNoTracking().SingleOrDefaultAsync(ct);
            if (post is null || !grant.CanRemove(post.AuthorId, actor.Id)) return NotFound();
            removed = await channelVideos.RemoveAsync(postId, ct);
            return removed ? null : NotFound();
        }, ct, allowModeration: true);
        // Manage has committed by now, so nothing shows the film any more.
        if (removed) films.Delete(postId);
        return result;
    }
}
