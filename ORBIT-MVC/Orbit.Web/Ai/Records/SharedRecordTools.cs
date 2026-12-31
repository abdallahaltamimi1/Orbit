using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Ai.Records;

/// <summary>Tools that several roles have. Each role gets its own registered copy, with a name that begins with the role, and the query below narrows itself to that person.</summary>
internal static class SharedTools
{
    public static string Prefix(AiRole role) => role switch { AiRole.Student => "student", AiRole.Teacher => "teacher", AiRole.SchoolAdmin => "school", _ => "platform" };

    public static string When(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, AmmanTime.Zone).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    public static string When(DateTime utc) => When(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    /// <summary>One of a few fixed states for the person's words, or the question to ask. The words of each state are the ones people use for it.</summary>
    public static (string? Code, RecordOutcome? Ask) State(RecordContext c, string? words, params (string Code, string Ar, string En, string[] Said)[] states)
    {
        if (words is null) return (null, null);
        var key = RecordArgs.Key(words).ToLowerInvariant();
        foreach (var state in states)
            if (state.Said.Prepend(state.Code).Append(state.Ar).Append(state.En).Any(said => key.Contains(RecordArgs.Key(said).ToLowerInvariant(), StringComparison.Ordinal))) return (state.Code, null);
        return (null, RecordArgs.AskChoice(c, "الحالة", "status", states.Select(s => c.T(s.Ar, s.En)), words));
    }
}

/// <summary>School announcements, by the visibility rule of the announcements page: a manager sees those of the managed school, everybody else only published ones addressed to them.</summary>
public sealed class AnnouncementsTool(AiRole role, RecordScopes scopes, SchoolAccess schools, IOptions<RecordOptions> options) : RecordTool(SharedTools.Prefix(role) + ".announcements", role,
    role == AiRole.SchoolAdmin ? "The school's announcements in ORBIT with status (published, scheduled, draft, archived) and date." : "Announcements of the person's school that were published for them, newest first.",
    new RecordParameter("search", "words of a title (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["title", "status", "date", "pinned"];

    private static readonly Dictionary<string, (string Ar, string En)> States = new() { ["Draft"] = ("مسودة", "Draft"), ["Scheduled"] = ("مجدول", "Scheduled"), ["Published"] = ("منشور", "Published"), ["Archived"] = ("مؤرشف", "Archived") };

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (c.Who.Role != Role || c.SchoolId is not { } school || !await MayReadAsync(c, ct)) return NoAccess(c);
        var (period, ask) = RecordPeriod.Read(c, a);
        if (ask is not null) return ask;
        var db = scopes.Db;
        var manager = Role == AiRole.SchoolAdmin;
        var rows = await db.Set<SchoolAnnouncement>().AsNoTracking()
            .Where(x => x.SchoolId == school && (manager || x.Status == "Published" && db.Set<SchoolAnnouncementRecipient>().Any(r => r.AnnouncementId == x.Id && r.UserId == c.UserId)))
            .Select(x => new { x.Id, x.Title, x.Status, At = x.PublishedAt ?? x.ScheduledAt ?? x.CreatedAt, x.Pinned }).OrderByDescending(x => x.At).ToListAsync(ct);
        if (period is not null) rows = rows.Where(x => period.Holds(x.At)).ToList();
        if (a["search"] is { } search) rows = rows.Where(x => RecordTable.Contains(x.Title, search)).ToList();
        var facts = new List<RecordFact> { new("announcements", "عدد الإعلانات", "Announcements", RecordArgs.Number(rows.Count)) };
        if (manager) facts.AddRange(States.Where(s => rows.Any(r => r.Status == s.Key)).Select(s => new RecordFact(s.Key.ToLowerInvariant(), s.Value.Ar, s.Value.En, RecordArgs.Number(rows.Count(r => r.Status == s.Key)))));
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("إعلانات المدرسة", "School announcements"),
            [new("title", "العنوان", "Title"), new("status", "الحالة", "Status", RecordValueKind.Status), new("date", "التاريخ", "Date", RecordValueKind.Date), new("pinned", "مثبّت", "Pinned", RecordValueKind.Status)],
            rows, x => [x.Title, States.TryGetValue(x.Status, out var name) ? c.T(name.Ar, name.En) : x.Status, SharedTools.When(x.At), x.Pinned ? c.T("نعم", "Yes") : c.T("لا", "No")], facts,
            [new(c.T("إعلانات المدرسة", "School announcements"), "/school-announcements"), .. rows.Take(3).Select(x => new ChatLink(x.Title, $"/school-announcements/{x.Id}"))], RecordTable.Scope(period));
    }

