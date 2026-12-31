using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Resources;
using Orbit.Web.Routing;

namespace Orbit.Web.Controllers;

[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed partial class RecruitmentController(OrbitIdentityContext db, SchoolAccess schools, UserManager<OrbitUser> users, DbContextOptions<OrbitIdentityContext> options, NotificationWriter notifications, SubscriptionEntitlements entitlements, IStringLocalizer<PublicPagesResource> publicText) : Controller
{
    private const int PageSize = 20;
    private const string JobRoute = "/schools/{schoolId:guid}/opportunities";
    private static readonly string[] ApplicationStatuses = ["Pending", "Review", "Shortlisted", "Accepted", "Rejected"];
    private IQueryable<RecruitmentOpportunity> Opportunities => db.Set<RecruitmentOpportunity>();
    private IQueryable<RecruitmentApplication> Applications => db.Set<RecruitmentApplication>();
    private IQueryable<RecruitmentInterview> Interviews => db.Set<RecruitmentInterview>();

    [HttpGet(AppRoutes.Jobs)]
    public async Task<IActionResult> Jobs([FromQuery] Guid? id, [FromQuery] string? search, [FromQuery] int page,
        [FromQuery] string? subject, [FromQuery] string? location, [FromQuery] string? grade,
        [FromQuery] int? maxExperience, CancellationToken ct)
    {
        if (!ModelState.IsValid || !ValidPage(page) || search?.Length > 150 || subject?.Length > 100 ||
            location?.Length > 100 || grade?.Length > 50 || maxExperience is < 0 or > 60) return BadRequest();
        if (!options.Extensions.Any(extension => extension.Info.IsDatabaseProvider))
            return id.HasValue ? NotFound() : View("~/Views/Public/Jobs.cshtml", new JobsPage(null, [], search, 1, false, subject, location, grade, maxExperience));
        var teacher = await CurrentTeacher(ct);
        var manager = await CurrentActor("School", ct);
        var managed = schools.ManagedSchools(manager ?? Guid.Empty);
        var published = from job in Opportunities
                        join school in db.Set<School>() on job.SchoolId equals school.Id
                        where job.Status == "Published" && school.Status == "Approved"
                        select job;
        var teacherId = teacher?.Id;
        if (id is Guid key)
        {
            var visible = Opportunities.Where(job => published.Any(p => p.Id == job.Id) ||
                managed.Contains(job.SchoolId) || Applications.Any(a => a.OpportunityId == job.Id && a.TeacherId == teacherId));
            var detail = await JobDetails(visible, key, ct);
            if (detail is null) return NotFound();
            var ownApplication = teacher is null ? null : await Applications.Where(a => a.OpportunityId == key && a.TeacherId == teacher.Id)
                .Select(a => (Guid?)a.Id).SingleOrDefaultAsync(ct);
            return View("Job", new JobPage(detail, null, [], [], 1, false, ownApplication,
                teacher is not null && Complete(teacher) && await published.AnyAsync(job => job.Id == key, ct)));
        }
        search = search?.Trim(); subject = subject?.Trim(); location = location?.Trim(); grade = grade?.Trim();
        if (!string.IsNullOrEmpty(search)) published = published.Where(job => job.Title.Contains(search) ||
            db.Set<School>().Any(school => school.Id == job.SchoolId && school.Name.Contains(search)));
        if (!string.IsNullOrEmpty(subject)) published = published.Where(job =>
            db.Set<SubjectCatalogEntry>().Any(item => item.Id == job.SubjectId &&
                (item.NameEn.Contains(subject) || (item.NameAr != null && item.NameAr.Contains(subject)))));
        if (!string.IsNullOrEmpty(location)) published = published.Where(job => job.Location.Contains(location));
        if (!string.IsNullOrEmpty(grade)) published = published.Where(job => job.Grades.Contains(grade));
        if (maxExperience is int years) published = published.Where(job => job.Experience <= years);
        var items = await JobCards(published)
            .Skip(Offset(page)).Take(PageSize + 1).ToListAsync(ct);
        return View("~/Views/Public/Jobs.cshtml", new JobsPage(null, items.Take(PageSize).ToList(), search, Math.Max(page, 1), items.Count > PageSize,
            subject, location, grade, maxExperience));
    }

    [Authorize(Roles = "School")]
    [HttpGet(JobRoute)]
    public async Task<IActionResult> Manage([FromRoute] Guid schoolId, [FromQuery] int page, CancellationToken ct)
    {
        if (await Manager(schoolId, ct) is null) return Forbid();
        if (!ValidPage(page)) return BadRequest();
        var items = await JobCards(Opportunities.Where(job => job.SchoolId == schoolId))
            .Skip(Offset(page)).Take(PageSize + 1).ToListAsync(ct);
        ViewData["Subjects"] = await Subjects(null, ct);
        return View("SchoolOpportunities", new JobsPage(schoolId, items.Take(PageSize).ToList(), null, Math.Max(page, 1), items.Count > PageSize));
    }

    [Authorize(Roles = "School")]
    [HttpGet(JobRoute + "/create")]
    public async Task<IActionResult> Create([FromRoute] Guid schoolId, CancellationToken ct)
    {
        if (await Manager(schoolId, ct) is null) return Forbid();
        return View(new JobEditor(schoolId, null, await Subjects(null, ct)));
    }

    [Authorize(Roles = "School")]
    [HttpGet(JobRoute + "/{id:guid}")]
    public async Task<IActionResult> ManageJob([FromRoute] Guid schoolId, [FromRoute] Guid id, [FromQuery] int page,
        [FromQuery] string? search, [FromQuery] string? status, [FromQuery] string? sort, CancellationToken ct)
    {
        if (await Manager(schoolId, ct) is null) return Forbid();
        if (!ValidPage(page)) return BadRequest();
        search = search?.Trim();
        status = string.IsNullOrEmpty(status) ? null : status;
        sort = string.IsNullOrEmpty(sort) ? "newest" : sort;
        if (search?.Length > 150 || sort is not ("newest" or "oldest") ||
            (status is not null && !ApplicationStatuses.Contains(status))) return BadRequest();
        var detail = await JobDetails(Opportunities.Where(job => job.SchoolId == schoolId), id, ct);
        if (detail is null) return NotFound();

        // The statistic cards count every application of this opportunity; only the table below is filtered.
        var all = Applications.Where(a => a.SchoolId == schoolId && a.OpportunityId == id);
        var stats = await ApplicationStatistics(all, ct);
        var shown = all;
        if (status is not null) shown = shown.Where(a => a.Status == status);
        if (!string.IsNullOrEmpty(search)) shown = shown.Where(a => a.TeacherName.Contains(search));

        var items = await ApplicationCards(shown, sort == "oldest").Skip(Offset(page)).Take(PageSize + 1).ToListAsync(ct);
        var subjects = detail.Job.Status == "Closed" ? [] : await Subjects(detail.Job.SubjectId, ct);
        return View("Job", new JobPage(detail, new JobEditor(schoolId, detail.Job, subjects), items.Take(PageSize).ToList(),
            await History(schoolId, id, null, null, ct), Math.Max(page, 1), items.Count > PageSize, null, false,
            stats, new ApplicationFilter(search, status, sort)));
    }

    [Authorize(Roles = "School")]
    [HttpPost(JobRoute + "/create")]
    [HttpPost(JobRoute + "/{id:guid}")]
    public async Task<IActionResult> SaveJob([FromRoute] Guid schoolId, [FromRoute] Guid? id, [FromForm] JobInput input, CancellationToken ct)
    {
        if (await Manager(schoolId, ct) is null) return Forbid();
        if (!ModelState.IsValid || input.Operation is not ("save" or "publish" or "close") ||
            (!id.HasValue && input.Operation != "save")) return Error(400, publicText["Jobs.InvalidOpportunity"]);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId, ct) || await Manager(schoolId, ct) is not Guid actor) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var job = new RecruitmentOpportunity { Id = Guid.NewGuid(), SchoolId = schoolId, CreatedAt = now };
        if (id.HasValue)
        {
            var existing = await Opportunities.SingleOrDefaultAsync(row => row.Id == id && row.SchoolId == schoolId, ct);
            if (existing is null) return NotFound();
            if (!CurrentVersion(existing.Version, input.Version)) return Stale();
            job = existing;
        }
        var before = id.HasValue ? JobSnapshot(job) : null;
        string action;
        switch (input.Operation)
        {
            case "save":
                if (job.Status == "Closed") return Stale();
                if (string.IsNullOrWhiteSpace(input.Title)) ModelState.AddModelError(nameof(input.Title), FormValidation.Required);
                if (string.IsNullOrWhiteSpace(input.Location)) ModelState.AddModelError(nameof(input.Location), FormValidation.Required);
                if (input.Employment is not ("FullTime" or "PartTime")) ModelState.AddModelError(nameof(input.Employment), FormValidation.Select);
                if (input.Experience is not (>= 0 and <= 60))
                    ModelState.AddModelError(nameof(input.Experience), ServerText.Say("أدخل عدد سنوات الخبرة من 0 إلى 60.", "Enter 0 to 60 years of experience."));
                if (!await db.Set<SubjectCatalogEntry>().AnyAsync(s => s.Id == input.SubjectId && s.IsActive, ct))
                    ModelState.AddModelError(nameof(input.SubjectId), FormValidation.Select);
                if (!ModelState.IsValid || input.Title is null || input.Location is null || input.Employment is null || input.Experience is null)
                    return Error(400, publicText["Jobs.InvalidFields"]);
                job.SubjectId = input.SubjectId;
                job.Title = input.Title.Trim();
                job.Location = input.Location.Trim();
                job.Employment = input.Employment;
                job.Experience = input.Experience.Value;
                job.Grades = Clean(input.Grades);
                job.Skills = Clean(input.Skills);
                job.Qualifications = Clean(input.Qualifications);
                job.Description = Clean(input.Description);
                if (!id.HasValue) db.Add(job);
                action = id.HasValue ? "JobEdited" : "JobCreated";
                break;
            case "publish":
                if (job.Status != "Draft" || !await db.Set<SubjectCatalogEntry>().AnyAsync(s => s.Id == job.SubjectId && s.IsActive, ct))
                    return Error(409, publicText["Jobs.InactiveSubject"]);
                if (!await entitlements.CanPublishJob(schoolId, now, ct))
                    return Error(403, publicText["Jobs.PlanLimit"]);
                job.Status = "Published";
                action = "JobPublished";
                await entitlements.RecordPublication("School", schoolId, actor,
                    SubscriptionResourceKind.Job, job.Id, now, ct);
                break;
            default:
                if (job.Status != "Published") return Stale();
                job.Status = "Closed";
                action = "JobClosed";
                break;
        }
        job.UpdatedAt = now;
        Audit(actor, now, job.SchoolId, job.Id, null, null, action, before, JobSnapshot(job));
        return await Commit(transaction, ct, input.Operation == "publish" ? () => notifications.Opportunity(job, ct) : null) ? RedirectToAction(nameof(ManageJob), new { schoolId, id = job.Id }) : Stale();
    }

    [Authorize(Roles = "Teacher")]
    [HttpPost("/jobs/{id:guid}/apply")]
    public async Task<IActionResult> Apply([FromRoute] Guid id, [FromForm] ApplyInput input, CancellationToken ct)
    {
        var profile = await CurrentTeacher(ct);
        if (profile is null) return Forbid();
        if (!input.Consent) ModelState.AddModelError(nameof(input.Consent), ServerText.Say("وافق على مشاركة الطلب للمتابعة.", "Confirm your consent to submit this application."));
        if (!ModelState.IsValid || !input.Consent || !Complete(profile))
            return Error(400, publicText["Jobs.InvalidApplication"]);
        var school = await Opportunities.Where(job => job.Id == id && job.Status != "Draft")
            .Select(job => (Guid?)job.SchoolId).SingleOrDefaultAsync(ct);
        if (!school.HasValue) return NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(school.Value, ct)) return NotFound();
        profile = await CurrentTeacher(ct);
        if (profile is null || !Complete(profile)) return Forbid();
        if (!await (from job in Opportunities
                    join owner in db.Set<School>() on job.SchoolId equals owner.Id
                    where job.Id == id && job.SchoolId == school && owner.Status == "Approved" && job.Status == "Published"
                    select job.Id).AnyAsync(ct)) return Error(409, publicText["Jobs.NotAvailable"]);
        if (await Applications.AnyAsync(a => a.OpportunityId == id && a.TeacherId == profile.Id, ct))
            return Error(409, publicText["Jobs.AlreadyApplied"]);
        var now = DateTimeOffset.UtcNow;
        var application = new RecruitmentApplication { Id = Guid.NewGuid(), SchoolId = school.Value, OpportunityId = id,
            TeacherId = profile.Id, TeacherName = profile.FullName, Qualification = profile.Qualification!,
            ExperienceYears = profile.ExperienceYears, Message = Clean(input.Message), CreatedAt = now, UpdatedAt = now,
            SubjectName = await db.Set<SubjectCatalogEntry>().Where(s => s.Id == profile.PrimarySubjectId)
                .Select(s => s.NameAr ?? s.NameEn).SingleOrDefaultAsync(ct) };
        db.Add(application);
        Audit(profile.UserId!.Value, now, school.Value, id, application.Id, null, "Applied", null, State(application.Status));
        return await Commit(transaction, ct, () => notifications.ApplicationReceived(application, ct)) ? RedirectToAction(nameof(Application), new { id = application.Id }) : Stale();
    }

    [Authorize(Roles = "Teacher")]
    [HttpGet(AppRoutes.Applications)]
    public async Task<IActionResult> MyApplications([FromQuery] int page, CancellationToken ct)
    {
        var teacher = await CurrentTeacher(ct);
        if (teacher is null) return Forbid();
        if (!ValidPage(page)) return BadRequest();
        var items = await ApplicationCards(Applications.Where(row => row.TeacherId == teacher.Id))
            .Skip(Offset(page)).Take(PageSize + 1).ToListAsync(ct);
        return View("~/Views/Activity/Applications.cshtml", new ApplicationList(items.Take(PageSize).ToList(), Math.Max(page, 1), items.Count > PageSize));
    }

    [Authorize(Roles = "School,Teacher")]
    [HttpGet("/applications/{id:guid}")]
    public async Task<IActionResult> Application([FromRoute] Guid id, CancellationToken ct)
    {
        var visible = await VisibleApplications(ct);
        var details = await (from application in visible
                             join job in Opportunities on application.OpportunityId equals job.Id
                             join school in db.Set<School>() on application.SchoolId equals school.Id
                             where application.Id == id
                             select new { Application = application, job.Title, School = school.Name }).SingleOrDefaultAsync(ct);
        if (details is null) return NotFound();
        var row = details.Application;
        var manager = await Manager(row.SchoolId, ct) is not null;
        var meetings = await Interviews.Where(item => item.ApplicationId == id)
            .OrderByDescending(item => item.StartAt).ThenBy(item => item.Id).ToListAsync(ct);
        var invitedBySchool = await db.Set<RecruitmentAudit>().AnyAsync(audit => audit.ApplicationId == id &&
            audit.SchoolId == row.SchoolId && audit.Action == "InterviewInvited", ct);
        var canViewPortfolio = manager && await ApplicantProfiles(id, row.SchoolId).AnyAsync(ct);
        return View(new ApplicationPage(row, details.Title, details.School, manager, meetings,
            manager ? await History(row.SchoolId, row.OpportunityId, row.Id, null, ct) : [], invitedBySchool, canViewPortfolio));
    }

    [Authorize(Roles = "School")]
    [HttpPost("/applications/{id:guid}/decision")]
    public async Task<IActionResult> Decide([FromRoute] Guid id, [FromForm] DecisionInput input, CancellationToken ct)
    {
        var school = await ManagedApplicationSchool(id, ct);
        if (!school.HasValue) return NotFound();
        if (!input.Confirmed) ModelState.AddModelError(nameof(input.Confirmed), ServerText.Say("أكّد القرار للمتابعة.", "Confirm the decision to continue."));
        if (input.Status is not ("Review" or "Shortlisted" or "Accepted" or "Rejected")) ModelState.AddModelError(nameof(input.Status), FormValidation.Select);
        if (!ModelState.IsValid || input.Status is not ("Review" or "Shortlisted" or "Accepted" or "Rejected") || !input.Confirmed)
            return Error(400, Orbit.Web.ServerText.Say("اختر الحالة وأكّد القرار.", "Choose the status and confirm the decision."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(school.Value, ct) || await Manager(school.Value, ct) is not Guid actor) return Forbid();
        var row = await Applications.SingleAsync(a => a.Id == id && a.SchoolId == school, ct);
        if (!CurrentVersion(row.Version, input.Version) || Terminal(row.Status) || row.Status == input.Status ||
            (row.Status == "Shortlisted" && input.Status == "Review")) return Stale();
        var now = DateTimeOffset.UtcNow;
        var before = row.Status;
        row.Status = input.Status;
        row.UpdatedAt = now;
        Audit(actor, now, row.SchoolId, row.OpportunityId, row.Id, null, "ApplicationStatus",
            State(before), State(row.Status), input.Reason);
        var cancelledInterviews = false;
        if (Terminal(row.Status))
        {
            foreach (var interview in await Interviews.Where(item => item.ApplicationId == id && item.Status == "Scheduled").ToListAsync(ct))
            {
                var previous = InterviewSnapshot(interview);
                cancelledInterviews = true;
                interview.Status = "Cancelled";
                interview.UpdatedAt = now;
                Audit(actor, now, row.SchoolId, row.OpportunityId, row.Id, interview.Id, "DecisionCancelled",
                    previous, InterviewSnapshot(interview), "إغلاق المقابلة عند اتخاذ القرار النهائي.");
            }
        }
        return await Commit(transaction, ct, async () =>
        {
            await notifications.ApplicationStatus(row, ct);
            if (cancelledInterviews) await notifications.TerminalInterviews(row, ct);
        }) ? RedirectToAction(nameof(Application), new { id }) : Stale();
    }

    private async Task<Guid?> CurrentActor(string role, CancellationToken ct)
    {
        if (!User.IsInRole(role) || !Guid.TryParse(users.GetUserId(User), out var actor)) return null;
        return await (from account in db.Users
                      join membership in db.UserRoles on account.Id equals membership.UserId
                      join identityRole in db.Roles on membership.RoleId equals identityRole.Id
                      where account.Id == actor && account.AccountStatus == "Active" && !account.MustChangePassword &&
                          identityRole.NormalizedName == role.ToUpperInvariant()
                      select account.Id).AnyAsync(ct) ? actor : null;
    }

    private async Task<TeacherRecord?> CurrentTeacher(CancellationToken ct) =>
        await CurrentActor("Teacher", ct) is Guid actor
            ? await db.Set<TeacherRecord>().AsNoTracking().SingleOrDefaultAsync(row => row.UserId == actor, ct)
            : null;

    private async Task<Guid?> Manager(Guid school, CancellationToken ct) =>
        await CurrentActor("School", ct) is Guid actor && await schools.IsManagerAsync(school, actor, ct) ? actor : null;

    private async Task<IQueryable<RecruitmentApplication>> VisibleApplications(CancellationToken ct)
    {
        var manager = await CurrentActor("School", ct);
        var teacher = await CurrentTeacher(ct);
        var managed = schools.ManagedSchools(manager ?? Guid.Empty);
        var teacherId = teacher?.Id;
        return Applications.AsNoTracking().Where(row => managed.Contains(row.SchoolId) || row.TeacherId == teacherId);
    }

    private async Task<Guid?> ManagedApplicationSchool(Guid id, CancellationToken ct)
    {
        if (await CurrentActor("School", ct) is not Guid actor) return null;
        var managed = schools.ManagedSchools(actor);
        return await Applications.Where(a => a.Id == id && managed.Contains(a.SchoolId))
            .Select(a => (Guid?)a.SchoolId).SingleOrDefaultAsync(ct);
    }

    private IQueryable<JobCard> JobCards(IQueryable<RecruitmentOpportunity> jobs) =>
        from job in jobs
        join school in db.Set<School>() on job.SchoolId equals school.Id
        join subject in db.Set<SubjectCatalogEntry>() on job.SubjectId equals subject.Id
        orderby job.CreatedAt descending, job.Id descending
        select new JobCard(job.Id, job.Title, school.Name, Models.OrbitCulture.IsRtl ? subject.NameAr ?? subject.NameEn : subject.NameEn, job.Location, job.Employment, job.Status, job.CreatedAt);

    private Task<JobDetail?> JobDetails(IQueryable<RecruitmentOpportunity> jobs, Guid id, CancellationToken ct) =>
        (from job in jobs
         join school in db.Set<School>() on job.SchoolId equals school.Id
         join subject in db.Set<SubjectCatalogEntry>() on job.SubjectId equals subject.Id
         where job.Id == id
         select new JobDetail(job, school.Name, Models.OrbitCulture.IsRtl ? subject.NameAr ?? subject.NameEn : subject.NameEn)).AsNoTracking().SingleOrDefaultAsync(ct);

    private IQueryable<ApplicationCard> ApplicationCards(IQueryable<RecruitmentApplication> rows, bool oldestFirst = false)
    {
        var joined = from row in rows
                     join job in Opportunities on row.OpportunityId equals job.Id
                     join school in db.Set<School>() on row.SchoolId equals school.Id
                     select new { row, JobTitle = job.Title, SchoolName = school.Name };
        // Sort by application date (the Id only keeps the order stable when two dates are equal), then build the card.
        var ordered = oldestFirst
            ? joined.OrderBy(item => item.row.CreatedAt).ThenBy(item => item.row.Id)
            : joined.OrderByDescending(item => item.row.CreatedAt).ThenByDescending(item => item.row.Id);
        return ordered.Select(item => new ApplicationCard(item.row.Id, item.row.TeacherName, item.JobTitle, item.SchoolName, item.row.Status, item.row.CreatedAt));
    }

    // One grouped query counts the applications per status; the page shows total, new (Pending), shortlisted and rejected.
    private static async Task<ApplicationStats> ApplicationStatistics(IQueryable<RecruitmentApplication> rows, CancellationToken ct)
    {
        var counts = await rows.GroupBy(a => a.Status).Select(group => new { Status = group.Key, Count = group.Count() }).ToListAsync(ct);
        int CountOf(string status) => counts.Where(item => item.Status == status).Sum(item => item.Count);
        return new ApplicationStats(counts.Sum(item => item.Count), CountOf("Pending"), CountOf("Review"),
            CountOf("Shortlisted"), CountOf("Accepted"), CountOf("Rejected"));
    }

    private Task<List<SubjectOption>> Subjects(Guid? selected, CancellationToken ct) =>
        db.Set<SubjectCatalogEntry>().Where(row => row.IsActive || row.Id == selected).OrderBy(row => Models.OrbitCulture.IsRtl ? row.NameAr ?? row.NameEn : row.NameEn)
            .Select(row => new SubjectOption(row.Id, Models.OrbitCulture.IsRtl ? row.NameAr ?? row.NameEn : row.NameEn)).ToListAsync(ct);

    private Task<List<AuditLine>> History(Guid school, Guid job, Guid? application, Guid? interview, CancellationToken ct) =>
        (from audit in db.Set<RecruitmentAudit>()
         join actor in db.Users on audit.ActorId equals actor.Id
         where audit.SchoolId == school && audit.OpportunityId == job && audit.ApplicationId == application && audit.InterviewId == interview
         orderby audit.OccurredAt descending, audit.Id descending
         select new AuditLine(audit.Action, actor.DisplayName, audit.OccurredAt, audit.Reason, audit.Before, audit.After)).ToListAsync(ct);

    private void Audit(Guid actor, DateTimeOffset now, Guid school, Guid job, Guid? application, Guid? interview,
        string action, string? before, string after, string? reason = null) =>
        db.Add(new RecruitmentAudit { Id = Guid.NewGuid(), ActorId = actor, OccurredAt = now, SchoolId = school,
            OpportunityId = job, ApplicationId = application, InterviewId = interview, Action = action,
            Before = before, After = after, Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim() });

    private Task<bool> LockSchool(Guid school, CancellationToken ct) => db.Database.SqlQuery<int>($"""
        SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK,HOLDLOCK) WHERE Id={school}
        """).AnyAsync(ct);

    private async Task<bool> Commit(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, CancellationToken ct, Func<Task>? notify = null)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            if (notify is not null) await notify();
            await transaction.CommitAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException) { return false; }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 1205 or 2601 or 2627 }) { return false; }
    }

    private IActionResult Error(int code, string message)
    {
        Response.StatusCode = code;
        return View("Error", message);
    }

    private IActionResult Stale() => Error(409, publicText["Jobs.Stale"]);
    private static bool Complete(TeacherRecord teacher) => !string.IsNullOrWhiteSpace(teacher.FullName) && !string.IsNullOrWhiteSpace(teacher.Qualification);
    private static string Clean(string? value) => value?.Trim() ?? "";
    private static bool CurrentVersion(byte[] current, string? submitted) => Convert.ToHexString(current) == submitted;
    private static bool ValidPage(int page) => page is >= 0 and <= 100000;
    private static int Offset(int page) => (Math.Max(page, 1) - 1) * PageSize;
    public static bool Terminal(string status) => status is "Accepted" or "Rejected";
    private static string State(string status) => JsonSerializer.Serialize(new { Status = status });
    private static string JobSnapshot(RecruitmentOpportunity job) => JsonSerializer.Serialize(new
    {
        job.Status, job.Title, job.SubjectId, job.Employment, job.Location, job.Experience, job.Grades,
        job.Skills, job.Qualifications, job.Description
    });

    public static string Label(string value) => value switch
    {
        "Draft" => "مسودة", "Published" => "منشورة", "Closed" => "مغلقة", "FullTime" => "دوام كامل", "PartTime" => "دوام جزئي",
        "Pending" => "قيد الانتظار", "Review" => "قيد المراجعة", "Shortlisted" => "القائمة المختصرة", "Accepted" => "مقبول", "Rejected" => "مرفوض",
        "Scheduled" => "مجدولة", "Completed" => "مكتملة", "Cancelled" => "ملغاة", "Online" => "عن بُعد", "InPerson" => "حضورية",
        "JobCreated" => "إنشاء الفرصة", "JobEdited" => "تعديل الفرصة", "JobPublished" => "نشر الفرصة", "JobClosed" => "إغلاق الفرصة",
        "InterviewInvited" => "دعوة إلى مقابلة", "Applied" => "إرسال الطلب", "ApplicationStatus" => "تحديث الطلب", "InterviewScheduled" => "جدولة المقابلة",
        "InterviewRescheduled" => "إعادة الجدولة", "InterviewCancelled" => "إلغاء المقابلة",
        "InterviewCompleted" => "إكمال المقابلة", "DecisionCancelled" => "إلغاء بقرار نهائي", _ => value
    };

    public sealed class JobInput
    {
        public Guid SubjectId { get; set; }
        [StringLength(150)] public string? Title { get; set; }
        [StringLength(100)] public string? Location { get; set; }
        public string? Employment { get; set; }
        public int? Experience { get; set; }
        [StringLength(400)] public string? Grades { get; set; }
        [StringLength(800)] public string? Skills { get; set; }
        [StringLength(800)] public string? Qualifications { get; set; }
        [StringLength(3000)] public string? Description { get; set; }
        public string? Operation { get; set; }
        public string? Version { get; set; }
    }
    public sealed class ApplyInput
    {
        [StringLength(2000)] public string? Message { get; set; }
        public bool Consent { get; set; }
    }
    public sealed class DecisionInput
    {
        public string? Status { get; set; }
        public string? Version { get; set; }
        public bool Confirmed { get; set; }
        [StringLength(500)] public string? Reason { get; set; }
    }

    public sealed record JobCard(Guid Id, string Title, string School, string Subject, string Location, string Employment, string Status, DateTimeOffset CreatedAt);
    public sealed record JobsPage(Guid? SchoolId, List<JobCard> Items, string? Search, int Page, bool HasNext,
        string? Subject = null, string? Location = null, string? Grade = null, int? MaxExperience = null);
    public sealed record SubjectOption(Guid Id, string Name);
    public sealed record JobEditor(Guid SchoolId, RecruitmentOpportunity? Job, List<SubjectOption> Subjects);
    public sealed record JobDetail(RecruitmentOpportunity Job, string School, string Subject);
    public sealed record JobPage(JobDetail Detail, JobEditor? Editor, List<ApplicationCard> Applications, List<AuditLine> History,
        int Page, bool HasNext, Guid? OwnApplication, bool CanApply, ApplicationStats? Stats = null, ApplicationFilter? Filter = null);
    public sealed record ApplicationStats(int Total, int New, int Review, int Shortlisted, int Accepted, int Rejected);
    public sealed record ApplicationFilter(string? Search, string? Status, string Sort)
    {
        public bool IsActive => !string.IsNullOrEmpty(Search) || Status is not null || Sort != "newest";
    }
    public sealed record ApplicationCard(Guid Id, string Teacher, string Job, string School, string Status, DateTimeOffset CreatedAt);
    public sealed record ApplicationList(List<ApplicationCard> Items, int Page, bool HasNext);
    public sealed record ApplicationPage(RecruitmentApplication Application, string Job, string School, bool Manager,
        List<RecruitmentInterview> Interviews, List<AuditLine> History, bool InvitedBySchool = false, bool CanViewPortfolio = false);
    public sealed record AuditLine(string Action, string Actor, DateTimeOffset At, string? Reason, string? Before, string After);
}

