using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Text;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

/// <summary>The digital classroom of a channel: units and topics, pinned and scheduled posts, the Members tab, and the search.</summary>
public sealed partial class ChannelWorkspaceController
{
    private const int MaxTopics = 80, MaxPins = 5, MaxHits = 20;

    private Task<bool> ClassroomReady(CancellationToken ct) => ClassroomAvailability.IsReadyAsync(db, ct);

    private async Task<ClassroomFacts?> LoadClassroom(ChannelGrant grant, CancellationToken ct)
    {
        if (!await ClassroomReady(ct)) return null;
        var id = grant.Channel.Id;
        var manages = grant is { CanPost: true, Writable: true };
        var settings = await db.Set<ChannelPostSetting>().AsNoTracking().Where(row => row.ChannelId == id).ToDictionaryAsync(row => row.PostId, ct);
        // Waiting posts are shown only to the people who may publish in the channel.
        var waitingIds = grant.CanPost ? settings.Values.Where(row => row.PublishAt is not null).Select(row => row.PostId).ToArray() : [];
        var waiting = waitingIds.Length == 0 ? [] : await db.Set<ChannelPost>().AsNoTracking()
            .Where(post => waitingIds.Contains(post.Id) && post.IsHidden && post.DeletedAt == null).ToListAsync(ct);
        return new(await ChannelOutline.ReadAsync(db, id, manages, ct), settings, [.. waiting.OrderBy(post => settings[post.Id].PublishAt)]);
    }

    /// <summary>A post its teacher may still change: a visible one, or one that waits for its publication time. A post hidden by moderation is neither.</summary>
    private async Task<IQueryable<ChannelPost>> EditablePost(Guid channelId, Guid postId, CancellationToken ct)
    {
        var posts = db.Set<ChannelPost>().Where(x => x.Id == postId && x.ChannelId == channelId && x.DeletedAt == null);
        return await ClassroomReady(ct)
            ? posts.Where(x => !x.IsHidden || db.Set<ChannelPostSetting>().Any(row => row.PostId == x.Id && row.PublishAt != null))
            : posts.Where(x => !x.IsHidden);
    }

    private async Task<ChannelPostSetting> SettingOf(Guid channelId, Guid postId, CancellationToken ct)
    {
        var setting = await db.Set<ChannelPostSetting>().SingleOrDefaultAsync(row => row.PostId == postId, ct);
        if (setting is null) db.Add(setting = new ChannelPostSetting { PostId = postId, ChannelId = channelId });
        return setting;
    }

    private async Task<bool> TopicExists(Guid channelId, Guid? topicId, CancellationToken ct) =>
        topicId is null || await db.Set<ChannelTopic>().AnyAsync(topic => topic.Id == topicId && topic.ChannelId == channelId, ct);

