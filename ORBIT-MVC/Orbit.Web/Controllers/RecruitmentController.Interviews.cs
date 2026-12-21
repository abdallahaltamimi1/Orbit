using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

public sealed partial class RecruitmentController
{
    private static readonly TimeZoneInfo Amman = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");

    [Authorize(Roles = "School,Teacher")]
    [HttpGet("/meetings")]
    public async Task<IActionResult> Meetings([FromQuery] Guid? schoolId, [FromQuery] string? status, [FromQuery] int page, CancellationToken ct)
    {
        if (!ModelState.IsValid || !ValidPage(page) || status is not (null or "Scheduled" or "Completed" or "Cancelled")) return BadRequest();
        if (schoolId.HasValue && User.IsInRole("School") && await Manager(schoolId.Value, ct) is null) return Forbid();
        if (User.IsInRole("School") && await CurrentActor("School", ct) is not Guid) return Forbid();
        if (!User.IsInRole("School") && await CurrentTeacher(ct) is null) return Forbid();
        var visible = await VisibleApplications(ct);
        var query = from interview in Interviews
                    join application in visible on interview.ApplicationId equals application.Id
                    join job in Opportunities on interview.OpportunityId equals job.Id
                    join school in db.Set<School>() on interview.SchoolId equals school.Id
                    where (!schoolId.HasValue || school.Id == schoolId) && (status == null || interview.Status == status)
                    orderby interview.StartAt descending, interview.Id descending
                    select new InterviewCard(interview.Id, application.Id, job.Id, job.Title, application.TeacherName,
                        school.Name, interview.Status, interview.StartAt);
        var rows = await query.Skip(Offset(page)).Take(PageSize + 1).ToListAsync(ct);
        return View(new MeetingPage(schoolId, status, rows.Take(PageSize).ToList(), Math.Max(page, 1), rows.Count > PageSize));
    }

    [Authorize(Roles = "School,Teacher")]
    [HttpGet("/meetings/interviews/{id:guid}")]
    public async Task<IActionResult> Interview([FromRoute] Guid id, CancellationToken ct)
    {
        var visible = await VisibleApplications(ct);
        var row = await (from interview in Interviews
                         join application in visible on interview.ApplicationId equals application.Id
                         join job in Opportunities on interview.OpportunityId equals job.Id
                         join school in db.Set<School>() on interview.SchoolId equals school.Id
                         where interview.Id == id
                         select new { Interview = interview, Application = application, job.Title, School = school.Name })
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (row is null) return NotFound();
        var manager = await Manager(row.Interview.SchoolId, ct) is not null;
        return View(new InterviewPage(row.Interview, row.Application.TeacherName, row.Application.Status, row.Title, row.School, manager,
            manager ? await History(row.Interview.SchoolId, row.Interview.OpportunityId, row.Application.Id, row.Interview.Id, ct) : []));
    }