    /// <summary>The membership is read again: an announcement was addressed to the people of that day, and somebody who left the school since then no longer reads it.</summary>
    private async Task<bool> MayReadAsync(RecordContext c, CancellationToken ct) => Role switch
    {
        AiRole.SchoolAdmin => await schools.IsManagerAsync(c.SchoolId!.Value, c.UserId, ct),
        AiRole.Student => await scopes.StudentAsync(c, ct) is not null,
        _ => await (from link in scopes.Db.Set<SchoolTeacher>().AsNoTracking() join teacher in scopes.Db.Set<TeacherRecord>().AsNoTracking() on link.TeacherId equals teacher.Id
                    where teacher.UserId == c.UserId && link.SchoolId == c.SchoolId && link.Status == "Active" select link.Id).AnyAsync(ct)
    };
}

/// <summary>The person's own notifications, from the rows of the notifications page.</summary>
public sealed class NotificationsTool(AiRole role, RecordScopes scopes, NotificationReader reader, IOptions<RecordOptions> options) : RecordTool(SharedTools.Prefix(role) + ".notifications", role,
    "The person's own notifications: message, date and whether it was read.", new RecordParameter("status", "unread or read (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["message", "status", "date"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (c.Who.Role != Role || !await scopes.Db.Users.AsNoTracking().AnyAsync(u => u.Id == c.UserId && u.AccountStatus == "Active", ct)) return NoAccess(c);
        var (state, askState) = SharedTools.State(c, a["status"], ("unread", "غير مقروء", "Unread", ["جديد", "غير مقر", "لم اقرا", "ما قريت", "new"]), ("read", "مقروء", "Read", []));
        if (askState is not null) return askState;
        var (period, ask) = RecordPeriod.Read(c, a);
        if (ask is not null) return ask;
        const int newest = 500;   // a list for reading; the counts below are of the whole box
        var owned = reader.Owned(c.UserId, Role == AiRole.SchoolAdmin);
        if (period is not null)
        {
            var (from, before) = (Reports.ReportContext.StartOf(period.From), Reports.ReportContext.StartOf(period.To.AddDays(1)));
            owned = owned.Where(n => n.CreatedAt >= from && n.CreatedAt < before);
        }
        var counts = new { All = await owned.CountAsync(ct), Unread = await owned.CountAsync(n => n.ReadAt == null, ct) };
        if (state is not null) owned = owned.Where(n => (n.ReadAt == null) == (state == "unread"));
        var rows = await owned.OrderByDescending(n => n.CreatedAt).Take(newest).Select(n => new { n.Message, n.CreatedAt, Unread = n.ReadAt == null }).ToListAsync(ct);
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("إشعاراتي", "My notifications"),
            [new("message", "الإشعار", "Notification"), new("status", "الحالة", "Status", RecordValueKind.Status), new("date", "التاريخ", "Date", RecordValueKind.Date)],
            rows, x => [x.Message, x.Unread ? c.T("غير مقروء", "Unread") : c.T("مقروء", "Read"), SharedTools.When(x.CreatedAt)],
            [new("unread", "غير المقروءة", "Unread", RecordArgs.Number(counts.Unread)), new("all", "كل الإشعارات", "All notifications", RecordArgs.Number(counts.All))],
            [new(c.T("الإشعارات", "Notifications"), Routing.AppRoutes.Notifications)], RecordTable.Scope(period));
    }
}

