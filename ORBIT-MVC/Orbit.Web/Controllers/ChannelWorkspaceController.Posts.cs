using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

public sealed partial class ChannelWorkspaceController
{
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var grant = await Grant(id, actor, ct);
        if (grant is null) return NotFound();
        var posts = await db.Set<ChannelPost>().AsNoTracking().Where(x => x.ChannelId == id && x.DeletedAt == null && !x.IsHidden)
            .OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var room = await LoadClassroom(grant, ct);
        var shown = room is null ? posts : [.. room.Waiting, .. posts];
        var postIds = shown.Select(x => x.Id).ToArray();
        var comments = await db.Set<ChannelComment>().AsNoTracking().Where(x => postIds.Contains(x.PostId) && x.DeletedAt == null)
            .OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var likes = await db.Set<ChannelPostLike>().AsNoTracking().Where(x => postIds.Contains(x.PostId)).ToListAsync(ct);
        var files = await db.Set<ChannelPostFile>().AsNoTracking().Where(x => postIds.Contains(x.PostId))
            .Select(x => new ChannelFileItem(x.Id, x.PostId, x.DisplayName, x.Size, x.ContentType)).ToListAsync(ct);
        var authorIds = shown.Select(x => x.AuthorId).Concat(comments.Select(x => x.AuthorId)).Distinct().ToArray();
        var authors = await db.Users.AsNoTracking().Where(x => authorIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
        var info = await LoadChannelInfo(grant, actor, ct);
        var videos = room is null ? default : await LoadVideos(id, postIds, actor, ct);
        // The announcement of a meeting has the meeting's Id. Its students and its organizer get a button to the meeting page.
        var meetings = await db.Set<LearningMeeting>().Where(x => postIds.Contains(x.Id) && x.ChannelId == id).Select(x => x.Id).ToListAsync(ct);
        // Pinned posts come first, the newest pin on top. OrderBy keeps the order of the rest.
        if (room is not null) posts = [.. posts.OrderByDescending(post => room.Settings.GetValueOrDefault(post.Id)?.PinnedAt)];
        return View(new ChannelPage(grant, posts, comments, likes, files, authors, actor.Id, info)
        {
            Room = room,
            Meetings = meetings.ToHashSet(),
            Videos = videos.With ?? new Dictionary<Guid, EducationalVideo>(),
            VideosAlone = videos.Alone ?? [],
            VideoForm = room is null ? null : await VideoForm(grant, actor, ct),
            CanJoin = User.IsInRole("Student") && grant is { Channel.Kind: "Independent", CanInteract: false, CanPost: false }
        });
    }

    /// <summary>
    /// Read-only facts for the channel header and the "About" panel. The caller has already passed Grant(),
    /// so nothing here widens access: we only show a count of members, never their names.
    /// </summary>
    private async Task<ChannelInfo> LoadChannelInfo(ChannelGrant grant, OrbitUser actor, CancellationToken ct)
    {
        var limits = uploadOptions.Value;
        var header = await ChannelHeader.ReadAsync(db, schoolChannels, grant.Channel, User, actor.Id, ct);
        return new ChannelInfo(header, actor.DisplayName, limits.FileCount, limits.FileBytes);
    }

    [HttpGet("{id:guid}/join")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> JoinPage(Guid id, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var channel = await db.Set<EducationalChannel>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == id && x.Kind == "Independent" && x.Status == "Active", ct);
        if (channel is null) return NotFound();
        return View(new JoinPageModel(channel.Id, channel.NameAr ?? channel.NameEn, channel.IsPrivate));
    }

    [HttpGet("join")]
    [Authorize(Roles = "Student")]
    public IActionResult FindJoin(Guid id) => id == Guid.Empty ? BadRequest() :
        RedirectToAction(nameof(JoinPage), new { id });

