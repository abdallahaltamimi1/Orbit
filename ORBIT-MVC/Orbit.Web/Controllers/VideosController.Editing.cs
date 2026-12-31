using System.Data;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

/// <summary>Adding, changing, publishing and removing a video. Only its own teacher can do any of these.</summary>
public sealed partial class VideosController
{
    private static readonly JsonSerializerOptions TagJson = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    private Task<EducationalVideo?> Own(Guid id, OrbitUser actor, CancellationToken ct) =>
        db.Set<EducationalVideo>().SingleOrDefaultAsync(video => video.Id == id && video.OwnerUserId == actor.Id && video.Status != "Removed", ct);

    /// <summary>The inside of the dialog. Opened from a channel it already knows the subject, the grade and the channel.</summary>
    [Authorize(Roles = "Teacher")]
    [HttpGet("editor")]
    public async Task<IActionResult> Editor(Guid? id, Guid? channelId, CancellationToken ct)
    {
        if (await Actor(ct) is not { } actor) return NotFound();
        var video = id is { } own ? await Own(own, actor, ct) : null;
        if (id is not null && video is null) return NotFound();
        var mine = await reading.TeacherChannelsAsync(actor.Id, ct);
        var channels = await db.Set<EducationalChannel>().AsNoTracking().Where(channel => mine.Contains(channel.Id)).ToListAsync(ct);
        var links = video is null ? [] : await db.Set<EducationalVideoChannel>().AsNoTracking().Where(link => link.VideoId == video.Id).ToListAsync(ct);
        var from = channels.SingleOrDefault(channel => channel.Id == channelId);
        var (subject, grade) = from is not null ? await CurriculumPlaces.OfChannelAsync(db, from, ct) : default;
        var plan = await entitlements.PersonalTeacher(actor.Id, clock.UtcNow, ct);
        var storage = await entitlements.StorageStatusAsync("Teacher", actor.Id, clock.UtcNow, ct);
        return PartialView("_Editor", new VideoEditor(video, await Subjects(ct),
            [.. channels.Select(channel => new VideoChannel(channel.Id, Arabic ? channel.NameAr ?? channel.NameEn : channel.NameEn)).OrderBy(channel => channel.Name, StringComparer.CurrentCulture)],
            video is not null ? [.. links.Select(link => link.ChannelId)] : from is not null ? [from.Id] : [],
            video is null ? [] : await FilesOf(video.Id, ct), plan?.Allows(SubscriptionFeature.Publishing) == true,
            video?.SubjectId ?? subject, video?.GradeLevel ?? grade,
            from is null ? null : await ChannelOutline.ReadAsync(db, from.Id, true, ct), links.SingleOrDefault(link => link.ChannelId == channelId)?.TopicId,
            fileLimits.Value.FileCount, fileLimits.Value.FileBytes, videoLimits.Value.FileBytes, Math.Max(0, storage.LimitBytes - storage.UsedBytes)));
    }

    /// <summary>The units and lessons of a subject and grade, so the form can offer them.</summary>
    [Authorize(Roles = "Teacher")]
    [HttpGet("places")]
    public async Task<IActionResult> Places(Guid subjectId, int grade, CancellationToken ct)
    {
        if (await Actor(ct) is null) return NotFound();
        var code = await db.Set<SubjectCatalogEntry>().Where(row => row.Id == subjectId).Select(row => row.Code).SingleOrDefaultAsync(ct);
        return Ok(code is null || grade is < 1 or > 12 ? [] : await CurriculumPlaces.ReadAsync(db, code, grade, Arabic, ct));
    }

    [Authorize(Roles = "Teacher")]
    [HttpPost("")]
    [ServiceFilter(typeof(VideoRequestLimit), Order = 900)]
    public Task<IActionResult> Create([FromForm] VideoInput input, CancellationToken ct) => Save(null, input, ct);

    [Authorize(Roles = "Teacher")]
    [HttpPost("{id:guid}")]
    [ServiceFilter(typeof(VideoRequestLimit), Order = 900)]
    public Task<IActionResult> Update(Guid id, [FromForm] VideoInput input, CancellationToken ct) => Save(id, input, ct);

