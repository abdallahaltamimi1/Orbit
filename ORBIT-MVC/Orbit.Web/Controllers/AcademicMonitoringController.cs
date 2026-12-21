using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "School,Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("schools/{schoolId:guid}/academic-monitoring")]
public sealed class AcademicMonitoringController(OrbitIdentityContext db, SchoolAccess schools,
    AcademicMonitoringQueries monitoring, UserManager<OrbitUser> users) : Controller
{
    private const int PageSize = 25;
    public static IReadOnlyDictionary<string, string> Kinds { get; } = new Dictionary<string, string>
    {
        ["Attendance"] = "الحضور", ["Behavior"] = "السلوك",
        ["Performance"] = "الأداء الأكاديمي", ["Note"] = "ملاحظة عامة"
    };
    public static IReadOnlyDictionary<string, string> Classifications { get; } = new Dictionary<string, string>
    {
        ["Present"] = "حاضر", ["Absent"] = "غائب", ["Late"] = "متأخر",
        ["Positive"] = "إيجابي", ["Concern"] = "يستحق المتابعة", ["Neutral"] = "محايد"
    };

    [HttpGet("")]
    public async Task<IActionResult> Index([FromRoute] Guid schoolId, [FromQuery] Filters filter, CancellationToken ct)
    {
        var actor = await AuthorizeSchool(schoolId, ct);
        if (actor is null) return Forbid();
        if (!ModelState.IsValid || filter.Page is < 1 or > int.MaxValue / PageSize ||
            (filter.Kind is not null && !Kinds.ContainsKey(filter.Kind))) return BadRequest();

        var teaching = monitoring.Teaching(schoolId, actor.Id, actor.Manager);
        var scope = filter.TeacherId is Guid teacher ? teaching.Where(t => t.SchoolTeacherId == teacher) : teaching;
        var records = Visible(schoolId, actor);
        var stats = monitoring.Opportunities(schoolId);
        if (!actor.Manager || filter.TeacherId.HasValue)
        {
            stats = stats.Where(o => scope.Any(t => t.AcademicYearId == o.AcademicYearId &&
                t.SectionId == o.SectionId && t.SubjectId == o.SubjectId));
        }
        if (filter.TeacherId.HasValue)
        {
            records = records.Where(row => scope.Any(t => t.AcademicYearId == row.AcademicYearId &&
                t.SectionId == row.SectionId && (row.SubjectId == null || t.SubjectId == row.SubjectId)));
        }

        var rows = from row in records
                   join enrollment in db.Set<StudentEnrollment>() on row.EnrollmentId equals enrollment.Id
                   join student in db.Set<StudentRecord>() on enrollment.StudentId equals student.Id
                   join section in db.Set<Section>() on row.SectionId equals section.Id
                   join year in db.Set<AcademicYear>() on row.AcademicYearId equals year.Id
                   select new { Row = row, Student = student.FullName, Section = section.Name, section.GradeId, Year = year.Name };
        if (filter.YearId.HasValue)
        {
            rows = rows.Where(row => row.Row.AcademicYearId == filter.YearId);
            stats = stats.Where(row => row.AcademicYearId == filter.YearId);
        }
        if (filter.GradeId.HasValue)
        {
            rows = rows.Where(row => row.GradeId == filter.GradeId);
            stats = stats.Where(row => row.GradeId == filter.GradeId);
        }
        if (filter.SectionId.HasValue)
        {
            rows = rows.Where(row => row.Row.SectionId == filter.SectionId);
            stats = stats.Where(row => row.SectionId == filter.SectionId);
        }
        if (filter.SubjectId.HasValue)
        {
            rows = rows.Where(row => row.Row.SubjectId == filter.SubjectId);
            stats = stats.Where(row => row.SubjectId == filter.SubjectId);
        }
        if (filter.Kind is not null) rows = rows.Where(row => row.Row.Kind == filter.Kind);

        var items = await rows.OrderByDescending(row => row.Row.CreatedAt).ThenByDescending(row => row.Row.Id)
            .Skip((filter.Page - 1) * PageSize).Take(PageSize + 1)
            .Select(row => new RecordSummary(row.Row.Id, row.Student, row.Section, row.Year, row.Row.Kind, row.Row.CreatedAt))
            .ToListAsync(ct);
        var totals = await stats.GroupBy(_ => 1).Select(group => new Statistics(
            group.Count(), group.Count(row => row.Submitted), group.Count(row => row.Late), group.Average(row => row.Percentage)))
            .SingleOrDefaultAsync(ct) ?? new Statistics(0, 0, 0, null);

        var sectionQuery = from section in db.Set<Section>()
                           join year in db.Set<AcademicYear>() on section.AcademicYearId equals year.Id
                           join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                           where section.SchoolId == schoolId && (year.Status == "Active" || year.Status == "Archived") &&
                               (actor.Manager || teaching.Any(t => t.SectionId == section.Id && t.AcademicYearId == year.Id))
                           select new { SectionId = section.Id, Section = year.Name + " · " + grade.Name + " · " + section.Name,
                               YearId = year.Id, Year = year.Name, GradeId = grade.Id, Grade = grade.Name };
        var options = await sectionQuery.OrderBy(row => row.Section).ToListAsync(ct);
        var assignments = await teaching.OrderBy(row => row.Teacher).ToListAsync(ct);
        var subjects = actor.Manager
            ? await db.Set<SchoolSubject>().Where(row => row.SchoolId == schoolId).OrderBy(row => row.Name)
                .Select(row => new Option(row.Id, row.Name)).ToListAsync(ct)
            : assignments.Select(row => new Option(row.SubjectId, row.Subject)).Distinct().OrderBy(row => row.Name).ToList();
        var selectors = new Selector[]
        {
            new("YearId", "السنة الدراسية", filter.YearId, options.Select(row => new Option(row.YearId, row.Year)).Distinct()),
            new("GradeId", "الصف", filter.GradeId, options.Select(row => new Option(row.GradeId, row.Grade)).Distinct()),
            new("SectionId", "الشعبة", filter.SectionId, options.Select(row => new Option(row.SectionId, row.Section))),
            new("SubjectId", "المادة", filter.SubjectId, subjects),
            new("TeacherId", "المعلّم المكلّف", filter.TeacherId,
                assignments.Select(row => new Option(row.SchoolTeacherId, row.Teacher)).Distinct())
        };
        return View(new Overview(schoolId, filter, totals, selectors, items.Take(PageSize).ToList(), items.Count > PageSize));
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
            if (!await Writable(existing, ct)) return Error(409, Orbit.Web.ServerText.Say("السجل للقراءة فقط.", "The record is read-only."));
            if (input.Version != Convert.ToHexString(existing.Version)) return Error(409, Orbit.Web.ServerText.Say("تغيّر السجل. أعد تحميل الصفحة.", "The record changed. Reload the page."));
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
            if (placement is null) return Error(400, Orbit.Web.ServerText.Say("اختر طالبًا بتوزيع نشط وتكليفًا صالحًا في الشعبة نفسها.", "Choose a student with an active placement and a valid assignment in the same section."));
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
            return Error(400, Orbit.Web.ServerText.Say("اختر التصنيف المناسب أو اكتب ملاحظة لا تتجاوز ٢٠٠٠ حرف.", "Choose the right classification or write a note of up to 2000 characters."));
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
            return Error(409, Orbit.Web.ServerText.Say("تغيّر السجل. أعد تحميل الصفحة.", "The record changed. Reload the page."));
        }
        TempData["MonitoringMessage"] = "تم حفظ السجل.";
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

    public static string Classification(string? value) =>
        value is not null && Classifications.TryGetValue(value, out var label) ? label : "—";

    private sealed record Actor(Guid Id, bool Manager);
    public sealed record Option(Guid Id, string Name);
    public sealed record Selector(string Field, string Label, Guid? Selected, IEnumerable<Option> Options);
    public sealed record Statistics(int Opportunities, int Submitted, int Late, decimal? Average);
    public sealed record RecordSummary(Guid Id, string Student, string Section, string Year, string Kind, DateTimeOffset CreatedAt);
    public sealed record Overview(Guid SchoolId, Filters Filter, Statistics Totals, Selector[] Selectors, List<RecordSummary> Records, bool HasNext);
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

