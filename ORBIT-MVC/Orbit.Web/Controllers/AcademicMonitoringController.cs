using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Models;
using Orbit.Web.Reports;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "School,Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("schools/{schoolId:guid}/academic-monitoring")]
public sealed partial class AcademicMonitoringController(OrbitIdentityContext db, SchoolAccess schools,
    AcademicMonitoringQueries monitoring, ParticipationMetrics metrics, ExamGradeQueries exams,
    SchoolChannelAccess channelAccess, UserManager<OrbitUser> users) : Controller
{
    private const int PageSize = 25;
    private static readonly string[] Tabs = ["overview", "assignments", "assessments", "records"];
    public static IReadOnlyList<string> Kinds { get; } = ["Attendance", "Behavior", "Performance", "Note"];
    public static string Kind(string kind) => kind switch
    {
        "Attendance" => Say("الحضور", "Attendance"), "Behavior" => Say("السلوك", "Behaviour"),
        "Performance" => Say("الأداء الأكاديمي", "Academic performance"), "Note" => Say("ملاحظة عامة", "General note"), _ => kind
    };

    [HttpGet("")]
    public async Task<IActionResult> Index([FromRoute] Guid schoolId, [FromQuery] Filters filter, CancellationToken ct)
    {
        var actor = await AuthorizeSchool(schoolId, ct);
        if (actor is null) return Forbid();
        if (!ModelState.IsValid || filter.Page is < 1 or > int.MaxValue / PageSize ||
            (filter.Kind is not null && !Kinds.Contains(filter.Kind))) return BadRequest();
        // Keep old deep links, including the role-specific report destinations.
        if (filter.Tab == "engagement" || (filter.Tab == "channels" && actor.Manager))
        {
            var report = filter.Tab == "channels" ? "channel-activity" :
                filter.View is "class-engagement" or "participation-trend" ? filter.View : "participation";
            var values = MonitoringHead.Carry(filter.YearId, filter.GradeId, filter.SectionId, filter.SubjectId,
                actor.Manager ? filter.TeacherId : null, filter.StudentId, filter.From, filter.To);
            var query = MonitoringHead.Names.Where(x => values.ContainsKey(x.Value))
                .ToDictionary(x => x.Key, x => values[x.Value]);
            query["school"] = schoolId.ToString();
            return LocalRedirect((actor.Manager ? "/reports/" : "/teacher/reports/") + report + QueryString.Create(query));
        }
        var tab = Tabs.Contains(filter.Tab) ? filter.Tab! : filter.Kind is not null ? "records" : "overview";
        var teaching = monitoring.Teaching(schoolId, actor.Id, actor.Manager);
        // One academic year at a time: the chosen one, else the year of the chosen class, else the active year.
        var years = await db.Set<AcademicYear>().Where(year => year.SchoolId == schoolId && (year.Status == "Active" || year.Status == "Archived") &&
                (actor.Manager || teaching.Any(t => t.AcademicYearId == year.Id)))
            .OrderByDescending(year => year.Status == "Active").ThenByDescending(year => year.StartDate).Select(year => new Option(year.Id, year.Name)).ToListAsync(ct);
        filter.YearId ??= await db.Set<Section>().Where(row => row.SchoolId == schoolId && row.Id == filter.SectionId).Select(row => (Guid?)row.AcademicYearId).SingleOrDefaultAsync(ct)
            ?? years.FirstOrDefault()?.Id;
        if (filter.YearId is { } chosen && years.All(year => year.Id != chosen))
        {
            // Another tab can show a coming year, which has nothing to monitor yet. A year that is not of this school is refused.
            if (!await db.Set<AcademicYear>().AnyAsync(year => year.Id == chosen && year.SchoolId == schoolId, ct)) return BadRequest();
            filter.YearId = years.FirstOrDefault()?.Id;
        }
        var sectionQuery = from section in db.Set<Section>()
                           join year in db.Set<AcademicYear>() on section.AcademicYearId equals year.Id
                           join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                           where section.SchoolId == schoolId && year.SchoolId == schoolId && grade.SchoolId == schoolId && year.Id == filter.YearId && (year.Status == "Active" || year.Status == "Archived") &&
                               (actor.Manager || teaching.Any(t => t.SectionId == section.Id && t.AcademicYearId == year.Id))
                           select new { SectionId = section.Id, Section = year.Name + " · " + grade.Name + " · " + section.Name,
                               YearId = year.Id, Year = year.Name, GradeId = grade.Id, Grade = grade.Name };
        var options = await sectionQuery.OrderBy(row => row.Section).ToListAsync(ct);
        if (!options.Any(row => row.GradeId == filter.GradeId)) filter.GradeId = null;
        if (!options.Any(row => row.SectionId == filter.SectionId && (filter.GradeId == null || row.GradeId == filter.GradeId))) filter.SectionId = null;
        var assignments = await teaching.Where(row => row.AcademicYearId == filter.YearId).OrderBy(row => row.Teacher).ToListAsync(ct);
        var subjects = actor.Manager
            ? await db.Set<SchoolSubject>().Where(row => row.SchoolId == schoolId).OrderBy(row => row.Name)
                .Select(row => new Option(row.Id, row.Name)).ToListAsync(ct)
            : assignments.Select(row => new Option(row.SubjectId, row.Subject)).Distinct().OrderBy(row => row.Name).ToList();
        if (!subjects.Any(row => row.Id == filter.SubjectId)) filter.SubjectId = null;
        if (!assignments.Any(row => row.SchoolTeacherId == filter.TeacherId)) filter.TeacherId = null;
        var selectors = new Selector[]
        {
            new("YearId", Say("السنة الدراسية", "Academic year"), filter.YearId, years, Required: true),
            new("GradeId", Say("الصف", "Grade"), filter.GradeId, options.Select(row => new Option(row.GradeId, row.Grade)).Distinct()),
            new("SectionId", Say("الشعبة", "Section"), filter.SectionId, options.Where(row => filter.GradeId is null || row.GradeId == filter.GradeId).Select(row => new Option(row.SectionId, row.Section))),
            new("SubjectId", Say("المادة", "Subject"), filter.SubjectId, subjects),
            new("TeacherId", Say("المعلّم المكلّف", "Assigned teacher"), filter.TeacherId,
                assignments.Select(row => new Option(row.SchoolTeacherId, row.Teacher)).Distinct())
        };
        var page = new Overview(schoolId, filter, selectors, tab, actor.Manager);
        var skip = (filter.Page - 1) * PageSize;
        if (tab == "records")
        {
            var records = Visible(schoolId, actor);
            if (filter.TeacherId is Guid teacher)
                records = records.Where(row => teaching.Any(t => t.SchoolTeacherId == teacher && t.AcademicYearId == row.AcademicYearId &&
                    t.SectionId == row.SectionId && (row.SubjectId == null || t.SubjectId == row.SubjectId)));
            var rows = from row in records
                       join enrollment in db.Set<StudentEnrollment>() on row.EnrollmentId equals enrollment.Id
                       join student in db.Set<StudentRecord>() on enrollment.StudentId equals student.Id
                       join section in db.Set<Section>() on row.SectionId equals section.Id
                       join year in db.Set<AcademicYear>() on row.AcademicYearId equals year.Id
                       select new { Row = row, Student = student.FullName, Section = section.Name, section.GradeId, Year = year.Name };
            if (filter.YearId.HasValue)
            {
                rows = rows.Where(row => row.Row.AcademicYearId == filter.YearId);
            }
            if (filter.GradeId.HasValue)
            {
                rows = rows.Where(row => row.GradeId == filter.GradeId);
            }
            if (filter.SectionId.HasValue)
            {
                rows = rows.Where(row => row.Row.SectionId == filter.SectionId);
            }
            if (filter.SubjectId.HasValue)
            {
                rows = rows.Where(row => row.Row.SubjectId == filter.SubjectId);
            }
            if (filter.Kind is not null) rows = rows.Where(row => row.Row.Kind == filter.Kind);
            var items = await rows.OrderByDescending(row => row.Row.CreatedAt).ThenByDescending(row => row.Row.Id)
                .Skip(skip).Take(PageSize + 1)
                .Select(row => new RecordSummary(row.Row.Id, row.Student, row.Section, row.Year, row.Row.Kind, row.Row.CreatedAt))
                .ToListAsync(ct);
            return View(page with { Records = items.Take(PageSize).ToList(), HasNext = items.Count > PageSize });
        }
        if (filter.YearId is null) return View(page);
        return await Operations(page, actor, skip, ct);
    }

    [HttpGet("create")]
    public async Task<IActionResult> Create([FromRoute] Guid schoolId, CancellationToken ct)
    {
        var actor = await AuthorizeSchool(schoolId, ct);
        if (actor is null) return Forbid();
        var scopes = monitoring.Teaching(schoolId, actor.Id, actor.Manager).Where(t => t.YearStatus == "Active");
        var placements = monitoring.CurrentPlacements(schoolId, DateTime.UtcNow);
        if (!actor.Manager) placements = placements.Where(p => scopes.Any(t => t.SectionId == p.SectionId && t.AcademicYearId == p.AcademicYearId));
        var choices = await placements.OrderBy(p => p.Context).ThenBy(p => p.Student).ToListAsync(ct);
        var assignments = await (from t in scopes
                                 join section in db.Set<Section>() on t.SectionId equals section.Id
                                 join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                                 orderby grade.Name, section.Name, t.Subject, t.Teacher
                                 select new Option(t.Id, grade.Name + " · " + section.Name + " · " + t.Subject + " · " + t.Teacher))
            .ToListAsync(ct);
        return View(new CreatePage(schoolId, actor.Manager, choices, assignments));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details([FromRoute] Guid schoolId, [FromRoute] Guid id, CancellationToken ct)
    {
        var actor = await AuthorizeSchool(schoolId, ct);
        if (actor is null) return Forbid();
        var details = await (from row in Visible(schoolId, actor)
                             join enrollment in db.Set<StudentEnrollment>() on row.EnrollmentId equals enrollment.Id
                             join student in db.Set<StudentRecord>() on enrollment.StudentId equals student.Id
                             join section in db.Set<Section>() on row.SectionId equals section.Id
                             join year in db.Set<AcademicYear>() on row.AcademicYearId equals year.Id
                             join creator in db.Users on row.CreatedById equals creator.Id
                             where row.Id == id
                             select new { Row = row, Student = student.FullName, Section = section.Name,
                                 Year = year.Name, Creator = creator.DisplayName }).SingleOrDefaultAsync(ct);
        if (details is null) return NotFound();
        var history = await (from audit in db.Set<MonitoringAudit>()
                             join account in db.Users on audit.ActorId equals account.Id
                             where audit.RecordId == id
                             orderby audit.OccurredAt descending, audit.Id descending
                             select new Revision(audit, account.DisplayName)).AsNoTracking().ToListAsync(ct);
        var editable = (actor.Manager || details.Row.CreatedById == actor.Id) && await Writable(details.Row, ct);
        return View(new RecordPage(details.Row, details.Student, details.Section, details.Year, details.Creator, history, editable));
    }

    [HttpPost("create")]
    [HttpPost("{id:guid}")]
    public async Task<IActionResult> Save([FromRoute] Guid schoolId, [FromRoute] Guid? id, [FromForm] RecordInput input, CancellationToken ct)
    {
        if (await AuthorizeSchool(schoolId, ct) is null) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK) WHERE Id={schoolId}
            """).AnyAsync(ct)) return Forbid();
        var actor = await AuthorizeSchool(schoolId, ct);
        if (actor is null) return Forbid();
        var now = DateTimeOffset.UtcNow;
        MonitoringRecord row;
        if (id.HasValue)
        {
            var existing = await Visible(schoolId, actor).AsTracking().SingleOrDefaultAsync(r => r.Id == id, ct);
            if (existing is null) return NotFound();
            if (!actor.Manager && existing.CreatedById != actor.Id) return Forbid();
            if (!await Writable(existing, ct)) return Error(409, Say("السجل للقراءة فقط.", "The record is read-only."));
            if (input.Version != Convert.ToHexString(existing.Version)) return Error(409, Say("تغيّر السجل. أعد تحميل الصفحة.", "The record changed. Reload the page."));
            row = existing;
        }
        else
        {
            var teaching = monitoring.Teaching(schoolId, actor.Id, actor.Manager)
                .Where(t => t.Id == input.TeachingAssignmentId && t.YearStatus == "Active");
            var placements = monitoring.CurrentPlacements(schoolId, now.UtcDateTime);
            if (!actor.Manager || input.TeachingAssignmentId.HasValue)
                placements = placements.Where(p => teaching.Any(t => t.AcademicYearId == p.AcademicYearId && t.SectionId == p.SectionId));
            var placement = await placements.SingleOrDefaultAsync(p => p.Id == input.PlacementId, ct);
            if (placement is null) return Error(400, Say("اختر طالبًا بتوزيع نشط وتكليفًا صالحًا في الشعبة نفسها.", "Choose a student with an active placement and a valid assignment in the same section."));
            var subject = await teaching.Select(t => (Guid?)t.SubjectId).SingleOrDefaultAsync(ct);
            row = new MonitoringRecord
            {
                Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = placement.AcademicYearId,
                EnrollmentId = placement.EnrollmentId, PlacementId = placement.Id, SectionId = placement.SectionId,
                SubjectId = subject, Kind = input.Kind ?? "", CreatedById = actor.Id, CreatedAt = now
            };
            db.Add(row);
        }

        var notes = input.Notes?.Trim() ?? "";
        var valid = row.Kind switch
        {
            "Attendance" => input.Classification is "Present" or "Absent" or "Late",
            "Behavior" => input.Classification is "Positive" or "Concern" or "Neutral",
            "Performance" or "Note" => input.Classification is null && notes.Length > 0,
            _ => false
        };
        if (!ModelState.IsValid || !valid || notes.Length > 2000)
            return Error(400, Say("اختر التصنيف المناسب أو اكتب ملاحظة لا تتجاوز ٢٠٠٠ حرف.", "Choose the right classification or write a note of up to 2000 characters."));
        db.Add(new MonitoringAudit
        {
            Id = Guid.NewGuid(), RecordId = row.Id, ActorId = actor.Id, OccurredAt = now,
            Action = id.HasValue ? "Edited" : "Created", OldClassification = row.Classification,
            OldNotes = id.HasValue ? row.Notes : null, NewClassification = input.Classification, NewNotes = notes
        });
        row.Classification = input.Classification;
        row.Notes = notes;
        row.UpdatedAt = now;
        if (id.HasValue) db.Entry(row).Property(r => r.UpdatedAt).IsModified = true;
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error(409, Say("تغيّر السجل. أعد تحميل الصفحة.", "The record changed. Reload the page."));
        }
        TempData["MonitoringMessage"] = Say("تم حفظ السجل.", "The record was saved.");
        return RedirectToAction(nameof(Details), new { schoolId, id = row.Id });
    }

    private async Task<Actor?> AuthorizeSchool(Guid schoolId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return null;
        if (User.IsInRole("School"))
            return await schools.IsManagerAsync(schoolId, actor, ct) ? new Actor(actor, true) : null;
        return User.IsInRole("Teacher") && await monitoring.Teaching(schoolId, actor, false).AnyAsync(ct)
            ? new Actor(actor, false) : null;
    }

    private IQueryable<MonitoringRecord> Visible(Guid schoolId, Actor actor)
    {
        var rows = db.Set<MonitoringRecord>().AsNoTracking().Where(row => row.SchoolId == schoolId);
        if (actor.Manager) return rows;
        var scopes = monitoring.Teaching(schoolId, actor.Id, false);
        return rows.Where(row => scopes.Any(t => t.AcademicYearId == row.AcademicYearId &&
            t.SectionId == row.SectionId && (row.SubjectId == null || t.SubjectId == row.SubjectId)));
    }

    private Task<bool> Writable(MonitoringRecord row, CancellationToken ct) =>
        (from section in db.Set<Section>()
         join grade in db.Set<Grade>() on section.GradeId equals grade.Id
         join year in db.Set<AcademicYear>() on section.AcademicYearId equals year.Id
         where section.Id == row.SectionId && section.SchoolId == row.SchoolId && year.Id == row.AcademicYearId &&
             section.Status == "Active" && grade.Status == "Active" && year.Status == "Active" &&
             (row.SubjectId == null || db.Set<SchoolSubject>().Any(subject => subject.Id == row.SubjectId &&
                 subject.SchoolId == row.SchoolId && subject.Status == "Active"))
         select section.Id).AnyAsync(ct);

    private IActionResult Error(int status, string message)
    {
        Response.StatusCode = status;
        return View("Error", message);
    }

    public static string Classification(string? value) => value switch
    {
        "Present" => Say("حاضر", "Present"), "Absent" => Say("غائب", "Absent"), "Late" => Say("متأخر", "Late"),
        "Positive" => Say("إيجابي", "Positive"), "Concern" => Say("يستحق المتابعة", "Needs follow-up"), "Neutral" => Say("محايد", "Neutral"), _ => "—"
    };

    private sealed record Actor(Guid Id, bool Manager);
    public sealed record Option(Guid Id, string Name);
    public sealed record Selector(string Field, string Label, Guid? Selected, IEnumerable<Option> Options, bool Required = false);
    public sealed record RecordSummary(Guid Id, string Student, string Section, string Year, string Kind, DateTimeOffset CreatedAt);
    public sealed record Overview(Guid SchoolId, Filters Filter, Selector[] Selectors, string Tab, bool Manager)
    {
        public List<RecordSummary> Records { get; init; } = [];
        public List<Activity> Events { get; init; } = [];
        public List<Work> WorkItems { get; init; } = [];
        public List<Submission> Submissions { get; init; } = [];
        public bool HasNext { get; init; }
        public bool ExamsAvailable { get; init; } = true;
    }
    public sealed record CreatePage(Guid SchoolId, bool Manager, List<AcademicMonitoringQueries.PlacementOption> Placements, List<Option> Assignments);
    public sealed record RecordPage(MonitoringRecord Record, string Student, string Section, string Year,
        string Creator, List<Revision> History, bool Editable);
    public sealed record Revision(MonitoringAudit Audit, string Actor);

    public sealed class Filters
    {
        public Guid? YearId { get; set; }
        public Guid? GradeId { get; set; }
        public Guid? SectionId { get; set; }
        public Guid? SubjectId { get; set; }
        public Guid? TeacherId { get; set; }
        /// <summary>Not used by the figures here, only taken along to the tabs that have it.</summary>
        public Guid? StudentId { get; set; }
        public Guid? AssignmentId { get; set; }
        public DateOnly? From { get; set; }
        public DateOnly? To { get; set; }
        public string? Tab { get; set; }
        public string? View { get; set; }
        public string? Kind { get; set; }
        public int Page { get; set; } = 1;
    }

    public sealed class RecordInput
    {
        public Guid? PlacementId { get; set; }
        public Guid? TeachingAssignmentId { get; set; }
        public string? Kind { get; set; }
        public string? Classification { get; set; }
        public string? Notes { get; set; }
        public string? Version { get; set; }
    }
}