/// <summary>Learning and staff meetings the person takes part in. Each one passes the check of its own page.</summary>
public sealed class MeetingsTool(AiRole role, RecordScopes scopes, LearningMeetingAccess access, IOptions<RecordOptions> options) : RecordTool(SharedTools.Prefix(role) + ".meetings", role,
    "The person's own learning and staff meetings in a period or with a status, also past or cancelled ones.",
    new RecordParameter("status", "upcoming, past or cancelled (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["title", "subject", "start", "end", "status"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (c.Who.Role != Role || !await scopes.Db.Users.AsNoTracking().AnyAsync(u => u.Id == c.UserId && u.AccountStatus == "Active", ct)) return NoAccess(c);
        var (state, askState) = SharedTools.State(c, a["status"], ("cancelled", "ملغى", "Cancelled", ["ملغ", "canceled"]), ("past", "سابق", "Past", ["سابق", "ماضي", "انته", "previous", "completed"]),
            ("upcoming", "قادم", "Upcoming", ["قادم", "جاي", "مجدول", "scheduled", "next", "coming"]));
        if (askState is not null) return askState;
        var (period, ask) = RecordPeriod.Read(c, a);
        if (ask is not null) return ask;
        string State(LearningMeeting m) => m.Status == "Cancelled" ? "cancelled" : m.EndAt <= c.UtcNow ? "past" : "upcoming";
        var found = await access.Visible(c.UserId, Role == AiRole.Student).AsNoTracking().OrderByDescending(m => m.StartAt).Take(200).ToListAsync(ct);
        var rows = new List<LearningMeeting>();
        foreach (var meeting in found.Where(m => (state is null || State(m) == state) && (period is null || period.Holds(RecordPeriod.LocalDay(m.StartAt)))))
            if (await access.CanRead(meeting, c.UserId, ct)) rows.Add(meeting);
        rows = [.. rows.Where(m => State(m) == "upcoming").OrderBy(m => m.StartAt), .. rows.Where(m => State(m) != "upcoming")];
        string Shown(LearningMeeting m) => State(m) switch { "cancelled" => c.T("ملغى", "Cancelled"), "past" => c.T("سابق", "Past"), _ => c.T("قادم", "Upcoming") };
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("اجتماعاتي", "My meetings"),
            [new("title", "العنوان", "Title"), new("subject", "المادة", "Subject"), new("start", "يبدأ", "Starts", RecordValueKind.Date), new("end", "ينتهي", "Ends", RecordValueKind.Date), new("status", "الحالة", "Status", RecordValueKind.Status)],
            rows, m => [m.Title, m.Subject.Length == 0 ? "-" : m.Subject, SharedTools.When(m.StartAt), SharedTools.When(m.EndAt), Shown(m)],
            [new("upcoming", "القادمة", "Upcoming", RecordArgs.Number(rows.Count(m => State(m) == "upcoming"))), new("meetings", "المعروضة", "Listed", RecordArgs.Number(rows.Count))],
            [new(c.T("الاجتماعات", "Meetings"), "/meetings/learning")], RecordTable.Scope(period));
    }
}

