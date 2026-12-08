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
    public async Task<IActionResult> Index(CancellationToken ct)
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
        var rows = await (from announcement in db.Set<SchoolAnnouncement>().AsNoTracking()
            join school in db.Set<School>() on announcement.SchoolId equals school.Id
            where managed.Contains(announcement.SchoolId) ||
                (membership.Contains(announcement.SchoolId) && announcement.Status == "Published" &&
                 db.Set<SchoolAnnouncementRecipient>().Any(recipient => recipient.AnnouncementId == announcement.Id &&
                     recipient.UserId == actor))
            orderby announcement.Pinned descending, announcement.PublishedAt descending, announcement.CreatedAt descending
            select new AnnouncementCard(announcement.Id, announcement.SchoolId, school.Name, announcement.Title,
                announcement.Content, announcement.Status, announcement.Pinned, announcement.PublishedAt,
                announcement.ScheduledAt, managed.Contains(announcement.SchoolId))).Take(100).ToListAsync(ct);
        var unreadDestinations = await db.Set<OrbitNotification>().AsNoTracking()
            .Where(notification => notification.RecipientId == actor && notification.ReadAt == null &&
                notification.EventKey.StartsWith("school-announcement:"))
            .Select(notification => notification.Destination).ToListAsync(ct);
        var unreadSet = unreadDestinations.ToHashSet(StringComparer.OrdinalIgnoreCase);
        rows = rows.Select(item => item with
        {
            IsUnread = unreadSet.Contains($"/school-announcements/{item.Id:D}")
        }).ToList();
        var schoolOptions = await db.Set<School>().Where(row => managed.Contains(row.Id))
            .OrderBy(row => row.Name).Select(row => new SchoolOption(row.Id, row.Name)).ToListAsync(ct);
        var choices = new List<SchoolChoices>();
        foreach (var school in schoolOptions)
        {
            var grades = await db.Set<Grade>().Where(row => row.SchoolId == school.Id && row.Status == "Active")
                .OrderBy(row => row.Name).Select(row => new Choice(row.Id, row.Name)).ToListAsync(ct);
            var sections = await (from section in db.Set<Section>()
                join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                where section.SchoolId == school.Id && section.Status == "Active"
                orderby grade.Name, section.Name
                select new Choice(section.Id, grade.Name + " · " + section.Name, section.GradeId)).ToListAsync(ct);
            var teacherIds = announcements.CurrentTeachers(school.Id);
            var studentIds = announcements.CurrentStudents(school.Id);
            var people = await db.Users.Where(row => teacherIds.Contains(row.Id) || studentIds.Contains(row.Id))
                .OrderBy(row => row.DisplayName).Select(row => new Choice(row.Id, row.DisplayName)).Take(500).ToListAsync(ct);
            choices.Add(new SchoolChoices(school, grades, sections, people));
        }
        return View(new AnnouncementIndex(rows, choices));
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
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.Content) ||
            input.Title.Trim().Length > 160 || input.Content.Trim().Length > 10000)
            return BadRequest(text["Announcements.InvalidContent"].Value);

        var targets = new List<SchoolAnnouncementTarget>();
        targets.AddRange(input.TargetKinds.Where(kind => kind is "Teacher" or "Student")
            .Select(kind => new SchoolAnnouncementTarget { Id = Guid.NewGuid(), Kind = kind }));
        targets.AddRange(input.GradeIds.Select(id => new SchoolAnnouncementTarget { Id = Guid.NewGuid(), Kind = "Grade", TargetId = id }));
        targets.AddRange(input.SectionIds.Select(id => new SchoolAnnouncementTarget { Id = Guid.NewGuid(), Kind = "Section", TargetId = id }));
        targets.AddRange(input.PersonIds.Select(id => new SchoolAnnouncementTarget { Id = Guid.NewGuid(), Kind = "Person", TargetId = id }));
        if (input.TargetKinds.Any(kind => kind is not ("Teacher" or "Student")))
            return BadRequest(text["Announcements.InvalidAudience"].Value);

        DateTimeOffset? scheduled = null;
        if (!string.IsNullOrWhiteSpace(input.Schedule))
        {
            if (!DateTime.TryParseExact(input.Schedule, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var local) || local.Year is < 1900 or > 9998)
                return BadRequest(text["Announcements.InvalidSchedule"].Value);
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");
            if (zone.IsAmbiguousTime(local) || zone.IsInvalidTime(local))
                return BadRequest(text["Announcements.InvalidSchedule"].Value);
            scheduled = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
            if (scheduled <= DateTimeOffset.UtcNow) return BadRequest(text["Announcements.InvalidSchedule"].Value);
        }

        var files = input.Files ?? [];
        if (files.Length > 5 || files.Sum(file => file.Length) > 15 * 1024 * 1024 ||
            files.Any(file => file.Length is < 1 or > 5 * 1024 * 1024 ||
                file.ContentType is not ("application/pdf" or "image/png" or "image/jpeg" or "image/webp")))
            return BadRequest(text["Announcements.InvalidAttachment"].Value);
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
            return BadRequest(text["Announcements.InvalidAudience"].Value);
        var storedFiles = await db.Set<SchoolAnnouncementAttachment>().Where(file => file.AnnouncementId == row.Id).ToListAsync(ct);
        if (storedFiles.Count + files.Length > 5 || storedFiles.Sum(file => (long)file.Size) + files.Sum(file => file.Length) > 15 * 1024 * 1024)
            return BadRequest(text["Announcements.InvalidAttachment"].Value);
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
                return BadRequest(text["Announcements.InvalidAttachment"].Value);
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
        bool IsUnread = false);
    public sealed record AnnouncementIndex(List<AnnouncementCard> Items, List<SchoolChoices> Schools);
    public sealed record AttachmentCard(Guid Id, string Name, int Size, string ContentType);
    public sealed record Audience(string Kind, Guid? TargetId);
    public sealed record AnnouncementDetails(SchoolAnnouncement Announcement, string School,
        List<AttachmentCard> Attachments, List<Audience> Targets, bool CanManage, SchoolChoices? Choices, bool IsUnread);
    public sealed record AnnouncementForm(SchoolChoices Choices, SchoolAnnouncement? Item,
        List<Audience> Targets, List<AttachmentCard> Attachments);
}