    private async Task<IActionResult> Save(Guid? id, VideoInput input, CancellationToken ct)
    {
        if (await Actor(ct) is not { } actor) return NotFound();
        if (await entitlements.PersonalTeacher(actor.Id, clock.UtcNow, ct) is not { } plan) return Refuse(403, "اشتراكك لا يسمح بإضافة فيديوهات الآن.", "Your plan does not allow videos right now.");
        var now = clock.UtcNow;

        // 1. The details. Everything is checked before anything is stored.
        var title = input.Title?.Trim();
        if (!ModelState.IsValid || string.IsNullOrEmpty(title) || input.Grade is not (>= 1 and <= 12) || input.Language is not ("ar" or "en") ||
            input.Visibility is not ("Channels" or "Platform") || input.Operation is not ("draft" or "publish") || !AmmanTime.TryReadSchedule(input.PublishAt, now, out var publishAt) ||
            input.SubjectId is not { } subjectId || !await db.Set<SubjectCatalogEntry>().AnyAsync(row => row.Id == subjectId && row.IsActive, ct))
            return Refuse(400, "أكمل العنوان والمادة والصف، وتأكد من وقت النشر.", "Complete the title, subject and grade, and check the publication time.");
        if (AssignmentQuestions.FromForm(input.QuestionsJson) is not { } questions || !VideoFormat.CanCheck(questions))
            return Refuse(400, "أحد أسئلة التدريب غير مكتمل.", "One of the practice questions is not complete.");
        if (input.Visibility == "Platform" && !plan.Allows(SubscriptionFeature.Publishing))
            return Refuse(403, "باقتك لا تشمل النشر لكل المنصة. اختر قنواتك.", "Your plan does not include publishing to the whole platform. Choose your channels.");
        var mine = await reading.TeacherChannelsAsync(actor.Id, ct);
        var chosen = input.ChannelIds.Distinct().ToList();
        if (chosen.Any(channel => !mine.Contains(channel))) return NotFound();
        if (chosen.Count == 0 && input.Visibility == "Channels" && input.Operation == "publish") return Refuse(400, "اختر قناة واحدة على الأقل.", "Choose at least one channel.");
        if (input.TopicId is { } topicId && !await db.Set<ChannelTopic>().AnyAsync(topic => topic.Id == topicId && topic.ChannelId == input.TopicChannelId, ct)) return NotFound();

        // 2. The film: a YouTube id or an uploaded file. It cannot be exchanged later, because students may already have worked with it.
        var video = id is { } existing ? await Own(existing, actor, ct) : null;
        if (id is not null && video is null) return NotFound();
        if (video is not null && Convert.ToHexString(video.Version) != input.Version) return Refuse(409, "تغيّر الفيديو. أعد تحميل الصفحة.", "The video changed. Reload the page.");
        string? youTubeId = null, filmType = null;
        if (video is null && input.Source == "YouTube")
        {
            youTubeId = VideoFormat.YouTubeId(input.YouTubeUrl);
            if (youTubeId is null) return Refuse(400, "هذا ليس رابط فيديو من YouTube.", "This is not a link to a YouTube video.");
        }
        else if (video is null)
        {
            if (input.Source != "Upload" || input.Video is null) return Refuse(400, "اختر ملف الفيديو أو ألصق رابط YouTube.", "Choose a video file or paste a YouTube link.");
            var check = await films.CheckAsync(input.Video, ct);
            if (check.Type is null) return Refuse(400, check.Refusal!, check.Refusal!);
            filmType = check.Type;
        }

        // 3. The attached files.
        var limits = fileLimits.Value;
        var kept = video is null ? 0 : await db.Set<EducationalVideoFile>().CountAsync(file => file.VideoId == video.Id && !input.RemoveFiles.Contains(file.Id), ct);
        if (kept + input.Files.Count > limits.FileCount) return Refuse(400, $"يمكن إرفاق {limits.FileCount} ملفات فقط.", $"Only {limits.FileCount} files can be attached.");
        var added = new List<SubmissionAttachment>();
        foreach (var file in input.Files)
        {
            if (await SubmissionUploads.Read(file, limits, ct) is not { } read) return Refuse(400, "أحد الملفات المرفقة غير مدعوم أو كبير جدًا.", "One of the attached files is not supported or is too large.");
            added.Add(read);
        }

        var isNew = video is null;
        var bytes = (isNew ? input.Video?.Length ?? 0 : 0) + added.Sum(file => (long)file.Size);
        video ??= new EducationalVideo { Id = Guid.NewGuid(), OwnerUserId = actor.Id, CreatedAt = now, Source = youTubeId is null ? "Upload" : "YouTube", YouTubeId = youTubeId, ContentType = filmType, Size = youTubeId is null ? input.Video!.Length : 0 };
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            // One save of a teacher at a time, so two uploads together cannot pass the storage limit.
            await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id={actor.Id}").AnyAsync(ct);
            if (!await entitlements.CanUploadFile("Teacher", actor.Id, bytes, now, ct))
                return Refuse(400, "لا توجد مساحة كافية في باقتك لهذا الفيديو.", "Your plan does not have enough storage for this video.");
            if (isNew && filmType is not null) await films.SaveAsync(video.Id, filmType, input.Video!, ct);
            if (video.Source == "Upload" && await films.SaveThumbnailAsync(video.Id, input.Thumbnail, ct)) video.HasThumbnail = true;
            (video.Title, video.Description, video.SubjectId, video.GradeLevel, video.Language) = (title, Clean(input.Description), subjectId, (byte)input.Grade.Value, input.Language);
            (video.Unit, video.Lesson, video.Visibility, video.UpdatedAt) = (Clean(input.Unit), Clean(input.Lesson), input.Visibility, now);
            if (input.Seconds is > 0 and < 86400) video.Seconds = input.Seconds;
            video.TagsJson = JsonSerializer.Serialize(VideoFormat.Tags(input.Tags), TagJson);
            video.QuestionsJson = AssignmentQuestions.Write(questions);
            // A published video stays published. A draft waits for its time only when the teacher asked to publish it.
            if (video.Status == "Draft") video.PublishAt = input.Operation == "publish" ? publishAt : null;
            if (isNew) db.Add(video);
            await db.SaveChangesAsync(ct);

            var links = await db.Set<EducationalVideoChannel>().Where(link => link.VideoId == video.Id).ToListAsync(ct);
            // A channel the teacher no longer publishes in is not in the form, so its link is left as it is.
            db.RemoveRange(links.Where(link => mine.Contains(link.ChannelId) && !chosen.Contains(link.ChannelId)));
            var fresh = chosen.Where(channel => links.All(link => link.ChannelId != channel)).Select(channel => new EducationalVideoChannel { VideoId = video.Id, ChannelId = channel }).ToList();
            db.AddRange(fresh);
            if (links.Concat(fresh).SingleOrDefault(link => link.ChannelId == input.TopicChannelId && chosen.Contains(link.ChannelId)) is { } placed) placed.TopicId = input.TopicId;
            await db.Set<EducationalVideoFile>().Where(file => file.VideoId == video.Id && input.RemoveFiles.Contains(file.Id)).ExecuteDeleteAsync(ct);
            db.AddRange(added.Select(file => new EducationalVideoFile { Id = file.Id, VideoId = video.Id, DisplayName = file.DisplayName, ContentType = file.ContentType, Size = file.Size, Content = file.Content, UploadedAt = now }));
            await db.SaveChangesAsync(ct);
            if (video.Status == "Published") await publisher.AnnounceVideoAsync(video, [.. fresh.Select(link => link.ChannelId)], ct);
            await transaction.CommitAsync(ct);
        }
        catch (Exception error)
        {
            // Nothing refers to a new film that was not saved, so its files go again.
            if (isNew) films.Delete(video.Id);
            if (error is DbUpdateConcurrencyException) return Refuse(409, "تغيّر الفيديو. أعد تحميل الصفحة.", "The video changed. Reload the page.");
            throw;
        }
        if (video.Status == "Draft" && input.Operation == "publish" && publishAt is null && !await publisher.PublishVideoAsync(video.Id, ct))
            return Refuse(403, "حُفظ الفيديو كمسودة، لكن لا يمكن نشره الآن. تحقق من باقتك وقنواتك.", "The video was saved as a draft, but it cannot be published now. Check your plan and channels.");
        return Back(video.Id);
    }

    [Authorize(Roles = "Teacher")]
    [HttpPost("{id:guid}/publish")]
    public async Task<IActionResult> Publish(Guid id, CancellationToken ct)
    {
        if (await Actor(ct) is not { } actor || await Own(id, actor, ct) is null) return NotFound();
        return await publisher.PublishVideoAsync(id, ct) ? Back(id)
            : Refuse(409, "تعذّر النشر. اختر قناة وتحقق من باقتك.", "It could not be published. Choose a channel and check your plan.");
    }

    /// <summary>Takes the video away from everyone and deletes its film and files, which frees the storage. The row stays for the assignments that name it.</summary>
    [Authorize(Roles = "Teacher")]
    [HttpPost("{id:guid}/remove")]
    public async Task<IActionResult> Remove(Guid id, bool confirmed, CancellationToken ct)
    {
        if (await Actor(ct) is not { } actor || !confirmed || await Own(id, actor, ct) is null) return NotFound();
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await channelVideos.RemoveAsync(id, ct);
            await transaction.CommitAsync(ct);
        }
        films.Delete(id);
        return Back(null);
    }

    /// <summary>Back to the page the dialog was opened on: the library or the page of the video. A removed video has no page of its own any more.</summary>
    private IActionResult Back(Guid? id)
    {
        if (Uri.TryCreate(Request.Headers.Referer.ToString(), UriKind.Absolute, out var page) && page.Host == Request.Host.Host && Url.IsLocalUrl(page.PathAndQuery) &&
            (page.AbsolutePath.EndsWith("/videos", StringComparison.OrdinalIgnoreCase) || id is not null && page.AbsolutePath.Equals($"/videos/{id}", StringComparison.OrdinalIgnoreCase)))
            return LocalRedirect(page.PathAndQuery);
        return id is null ? LocalRedirect("/videos?mine=true") : RedirectToAction(nameof(Show), new { id });
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    private ContentResult Refuse(int status, string arabic, string english) =>
        new() { StatusCode = status, Content = ServerText.Say(arabic, english), ContentType = "text/plain; charset=utf-8" };
}
