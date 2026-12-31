using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Routing;

namespace Orbit.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin/moderation")]
public sealed class AdminModerationController(OrbitIdentityContext db, UserManager<OrbitUser> users) : Controller
{
    private async Task<Guid?> AdminId(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return null;
        return await (from account in db.Users.AsNoTracking()
                      join link in db.UserRoles.AsNoTracking() on account.Id equals link.UserId
                      join role in db.Roles.AsNoTracking() on link.RoleId equals role.Id
                      where account.Id == id && account.AccountStatus == "Active" && !account.MustChangePassword &&
                            role.NormalizedName == "ADMIN"
                      select account.Id).AnyAsync(ct) ? id : null;
    }

    private IQueryable<PostRow> ReportedPosts() =>
        from post in db.Set<ChannelPost>().AsNoTracking()
        join channel in db.Set<EducationalChannel>().AsNoTracking() on post.ChannelId equals channel.Id
        join author in db.Users.AsNoTracking() on post.AuthorId equals author.Id
        where db.Set<ChannelPostReport>().Any(report => report.PostId == post.Id)
        select new PostRow
        {
            Id = post.Id, ChannelId = post.ChannelId, SchoolId = channel.SchoolId, Title = post.Title,
            Channel = channel.NameAr ?? channel.NameEn, Author = author.DisplayName, Hidden = post.IsHidden,
            Deleted = post.DeletedAt != null,
            Reports = db.Set<ChannelPostReport>().Count(report => report.PostId == post.Id),
            PendingReports = db.Set<ChannelPostReport>().Count(report => report.PostId == post.Id && report.ResolvedAt == null),
            CreatedAt = post.CreatedAt
        };