    [HttpPost("{id:guid}/posts")]
    [ServiceFilter(typeof(PostRequestLimit), Order = 900)]
    public async Task<IActionResult> CreatePost(Guid id, string kind, string title, string body,
        List<IFormFile>? files, CancellationToken ct, Guid? topicId = null, string? publishAt = null, [FromForm] PostVideoInput? clip = null)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!User.IsInRole("Teacher")) return Forbid();
        if (!ValidPost(kind, title, body)) return BadRequest(Orbit.Web.ServerText.Say("بيانات المنشور غير صالحة.", "The post details are not valid."));
        if (kind == "Lesson" && await db.Database.SqlQueryRaw<int>("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
                WHERE MigrationId = N'20261201211321_LessonChannelPublication') THEN 1 ELSE 0 END AS [Value]
            """).SingleAsync(ct) != 1) return StatusCode(503, Orbit.Web.ServerText.Say("نشر الدروس غير متاح حتى تكتمل ترقية القاعدة.", "Publishing lessons is not available until the database update is complete."));
        if (!AmmanTime.TryReadSchedule(publishAt, DateTimeOffset.UtcNow, out var scheduled))
            return this.FieldError("publishAt", Orbit.Web.ServerText.Say("موعد النشر غير صالح.", "The publication time is not valid."));
        var organized = topicId is not null || scheduled is not null;
        if (organized && !await ClassroomReady(ct)) return StatusCode(503);
        files ??= [];
        var uploads = await ReadFiles(files, ct);
        if (uploads is null) return this.FieldError("files", Orbit.Web.ServerText.Say("نوع المرفق أو حجمه غير صالح.", "The attachment type or size is not valid."));
        var (film, refused) = await ReadVideo(id, clip, actor, ct);
        if (refused is not null) return refused;
        using var temporaryFilm = film;   // Leaving this method without a saved post deletes the uploaded film again.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { CanPost: true, Writable: true } || film is not null && !MayAttachVideo(grant, actor)) return NotFound();
        var storageOwnerKind = grant.Channel.Kind == "School" ? "School" : "Teacher";
        var storageOwnerId = grant.Channel.SchoolId ?? actor.Id;
        if (uploads.Count > 0 && !await entitlements.CanUploadFile(storageOwnerKind, storageOwnerId,
            uploads.Sum(file => (long)file.Size), DateTimeOffset.UtcNow, ct))
            return BadRequest(Orbit.Web.ServerText.Say("تجاوزت مساحة التخزين المتاحة.", "The available storage was exceeded."));
        if (organized && !await TopicExists(id, topicId, ct)) return BadRequest();
        var now = publicationClock.UtcNow;
        if (kind == "Lesson")
        {
            if (!User.IsInRole("Teacher")) return StatusCode(403);
            var publicationTime = await entitlements.CanPublishLesson(actor.Id, grant.Channel, now, ct);
            if (!publicationTime.HasValue)
                return StatusCode(403, Orbit.Web.ServerText.Say("لا تسمح الباقة أو صلاحيات المدرسة بنشر درس جديد.", "Your plan or the school's permissions do not allow publishing a new lesson."));
            now = publicationTime.Value;
        }
        var post = new ChannelPost { Id = Guid.NewGuid(), ChannelId = id, AuthorId = actor.Id,
            Kind = kind, Title = title.Trim(), Body = body.Trim(), CreatedAt = now, UpdatedAt = now, IsHidden = scheduled is not null };
        // A scheduled lesson is recorded as a publication when it really is published (ClassroomPublisher).
        if (kind == "Lesson" && scheduled is null)
            await entitlements.RecordPublication(grant.Channel.Kind == "School" ? "School" : "Teacher",
                grant.Channel.SchoolId ?? actor.Id, actor.Id, SubscriptionResourceKind.Lesson, post.Id, now, ct);
        db.Add(post);
        db.AddRange(uploads.Select(file => new ChannelPostFile { Id = file.Id, PostId = post.Id,
            DisplayName = file.DisplayName, ContentType = file.ContentType, Size = file.Size,
            Content = file.Content, UploadedAt = now }));
        if (organized) db.Add(new ChannelPostSetting { PostId = post.Id, ChannelId = id, TopicId = topicId, PublishAt = scheduled });
        if (film is not null && await channelVideos.AttachAsync(film, post, ct) is { } refusal) return BadRequest(refusal);
        await db.SaveChangesAsync(ct);
        if (scheduled is null) await notifications.NewPost(grant.Channel, post, ct);
        await transaction.CommitAsync(ct);
        film?.Keep(post.Id);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/posts/{postId:guid}/report")]
    [Authorize(Roles = "Teacher,Student")]
    public async Task<IActionResult> ReportPost(Guid id, Guid postId, string? reason, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        reason = reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500) return BadRequest(Orbit.Web.ServerText.Say("سبب البلاغ مطلوب (حتى 500 حرف).", "A report reason is required (up to 500 characters)."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        if (await Grant(id, actor, ct) is null) return NotFound();
        var post = await db.Set<ChannelPost>().SingleOrDefaultAsync(x =>
            x.Id == postId && x.ChannelId == id && x.DeletedAt == null && !x.IsHidden, ct);
        if (post is null) return NotFound();
        if (await db.Set<ChannelPostReport>().AnyAsync(x => x.PostId == postId && x.ReporterId == actor.Id, ct))
            return Conflict(Orbit.Web.ServerText.Say("أبلغت عن هذا المنشور من قبل.", "You have already reported this post."));
        db.Add(new ChannelPostReport { Id = Guid.NewGuid(), PostId = postId, ReporterId = actor.Id,
            Reason = reason, CreatedAt = DateTimeOffset.UtcNow });
        post.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/posts/{postId:guid}/edit")]
    public async Task<IActionResult> EditPost(Guid id, Guid postId, string kind, string title,
        string body, string version, CancellationToken ct, Guid? topicId = null, string? publishAt = null, bool organize = false)
    {
        if (!User.IsInRole("Teacher")) return Forbid();
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!ValidPost(kind, title, body)) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { CanAuthor: true }) return NotFound();
        var post = await (await EditablePost(id, postId, ct)).SingleOrDefaultAsync(ct);
        if (post is null || !grant.CanEdit(post.AuthorId, actor.Id)) return NotFound();
        if (Convert.ToHexString(post.Version) != version) return Conflict(Orbit.Web.ServerText.Say("تغير المنشور. أعد تحميل الصفحة.", "The post changed. Reload the page."));
        if (post.Kind == "Lesson" && kind != "Lesson" || post.Kind != "Lesson" && kind == "Lesson")
            return BadRequest(Orbit.Web.ServerText.Say("لا يمكن تغيير نوع الدرس بعد نشره.", "A lesson's type cannot be changed after it is published."));
        if (organize && await ClassroomReady(ct))
        {
            if (!await TopicExists(id, topicId, ct)) return BadRequest();
            var setting = await SettingOf(id, postId, ct);
            setting.TopicId = topicId;
            // Only a post that still waits has a publication time to change. "Now" is the button on the card, not an empty field.
            if (setting.PublishAt is not null && !string.IsNullOrWhiteSpace(publishAt))
            {
                if (!AmmanTime.TryReadSchedule(publishAt, DateTimeOffset.UtcNow, out var moved))
                    return this.FieldError("publishAt", Orbit.Web.ServerText.Say("موعد النشر غير صالح.", "The publication time is not valid."));
                setting.PublishAt = moved ?? DateTimeOffset.UtcNow;
            }
        }
        post.Kind = kind; post.Title = title.Trim(); post.Body = body.Trim(); post.UpdatedAt = DateTimeOffset.UtcNow;
        // The video of the post is listed under the title of the post.
        if (await ClassroomReady(ct)) await db.Set<EducationalVideo>().Where(video => video.Id == postId).ExecuteUpdateAsync(video => video.SetProperty(x => x.Title, post.Title), ct);
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Orbit.Web.ServerText.Say("تغير المنشور. أعد تحميل الصفحة.", "The post changed. Reload the page.")); }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/posts/{postId:guid}/delete")]
    public async Task<IActionResult> DeletePost(Guid id, Guid postId, string version, bool confirmed, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!confirmed) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { Writable: true }) return NotFound();
        var post = await (await EditablePost(id, postId, ct)).SingleOrDefaultAsync(ct);
        if (post is null || !grant.CanRemove(post.AuthorId, actor.Id)) return NotFound();
        if (Convert.ToHexString(post.Version) != version) return Conflict();
        post.DeletedAt = DateTimeOffset.UtcNow; post.UpdatedAt = post.DeletedAt.Value;
        var hadVideo = await ClassroomReady(ct) && await channelVideos.RemoveAsync(postId, ct);
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        if (hadVideo) films.Delete(postId);
        return RedirectToAction(nameof(Details), new { id });
    }

    private bool ValidPost(string kind, string title, string body)
    {
        if (kind is not ("Post" or "Announcement" or "Lesson")) ModelState.AddModelError(nameof(kind), FormValidation.Select);
        var validTitle = FormValidation.CheckText(ModelState, nameof(title), title, 160);
        var validBody = FormValidation.CheckText(ModelState, nameof(body), body, 10000);
        return kind is "Post" or "Announcement" or "Lesson" && validTitle && validBody;
    }

    public sealed record ChannelFileItem(Guid Id, Guid PostId, string Name, int Size, string ContentType);
    public sealed record ChannelPage(ChannelGrant Grant, IReadOnlyList<ChannelPost> Posts,
        IReadOnlyList<ChannelComment> Comments, IReadOnlyList<ChannelPostLike> Likes,
        IReadOnlyList<ChannelFileItem> Files, IReadOnlyDictionary<Guid, string> Authors, Guid ActorId, ChannelInfo Info)
    {
        public IReadOnlySet<Guid> Meetings { get; init; } = new HashSet<Guid>();
        /// <summary>The video of each post that has one, under the Id of the post.</summary>
        public IReadOnlyDictionary<Guid, EducationalVideo> Videos { get; init; } = new Dictionary<Guid, EducationalVideo>();
        /// <summary>Videos of this channel without a post. They stand in the feed as cards of their own.</summary>
        public IReadOnlyList<VideoCard> VideosAlone { get; init; } = [];
        /// <summary>What the dialogs need to offer a video. Null for a reader who cannot attach one.</summary>
        public PostVideoForm? VideoForm { get; init; }
        /// <summary>The reader is a student who may read this public channel but has not joined it, so likes and comments are still closed.</summary>
        public bool CanJoin { get; init; }
        /// <summary>Units, pins and waiting posts. Null while the classroom tables do not exist.</summary>
        public ClassroomFacts? Room { get; init; }
    }

    /// <summary>Display-only channel facts. MaxFileBytes and MaxFiles mirror the server upload limits so the picker can warn early.</summary>
    public sealed record ChannelInfo(ChannelHeader Header, string ActorName, int MaxFiles, int MaxFileBytes);
    public sealed record JoinPageModel(Guid Id, string Name, bool Private);
}