    [Authorize(Roles = "School")]
    [HttpPost("/applications/{applicationId:guid}/interviews")]
    [HttpPost("/applications/{applicationId:guid}/interviews/{id:guid}")]
    public async Task<IActionResult> SaveInterview([FromRoute] Guid applicationId, [FromRoute] Guid? id,
        [FromForm] InterviewInput input, CancellationToken ct)
    {
        var school = await ManagedApplicationSchool(applicationId, ct);
        if (!school.HasValue) return NotFound();
        if (!ModelState.IsValid || input.Operation is not ("schedule" or "cancel" or "complete") ||
            (!id.HasValue && input.Operation != "schedule"))
            return Error(400, Orbit.Web.ServerText.Say("بيانات المقابلة غير صالحة.", "The interview details are not valid."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(school.Value, ct) || await Manager(school.Value, ct) is not Guid actor) return Forbid();
        var application = await Applications.SingleAsync(a => a.Id == applicationId && a.SchoolId == school, ct);
        var row = new RecruitmentInterview { Id = Guid.NewGuid(), SchoolId = school.Value,
            OpportunityId = application.OpportunityId, ApplicationId = applicationId };
        if (id.HasValue)
        {
            var existing = await Interviews.SingleOrDefaultAsync(item => item.Id == id && item.ApplicationId == applicationId &&
                item.SchoolId == school, ct);
            if (existing is null) return NotFound();
            if (existing.Status != "Scheduled" || !CurrentVersion(existing.Version, input.Version)) return Stale();
            row = existing;
        }
        if (Terminal(application.Status)) return Stale();
        var before = id.HasValue ? InterviewSnapshot(row) : null;
        var reason = Clean(input.Reason);
        var now = DateTimeOffset.UtcNow;
        string action;
        switch (input.Operation)
        {
            case "schedule":
                if (id.HasValue && reason.Length == 0) return Error(400, Orbit.Web.ServerText.Say("أدخل سبب إعادة الجدولة.", "Enter the reason for rescheduling."));
                if (!TryStart(input.Start, out var start) || start <= now || input.Duration is not (>= 15 and <= 180))
                    return Error(400, Orbit.Web.ServerText.Say("اختر موعدًا مستقبليًا بتوقيت عمّان ومدة بين ١٥ و١٨٠ دقيقة.", "Choose a future time (Amman time) and a duration between 15 and 180 minutes."));
                var location = Clean(input.Location);
                var url = Clean(input.ExternalUrl);
                if (input.Mode is not ("Online" or "InPerson") || (input.Mode == "Online" ? !SecureLink(url) : location.Length == 0))
                    return Error(400, Orbit.Web.ServerText.Say("أدخل رابط HTTPS صالحًا أو موقعًا للمقابلة الحضورية.", "Enter a valid HTTPS link or a location for an in-person interview."));
                var end = start.AddMinutes(input.Duration.Value);
                if (id.HasValue && row.StartAt == start && row.EndAt == end && row.Mode == input.Mode &&
                    row.Location == (input.Mode == "InPerson" ? location : "") &&
                    row.ExternalUrl == (input.Mode == "Online" ? url : "") && row.Notes == Clean(input.Notes))
                    return RedirectToAction(nameof(Interview), new { id = row.Id });

                // The applicant is a real participant across schools. No interviewer or room is allocated.
                if (!await db.Database.SqlQuery<int>($"""
                    SELECT 1 AS [Value] FROM dbo.Teachers WITH (UPDLOCK,HOLDLOCK) WHERE Id={application.TeacherId}
                    """).AnyAsync(ct)) return NotFound();
                if (!await (from teacher in db.Set<TeacherRecord>()
                            join account in db.Users on teacher.UserId equals account.Id
                            where teacher.Id == application.TeacherId && account.AccountStatus == "Active" && !account.MustChangePassword
                            select teacher.Id).AnyAsync(ct))
                    return Error(409, Orbit.Web.ServerText.Say("حساب المتقدّم غير متاح لجدولة مقابلة.", "The applicant's account is not available for scheduling an interview."));
                if (await (from meeting in Interviews
                           join applicant in Applications on meeting.ApplicationId equals applicant.Id
                           where applicant.TeacherId == application.TeacherId && meeting.Id != row.Id && meeting.Status == "Scheduled" &&
                               meeting.StartAt < end && meeting.EndAt > start
                           select meeting.Id).AnyAsync(ct)) return Error(409, Orbit.Web.ServerText.Say("يتعارض الموعد مع مقابلة أخرى للمتقدّم.", "The time conflicts with another interview of the applicant."));

                now = DateTimeOffset.UtcNow;
                if (start <= now) return Error(400, Orbit.Web.ServerText.Say("اختر موعدًا مستقبليًا.", "Choose a future time."));
                row.Mode = input.Mode;
                row.Location = input.Mode == "InPerson" ? location : "";
                row.ExternalUrl = input.Mode == "Online" ? url : "";
                row.Notes = Clean(input.Notes);
                row.StartAt = start;
                row.EndAt = end;
                if (!id.HasValue) db.Add(row);
                action = id.HasValue ? "InterviewRescheduled" : "InterviewScheduled";
                break;
            case "cancel":
                if (reason.Length == 0) return Error(400, Orbit.Web.ServerText.Say("أدخل سبب إلغاء المقابلة.", "Enter the reason for cancelling the interview."));
                row.Status = "Cancelled";
                action = "InterviewCancelled";
                break;
            default:
                if (row.EndAt > now) return Error(409, Orbit.Web.ServerText.Say("يمكن إكمال المقابلة بعد موعد انتهائها.", "The interview can be completed after its end time."));
                row.Status = "Completed";
                action = "InterviewCompleted";
                break;
        }
        row.UpdatedAt = now;
        Audit(actor, now, row.SchoolId, row.OpportunityId, row.ApplicationId, row.Id, action,
            before, InterviewSnapshot(row), reason);
        return await Commit(transaction, ct, () => notifications.Interview(application, row, ct)) ? RedirectToAction(nameof(Interview), new { id = row.Id }) : Stale();
    }

    private static bool TryStart(string? value, out DateTimeOffset utc)
    {
        utc = default;
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) ||
            local.Year is < 1900 or > 9998 || Amman.IsInvalidTime(local) || Amman.IsAmbiguousTime(local)) return false;
        utc = new DateTimeOffset(local, Amman.GetUtcOffset(local)).ToUniversalTime();
        return true;
    }

    private static bool SecureLink(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps &&
        link.Host.Length > 0 && link.UserInfo.Length == 0 && !value.Any(char.IsControl);

    private static string InterviewSnapshot(RecruitmentInterview row) => JsonSerializer.Serialize(new
    {
        row.Status, row.StartAt, row.EndAt, row.Mode, row.Location, row.ExternalUrl, row.Notes
    });

    public sealed class InterviewInput
    {
        public string? Operation { get; set; }
        public string? Version { get; set; }
        public string? Start { get; set; }
        public int? Duration { get; set; }
        public string? Mode { get; set; }
        [StringLength(500)] public string? Location { get; set; }
        [StringLength(1000)] public string? ExternalUrl { get; set; }
        [StringLength(1500)] public string? Notes { get; set; }
        [StringLength(500)] public string? Reason { get; set; }
    }

    public sealed record InterviewCard(Guid Id, Guid ApplicationId, Guid OpportunityId, string Job, string Teacher,
        string School, string Status, DateTimeOffset StartAt);
    public sealed record MeetingPage(Guid? SchoolId, string? Status, List<InterviewCard> Interviews, int Page, bool HasNext);
    public sealed record InterviewPage(RecruitmentInterview Interview, string Teacher, string ApplicationStatus,
        string Job, string School, bool Manager, List<AuditLine> History);
}