    [HttpGet("")]
    public async Task<IActionResult> Index(string? search, string? state, int page = 1, string? tab = null, CancellationToken ct = default)
    {
        if (await AdminId(ct) is null) return Forbid();
        if (tab is not (null or "posts" or "exchange") || search?.Length > 100 || state is not (null or "Pending" or "Dismissed" or "Hidden") || page is < 1 or > 100000)
            return BadRequest();
        var query = ReportedPosts();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.Title.Contains(term) || x.Channel.Contains(term));
        }
        if (state == "Hidden") query = query.Where(x => x.Hidden);
        if (state == "Pending") query = query.Where(x => !x.Hidden && x.PendingReports > 0 && !x.Deleted);
        if (state == "Dismissed") query = query.Where(x => !x.Hidden && x.PendingReports == 0);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((page - 1) * 20).Take(20).ToListAsync(ct);
        var all = ReportedPosts();
        var counts = new Summary(await all.CountAsync(ct),
            await all.CountAsync(x => !x.Hidden && x.PendingReports > 0 && !x.Deleted, ct),
            await all.CountAsync(x => !x.Hidden && x.PendingReports == 0, ct),
            await all.CountAsync(x => x.Hidden, ct));
        var exchangePending = await db.Set<ExchangeReport>().AsNoTracking().CountAsync(x => x.ResolvedAt == null, ct);
        var exchange = tab == "exchange" ? await ExchangeModerationController.ReportsAsync(db, ct) : null;
        return View(new Directory(rows, counts, search, state, page, total, exchangePending, exchange));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        if (await AdminId(ct) is null) return Forbid();
        var post = await ReportedPosts().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (post is null) return NotFound();
        var content = await db.Set<ChannelPost>().AsNoTracking().SingleAsync(x => x.Id == id, ct);
        var school = post.SchoolId is Guid schoolId ? await db.Set<Orbit.Web.Data.School>().AsNoTracking()
            .Where(x => x.Id == schoolId).Select(x => x.Name).SingleOrDefaultAsync(ct) : null;
        var reports = await (from report in db.Set<ChannelPostReport>().AsNoTracking()
                             join reporter in db.Users.AsNoTracking() on report.ReporterId equals reporter.Id
                             where report.PostId == id
                             orderby report.CreatedAt descending
                             select new ReportRow(reporter.DisplayName, report.Reason, report.CreatedAt, report.ResolvedAt))
            .ToListAsync(ct);
        var history = await (from audit in db.Set<AdminModerationAudit>().AsNoTracking()
                             join admin in db.Users.AsNoTracking() on audit.AdminId equals admin.Id
                             where audit.PostId == id
                             orderby audit.OccurredAt descending, audit.Id descending
                             select new HistoryRow(admin.DisplayName, audit.Action, audit.Reason, audit.PreviousState,
                                 audit.NewState, audit.OccurredAt)).ToListAsync(ct);
        var files = await db.Set<ChannelPostFile>().AsNoTracking().Where(x => x.PostId == id)
            .Select(x => new FileRow(x.Id, x.DisplayName, x.Size)).ToListAsync(ct);
        return View(new Detail(post, content.Body, school, reports, history, files,
            Convert.ToHexString(content.Version)) { Video = await VideoOf(id, ct) });
    }

    /// <summary>The video that came with the post. It has the Id of the post.</summary>
    private async Task<EducationalVideo?> VideoOf(Guid postId, CancellationToken ct) => !await ClassroomAvailability.IsReadyAsync(db, ct) ? null
        : await db.Set<EducationalVideo>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == postId && x.Status == "Published", ct);

    /// <summary>The film of a reported post, so that a report about the video can be judged.</summary>
    [HttpGet("{id:guid}/video")]
    public async Task<IActionResult> Video(Guid id, [FromServices] VideoFiles films, CancellationToken ct)
    {
        if (await AdminId(ct) is null) return Forbid();
        if (!await db.Set<ChannelPostReport>().AnyAsync(x => x.PostId == id, ct) || await VideoOf(id, ct) is not { ContentType: { } type }) return NotFound();
        var path = films.VideoPath(id, type);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return System.IO.File.Exists(path) ? File(VideoFiles.Open(path), type, enableRangeProcessing: true) : NotFound();
    }

    [HttpGet("{id:guid}/files/{fileId:guid}")]
    public async Task<IActionResult> File(Guid id, Guid fileId, CancellationToken ct)
    {
        if (await AdminId(ct) is null) return Forbid();
        if (!await db.Set<ChannelPostReport>().AnyAsync(x => x.PostId == id, ct)) return NotFound();
        var file = await db.Set<ChannelPostFile>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.PostId == id && x.Id == fileId, ct);
        if (file is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        Response.Headers.CacheControl = "no-store";
        return File(file.Content, "application/octet-stream", file.DisplayName);
    }

    [HttpPost("{id:guid}/{actionName}")]
    public async Task<IActionResult> Decide(Guid id, string actionName, string? reason, string? version, CancellationToken ct)
    {
        var admin = await AdminId(ct);
        if (admin is null) return Forbid();
        reason = reason?.Trim();
        if (actionName is not ("dismiss" or "hide" or "restore") || string.IsNullOrWhiteSpace(reason) || reason.Length > 180 ||
            string.IsNullOrWhiteSpace(version)) return BadRequest();
        var channelId = await db.Set<ChannelPost>().AsNoTracking().Where(x => x.Id == id)
            .Select(x => (Guid?)x.ChannelId).SingleOrDefaultAsync(ct);
        if (channelId is null) return NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // Match the channel lock used by member post writes.
        if (!await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.Channels WITH (UPDLOCK,HOLDLOCK) WHERE Id={channelId.Value}")
            .AnyAsync(ct)) return NotFound();
        var post = await db.Set<ChannelPost>().SingleOrDefaultAsync(x => x.Id == id && x.ChannelId == channelId, ct);
        if (post is null) return NotFound();
        if (Convert.ToHexString(post.Version) != version) return Conflict();
        var reports = await db.Set<ChannelPostReport>().Where(x => x.PostId == id && x.ResolvedAt == null).ToListAsync(ct);
        if (!await db.Set<ChannelPostReport>().AnyAsync(x => x.PostId == id, ct)) return NotFound();
        var before = post.IsHidden ? "Hidden" : reports.Count > 0 ? "Pending" : "Dismissed";
        if (actionName == "restore" ? !post.IsHidden : post.IsHidden || post.DeletedAt != null || reports.Count == 0)
            return Conflict();
        var now = DateTimeOffset.UtcNow;
        if (actionName == "hide") post.IsHidden = true;
        if (actionName == "restore") post.IsHidden = false;
        post.UpdatedAt = now;
        foreach (var report in reports) report.ResolvedAt = now;
        var after = post.IsHidden ? "Hidden" : "Dismissed";
        db.Add(new AdminModerationAudit { Id = Guid.NewGuid(), AdminId = admin.Value, PostId = id,
            ChannelId = post.ChannelId, SchoolId = await db.Set<EducationalChannel>().Where(x => x.Id == post.ChannelId)
                .Select(x => x.SchoolId).SingleAsync(ct), Action = actionName switch { "hide" => "Hide", "restore" => "Restore", _ => "Dismiss" },
            Reason = reason, PreviousState = before, NewState = after, OccurredAt = now });
        if (actionName is "hide" or "restore")
        {
            var noticeId = Guid.NewGuid();
            db.Add(new OrbitNotification { Id = noticeId, RecipientId = post.AuthorId, Category = "Security",
                EventKey = $"moderation:{noticeId:N}", Message = $"{(actionName == "hide" ? "تم إخفاء" : "تمت استعادة")} منشورك. السبب: {reason}",
                Destination = AppRoutes.Profile, CreatedAt = now });
        }
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return RedirectToAction(nameof(Details), new { id });
    }

    public sealed class PostRow
    {
        public Guid Id { get; init; }
        public Guid ChannelId { get; init; }
        public Guid? SchoolId { get; init; }
        public string Title { get; init; } = "";
        public string Channel { get; init; } = "";
        public string Author { get; init; } = "";
        public bool Hidden { get; init; }
        public bool Deleted { get; init; }
        public int Reports { get; init; }
        public int PendingReports { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
    }
    public sealed record Summary(int Total, int Pending, int Dismissed, int Hidden);
    /// <param name="Exchange">The Book Exchange reports when that tab is open, otherwise null.</param>
    public sealed record Directory(IReadOnlyList<PostRow> Rows, Summary Counts, string? Search, string? State, int Page, int Total,
        int ExchangePending, IReadOnlyList<ExchangeModerationController.ReportRow>? Exchange);
    public sealed record ReportRow(string Reporter, string Reason, DateTimeOffset At, DateTimeOffset? ResolvedAt);
    public sealed record HistoryRow(string Admin, string Action, string Reason, string Before, string After, DateTimeOffset At);
    public sealed record FileRow(Guid Id, string Name, int Size);
    public sealed record Detail(PostRow Post, string Body, string? School, IReadOnlyList<ReportRow> Reports,
        IReadOnlyList<HistoryRow> History, IReadOnlyList<FileRow> Files, string Version)
    {
        public EducationalVideo? Video { get; init; }
    }
}
