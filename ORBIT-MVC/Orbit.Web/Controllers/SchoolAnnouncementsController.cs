using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "School,Teacher,Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("school-announcements")]
public sealed class SchoolAnnouncementsController(OrbitIdentityContext db, SchoolAccess schools,
    SchoolAnnouncementService announcements, UserManager<OrbitUser> users,
    IStringLocalizer<SchoolPagesResource> text) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct, [FromQuery] AnnouncementFilter? filter = null)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var managed = await schools.ManagedSchools(actor).ToListAsync(ct);
        var membership = User.IsInRole("Teacher")
            ? await (from link in db.Set<SchoolTeacher>()
                join teacher in db.Set<TeacherRecord>() on link.TeacherId equals teacher.Id
                where teacher.UserId == actor && link.Status == "Active"
                select link.SchoolId).Distinct().ToListAsync(ct)
            : User.IsInRole("Student")
                ? await (from enrollment in db.Set<StudentEnrollment>()
                    join student in db.Set<StudentRecord>() on enrollment.StudentId equals student.Id
                    where student.UserId == actor && enrollment.Status == "Enrolled" && enrollment.EndedAt == null
                    select enrollment.SchoolId).Distinct().ToListAsync(ct)
                : [];
        // Both totals and pages start with the same visibility rules, including recipient snapshots.
        var visible = from announcement in db.Set<SchoolAnnouncement>().AsNoTracking()
            join school in db.Set<School>() on announcement.SchoolId equals school.Id
            where managed.Contains(announcement.SchoolId) ||
                (membership.Contains(announcement.SchoolId) && announcement.Status == "Published" &&
                 db.Set<SchoolAnnouncementRecipient>().Any(recipient => recipient.AnnouncementId == announcement.Id &&
                     recipient.UserId == actor))
            select new { Item = announcement, School = school.Name };

        filter ??= new();
        filter.Q = filter.Q?.Trim();
        if (!AudienceKeys.ContainsKey(filter.Audience ?? "")) filter.Audience = null;
        var managing = managed.Count > 0;
        var tabs = managing ? new[] { "All", "Published", "Scheduled", "Draft", "Archived" } : new[] { "All", "Pinned", "Unread" };
        if (!tabs.Contains(filter.Tab)) filter.Tab = "All";
        var unreadDestinations = await db.Set<OrbitNotification>().AsNoTracking()
            .Where(n => n.RecipientId == actor && n.ReadAt == null && n.EventKey.StartsWith("school-announcement:"))
            .Select(n => n.Destination).ToListAsync(ct);
        var unread = unreadDestinations.Select(url =>
                url is not null && url.StartsWith("/school-announcements/", StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParseExact(url["/school-announcements/".Length..], "D", out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty).ToHashSet();

        if (!string.IsNullOrEmpty(filter.Q))
            visible = visible.Where(x => x.Item.Title.Contains(filter.Q) || x.Item.Content.Contains(filter.Q));
        filter.Pinned &= managing;
        if (filter.Pinned) visible = visible.Where(x => x.Item.Pinned);
        if (filter.Audience != null)
            visible = visible.Where(x => db.Set<SchoolAnnouncementTarget>().Any(t =>
                t.AnnouncementId == x.Item.Id && t.Kind == filter.Audience));

        var unreadCount = !managing && unread.Count > 0
            ? await visible.CountAsync(x => unread.Contains(x.Item.Id), ct) : 0;
        var counts = await visible.GroupBy(x => x.Item.Status)
            .Select(g => new { Status = g.Key, Total = g.Count(), Pinned = g.Count(x => x.Item.Pinned) }).ToListAsync(ct);
        var totals = tabs.ToDictionary(tab => tab, tab => tab switch
        {
            "All" => counts.Sum(x => x.Total),
            "Pinned" => counts.Sum(x => x.Pinned),
            "Unread" => unreadCount,
            _ => counts.FirstOrDefault(x => x.Status == tab)?.Total ?? 0
        });
        visible = filter.Tab switch
        {
            "All" => visible,
            "Pinned" => visible.Where(x => x.Item.Pinned),
            "Unread" => visible.Where(x => unread.Contains(x.Item.Id)),
            _ => visible.Where(x => x.Item.Status == filter.Tab)
        };
        const int pageSize = 20;
        var pages = Math.Max(1, (int)Math.Ceiling(totals[filter.Tab] / (double)pageSize));
        filter.Page = Math.Clamp(filter.Page, 1, pages);
        var rows = await visible.OrderByDescending(x => x.Item.Pinned).ThenByDescending(x => x.Item.PublishedAt)
            .ThenByDescending(x => x.Item.CreatedAt).ThenBy(x => x.Item.Id).Skip((filter.Page - 1) * pageSize).Take(pageSize)
            .Select(x => new AnnouncementCard(x.Item.Id, x.Item.SchoolId, x.School, x.Item.Title,
                x.Item.Content.Substring(0, 320), x.Item.Status, x.Item.Pinned, x.Item.PublishedAt,
                x.Item.ScheduledAt, managed.Contains(x.Item.SchoolId), unread.Contains(x.Item.Id),
                x.Item.CreatedAt, db.Set<SchoolAnnouncementAttachment>().Count(a => a.AnnouncementId == x.Item.Id)))
            .ToListAsync(ct);
        // Expose only audience categories, never individual recipient identities in the feed.
        var ids = rows.Select(x => x.Id).ToArray();
        var groups = await db.Set<SchoolAnnouncementTarget>().Where(t => ids.Contains(t.AnnouncementId))
            .Select(t => new { t.AnnouncementId, t.Kind }).Distinct().ToListAsync(ct);
        var audiences = groups.ToLookup(t => t.AnnouncementId, t => t.Kind);
        var schoolOptions = await db.Set<School>().Where(row => managed.Contains(row.Id))
            .OrderBy(row => row.Name).Select(row => new SchoolOption(row.Id, row.Name)).ToListAsync(ct);
        var choices = new List<SchoolChoices>();
        foreach (var school in schoolOptions)
            choices.Add(await BuildChoices(school.Id, school.Name, ct));
        return View(new AnnouncementIndex(rows, choices, filter, totals, pages, audiences));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!await announcements.CanRead(id, actor, ct)) return NotFound();
        var row = await db.Set<SchoolAnnouncement>().AsNoTracking().SingleAsync(item => item.Id == id, ct);
        var school = await db.Set<School>().Where(item => item.Id == row.SchoolId).Select(item => item.Name).SingleAsync(ct);
        var attachments = await db.Set<SchoolAnnouncementAttachment>().Where(item => item.AnnouncementId == id)
            .Select(item => new AttachmentCard(item.Id, item.Name, item.Size, item.ContentType)).ToListAsync(ct);
        var targets = await db.Set<SchoolAnnouncementTarget>().Where(item => item.AnnouncementId == id)
            .Select(item => new Audience(item.Kind, item.TargetId)).ToListAsync(ct);
        var canManage = await schools.IsManagerAsync(row.SchoolId, actor, ct);
        var isUnread = !canManage && await db.Set<OrbitNotification>().AsNoTracking().AnyAsync(item =>
            item.RecipientId == actor && item.EventKey == $"school-announcement:{id:N}" && item.ReadAt == null, ct);
        var choices = canManage && row.Status is ("Draft" or "Scheduled")
            ? await BuildChoices(row.SchoolId, school, ct) : null;
        return View(new AnnouncementDetails(row, school, attachments, targets, canManage, choices, isUnread));
    }

    [HttpGet("{id:guid}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> Attachment(Guid id, Guid attachmentId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!await announcements.CanRead(id, actor, ct)) return NotFound();
        var file = await db.Set<SchoolAnnouncementAttachment>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == attachmentId && row.AnnouncementId == id, ct);
        if (file is null) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(file.Content, file.ContentType, file.Name);
    }

    [HttpGet("{id:guid}/attachments/{attachmentId:guid}/preview")]
    public async Task<IActionResult> PreviewAttachment(Guid id, Guid attachmentId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!await announcements.CanRead(id, actor, ct)) return NotFound();
        var file = await db.Set<SchoolAnnouncementAttachment>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == attachmentId && row.AnnouncementId == id, ct);
        if (file is null || file.ContentType is not ("image/png" or "image/jpeg" or "image/webp")) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        return File(file.Content, file.ContentType);
    }

    [HttpPost("/schools/{schoolId:guid}/announcements")]
    public async Task<IActionResult> Save(Guid schoolId, [FromForm] AnnouncementInput input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!await schools.IsManagerAsync(schoolId, actor, ct)) return NotFound();
        FormValidation.CheckText(ModelState, nameof(input.Title), input.Title, 160);
        FormValidation.CheckText(ModelState, nameof(input.Content), input.Content, 10000);
        if (!ModelState.IsValid || input.Title is null || input.Content is null)
            return BadRequest(text["Announcements.InvalidContent"].Value);

        var targets = new List<SchoolAnnouncementTarget>();
        targets.AddRange(input.TargetKinds.Where(kind => kind is "Teacher" or "Student")
            .Select(kind => new SchoolAnnouncementTarget { Id = Guid.NewGuid(), Kind = kind }));
        targets.AddRange(input.GradeIds.Select(id => new SchoolAnnouncementTarget { Id = Guid.NewGuid(), Kind = "Grade", TargetId = id }));
        targets.AddRange(input.SectionIds.Select(id => new SchoolAnnouncementTarget { Id = Guid.NewGuid(), Kind = "Section", TargetId = id }));
        targets.AddRange(input.PersonIds.Select(id => new SchoolAnnouncementTarget { Id = Guid.NewGuid(), Kind = "Person", TargetId = id }));
        if (input.TargetKinds.Any(kind => kind is not ("Teacher" or "Student")))
            return this.FieldError(nameof(input.TargetKinds), text["Announcements.InvalidAudience"]);

        DateTimeOffset? scheduled = null;
        if (!string.IsNullOrWhiteSpace(input.Schedule))
        {
            if (!DateTime.TryParseExact(input.Schedule, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var local) || local.Year is < 1900 or > 9998)
                return this.FieldError(nameof(input.Schedule), text["Announcements.InvalidSchedule"]);
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");
            if (zone.IsAmbiguousTime(local) || zone.IsInvalidTime(local))
                return this.FieldError(nameof(input.Schedule), text["Announcements.InvalidSchedule"]);
            scheduled = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
            if (scheduled <= DateTimeOffset.UtcNow) return this.FieldError(nameof(input.Schedule), text["Announcements.InvalidSchedule"]);
        }

        var files = input.Files ?? [];
        if (files.Length > 5 || files.Sum(file => file.Length) > 15 * 1024 * 1024 ||
            files.Any(file => file.Length is < 1 or > 5 * 1024 * 1024 ||
                file.ContentType is not ("application/pdf" or "image/png" or "image/jpeg" or "image/webp")))
            return this.FieldError(nameof(input.Files), text["Announcements.InvalidAttachment"]);
        var now = DateTimeOffset.UtcNow;
        SchoolAnnouncement row;
        if (input.Id.HasValue)
        {
            var existing = await db.Set<SchoolAnnouncement>().SingleOrDefaultAsync(item => item.Id == input.Id && item.SchoolId == schoolId, ct);
            if (existing is null) return NotFound();
            row = existing;
            if (row.Status == "Archived") return Conflict(text["Announcements.Archived"].Value);
            if (Convert.ToHexString(row.Version) != input.Version) return Conflict(text["Announcements.Changed"].Value);
        }
        else
        {
            row = new SchoolAnnouncement { Id = Guid.NewGuid(), SchoolId = schoolId, CreatedById = actor, CreatedAt = now };
            db.Add(row);
        }
        if (row.Status == "Published")
        {
            if (scheduled.HasValue || !await SameTargets(row.Id, targets, ct))
                return Conflict(text["Announcements.PublishedAudience"].Value);
        }
        else if (!await announcements.ValidTargets(schoolId, targets, ct))
            return this.FieldError(nameof(input.TargetKinds), text["Announcements.InvalidAudience"]);
        var storedFiles = await db.Set<SchoolAnnouncementAttachment>().Where(file => file.AnnouncementId == row.Id).ToListAsync(ct);
        if (storedFiles.Count + files.Length > 5 || storedFiles.Sum(file => (long)file.Size) + files.Sum(file => file.Length) > 15 * 1024 * 1024)
            return this.FieldError(nameof(input.Files), text["Announcements.InvalidAttachment"]);
        row.Title = input.Title.Trim();
        row.Content = input.Content.Trim();
        row.Pinned = input.Pinned;
        row.UpdatedAt = now;
        if (row.Status != "Published")
        {
            row.Status = scheduled.HasValue ? "Scheduled" : "Draft";
            row.ScheduledAt = scheduled;
            db.RemoveRange(db.Set<SchoolAnnouncementTarget>().Where(item => item.AnnouncementId == row.Id));
            db.AddRange(targets.Select(target => { target.AnnouncementId = row.Id; return target; }));
        }

        foreach (var file in files)
        {
            await using var stream = file.OpenReadStream();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, ct);
            if (!ValidSignature(memory.GetBuffer().AsSpan(0, (int)memory.Length), file.ContentType))
                return this.FieldError(nameof(input.Files), text["Announcements.InvalidAttachment"]);
            db.Add(new SchoolAnnouncementAttachment { Id = Guid.NewGuid(), AnnouncementId = row.Id,
                Name = Path.GetFileName(file.FileName)[..Math.Min(Path.GetFileName(file.FileName).Length, 160)],
                ContentType = file.ContentType, Size = (int)memory.Length, Content = memory.ToArray() });
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(text["Announcements.Changed"].Value); }
        if (input.PublishNow && !input.Id.HasValue && !scheduled.HasValue &&
            !await announcements.Publish(row.Id, false, null, ct))
            return Conflict(text["Announcements.PublishConflict"].Value);
        return RedirectToAction(nameof(Details), new { id = row.Id });
    }

    [HttpPost("/schools/{schoolId:guid}/announcements/{id:guid}/publish")]
    public async Task<IActionResult> Publish(Guid schoolId, Guid id, [FromForm] string version, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!await schools.IsManagerAsync(schoolId, actor, ct) ||
            !await db.Set<SchoolAnnouncement>().AnyAsync(row => row.Id == id && row.SchoolId == schoolId, ct)) return NotFound();
        if (!await announcements.Publish(id, false, version, ct)) return Conflict(text["Announcements.PublishConflict"].Value);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/schools/{schoolId:guid}/announcements/{id:guid}/archive")]
    public async Task<IActionResult> Archive(Guid schoolId, Guid id, [FromForm] string version, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!await schools.IsManagerAsync(schoolId, actor, ct)) return NotFound();
        var row = await db.Set<SchoolAnnouncement>().SingleOrDefaultAsync(item => item.Id == id && item.SchoolId == schoolId, ct);
        if (row is null) return NotFound();
        if (Convert.ToHexString(row.Version) != version) return Conflict(text["Announcements.Changed"].Value);
        row.Status = "Archived";
        row.Pinned = false;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(text["Announcements.Changed"].Value); }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/schools/{schoolId:guid}/announcements/{id:guid}/attachments/{attachmentId:guid}/delete")]
    public async Task<IActionResult> DeleteAttachment(Guid schoolId, Guid id, Guid attachmentId,
        [FromForm] string version, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!await schools.IsManagerAsync(schoolId, actor, ct)) return NotFound();
        var row = await db.Set<SchoolAnnouncement>().SingleOrDefaultAsync(item => item.Id == id && item.SchoolId == schoolId, ct);
        if (row is null || row.Status == "Archived") return NotFound();
        if (Convert.ToHexString(row.Version) != version) return Conflict(text["Announcements.Changed"].Value);
        var file = await db.Set<SchoolAnnouncementAttachment>().SingleOrDefaultAsync(item =>
            item.Id == attachmentId && item.AnnouncementId == id, ct);
        if (file is null) return NotFound();
        db.Remove(file);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(text["Announcements.Changed"].Value); }
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<bool> SameTargets(Guid id, List<SchoolAnnouncementTarget> targets, CancellationToken ct)
    {
        var existing = await db.Set<SchoolAnnouncementTarget>().Where(row => row.AnnouncementId == id)
            .Select(row => new Audience(row.Kind, row.TargetId)).ToListAsync(ct);
        return existing.OrderBy(row => row.Kind).ThenBy(row => row.TargetId)
            .SequenceEqual(targets.Select(row => new Audience(row.Kind, row.TargetId)).OrderBy(row => row.Kind).ThenBy(row => row.TargetId));
    }

    private async Task<SchoolChoices> BuildChoices(Guid schoolId, string schoolName, CancellationToken ct)
    {
        var grades = await db.Set<Grade>().Where(row => row.SchoolId == schoolId && row.Status == "Active")
            .OrderBy(row => row.Name).Select(row => new Choice(row.Id, row.Name)).ToListAsync(ct);
        var sections = await (from section in db.Set<Section>()
            join grade in db.Set<Grade>() on section.GradeId equals grade.Id
            where section.SchoolId == schoolId && section.Status == "Active"
            orderby grade.Name, section.Name
            select new Choice(section.Id, grade.Name + " · " + section.Name, section.GradeId)).ToListAsync(ct);
        var teacherIds = announcements.CurrentTeachers(schoolId);
        var studentIds = announcements.CurrentStudents(schoolId);
        var people = await db.Users.Where(row => teacherIds.Contains(row.Id) || studentIds.Contains(row.Id))
            .OrderBy(row => row.DisplayName).Select(row => new Choice(row.Id, row.DisplayName)).Take(500).ToListAsync(ct);
        return new SchoolChoices(new SchoolOption(schoolId, schoolName), grades, sections, people);
    }

    private static bool ValidSignature(ReadOnlySpan<byte> data, string type) => type switch
    {
        "application/pdf" => data.StartsWith("%PDF-"u8),
        "image/png" => data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        "image/jpeg" => data.StartsWith(new byte[] { 255, 216, 255 }),
        "image/webp" => data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8),
        _ => false
    };

    public sealed class AnnouncementInput
    {
        public Guid? Id { get; set; }
        public string? Version { get; set; }
        public string? Title { get; set; }
        public string? Content { get; set; }
        public string[] TargetKinds { get; set; } = [];
        public Guid[] GradeIds { get; set; } = [];
        public Guid[] SectionIds { get; set; } = [];
        public Guid[] PersonIds { get; set; } = [];
        public string? Schedule { get; set; }
        public bool Pinned { get; set; }
        public bool PublishNow { get; set; }
        public IFormFile[]? Files { get; set; }
    }
    public sealed record Choice(Guid Id, string Name, Guid? GradeId = null);
    public sealed record SchoolOption(Guid Id, string Name);
    public sealed record SchoolChoices(SchoolOption School, List<Choice> Grades, List<Choice> Sections, List<Choice> People);
    public sealed record AnnouncementCard(Guid Id, Guid SchoolId, string School, string Title, string Content,
        string Status, bool Pinned, DateTimeOffset? PublishedAt, DateTimeOffset? ScheduledAt, bool CanManage,
        bool IsUnread, DateTimeOffset CreatedAt, int FileCount);
    public static readonly IReadOnlyDictionary<string, string> AudienceKeys = new Dictionary<string, string>
    {
        ["Teacher"] = "Teachers", ["Student"] = "Students", ["Grade"] = "Grades",
        ["Section"] = "Sections", ["Person"] = "Individuals"
    };
    public sealed class AnnouncementFilter
    {
        public string? Q { get; set; }
        public string? Audience { get; set; }
        public bool Pinned { get; set; }
        public string Tab { get; set; } = "All";
        public int Page { get; set; } = 1;
    }
    public sealed record AnnouncementIndex(List<AnnouncementCard> Items, List<SchoolChoices> Schools,
        AnnouncementFilter Filter, Dictionary<string, int> Totals, int Pages, ILookup<Guid, string> Audiences);
    public sealed record AttachmentCard(Guid Id, string Name, int Size, string ContentType);
    public sealed record Audience(string Kind, Guid? TargetId);
    public sealed record AnnouncementDetails(SchoolAnnouncement Announcement, string School,
        List<AttachmentCard> Attachments, List<Audience> Targets, bool CanManage, SchoolChoices? Choices, bool IsUnread);
    public sealed record AnnouncementForm(SchoolChoices Choices, SchoolAnnouncement? Item,
        List<Audience> Targets, List<AttachmentCard> Attachments);
}