    /// <summary>Only pinning and removing video also allow the channel's moderator.</summary>
    private async Task<IActionResult> Manage(Guid id, Func<ChannelGrant, OrbitUser, Task<IActionResult?>> change, CancellationToken ct,
        bool allowModeration = false)
    {
        if (!allowModeration && !User.IsInRole("Teacher")) return Forbid();
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct) || !await ClassroomReady(ct)) return StatusCode(503);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { Writable: true } || !(grant.CanPost || allowModeration && grant.CanModerate)) return NotFound();
        if (await change(grant, actor) is { } refused) return refused;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Back(id);
    }

    /// <summary>Back to the tab the form was sent from. Only pages of this same channel are accepted.</summary>
    private IActionResult Back(Guid id)
    {
        var from = Request.Headers.Referer.ToString();
        if (Uri.TryCreate(from, UriKind.Absolute, out var page) && page.Host == Request.Host.Host && page.AbsolutePath.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase) &&
            Url.IsLocalUrl(page.PathAndQuery)) return LocalRedirect(page.PathAndQuery);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/topics")]
    public Task<IActionResult> AddTopic(Guid id, string? title, Guid? parentId, CancellationToken ct) => Manage(id, async (_, _) =>
    {
        title = title?.Trim();
        if (title is not { Length: >= 1 and <= 120 }) return BadRequest(ServerText.Say("اكتب اسمًا حتى 120 حرفًا.", "Enter a name of up to 120 characters."));
        var topics = await db.Set<ChannelTopic>().Where(topic => topic.ChannelId == id).ToListAsync(ct);
        // Two levels only: a topic belongs to a unit, and a unit belongs to nothing.
        if (parentId is not null && !topics.Any(topic => topic.Id == parentId && topic.ParentId is null)) return BadRequest();
        if (topics.Count >= MaxTopics) return BadRequest(ServerText.Say("وصلت القناة إلى أكبر عدد من الوحدات والمواضيع.", "The channel has the largest number of units and topics allowed."));
        if (topics.Any(topic => topic.ParentId == parentId && string.Equals(topic.Title, title, StringComparison.OrdinalIgnoreCase)))
            return Conflict(ServerText.Say("هذا الاسم موجود بالفعل.", "This name already exists."));
        db.Add(new ChannelTopic
        {
            Id = Guid.NewGuid(), ChannelId = id, ParentId = parentId, Title = title, CreatedAt = DateTimeOffset.UtcNow,
            Position = topics.Where(topic => topic.ParentId == parentId).Select(topic => topic.Position).DefaultIfEmpty(0).Max() + 1
        });
        return null;
    }, ct);

    /// <summary>Renames, moves up or deletes a unit or a topic. Deleting one keeps everything that was in it: those items only lose their unit.</summary>
    [HttpPost("{id:guid}/topics/{topicId:guid}")]
    public Task<IActionResult> ChangeTopic(Guid id, Guid topicId, string? operation, string? title, CancellationToken ct) => Manage(id, async (_, _) =>
    {
        var topics = await db.Set<ChannelTopic>().Where(topic => topic.ChannelId == id).OrderBy(topic => topic.Position).ThenBy(topic => topic.CreatedAt).ToListAsync(ct);
        var topic = topics.SingleOrDefault(row => row.Id == topicId);
        if (topic is null) return NotFound();
        switch (operation)
        {
            case "rename":
                title = title?.Trim();
                if (title is not { Length: >= 1 and <= 120 }) return BadRequest(ServerText.Say("اكتب اسمًا حتى 120 حرفًا.", "Enter a name of up to 120 characters."));
                topic.Title = title;
                return null;
            case "up":
                var siblings = topics.Where(row => row.ParentId == topic.ParentId).ToList();
                var at = siblings.IndexOf(topic);
                if (at > 0) (siblings[at - 1], siblings[at]) = (siblings[at], siblings[at - 1]);
                for (var i = 0; i < siblings.Count; i++) siblings[i].Position = i + 1;
                return null;
            case "delete":
                var gone = topics.Where(row => row.Id == topicId || row.ParentId == topicId).ToList();
                var ids = gone.Select(row => (Guid?)row.Id).ToArray();
                await db.Set<ChannelPostSetting>().Where(row => ids.Contains(row.TopicId)).ExecuteUpdateAsync(row => row.SetProperty(x => x.TopicId, (Guid?)null), ct);
                await db.Set<AssignmentSetting>().Where(row => ids.Contains(row.TopicId)).ExecuteUpdateAsync(row => row.SetProperty(x => x.TopicId, (Guid?)null), ct);
                await db.Set<EducationalVideoChannel>().Where(row => ids.Contains(row.TopicId)).ExecuteUpdateAsync(row => row.SetProperty(x => x.TopicId, (Guid?)null), ct);
                // The topics inside a unit go before the unit itself.
                db.RemoveRange(gone.Where(row => row.ParentId is not null));
                await db.SaveChangesAsync(ct);
                db.RemoveRange(gone.Where(row => row.ParentId is null));
                return null;
            default: return BadRequest();
        }
    }, ct);

    [HttpPost("{id:guid}/posts/{postId:guid}/pin")]
    public Task<IActionResult> Pin(Guid id, Guid postId, bool pinned, CancellationToken ct) => Manage(id, async (_, _) =>
    {
        if (!await OpenPost(id, postId).AnyAsync(ct)) return NotFound();
        if (pinned && await db.Set<ChannelPostSetting>().CountAsync(row => row.ChannelId == id && row.PinnedAt != null && row.PostId != postId &&
                db.Set<ChannelPost>().Any(post => post.Id == row.PostId && post.DeletedAt == null && !post.IsHidden), ct) >= MaxPins)
            return BadRequest(ServerText.Say($"يمكن تثبيت {MaxPins} منشورات فقط. ألغِ تثبيت أحدها أولًا.", $"Only {MaxPins} posts can be pinned. Unpin one first."));
        (await SettingOf(id, postId, ct)).PinnedAt = pinned ? DateTimeOffset.UtcNow : null;
        return null;
    }, ct, allowModeration: true);

    /// <summary>Publishes a waiting post now instead of at its time.</summary>
    [HttpPost("{id:guid}/posts/{postId:guid}/publish")]
    public async Task<IActionResult> PublishNow(Guid id, Guid postId, [FromServices] ClassroomPublisher publisher, CancellationToken ct)
    {
        if (!User.IsInRole("Teacher")) return Forbid();
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct) || !await ClassroomReady(ct)) return StatusCode(503);
        if (await Grant(id, actor, ct) is not { CanPost: true, Writable: true } grant) return NotFound();
        if (!await db.Set<ChannelPost>().AnyAsync(post => post.Id == postId && post.ChannelId == id && post.AuthorId == actor.Id, ct)) return NotFound();
        return await publisher.PublishPostAsync(postId, ct) ? RedirectToAction(nameof(Details), new { id })
            : Conflict(ServerText.Say("تعذّر النشر. تحقق من صلاحيات النشر وباقتك.", "It could not be published. Check your publishing permission and plan."));
    }

    /// <summary>
    /// The members of a channel. The teacher and the managers of the school see the names, as they do in their other lists. A student sees the
    /// teacher and how many students there are, never the names of other students.
    /// </summary>
    [HttpGet("{id:guid}/members")]
    public async Task<IActionResult> Members(Guid id, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (await Grant(id, actor, ct) is not { } grant) return NotFound();
        var header = await ChannelHeader.ReadAsync(db, schoolChannels, grant.Channel, User, actor.Id, ct);
        return View(new ChannelMembersPage(header, grant.CanPost || grant.CanModerate ? await StudentsOf(grant.Channel, ct) : null, !grant.Writable));
    }

    private async Task<List<ChannelMember>> StudentsOf(EducationalChannel channel, CancellationToken ct)
    {
        if (channel.Kind == "Independent")
            return await (from member in db.Set<ChannelMembership>().AsNoTracking()
                          join account in db.Users.AsNoTracking() on member.UserId equals account.Id
                          where member.ChannelId == channel.Id && member.Status == "Active" && member.LeftAt == null
                          orderby account.DisplayName
                          select new ChannelMember(account.DisplayName, null, member.JoinedAt)).ToListAsync(ct);
        var placed = await schoolChannels.StudentChannelSections(null, DateTime.UtcNow, channel.Id).ToListAsync(ct);
        var userIds = placed.Select(row => row.UserId).Distinct().ToArray();
        var sectionIds = placed.Select(row => row.SectionId).Distinct().ToArray();
        var names = await db.Users.AsNoTracking().Where(account => userIds.Contains(account.Id)).ToDictionaryAsync(account => account.Id, account => account.DisplayName, ct);
        var classes = await (from section in db.Set<Section>().AsNoTracking()
                             join grade in db.Set<Grade>().AsNoTracking() on section.GradeId equals grade.Id
                             where sectionIds.Contains(section.Id)
                             select new { section.Id, Name = grade.Name + " · " + section.Name }).ToDictionaryAsync(row => row.Id, row => row.Name, ct);
        return [.. placed.Where(row => names.ContainsKey(row.UserId)).DistinctBy(row => row.UserId)
            .Select(row => new ChannelMember(names[row.UserId], classes.GetValueOrDefault(row.SectionId), null))
            .OrderBy(member => member.Class, StringComparer.CurrentCulture).ThenBy(member => member.Name, StringComparer.CurrentCulture)];
    }

    /// <summary>
    /// Finds posts, lessons, files, videos and assignments of one channel by their words. Spelling variants of Arabic letters count as the same.
    /// Only what the reader sees on the tabs of the channel is searched.
    /// </summary>
    [HttpGet("{id:guid}/search")]
    public async Task<IActionResult> Search(Guid id, string? q, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (await Grant(id, actor, ct) is not { } grant) return NotFound();
        q = q?.Trim();
        if (q is not { Length: >= 2 and <= 100 }) return PartialView("_Search", new ChannelSearchPage(q ?? "", []));
        var words = ArabicText.Normalize(q).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Matches(params string?[] texts)
        {
            var text = ArabicText.Normalize(string.Join(' ', texts));
            return words.All(text.Contains);
        }
        var hits = new List<ChannelSearchHit>();
        var page = $"/channel-workspace/{id}";

        var posts = await db.Set<ChannelPost>().AsNoTracking().Where(post => post.ChannelId == id && post.DeletedAt == null && !post.IsHidden)
            .OrderByDescending(post => post.CreatedAt).Take(1000).ToListAsync(ct);
        string Anchor(ChannelPost post) => $"{page}{(post.Kind == "Lesson" ? "?show=Lesson" : "")}#post-{post.Id}";
        hits.AddRange(posts.Where(post => Matches(post.Title, post.Body)).Select(post => new ChannelSearchHit(post.Kind, post.Title, Extract(post.Body), Anchor(post))));

        var postsById = posts.ToDictionary(post => post.Id);
        var files = await db.Set<ChannelPostFile>().AsNoTracking().Where(file => db.Set<ChannelPost>().Any(post => post.Id == file.PostId && post.ChannelId == id && post.DeletedAt == null && !post.IsHidden))
            .Select(file => new { file.PostId, file.DisplayName }).ToListAsync(ct);
        hits.AddRange(files.Where(file => postsById.ContainsKey(file.PostId) && Matches(file.DisplayName))
            .Select(file => new ChannelSearchHit("File", file.DisplayName, postsById[file.PostId].Title, Anchor(postsById[file.PostId]))));

        if (await ClassroomReady(ct))
        {
            // The video of a post is found through its post, which has the same title. Here come the videos without a post.
            hits.AddRange((await LoadVideos(id, [], actor, ct)).Alone.Select(card => card.Video).Where(video => video.Status == "Published" && Matches(video.Title, video.Description, video.Unit, video.Lesson, video.TagsJson))
                .Select(video => new ChannelSearchHit("Video", video.Title, Extract(video.Description ?? ""), $"{page}#post-{video.Id}")));
        }

        if (grant.Channel.Kind == "School" && !User.IsInRole("School"))
        {
            var assignments = db.Set<EducationalAssignment>().AsNoTracking().Where(row => row.ChannelId == id);
            if (!grant.CanPost)
            {
                // The same rule as the assignments page: published, and addressed to the class of the student.
                var sections = await schoolChannels.StudentChannelSections(actor.Id, DateTime.UtcNow, id).Select(row => row.SectionId).ToListAsync(ct);
                assignments = assignments.Where(row => row.Status == "Published" && db.Set<AssignmentSection>().Any(target => target.AssignmentId == row.Id && sections.Contains(target.SectionId)));
            }
            hits.AddRange((await assignments.ToListAsync(ct)).Where(row => Matches(row.Title, row.Instructions))
                .Select(row => new ChannelSearchHit("Assignment", row.Title, Extract(row.Instructions), $"/school-channels/{id}/assignments/{row.Id}{(grant.CanPost ? "" : "/submission")}")));
        }
        // A match in the title comes before a match in the text.
        return PartialView("_Search", new ChannelSearchPage(q, [.. hits.OrderByDescending(hit => Matches(hit.Title)).Take(MaxHits)]));
    }

    private static string Extract(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= 110 ? line : line[..110].TrimEnd() + "…";
    }
}