/// <summary>Job interviews: for a manager those of the managed school, for a teacher only the own ones, as on the interviews page.</summary>
public sealed class InterviewsTool(AiRole role, RecordScopes scopes, SchoolAccess schools, IStringLocalizer<TeacherPagesResource> texts, IOptions<RecordOptions> options) : RecordTool(SharedTools.Prefix(role) + ".interviews", role,
    role == AiRole.SchoolAdmin ? "Job interviews of the school: applicant, vacancy, time, way and status." : "The teacher's own job interviews: school, vacancy, time, way and status.",
    new RecordParameter("status", "scheduled, completed or cancelled (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["who", "vacancy", "start", "mode", "status"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (c.Who.Role != Role || !await scopes.Db.Users.AsNoTracking().AnyAsync(u => u.Id == c.UserId && u.AccountStatus == "Active", ct)) return NoAccess(c);
        var manager = Role == AiRole.SchoolAdmin;
        if (manager && (c.SchoolId is not { } own || !await schools.IsManagerAsync(own, c.UserId, ct))) return NoAccess(c);
        var (state, askState) = SharedTools.State(c, a["status"], ("Cancelled", "ملغاة", "Cancelled", ["ملغ", "canceled"]), ("Completed", "منتهية", "Completed", ["سابق", "تمت", "انته", "past", "done"]),
            ("Scheduled", "مجدولة", "Scheduled", ["قادم", "جاي", "upcoming", "next"]));
        if (askState is not null) return askState;
        var (period, ask) = RecordPeriod.Read(c, a);
        if (ask is not null) return ask;
        var db = scopes.Db;
        var rows = await (from interview in db.Set<RecruitmentInterview>().AsNoTracking()
                          join application in db.Set<RecruitmentApplication>().AsNoTracking() on interview.ApplicationId equals application.Id
                          join job in db.Set<RecruitmentOpportunity>().AsNoTracking() on interview.OpportunityId equals job.Id
                          join school in db.Set<School>().AsNoTracking() on interview.SchoolId equals school.Id
                          where manager ? interview.SchoolId == c.SchoolId : db.Set<TeacherRecord>().Any(t => t.Id == application.TeacherId && t.UserId == c.UserId)
                          orderby interview.StartAt descending
                          select new { interview.Id, Who = manager ? application.TeacherName : school.Name, job.Title, interview.StartAt, interview.Mode, interview.Status }).ToListAsync(ct);
        if (state is not null) rows = rows.Where(x => x.Status == state).ToList();
        if (period is not null) rows = rows.Where(x => period.Holds(x.StartAt)).ToList();
        // What is still to come is what people ask for, so it comes first and the nearest one leads.
        bool Coming(string status, DateTimeOffset start) => status == "Scheduled" && start.UtcDateTime > c.UtcNow;
        rows = [.. rows.Where(x => Coming(x.Status, x.StartAt)).OrderBy(x => x.StartAt), .. rows.Where(x => !Coming(x.Status, x.StartAt))];
        return RecordTable.Of(this, c, a, options.Value.PageSize, manager ? ("مقابلات التوظيف", "Job interviews") : ("مقابلاتي", "My interviews"),
            [manager ? new("who", "المتقدم", "Applicant", RecordValueKind.Person) : new("who", "المدرسة", "School"), new("vacancy", "الشاغر", "Vacancy"), new("start", "الموعد", "Time", RecordValueKind.Date),
             new("mode", "الطريقة", "Way", RecordValueKind.Status), new("status", "الحالة", "Status", RecordValueKind.Status)],
            rows, x => [x.Who, x.Title, SharedTools.When(x.StartAt), Way(c, x.Mode), texts["Career.Status." + x.Status].Value],
            [new("upcoming", "القادمة", "Upcoming", RecordArgs.Number(rows.Count(x => Coming(x.Status, x.StartAt)))), new("interviews", "المعروضة", "Listed", RecordArgs.Number(rows.Count))],
            [new(c.T("المقابلات", "Interviews"), manager ? $"/meetings?schoolId={c.SchoolId}" : "/meetings"), .. rows.Take(3).Select(x => new ChatLink(x.Title + " · " + x.Who, $"/meetings/interviews/{x.Id}"))], RecordTable.Scope(period));
    }

    private static string Way(RecordContext c, string mode) => mode switch { "Online" => c.T("عن بعد", "Online"), "InPerson" or "Onsite" or "OnSite" => c.T("حضوري", "In person"), "" => "-", _ => mode };
}
