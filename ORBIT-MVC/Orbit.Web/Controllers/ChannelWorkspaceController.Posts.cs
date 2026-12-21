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
        var postIds = posts.Select(x => x.Id).ToArray();
        var comments = await db.Set<ChannelComment>().AsNoTracking().Where(x => postIds.Contains(x.PostId) && x.DeletedAt == null)
            .OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var likes = await db.Set<ChannelPostLike>().AsNoTracking().Where(x => postIds.Contains(x.PostId)).ToListAsync(ct);
        var files = await db.Set<ChannelPostFile>().AsNoTracking().Where(x => postIds.Contains(x.PostId))
            .Select(x => new ChannelFileItem(x.Id, x.PostId, x.DisplayName, x.Size, x.ContentType)).ToListAsync(ct);
        var authorIds = posts.Select(x => x.AuthorId).Concat(comments.Select(x => x.AuthorId)).Distinct().ToArray();
        var authors = await db.Users.AsNoTracking().Where(x => authorIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
        var info = await LoadChannelInfo(grant, actor, ct);
        return View(new ChannelPage(grant, posts, comments, likes, files, authors, actor.Id, info));
    }

    /// <summary>
    /// Read-only facts for the channel header and the "About" panel. The caller has already passed Grant(),
    /// so nothing here widens access: we only show a count of members, never their names.
    /// </summary>
    private async Task<ChannelInfo> LoadChannelInfo(ChannelGrant grant, OrbitUser actor, CancellationToken ct)
    {
        var channel = grant.Channel;
        var useArabic = OrbitCulture.Code == "ar";
        var ownerName = await db.Users.AsNoTracking().Where(x => x.Id == channel.OwnerUserId)
            .Select(x => x.DisplayName).SingleOrDefaultAsync(ct) ?? "";

        string? schoolName = null, yearName = null, subjectName = null;
        int memberCount;
        if (channel.Kind == "School")
        {
            schoolName = await db.Set<School>().AsNoTracking().Where(x => x.Id == channel.SchoolId)
                .Select(x => x.Name).SingleOrDefaultAsync(ct);
            yearName = await db.Set<AcademicYear>().AsNoTracking().Where(x => x.Id == channel.AcademicYearId)
                .Select(x => x.Name).SingleOrDefaultAsync(ct);
            subjectName = await db.Set<SchoolSubject>().AsNoTracking().Where(x => x.Id == channel.SubjectId)
                .Select(x => x.Name).SingleOrDefaultAsync(ct);
            // Members of a school channel are the enrolled students of the sections it targets (the existing access query).
            memberCount = await schoolChannels.StudentChannelSections(null, DateTime.UtcNow, channel.Id)
                .Select(x => x.UserId).Distinct().CountAsync(ct);
        }
        else
        {
            var subject = await db.Set<SubjectCatalogEntry>().AsNoTracking()
                .Where(x => x.Id == channel.StandaloneSubjectId).SingleOrDefaultAsync(ct);
            subjectName = subject is null ? null : useArabic ? subject.NameAr ?? subject.NameEn : subject.NameEn;
            memberCount = await db.Set<ChannelMembership>().CountAsync(x => x.ChannelId == channel.Id &&
                x.Status == "Active" && x.LeftAt == null, ct);
        }

        var canOpenSettings = await CanOpenSettings(grant, actor, ct);
        var limits = uploadOptions.Value;
        // Assignments live on their own existing page; school managers do not use it (same rule as the details page).
        var hasAssignments = channel.Kind == "School" && !User.IsInRole("School");
        return new ChannelInfo(schoolName, yearName, subjectName, ownerName, actor.DisplayName, memberCount,
            hasAssignments, canOpenSettings, limits.FileCount, limits.FileBytes);
    }

    /// <summary>
    /// Same rule as the School Channel settings page (SchoolChannelsController.Details), so the button never leads to an empty page:
    /// the channel must be writable (active channel in an active year) and the user must be either the owning teacher (edit form)
    /// or a school manager for whom at least one teacher can take over the channel (transfer form).
    /// </summary>
    private async Task<bool> CanOpenSettings(ChannelGrant grant, OrbitUser actor, CancellationToken ct)
    {
        if (grant.Channel.Kind != "School" || !grant.Writable) return false;
        if (User.IsInRole("Teacher")) return grant.Channel.OwnerUserId == actor.Id;
        if (User.IsInRole("School") && grant.CanModerate)
            return (await schoolChannels.TransferCandidates(grant.Channel.Id, ct)).Count > 0;
        return false;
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
    [ServiceFilter(typeof(SubmissionRequestLimit), Order = 900)]
    public async Task<IActionResult> CreatePost(Guid id, string kind, string title, string body,
        List<IFormFile>? files, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!ValidPost(kind, title, body)) return BadRequest(Orbit.Web.ServerText.Say("بيانات المنشور غير صالحة.", "The post details are not valid."));
        if (kind == "Lesson" && await db.Database.SqlQueryRaw<int>("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
                WHERE MigrationId = N'20261201211321_LessonChannelPublication') THEN 1 ELSE 0 END AS [Value]
            """).SingleAsync(ct) != 1) return StatusCode(503, Orbit.Web.ServerText.Say("نشر الدروس غير متاح حتى تكتمل ترقية القاعدة.", "Publishing lessons is not available until the database update is complete."));
        files ??= [];
        var uploads = await ReadFiles(files, ct);
        if (uploads is null) return BadRequest(Orbit.Web.ServerText.Say("نوع المرفق أو حجمه غير صالح.", "The attachment type or size is not valid."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { CanPost: true, Writable: true }) return NotFound();
        var storageOwnerKind = grant.Channel.Kind == "School" ? "School" : "Teacher";
        var storageOwnerId = grant.Channel.SchoolId ?? actor.Id;
        if (uploads.Count > 0 && !await entitlements.CanUploadFile(storageOwnerKind, storageOwnerId,
            uploads.Sum(file => (long)file.Size), DateTimeOffset.UtcNow, ct))
            return BadRequest(Orbit.Web.ServerText.Say("تجاوزت مساحة التخزين المتاحة.", "The available storage was exceeded."));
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
            Kind = kind, Title = title.Trim(), Body = body.Trim(), CreatedAt = now, UpdatedAt = now };
        if (kind == "Lesson")
            await entitlements.RecordPublication(grant.Channel.Kind == "School" ? "School" : "Teacher",
                grant.Channel.SchoolId ?? actor.Id, actor.Id, SubscriptionResourceKind.Lesson, post.Id, now, ct);
        db.Add(post);
        db.AddRange(uploads.Select(file => new ChannelPostFile { Id = file.Id, PostId = post.Id,
            DisplayName = file.DisplayName, ContentType = file.ContentType, Size = file.Size,
            Content = file.Content, UploadedAt = now }));
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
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
        string body, string version, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!ValidPost(kind, title, body)) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { Writable: true }) return NotFound();
        var post = await db.Set<ChannelPost>().SingleOrDefaultAsync(x => x.Id == postId &&
            x.ChannelId == id && x.DeletedAt == null && !x.IsHidden, ct);
        if (post is null || (post.AuthorId != actor.Id && !grant.CanModerate)) return NotFound();
        if (Convert.ToHexString(post.Version) != version) return Conflict(Orbit.Web.ServerText.Say("تغير المنشور. أعد تحميل الصفحة.", "The post changed. Reload the page."));
        if (post.Kind == "Lesson" && kind != "Lesson" || post.Kind != "Lesson" && kind == "Lesson")
            return BadRequest(Orbit.Web.ServerText.Say("لا يمكن تغيير نوع الدرس بعد نشره.", "A lesson's type cannot be changed after it is published."));
        post.Kind = kind; post.Title = title.Trim(); post.Body = body.Trim(); post.UpdatedAt = DateTimeOffset.UtcNow;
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
        var post = await db.Set<ChannelPost>().SingleOrDefaultAsync(x => x.Id == postId &&
            x.ChannelId == id && x.DeletedAt == null && !x.IsHidden, ct);
        if (post is null || (post.AuthorId != actor.Id && !grant.CanModerate)) return NotFound();
        if (Convert.ToHexString(post.Version) != version) return Conflict();
        post.DeletedAt = DateTimeOffset.UtcNow; post.UpdatedAt = post.DeletedAt.Value;
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return RedirectToAction(nameof(Details), new { id });
    }

    private static bool ValidPost(string kind, string title, string body) =>
        kind is "Post" or "Announcement" or "Lesson" && !string.IsNullOrWhiteSpace(title) && title.Trim().Length <= 160 &&
        !string.IsNullOrWhiteSpace(body) && body.Trim().Length <= 10000;

    public sealed record ChannelFileItem(Guid Id, Guid PostId, string Name, int Size, string ContentType);
    public sealed record ChannelPage(ChannelGrant Grant, IReadOnlyList<ChannelPost> Posts,
        IReadOnlyList<ChannelComment> Comments, IReadOnlyList<ChannelPostLike> Likes,
        IReadOnlyList<ChannelFileItem> Files, IReadOnlyDictionary<Guid, string> Authors, Guid ActorId, ChannelInfo Info);

    /// <summary>Display-only channel facts. MaxFileBytes and MaxFiles mirror the server upload limits so the picker can warn early.</summary>
    public sealed record ChannelInfo(string? SchoolName, string? YearName, string? SubjectName, string OwnerName,
        string ActorName, int MemberCount, bool HasAssignments, bool CanOpenSettings, int MaxFiles, int MaxFileBytes);
    public sealed record JoinPageModel(Guid Id, string Name, bool Private);
}
