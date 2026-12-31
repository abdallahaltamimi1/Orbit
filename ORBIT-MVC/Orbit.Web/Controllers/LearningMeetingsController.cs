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
    public async Task<IActionResult> Index(CancellationToken ct, string? view = null)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var past = view == "past";
        var now = DateTime.UtcNow;
        var mine = access.Visible(actor, User.IsInRole("Student")).AsNoTracking()
            .Where(row => past ? row.EndAt <= now || row.Status == "Cancelled" : row.EndAt > now && row.Status == "Scheduled");
        var candidates = await (past ? mine.OrderByDescending(row => row.StartAt) : mine.OrderBy(row => row.StartAt)).Take(100).ToListAsync(ct);
        var cards = new List<MeetingCard>();
        var allowed = new Dictionary<(string, Guid?, Guid?, bool), bool>();   // one check for all meetings of the same channel
        var wide = await access.ChannelWide(candidates.Select(row => row.Id), ct);
        var channelIds = candidates.Where(row => row.ChannelId != null).Select(row => row.ChannelId!.Value).Distinct().ToList();
        var names = await db.Set<EducationalChannel>().AsNoTracking().Where(row => channelIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, ct);
        var organizerIds = candidates.Select(row => row.OrganizerId).Distinct().ToList();
        var organizers = await db.Users.Where(user => organizerIds.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);
        foreach (var row in candidates)
        {
            var key = (row.Kind, row.SchoolId, row.ChannelId, row.OrganizerId == actor);
            if (!allowed.TryGetValue(key, out var open)) allowed[key] = open = await access.CanRead(row, actor, ct);
            if (!open) continue;
            cards.Add(new MeetingCard(row.Id, row.Title, row.Kind, row.Status, row.StartAt, row.EndAt, row.OrganizerId == actor,
                State(row), row.ExternalUrl, row.ChannelId is Guid channel && names.TryGetValue(channel, out var found) ? Name(found) : null, wide.Contains(row.Id))
            {
                Teacher = organizers.GetValueOrDefault(row.OrganizerId),
                // Without a subject of its own a meeting stores its title there, which would only repeat the heading.
                Subject = row.Subject.Length > 0 && !row.Title.StartsWith(row.Subject, StringComparison.Ordinal) ? row.Subject : null
            });
        }
        return View(new MeetingIndex(cards, await Options(actor, ct), past));
    }

    /// <summary>The channels and groups this person may invite. A channel of an academic year that is not active is not offered, because saving would refuse it.</summary>
    private async Task<List<MeetingOption>> Options(Guid actor, CancellationToken ct)
    {
        var options = new List<MeetingOption>();
        var active = db.Set<EducationalChannel>().AsNoTracking().Where(row => row.Status == "Active" &&
            (row.Kind == "Independent" || db.Set<AcademicYear>().Any(year => year.Id == row.AcademicYearId && year.Status == "Active")));
        if (User.IsInRole("Teacher"))
        {
            var authorized = await channels.TeacherChannels(actor).ToListAsync(ct);
            var teacherChannels = await active.Where(row => row.Kind == "Independent" && row.OwnerUserId == actor ||
                row.Kind == "School" && authorized.Contains(row.Id)).OrderBy(row => row.NameEn).ToListAsync(ct);
            options.AddRange(teacherChannels.Select(row => new MeetingOption(row.SchoolId, row.Id, Name(row), "TeacherStudent")));
        }
        if (User.IsInRole("School"))
        {
            var managed = await schools.ManagedSchools(actor).ToListAsync(ct);
            var schoolNames = await db.Set<School>().Where(row => managed.Contains(row.Id))
                .Select(row => new { row.Id, row.Name }).ToListAsync(ct);
            options.AddRange(schoolNames.Select(row => new MeetingOption(row.Id, null, row.Name, "Staff")));
            var classroomChannels = await active.Where(row => row.Kind == "School" && row.SchoolId != null && managed.Contains(row.SchoolId.Value))
                .OrderBy(row => row.NameEn).ToListAsync(ct);
            options.AddRange(classroomChannels.Select(row => new MeetingOption(row.SchoolId, row.Id, Name(row), "Classroom")));
        }
        return options;
    }

    private static string Name(EducationalChannel channel) => ServerText.Say(channel.NameAr ?? channel.NameEn, channel.NameEn);

    /// <summary>The students of one channel, for the list in the dialog. Only the teacher who may meet them gets their names.</summary>
    [Authorize(Roles = "Teacher")]
    [HttpGet("students")]
    public async Task<IActionResult> Students([FromQuery] Guid channelId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var schoolId = await db.Set<EducationalChannel>().Where(row => row.Id == channelId).Select(row => row.SchoolId).SingleOrDefaultAsync(ct);
        var scope = await access.Organizable(actor, "TeacherStudent", schoolId, channelId, ct);
        return scope is null ? NotFound() : Json(await access.People(await access.Eligible(scope, ct), ct));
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
        var wide = (await access.ChannelWide([id], ct)).Contains(id);
        // Only the organizer sees who was invited. A student never sees the names of the other students.
        var invited = row.OrganizerId == actor && !wide
            ? await access.People(await db.Set<MeetingRecipient>().Where(item => item.MeetingId == id).Select(item => item.UserId).ToListAsync(ct), ct) : [];
        var organizer = await db.Users.Where(user => user.Id == row.OrganizerId).Select(user => user.DisplayName).SingleAsync(ct);
        var channel = await db.Set<EducationalChannel>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == row.ChannelId, ct);
        return View(new MeetingDetails(row, canManage, State(row), organizer, channel is null ? null : Name(channel), wide, invited));
    }

    [HttpPost("")]
    public async Task<IActionResult> Save([FromForm] MeetingInput input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!User.IsInRole("Teacher") && !User.IsInRole("School")) return Forbid();
        if (input.Kind is not ("TeacherStudent" or "Classroom" or "Staff"))
            ModelState.AddModelError(nameof(input.Kind), FormValidation.Select);
        FormValidation.CheckText(ModelState, nameof(input.Title), input.Title, 150);
        if (input.Subject?.Trim().Length > 100) ModelState.AddModelError(nameof(input.Subject), FormValidation.Length(100));
        if (input.Description?.Trim().Length > 3000) ModelState.AddModelError(nameof(input.Description), FormValidation.Length(3000));
        if (!TryStart(input.Start, out var start) || start <= DateTime.UtcNow)
            ModelState.AddModelError(nameof(input.Start), ServerText.Say("اختر موعدًا مستقبليًا.", "Choose a future meeting time."));
        if (input.DurationMinutes is null or < 15 or > 1440)
            ModelState.AddModelError(nameof(input.DurationMinutes), ServerText.Say("أدخل مدة من 15 إلى 1440 دقيقة.", "Enter a duration between 15 and 1440 minutes."));
        if (!ValidExternalLink(input.ExternalUrl)) ModelState.AddModelError(nameof(input.ExternalUrl), text["Meetings.LinkHint"]);
        if (input.Id is null && input.Kind == "TeacherStudent" && input.Audience == "students" && input.PersonIds.Length == 0)
            ModelState.AddModelError(nameof(input.PersonIds), text["Meetings.InvalidAudience"]);
        if (!ModelState.IsValid || input.Kind is null || input.Title is null)
            return BadRequest(text["Meetings.InvalidInput"].Value);
        // Only a teacher meeting can create a channel-wide announcement.
        if (input.Kind == "TeacherStudent" && !User.IsInRole("Teacher")) return Forbid();
        var scope = await access.Organizable(actor, input.Kind, input.SchoolId, input.ChannelId, ct);
        if (scope is null) return NotFound();
        var eligible = (await access.Eligible(scope, ct)).ToHashSet();
        if (eligible.Count > 2000) return Conflict(text["Meetings.AudienceLimit"].Value);
        var educational = input.Kind == "TeacherStudent";

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        LearningMeeting meeting;
        HashSet<Guid> target;
        bool wide, created = input.Id is null;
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
            wide = (await access.ChannelWide([id], ct)).Contains(id);
            // A change of the time never widens the audience: a meeting with chosen students stays with exactly those students.
            target = !educational || wide ? eligible :
                (await db.Set<MeetingRecipient>().Where(row => row.MeetingId == id).Select(row => row.UserId).ToListAsync(ct)).Where(eligible.Contains).ToHashSet();
        }
        else
        {
            // The audience is always said in words. An empty list of students is a mistake, never "everybody".
            wide = educational && input.Audience == "channel";
            var chosen = input.PersonIds.ToHashSet();
            if (educational && !wide ? input.Audience != "students" || chosen.Count == 0 || !chosen.IsSubsetOf(eligible) : chosen.Count > 0)
                return this.FieldError(nameof(input.PersonIds), text["Meetings.InvalidAudience"]);
            target = educational && !wide ? chosen : eligible;
            // The page gives every new meeting its own number, so the same form sent twice makes one meeting.
            if (input.Key is Guid key && await db.Set<LearningMeeting>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == key, ct) is { } earlier)
            {
                if (earlier.OrganizerId == actor && earlier.Title == input.Title.Trim() && earlier.StartAt == start && earlier.ChannelId == scope.ChannelId)
                    return RedirectToAction(nameof(Details), new { id = key });
                input.Key = null;
            }
            // The announcement takes the number of the meeting, so the number of an existing post must never become a meeting.
            if (input.Key is Guid number && await db.Set<ChannelPost>().AnyAsync(row => row.Id == number, ct)) input.Key = null;
            meeting = new LearningMeeting { Id = input.Key ?? Guid.NewGuid(), OrganizerId = actor,
                SchoolId = scope.SchoolId, ChannelId = scope.ChannelId, Kind = scope.Kind,
                CreatedAt = DateTime.UtcNow };
            db.Add(meeting);
        }
        target.Remove(actor);
        if (target.Count == 0) return this.FieldError(nameof(input.PersonIds), text["Meetings.InvalidAudience"]);
        meeting.Title = input.Title.Trim();
        // The subject is not asked for any more: it follows from the title unless a caller still sends one.
        meeting.Subject = string.IsNullOrWhiteSpace(input.Subject) ? created ? meeting.Title[..Math.Min(100, meeting.Title.Length)] : meeting.Subject : input.Subject.Trim();
        meeting.Description = input.Description?.Trim() ?? "";
        meeting.ExternalUrl = input.ExternalUrl!.Trim();
        var moved = !created && (meeting.StartAt != start || meeting.EndAt != start.AddMinutes(input.DurationMinutes!.Value));
        meeting.StartAt = start;
        meeting.EndAt = start.AddMinutes(input.DurationMinutes!.Value);
        // Saving without a change writes nothing, so nobody gets a second notification.
        if (!created && db.Entry(meeting).State == EntityState.Unchanged) return RedirectToAction(nameof(Details), new { id = meeting.Id });
        meeting.UpdatedAt = DateTime.UtcNow;
        var current = await db.Set<MeetingRecipient>().Where(row => row.MeetingId == meeting.Id).ToListAsync(ct);
        db.RemoveRange(current.Where(row => !target.Contains(row.UserId)));
        db.AddRange(target.Except(current.Select(row => row.UserId)).Select(id => new MeetingRecipient
        {
            MeetingId = meeting.Id, UserId = id
        }));
        if (wide) await Announce(meeting, ct);
        try
        {
            await db.SaveChangesAsync(ct);
            await Notify(meeting, created ? "new" : moved ? "moved" : "changed", ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return Conflict(text["Meetings.Changed"].Value); }
        return RedirectToAction(nameof(Details), new { id = meeting.Id });
    }

    private async Task Notify(LearningMeeting meeting, string change, CancellationToken ct)
    {
        var recipients = db.Set<MeetingRecipient>().Where(row => row.MeetingId == meeting.Id).Select(row => row.UserId);
        foreach (var role in new[] { "STUDENT", "TEACHER", "SCHOOL" }) await notifications.LearningMeeting(meeting, recipients, role, ct, change);
    }

    /// <summary>
    /// The announcement of a meeting for a whole channel. It has the same Id as the meeting, so there can only be one: a new time or a cancellation rewrites
    /// it. The link itself stays on the meeting page, which checks who opens it.
    /// </summary>
    private async Task Announce(LearningMeeting meeting, CancellationToken ct)
    {
        var post = await db.Set<ChannelPost>().SingleOrDefaultAsync(row => row.Id == meeting.Id, ct);
        if (post is null)
        {
            post = new ChannelPost { Id = meeting.Id, ChannelId = meeting.ChannelId!.Value, AuthorId = meeting.OrganizerId, Kind = "Announcement", CreatedAt = DateTimeOffset.UtcNow };
            db.Add(post);
        }
        var cancelled = meeting.Status == "Cancelled";
        var title = cancelled ? ServerText.Say("أُلغي الاجتماع: ", "Meeting cancelled: ") + meeting.Title : ServerText.Say("اجتماع: ", "Meeting: ") + meeting.Title;
        post.Title = title[..Math.Min(160, title.Length)];
        var when = TimeZoneInfo.ConvertTimeFromUtc(meeting.StartAt, Amman).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var minutes = (int)(meeting.EndAt - meeting.StartAt).TotalMinutes;
        post.Body = (cancelled ? ServerText.Say($"أُلغي الاجتماع الذي كان موعده {when}.", $"The meeting planned for {when} was cancelled.")
            : ServerText.Say($"الموعد: {when}. المدة: {minutes} دقيقة.", $"Time: {when}. Duration: {minutes} minutes."))
            + (meeting.Description.Length > 0 && !cancelled ? "\n\n" + meeting.Description : "");
        post.UpdatedAt = DateTimeOffset.UtcNow;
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
        if ((await access.ChannelWide([id], ct)).Contains(id)) await Announce(meeting, ct);
        try
        {
            await db.SaveChangesAsync(ct);
            await Notify(meeting, "cancelled", ct);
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

    internal static bool ValidExternalLink(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length is < 12 or > 1000 || value.Any(char.IsControl) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0) return false;
        // "meet.google.com/new" opens another empty room for everyone who clicks it, so only the address of one room is accepted.
        if (uri.AbsolutePath.Trim('/') is "" or "new" or "landing") return false;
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
        /// <summary>"channel" for everybody in the channel or "students" for the people in PersonIds. Only read when a teacher's meeting is created.</summary>
        public string? Audience { get; set; }
        public Guid[] PersonIds { get; set; } = [];
        /// <summary>The number of a new meeting, given by the page.</summary>
        public Guid? Key { get; set; }
    }
    public sealed record MeetingOption(Guid? SchoolId, Guid? ChannelId, string Name, string Kind);
    public sealed record MeetingCard(Guid Id, string Title, string Kind, string Status, DateTime StartAt, DateTime EndAt,
        bool Organizer, string State, string ExternalUrl, string? Channel, bool ChannelWide)
    {
        /// <summary>The name of the person who planned the meeting.</summary>
        public string? Teacher { get; init; }
        public string? Subject { get; init; }
    }
    public sealed record MeetingIndex(List<MeetingCard> Items, List<MeetingOption> Options, bool Past);
    public sealed record MeetingDetails(LearningMeeting Meeting, bool CanManage, string State, string Organizer, string? Channel,
        bool ChannelWide, IReadOnlyList<LearningMeetingAccess.Person> Invited);
}
