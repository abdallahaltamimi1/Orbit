using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Data;

namespace Orbit.Web.Scheduling;

/// <summary>A proposed distribution of classes.</summary>
public sealed record AssignmentContent(List<Guid> Sections, List<AssignmentItem> Items, bool Proven);

/// <summary>A proposed timetable.</summary>
/// <param name="Before">The timetable of these classes when the proposal was made, for the comparison.</param>
/// <param name="Base">The draft and the publication of each class at that time. A later change by hand is then noticed.</param>
/// <param name="Suggestions">Mandatory rules that would have to give way so that everything fits.</param>
public sealed record TimetableContent(List<Guid> Sections, List<Lesson> Lessons, List<Lesson> Before, Dictionary<Guid, Guid?[]> Base, bool Proven, List<string> Suggestions)
{
    // Absent on pre-existing proposals. Their original validation still applies.
    public bool WeeklyOnly { get; init; }
    /// <summary>Unavailable periods from an instruction. They are a hard rule for every later step of this proposal.</summary>
    public Dictionary<Guid, long> Away { get; init; } = [];
}

/// <summary>
/// Reads a school for the engine and keeps the proposals. Every query names the school and the year; the caller has already checked that the person
/// manages this school.
/// </summary>
public sealed class SchedulingStore(OrbitIdentityContext db)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public async Task<SchoolFacts> ReadAsync(Guid schoolId, Guid yearId, CancellationToken ct)
    {
        var arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        var week = await db.Set<SchedulingWeek>().AsNoTracking().SingleOrDefaultAsync(x => x.SchoolId == schoolId && x.AcademicYearId == yearId, ct);
        var sections = await (from section in db.Set<Section>().AsNoTracking()
                              join grade in db.Set<Grade>().AsNoTracking() on section.GradeId equals grade.Id
                              where section.SchoolId == schoolId && grade.SchoolId == schoolId && section.AcademicYearId == yearId && section.Status == "Active" && grade.Status == "Active"
                              orderby grade.NumericLevel, grade.Name, section.Name, section.Id
                              select new { section.Id, section.GradeId, Section = section.Name, Grade = grade.Name }).ToListAsync(ct);
        var subjects = await (from subject in db.Set<SchoolSubject>().AsNoTracking()
                              join entry in db.Set<SubjectCatalogEntry>().AsNoTracking() on subject.CatalogSubjectId equals entry.Id into entries
                              from entry in entries.DefaultIfEmpty()
                              where subject.SchoolId == schoolId && subject.Status == "Active"
                              orderby subject.Name
                              select new { subject.Id, subject.Name, subject.CatalogSubjectId, Ar = entry != null ? entry.NameAr : subject.NameAr, En = entry != null ? entry.NameEn : subject.NameEn }).ToListAsync(ct);
        var byCatalog = subjects.Where(s => s.CatalogSubjectId is not null).ToDictionary(s => s.CatalogSubjectId!.Value, s => s.Id);

        var limits = await db.Set<SchedulingTeacher>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId).ToDictionaryAsync(x => x.SchoolTeacherId, ct);
        var extra = (await db.Set<SchedulingTeacherSubject>().AsNoTracking().Where(x => x.SchoolId == schoolId).ToListAsync(ct)).ToLookup(x => x.SchoolTeacherId, x => x.SubjectId);
        var teachers = await (from roster in db.Set<SchoolTeacher>().AsNoTracking()
                              join person in db.Set<TeacherRecord>().AsNoTracking() on roster.TeacherId equals person.Id
                              where roster.SchoolId == schoolId
                              orderby person.FullName, roster.Id
                              select new { roster.Id, person.FullName, Active = roster.Status == "Active", person.PrimarySubjectId, HasAccount = person.UserId != null }).ToListAsync(ct);

        var needs = await ReadNeedsAsync(schoolId, yearId, ct);
        var known = subjects.Select(s => s.Id).ToHashSet();
        var needOf = new Dictionary<(Guid, Guid), Need>();
        // A row for the grade counts for every class of it; a row for one class replaces it there.
        foreach (var row in needs.Where(n => known.Contains(n.SubjectId)).OrderBy(n => n.SectionId is not null))
            foreach (var section in sections.Where(s => row.SectionId is null ? s.GradeId == row.GradeId : s.Id == row.SectionId))
                needOf[(section.Id, row.SubjectId)] = new(section.Id, row.SubjectId, row.Periods, row.MaxPerDay, row.ResourceId, row.ResourcePeriods);

        var current = db.Set<TimetableRevision>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.Current);
        var saved = await (from revision in current
                           join cell in db.Set<TimetableCell>().AsNoTracking() on revision.Id equals cell.RevisionId
                           join use in db.Set<TimetableCellResource>().AsNoTracking() on cell.Id equals use.CellId into uses
                           from use in uses.DefaultIfEmpty()
                           select new { cell.AssignmentId, cell.SectionId, cell.SubjectId, cell.SchoolTeacherId, cell.DayNumber, cell.PeriodNumber, revision.Published, Room = use != null ? (Guid?)use.ResourceId : null }).ToListAsync(ct);
        var used = saved.Select(x => x.AssignmentId).ToHashSet();
        var active = sections.Select(s => s.Id).ToHashSet();
        var assignments = await db.Set<TeachingAssignment>().AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.Status == "Active").Select(x => new { x.Id, x.SectionId, x.SubjectId, x.SchoolTeacherId }).ToListAsync(ct);
        var rules = await db.Set<SchedulingRule>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(ct);

        return new SchoolFacts
        {
            Week = week is null ? SchoolWeek.Default : new([.. week.PeriodsPerDay.Select(digit => digit - '0')], week.BlockedPeriods, week.BreakAfter),
            Grades = sections.DistinctBy(s => s.GradeId).ToDictionary(s => s.GradeId, s => AcademicLabels.Grade(s.Grade)),
            Sections = sections.ToDictionary(s => s.Id, s => new FactSection(s.Id, s.GradeId, AcademicLabels.Placement(s.Grade, s.Section))),
            Subjects = subjects.ToDictionary(s => s.Id, s => new FactSubject(s.Id, (arabic ? s.Ar : s.En) is { Length: > 0 } name ? name : s.Name, s.Name)),
            Teachers = teachers.ToDictionary(t => t.Id, t =>
            {
                var own = limits.GetValueOrDefault(t.Id);
                var may = extra[t.Id].Where(known.Contains).ToHashSet();
                if (t.PrimarySubjectId is { } primary && byCatalog.TryGetValue(primary, out var subject)) may.Add(subject);
                return new FactTeacher(t.Id, t.FullName, t.Active, own?.MaxPerWeek, own?.MaxPerDay, own?.UnavailablePeriods ?? 0, may, t.HasAccount);
            }),
            Resources = (await db.Set<SchedulingResource>().AsNoTracking().Where(x => x.SchoolId == schoolId).OrderBy(x => x.Name).ToListAsync(ct)).ToDictionary(x => x.Id, x => new FactResource(x.Id, x.Name, x.Capacity)),
            Needs = needOf,
            Assignments = assignments.Where(a => active.Contains(a.SectionId) && known.Contains(a.SubjectId)).ToDictionary(a => a.Id, a => new Teaching(a.Id, a.SectionId, a.SubjectId, a.SchoolTeacherId, used.Contains(a.Id))),
            Saved = [.. saved.Select(x => new SavedLesson(x.AssignmentId, x.SectionId, x.SubjectId, x.SchoolTeacherId, WeekGrid.Slot(x.DayNumber, x.PeriodNumber), x.Published,
                // A timetable saved by hand does not say which lessons are in the laboratory. When all of them must be, it is known anyway.
                x.Room ?? (needOf.GetValueOrDefault((x.SectionId, x.SubjectId)) is { ResourceId: { } room } need && need.ResourcePeriods == need.Periods ? room : null)))],
            Rules = [.. rules.Select(ToRule).OfType<PlanRule>()]
        };
    }

    public Task<List<SchedulingRequirement>> ReadNeedsAsync(Guid schoolId, Guid yearId, CancellationToken ct) =>
        db.Set<SchedulingRequirement>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId).ToListAsync(ct);

    /// <summary>Null for a kind that a newer version of ORBIT wrote and this one does not know.</summary>
    private static PlanRule? ToRule(SchedulingRule row)
    {
        if (!Enum.TryParse<RuleKind>(row.Kind, out var kind) || !Enum.TryParse<TargetKind>(row.Target, out var target)) return null;
        return new(row.Id, kind, row.Required, target, row.TargetId, Enum.TryParse<TargetKind>(row.Second, out var second) ? second : null, row.SecondId, row.Days, row.Periods, row.Count, row.Note);
    }

    public static SchedulingRule ToRow(PlanRule rule, Guid schoolId, Guid yearId, Guid actor) => new()
    {
        Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId, Kind = rule.Kind.ToString(), Required = rule.Required, Target = rule.Target.ToString(), TargetId = rule.TargetId,
        Second = rule.Second?.ToString(), SecondId = rule.SecondId, Days = (byte)rule.Days, Periods = (byte)rule.Periods, Count = (byte?)rule.Count,
        Note = rule.Note?.Trim() is { Length: > 0 } note ? note[..Math.Min(500, note.Length)] : null, CreatedById = actor, CreatedAt = DateTime.UtcNow
    };

    // ---- Proposals ----------------------------------------------------------------------------------------------------------------------

    public Task<SchedulingPlan?> PlanAsync(Guid schoolId, Guid yearId, Guid planId, CancellationToken ct) =>
        db.Set<SchedulingPlan>().SingleOrDefaultAsync(x => x.Id == planId && x.SchoolId == schoolId && x.AcademicYearId == yearId, ct);

    /// <summary>The timetable proposal that the school decided on last.</summary>
    public Task<SchedulingPlan?> LastDecidedTimetableAsync(Guid schoolId, Guid yearId, CancellationToken ct) =>
        db.Set<SchedulingPlan>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.Kind == SchedulingPlan.Timetable && (x.Status == SchedulingPlan.Applied || x.Status == SchedulingPlan.Published))
            .OrderByDescending(x => x.DecidedAt).FirstOrDefaultAsync(ct);

    public static T Content<T>(SchedulingPlan plan) => JsonSerializer.Deserialize<T>(plan.ContentJson, Json)!;

    public async Task<Guid> AddPlanAsync<T>(Guid schoolId, Guid yearId, Guid actor, string kind, T content, CancellationToken ct)
    {
        var plan = new SchedulingPlan { Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId, Kind = kind, ContentJson = JsonSerializer.Serialize(content, Json), CreatedById = actor, CreatedAt = DateTime.UtcNow };
        db.Add(plan);
        await db.SaveChangesAsync(ct);
        return plan.Id;
    }

    /// <summary>The draft and the publication of each class now: [draft, publication].</summary>
    public async Task<Dictionary<Guid, Guid?[]>> RevisionsAsync(Guid schoolId, Guid yearId, IReadOnlyCollection<Guid> sections, CancellationToken ct)
    {
        var rows = await db.Set<TimetableRevision>().AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.Current && sections.Contains(x.SectionId)).Select(x => new { x.Id, x.SectionId, x.Published }).ToListAsync(ct);
        return sections.Distinct().ToDictionary(id => id, id => new[] { rows.FirstOrDefault(r => r.SectionId == id && !r.Published)?.Id, rows.FirstOrDefault(r => r.SectionId == id && r.Published)?.Id });
    }

    /// <summary>
    /// Writes an approved distribution as ordinary assignments. The caller has checked it and holds the transaction with the lock on the school.
    /// Returns how many assignments were created.
    /// </summary>
    public async Task<int> WriteAssignmentsAsync(Guid schoolId, Guid yearId, IReadOnlyCollection<AssignmentItem> items, Guid actor, string reason, CancellationToken ct)
    {
        var writer = new TeachingAssignmentWriter(db);
        var changed = items.Where(item => item.TeacherId is not null && item.TeacherId != item.ExistingTeacherId).ToList();
        var old = changed.Where(item => item.Existing is not null).Select(item => item.Existing!.Value).ToArray();
        var versions = await db.Set<TeachingAssignment>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && old.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Version, ct);
        foreach (var item in changed)
        {
            // The database allows one active teacher for a subject in a class, so the old assignment ends first.
            if (item.Existing is { } existing) await writer.RetireAsync(schoolId, yearId, existing, versions[existing], reason, actor, ct);
            await writer.CreateAsync(schoolId, yearId, item.SectionId, item.SubjectId, item.TeacherId!.Value, item.Existing, reason, actor, ct);
        }
        return changed.Count;
    }

    /// <summary>
    /// Writes a checked timetable as new versions of all its classes in one step. Publishing class by class can get stuck when two classes exchange
    /// lessons of one teacher; here all old places are freed before the new ones are taken. The earlier versions stay as history.
    /// </summary>
    public async Task WriteTimetableAsync(Guid schoolId, Guid yearId, TimetableProblem problem, IReadOnlyList<Lesson> lessons, bool publish, Guid actor, CancellationToken ct)
    {
        var sections = problem.Sections.ToArray();
        // A publication also becomes the draft, so the manual page shows "same as the published timetable".
        var replaced = await db.Set<TimetableRevision>().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.Current && sections.Contains(x.SectionId) && (publish || !x.Published)).ToListAsync(ct);
        foreach (var revision in replaced) revision.Current = false;
        await db.SaveChangesAsync(ct);
        if (publish) await db.Set<PublishedTimetableOccupancy>().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && sections.Contains(x.SectionId)).ExecuteDeleteAsync(ct);

        var now = DateTime.UtcNow;
        var bySection = lessons.ToLookup(lesson => problem.ById[lesson.AssignmentId].SectionId);
        foreach (var section in sections)
            foreach (var published in publish ? new[] { false, true } : [false])
            {
                var revision = new TimetableRevision { Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId, SectionId = section, SavedById = actor, SavedAt = now, Published = published, Current = true };
                db.Add(revision);
                foreach (var lesson in bySection[section])
                {
                    var course = problem.ById[lesson.AssignmentId];
                    var cell = new TimetableCell
                    {
                        Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId, SectionId = section, RevisionId = revision.Id, AssignmentId = course.AssignmentId,
                        SubjectId = course.SubjectId, SchoolTeacherId = course.TeacherId, DayNumber = (byte)WeekGrid.Day(lesson.Slot), PeriodNumber = (byte)WeekGrid.Period(lesson.Slot),
                        SubjectName = problem.Facts.Subjects[course.SubjectId].StoredName, TeacherName = problem.Facts.Teachers[course.TeacherId].Name
                    };
                    db.Add(cell);
                    if (lesson.ResourceId is { } room) db.Add(new TimetableCellResource { CellId = cell.Id, SchoolId = schoolId, ResourceId = room });
                    if (published)
                        db.Add(new PublishedTimetableOccupancy { SchoolId = schoolId, AcademicYearId = yearId, SectionId = section, CellId = cell.Id, SchoolTeacherId = course.TeacherId, DayNumber = cell.DayNumber, PeriodNumber = cell.PeriodNumber });
                }
            }
        await db.SaveChangesAsync(ct);
    }
}
