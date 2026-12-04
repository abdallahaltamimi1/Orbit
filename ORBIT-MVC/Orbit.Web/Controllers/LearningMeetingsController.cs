using System.Data;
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
[Route("meetings/learning")]
public sealed class LearningMeetingsController(OrbitIdentityContext db, SchoolAccess schools,
    SchoolChannelAccess channels, LearningMeetingAccess access, NotificationWriter notifications,
    UserManager<OrbitUser> users, IStringLocalizer<SharedResource> text) : Controller
{
    private static readonly TimeZoneInfo Amman = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var candidates = await db.Set<LearningMeeting>().AsNoTracking()
            .Where(row => row.OrganizerId == actor || db.Set<MeetingRecipient>().Any(recipient =>
                recipient.MeetingId == row.Id && recipient.UserId == actor))
            .OrderByDescending(row => row.StartAt).Take(100).ToListAsync(ct);
        var cards = new List<MeetingCard>();
        foreach (var row in candidates)
            if (await access.CanRead(row, actor, ct))
                cards.Add(new MeetingCard(row.Id, row.Title, row.Kind, row.Status, row.StartAt, row.EndAt,
                    row.OrganizerId == actor));
        var options = new List<MeetingOption>();
        if (User.IsInRole("Teacher"))
        {
            var authorized = await channels.TeacherChannels(actor).ToListAsync(ct);
            var teacherChannels = await db.Set<EducationalChannel>().Where(row => row.Status == "Active" &&
                (row.Kind == "Independent" && row.OwnerUserId == actor ||
                 row.Kind == "School" && authorized.Contains(row.Id)))
                .OrderBy(row => row.NameEn).ToListAsync(ct);
            options.AddRange(teacherChannels.Select(row => new MeetingOption(row.SchoolId, row.Id,
                row.NameAr ?? row.NameEn, "TeacherStudent")));
        }
        if (User.IsInRole("School"))
        {
            var managed = await schools.ManagedSchools(actor).ToListAsync(ct);
            var schoolNames = await db.Set<School>().Where(row => managed.Contains(row.Id))
                .Select(row => new { row.Id, row.Name }).ToListAsync(ct);
            options.AddRange(schoolNames.Select(row => new MeetingOption(row.Id, null, row.Name, "Staff")));
            var classroomChannels = await db.Set<EducationalChannel>().Where(row => row.Kind == "School" &&
                row.Status == "Active" && row.SchoolId != null && managed.Contains(row.SchoolId.Value))
                .OrderBy(row => row.NameEn).ToListAsync(ct);
            options.AddRange(classroomChannels.Select(row => new MeetingOption(row.SchoolId, row.Id,
                row.NameAr ?? row.NameEn, "Classroom")));
        }
        return View(new MeetingIndex(cards, options));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var row = await db.Set<LearningMeeting>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, ct);
        if (row is null || !await access.CanRead(row, actor, ct)) return NotFound();
        var canManage = row.Status == "Scheduled" && row.StartAt > DateTime.UtcNow &&
            (row.OrganizerId == actor || row.Kind is "Staff" or "Classroom" && row.SchoolId.HasValue &&
                await schools.IsManagerAsync(row.SchoolId.Value, actor, ct));
        return View(new MeetingDetails(row, canManage, State(row)));
    }

    [HttpPost("")]
    public async Task<IActionResult> Save([FromForm] MeetingInput input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!User.IsInRole("Teacher") && !User.IsInRole("School")) return Forbid();
        if (!ModelState.IsValid || input.Kind is not ("TeacherStudent" or "Classroom" or "Staff") ||
            string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 150 ||
            string.IsNullOrWhiteSpace(input.Subject) || input.Subject.Trim().Length > 100 ||
            string.IsNullOrWhiteSpace(input.Description) || input.Description.Trim().Length > 3000 ||
            !TryStart(input.Start, out var start) || start <= DateTime.UtcNow ||
            input.DurationMinutes is null or < 15 or > 1440 || !ValidExternalLink(input.ExternalUrl))
            return BadRequest(text["Meetings.InvalidInput"].Value);
        var scope = await access.Organizable(actor, input.Kind, input.SchoolId, input.ChannelId, ct);
        if (scope is null) return NotFound();
        var eligible = await access.Eligible(scope, ct);
        if (eligible.Count > 2000) return Conflict(text["Meetings.AudienceLimit"].Value);
        var selected = input.PersonIds.Length == 0 ? eligible : input.PersonIds.Distinct().ToList();
        if (selected.Count == 0 || selected.Count > 2000 || selected.Any(id => !eligible.Contains(id)) ||
            input.PersonIds.Length != input.PersonIds.Distinct().Count())
            return BadRequest(text["Meetings.InvalidAudience"].Value);
        if (input.Kind != "TeacherStudent" && input.PersonIds.Length > 0)
            return BadRequest(text["Meetings.InvalidAudience"].Value);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        LearningMeeting meeting;
        if (input.Id is Guid id)
        {
            var existing = await db.Set<LearningMeeting>().SingleOrDefaultAsync(row => row.Id == id, ct);
            if (existing is null || existing.Kind != input.Kind || existing.ChannelId != scope.ChannelId ||
                existing.SchoolId != scope.SchoolId) return NotFound();
            if (existing.OrganizerId != actor && !(existing.Kind is "Staff" or "Classroom" &&
                existing.SchoolId is Guid schoolId && await schools.IsManagerAsync(schoolId, actor, ct))) return NotFound();
            if (existing.Status != "Scheduled" || existing.StartAt <= DateTime.UtcNow ||
                Convert.ToHexString(existing.Version) != input.Version) return Conflict(text["Meetings.Changed"].Value);
            meeting = existing;
        }
        else
        {
            meeting = new LearningMeeting { Id = Guid.NewGuid(), OrganizerId = actor,
                SchoolId = scope.SchoolId, ChannelId = scope.ChannelId, Kind = scope.Kind,
                CreatedAt = DateTime.UtcNow };
            db.Add(meeting);
        }
        meeting.Title = input.Title.Trim();
        meeting.Subject = input.Subject.Trim();
        meeting.Description = input.Description.Trim();
        meeting.ExternalUrl = input.ExternalUrl!.Trim();
        meeting.StartAt = start;
        meeting.EndAt = start.AddMinutes(input.DurationMinutes!.Value);
        meeting.UpdatedAt = DateTime.UtcNow;
        var current = await db.Set<MeetingRecipient>().Where(row => row.MeetingId == meeting.Id).ToListAsync(ct);
        var target = selected.Where(id => id != actor).ToHashSet();
        db.RemoveRange(current.Where(row => !target.Contains(row.UserId)));
        db.AddRange(target.Except(current.Select(row => row.UserId)).Select(id => new MeetingRecipient
        {
            MeetingId = meeting.Id, UserId = id
        }));
        try
        {
            await db.SaveChangesAsync(ct);
            var recipients = db.Set<MeetingRecipient>().Where(row => row.MeetingId == meeting.Id).Select(row => row.UserId);
            await notifications.LearningMeeting(meeting, recipients, "STUDENT", ct);
            await notifications.LearningMeeting(meeting, recipients, "TEACHER", ct);
            await notifications.LearningMeeting(meeting, recipients, "SCHOOL", ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return Conflict(text["Meetings.Changed"].Value); }
        return RedirectToAction(nameof(Details), new { id = meeting.Id });
    }

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, [FromForm] string version, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var meeting = await db.Set<LearningMeeting>().SingleOrDefaultAsync(row => row.Id == id, ct);
        if (meeting is null) return NotFound();
        if (meeting.OrganizerId != actor && !(meeting.Kind is "Staff" or "Classroom" &&
            meeting.SchoolId is Guid schoolId && await schools.IsManagerAsync(schoolId, actor, ct))) return NotFound();
        if (meeting.Status != "Scheduled" || meeting.StartAt <= DateTime.UtcNow ||
            Convert.ToHexString(meeting.Version) != version) return Conflict(text["Meetings.Changed"].Value);
        if (await access.Organizable(actor, meeting.Kind, meeting.SchoolId, meeting.ChannelId, ct) is null) return NotFound();
        meeting.Status = "Cancelled";
        meeting.UpdatedAt = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync(ct);
            var recipients = db.Set<MeetingRecipient>().Where(row => row.MeetingId == meeting.Id).Select(row => row.UserId);
            await notifications.LearningMeeting(meeting, recipients, "STUDENT", ct);
            await notifications.LearningMeeting(meeting, recipients, "TEACHER", ct);
            await notifications.LearningMeeting(meeting, recipients, "SCHOOL", ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return Conflict(text["Meetings.Changed"].Value); }
        return RedirectToAction(nameof(Details), new { id });
    }

    private static bool TryStart(string? value, out DateTime utc)
    {
        utc = default;
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var local) || local.Year is < 1900 or > 9998 ||
            Amman.IsAmbiguousTime(local) || Amman.IsInvalidTime(local)) return false;
        utc = new DateTimeOffset(local, Amman.GetUtcOffset(local)).UtcDateTime;
        return true;
    }

    private static bool ValidExternalLink(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length is < 12 or > 1000 || value.Any(char.IsControl) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0) return false;
        return uri.Host.Equals("meet.google.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.Equals("zoom.us", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".zoom.us", StringComparison.OrdinalIgnoreCase);
    }

    public static string State(LearningMeeting meeting) => meeting.Status == "Cancelled" ? "Cancelled" :
        meeting.StartAt > DateTime.UtcNow ? "Upcoming" : meeting.EndAt > DateTime.UtcNow ? "Live" : "Past";

    public sealed class MeetingInput
    {
        public Guid? Id { get; set; }
        public string? Version { get; set; }
        public string? Kind { get; set; }
        public Guid? SchoolId { get; set; }
        public Guid? ChannelId { get; set; }
        public string? Title { get; set; }
        public string? Subject { get; set; }
        public string? Description { get; set; }
        public string? ExternalUrl { get; set; }
        public string? Start { get; set; }
        public int? DurationMinutes { get; set; }
        public Guid[] PersonIds { get; set; } = [];
    }
    public sealed record MeetingOption(Guid? SchoolId, Guid? ChannelId, string Name, string Kind);
    public sealed record MeetingCard(Guid Id, string Title, string Kind, string Status, DateTime StartAt, DateTime EndAt,
        bool Organizer);
    public sealed record MeetingIndex(List<MeetingCard> Items, List<MeetingOption> Options);
    public sealed record MeetingDetails(LearningMeeting Meeting, bool CanManage, string State);
}
