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
        if (input.Operation == "schedule") ValidateSchedule(input, id.HasValue);
        if (input.Operation == "cancel" && Clean(input.Reason).Length == 0)
            ModelState.AddModelError(nameof(input.Reason), ServerText.Say("أدخل سبب إلغاء المقابلة.", "Enter the reason for cancelling the interview."));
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
                var problem = await PrepareSchedule(application, row, id, input, ct);
                if (problem is not null) return problem;
                action = id.HasValue ? "InterviewRescheduled" : "InterviewScheduled";
                break;
            case "cancel":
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

    // Both portfolio invitations and existing applications use the same interview checks and conflict rule.
    private async Task<IActionResult?> PrepareSchedule(RecruitmentApplication application, RecruitmentInterview row,
        Guid? id, InterviewInput input, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (!TryStart(input.Start, out var start) || start <= now) return PastInterview();
        var location = Clean(input.Location);
        var url = Clean(input.ExternalUrl);
        var end = start.AddMinutes(input.Duration!.Value);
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
        if (start <= now) return PastInterview();
        row.Mode = input.Mode!;
        row.Location = input.Mode == "InPerson" ? location : "";
        row.ExternalUrl = input.Mode == "Online" ? url : "";
        row.Notes = Clean(input.Notes);
        row.StartAt = start;
        row.EndAt = end;
        if (!id.HasValue) db.Add(row);
        return null;
    }

    [Authorize(Roles = "School")]
    [HttpPost("/schools/{schoolId:guid}/teachers/{teacherId:guid}/interview-invitations")]
    public async Task<IActionResult> InviteToInterview([FromRoute] Guid schoolId, [FromRoute] Guid teacherId,
        [FromForm] Guid jobId, [FromForm] InterviewInput input, CancellationToken ct)
    {
        if (await Manager(schoolId, ct) is null) return Forbid();
        if (input.Operation == "schedule") ValidateSchedule(input, false);
        if (jobId == Guid.Empty) ModelState.AddModelError(nameof(jobId), FormValidation.Select);
        if (!ModelState.IsValid || input.Operation != "schedule" || jobId == Guid.Empty) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId, ct) || await Manager(schoolId, ct) is not Guid actor) return Forbid();
        var job = await Opportunities.SingleOrDefaultAsync(row => row.Id == jobId && row.SchoolId == schoolId &&
            row.Status == "Published", ct);
        if (job is null) return NotFound();
        // A portfolio is visible to this manager only while its teacher is available and shares it with schools.
        var teacher = await (from row in db.Set<TeacherRecord>()
                             join account in db.Users on row.UserId equals account.Id
                             where row.Id == teacherId && row.Available && row.ShareWithSchools &&
                                 account.AccountStatus == "Active" && !account.MustChangePassword
                             select row).SingleOrDefaultAsync(ct);
        if (teacher is null || !Complete(teacher)) return NotFound();
        var application = await Applications.SingleOrDefaultAsync(row => row.OpportunityId == jobId && row.TeacherId == teacherId, ct);
        if (application is not null && Terminal(application.Status)) return Stale();
        var now = DateTimeOffset.UtcNow;
        if (application is null)
        {
            application = new RecruitmentApplication
            {
                Id = Guid.NewGuid(), SchoolId = schoolId, OpportunityId = jobId, TeacherId = teacher.Id,
                TeacherName = teacher.FullName, Qualification = teacher.Qualification!,
                ExperienceYears = teacher.ExperienceYears, CreatedAt = now, UpdatedAt = now,
                SubjectName = await db.Set<SubjectCatalogEntry>().Where(subject => subject.Id == teacher.PrimarySubjectId)
                    .Select(subject => subject.NameAr ?? subject.NameEn).SingleOrDefaultAsync(ct)
            };
            db.Add(application);
            // This recruitment case was started by the school, not submitted by the teacher.
            Audit(actor, now, schoolId, jobId, application.Id, null, "InterviewInvited", null, State(application.Status));
        }
        var interview = new RecruitmentInterview { Id = Guid.NewGuid(), SchoolId = schoolId,
            OpportunityId = jobId, ApplicationId = application.Id };
        var problem = await PrepareSchedule(application, interview, null, input, ct);
        if (problem is not null) return problem;
        interview.UpdatedAt = DateTimeOffset.UtcNow;
        Audit(actor, interview.UpdatedAt, schoolId, jobId, application.Id, interview.Id,
            "InterviewScheduled", null, InterviewSnapshot(interview));
        return await Commit(transaction, ct, () => notifications.Interview(application, interview, ct))
            ? RedirectToAction(nameof(Interview), new { id = interview.Id }) : Stale();
    }

    private static string FutureInterview => ServerText.Say("يجب أن يكون موعد المقابلة في المستقبل.", "The interview date must be in the future.");

    private IActionResult PastInterview()
    {
        ModelState.AddModelError(nameof(InterviewInput.Start), FutureInterview);
        return Error(400, FutureInterview);
    }

    // Both scheduling routes validate every applicable field before opening a transaction.
    private void ValidateSchedule(InterviewInput input, bool rescheduling)
    {
        if (!TryStart(input.Start, out var start) || start <= DateTimeOffset.UtcNow)
            ModelState.AddModelError(nameof(input.Start), FutureInterview);
        if (input.Duration is not (>= 15 and <= 180))
            ModelState.AddModelError(nameof(input.Duration), ServerText.Say("أدخل مدة من 15 إلى 180 دقيقة.", "Enter a duration between 15 and 180 minutes."));
        if (input.Mode is not ("Online" or "InPerson"))
            ModelState.AddModelError(nameof(input.Mode), FormValidation.Select);
        if (input.Mode == "Online" && !SecureLink(Clean(input.ExternalUrl)))
            ModelState.AddModelError(nameof(input.ExternalUrl), ServerText.Say("أدخل رابط اجتماع صالحًا يبدأ بـ HTTPS.", "Please enter a valid HTTPS meeting link."));
        if (input.Mode == "InPerson" && Clean(input.Location).Length == 0)
            ModelState.AddModelError(nameof(input.Location), ServerText.Say("يرجى إدخال موقع المقابلة.", "Please enter the interview location."));
        if (rescheduling && Clean(input.Reason).Length == 0)
            ModelState.AddModelError(nameof(input.Reason), ServerText.Say("أدخل سبب إعادة الجدولة.", "Enter the reason for rescheduling."));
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

