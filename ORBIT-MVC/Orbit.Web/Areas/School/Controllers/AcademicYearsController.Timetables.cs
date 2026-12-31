using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    [HttpGet("{yearId:guid}/timetables")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Timetables(Guid schoolId, Guid yearId, Guid? sectionId, CancellationToken ct, string? view = null)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        if (!ModelState.IsValid) return BadRequest();
        var years = await ReadYears(schoolId, ct);
        var year = years.SingleOrDefault(x => x.Id == yearId);
        if (year is null) return NotFound();
        var sections = await (
            from section in db.Set<Section>()
            join grade in db.Set<Grade>() on section.GradeId equals grade.Id
            where section.SchoolId == schoolId && section.AcademicYearId == yearId
            orderby grade.Name, section.Name, section.Id
            select new TimetableSection(section.Id, AcademicLabels.Grade(grade.Name), AcademicLabels.Section(section.Name),
                section.Status == "Active" && grade.Status == "Active")).ToListAsync(ct);
        var selected = sectionId.HasValue ? sections.SingleOrDefault(x => x.Id == sectionId) :
            sections.FirstOrDefault(x => x.Writable) ?? sections.FirstOrDefault();
        if (selected is null && sectionId.HasValue) return NotFound();
        if (selected is null) return View(new TimetablePage(years, year, sections, null, null, null, [], [], [], []));

        var current = await CurrentTimetables(schoolId, yearId)
            .Where(x => x.SectionId == selected.Id).ToListAsync(ct);
        var draft = current.SingleOrDefault(x => !x.Published);
        var published = current.SingleOrDefault(x => x.Published);
        var options = await ReadTimetableAssignments(schoolId, yearId, selected.Id, ct);
        var sources = await CurrentTimetables(schoolId, yearId)
            .Where(x => !x.Published && x.SectionId != selected.Id).ToListAsync(ct);
        var draftCells = await ReadTimetableCells(draft?.Id, ct);
        var publishedCells = await ReadTimetableCells(published?.Id, ct);
        var writable = selected.Writable && year.Status != "Archived";
        return View(new TimetablePage(years, year, sections, selected, draft, published, draftCells, publishedCells, options, sources)
        {
            // Without a choice the draft opens. A timetable that can no longer change opens on what was published.
            ShowPublished = view == "published" || view != "draft" && !writable && published is not null,
            Busy = await BusyPeriods(schoolId, yearId, selected.Id, options.Select(x => x.SchoolTeacherId), ct),
            Changes = draft is null ? [] : draftCells.Select(Placed).Except(publishedCells.Select(Placed)).Concat(publishedCells.Select(Placed).Except(draftCells.Select(Placed)))
                .Select(x => x.Slot).ToHashSet()
        });
    }

    [HttpPost("{yearId:guid}/timetables/{sectionId:guid}")]
    public async Task<IActionResult> SaveTimetable(Guid schoolId, Guid yearId, Guid sectionId,
        TimetableInput input, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        if (!ModelState.IsValid || input.Operation is not ("save" or "copy" or "restore" or "publish"))
            return BadRequest(Orbit.Web.ServerText.Say("بيانات الجدول غير صالحة.", "The timetable data is not valid."));
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(x => x.Id == yearId);
        var section = await db.Set<Section>().SingleOrDefaultAsync(
            x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.Id == sectionId, ct);
        if (year is null || section is null) return NotFound();
        var gradeActive = await db.Set<Grade>().AnyAsync(
            x => x.SchoolId == schoolId && x.Id == section.GradeId && x.Status == "Active", ct);
        if (year.Status == "Archived" || section.Status != "Active" || !gradeActive)
            return Conflict(Orbit.Web.ServerText.Say("الجدول المؤرشف للقراءة فقط.", "An archived timetable is read-only."));

        var publishing = input.Operation == "publish";
        var current = await CurrentTimetables(schoolId, yearId)
            .Where(x => x.SectionId == sectionId).ToListAsync(ct);
        var draft = current.SingleOrDefault(x => !x.Published);
        var publication = current.SingleOrDefault(x => x.Published);
        if (input.DraftId != draft?.Id || (publishing && input.PublicationId != publication?.Id))
            return Conflict(Orbit.Web.ServerText.Say("تغيّر الجدول منذ فتح الصفحة. أعد تحميله.", "The timetable changed since the page was opened. Reload it."));
        if (publishing && (draft is null || !input.Confirmed || year.Status != "Active"))
            return BadRequest(Orbit.Web.ServerText.Say("يتطلب النشر سنة نشطة ومسودة محفوظة وتأكيدًا صريحًا.", "Publishing needs an active year, a saved draft and explicit confirmation."));

        var options = await ReadTimetableAssignments(schoolId, yearId, sectionId, ct);
        var assignmentIds = input.Slots;
        if (publishing)
        {
            assignmentIds = new Guid?[35];
            foreach (var cell in await ReadTimetableCells(draft!.Id, ct))
                assignmentIds[cell.DayNumber * 7 + cell.PeriodNumber - 1] = cell.AssignmentId;
        }
        if (input.Operation == "restore")
        {
            // The published timetable becomes the new draft. The publication itself is not touched.
            if (publication is null || !input.Confirmed)
                return BadRequest(Orbit.Web.ServerText.Say("لا يوجد جدول منشور لهذه الشعبة، أو لم يُؤكَّد استبدال المسودة.", "This section has no published timetable, or replacing the draft was not confirmed."));
            assignmentIds = new Guid?[35];
            foreach (var cell in await ReadTimetableCells(publication.Id, ct))
                assignmentIds[Slot(cell)] = cell.AssignmentId;
        }
        if (input.Operation == "copy")
        {
            if (!input.Confirmed || !await CurrentTimetables(schoolId, yearId).AnyAsync(x =>
                x.Id == input.SourceId && x.SectionId != sectionId && !x.Published, ct))
                return BadRequest(Orbit.Web.ServerText.Say("اختر مسودة حالية من هذه السنة وأكّد استبدال المسودة.", "Choose a current draft from this year and confirm replacing the draft."));
            var destinationAssignments = options.ToDictionary(x => x.SubjectId);
            assignmentIds = new Guid?[35];
            foreach (var cell in await ReadTimetableCells(input.SourceId, ct))
            {
                if (!destinationAssignments.TryGetValue(cell.SubjectId, out var assignment))
                    return Conflict(Orbit.Web.ServerText.Say("لا يوجد تكليف نشط لإحدى مواد المسودة في الشعبة المستهدفة.", "One of the draft's subjects has no active assignment in the target section."));
                assignmentIds[cell.DayNumber * 7 + cell.PeriodNumber - 1] = assignment.Id;
            }
        }
        if (assignmentIds.Length != 35) return BadRequest(Orbit.Web.ServerText.Say("يجب تحديد الحصص الخمس والثلاثين.", "All thirty-five periods must be set."));
        var byId = options.ToDictionary(x => x.Id);
        if (assignmentIds.Any(id => id.HasValue && !byId.ContainsKey(id.Value)))
            return BadRequest(Orbit.Web.ServerText.Say("يوجد تكليف غير نشط أو لا ينتمي إلى الشعبة المحددة.", "An assignment is not active or does not belong to the selected section."));

        var replacement = new TimetableRevision
        {
            Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId, SectionId = sectionId,
            Published = publishing, Current = true, SavedAt = DateTime.UtcNow, SavedById = Guid.Parse(users.GetUserId(User)!)
        };
        var cells = new List<TimetableCell>();
        for (var slot = 0; slot < assignmentIds.Length; slot++)
        {
            if (assignmentIds[slot] is not Guid id) continue;
            var assignment = byId[id];
            cells.Add(new TimetableCell
            {
                Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId, SectionId = sectionId,
                RevisionId = replacement.Id, AssignmentId = id, SubjectId = assignment.SubjectId,
                SchoolTeacherId = assignment.SchoolTeacherId, SubjectName = assignment.SubjectName,
                TeacherName = assignment.TeacherName, DayNumber = (byte)(slot / 7), PeriodNumber = (byte)(slot % 7 + 1)
            });
        }

        // A teacher cannot be in two classes in one period. The drafts and the published timetables of the other sections both count.
        var busy = (await BusyPeriods(schoolId, yearId, sectionId, cells.Select(x => x.SchoolTeacherId), ct)).ToLookup(x => (x.Teacher, x.Slot));
        var conflicts = cells.Where(x => busy.Contains((x.SchoolTeacherId, Slot(x)))).ToList();
        if (conflicts.Count > 0)
        {
            var lines = conflicts.Take(3).Select(x =>
            {
                var other = busy[(x.SchoolTeacherId, Slot(x))].First();
                return Orbit.Web.ServerText.Say(
                    $"{x.TeacherName}: {TimetableDays[x.DayNumber]}، الحصة {x.PeriodNumber}، لديه حصة في {other.Class} ({(other.Published ? "جدول منشور" : "مسودة")}).",
                    $"{x.TeacherName}: {TimetableDaysEnglish[x.DayNumber]}, period {x.PeriodNumber}, already teaches {other.Class} ({(other.Published ? "published" : "draft")}).");
            });
            var rest = conflicts.Count > 3 ? Orbit.Web.ServerText.Say($" وتعارضات أخرى: {conflicts.Count - 3}.", $" Other conflicts: {conflicts.Count - 3}.") : "";
            return Conflict(string.Join(" ", lines) + rest);
        }

        var superseded = publishing ? publication : draft;
        if (superseded is not null)
        {
            superseded.Current = false;
            await db.SaveChangesAsync(ct);
        }
        if (publishing)
        {
            await db.Set<PublishedTimetableOccupancy>().Where(x =>
                x.SchoolId == schoolId && x.AcademicYearId == yearId && x.SectionId == sectionId).ExecuteDeleteAsync(ct);
        }
        db.Add(replacement);
        db.AddRange(cells);
        if (publishing)
        {
            db.AddRange(cells.Select(x => new PublishedTimetableOccupancy
            {
                SchoolId = schoolId, AcademicYearId = yearId, SectionId = sectionId, CellId = x.Id,
                SchoolTeacherId = x.SchoolTeacherId, DayNumber = x.DayNumber, PeriodNumber = x.PeriodNumber
            }));
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Timetables), new { schoolId, yearId, sectionId, view = publishing ? "published" : "draft" });
    }

    private IQueryable<TimetableRevision> CurrentTimetables(Guid schoolId, Guid yearId) =>
        db.Set<TimetableRevision>().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.Current);

    private static int Slot(TimetableCell cell) => cell.DayNumber * 7 + cell.PeriodNumber - 1;
    private static (int Slot, Guid Assignment) Placed(TimetableCell cell) => (Slot(cell), cell.AssignmentId);

    /// <summary>The periods in which these teachers teach another section, in a draft or in a published timetable of the same year.</summary>
    private async Task<List<TimetableBusy>> BusyPeriods(Guid schoolId, Guid yearId, Guid sectionId, IEnumerable<Guid> teacherIds, CancellationToken ct)
    {
        var teachers = teacherIds.Distinct().ToArray();
        return await (
            from revision in CurrentTimetables(schoolId, yearId)
            join cell in db.Set<TimetableCell>() on revision.Id equals cell.RevisionId
            join section in db.Set<Section>() on revision.SectionId equals section.Id
            join grade in db.Set<Grade>() on section.GradeId equals grade.Id
            where revision.SectionId != sectionId && teachers.Contains(cell.SchoolTeacherId)
            orderby revision.Published descending
            select new TimetableBusy(cell.SchoolTeacherId, cell.DayNumber * 7 + cell.PeriodNumber - 1,
                AcademicLabels.Placement(grade.Name, section.Name), revision.Published)).ToListAsync(ct);
    }

    private Task<List<TimetableCell>> ReadTimetableCells(Guid? revisionId, CancellationToken ct) =>
        db.Set<TimetableCell>().AsNoTracking().Where(x => x.RevisionId == revisionId).ToListAsync(ct);

    private Task<List<TimetableAssignment>> ReadTimetableAssignments(Guid schoolId, Guid yearId, Guid sectionId, CancellationToken ct) =>
        db.Database.SqlQuery<TimetableAssignment>($"""
            SELECT a.Id, a.SubjectId, a.SchoolTeacherId, subject.Name AS SubjectName, teacher.FullName AS TeacherName
            FROM dbo.TeachingAssignments a
            JOIN dbo.SchoolSubjects subject ON subject.SchoolId = a.SchoolId AND subject.Id = a.SubjectId
            JOIN dbo.SchoolTeachers roster ON roster.SchoolId = a.SchoolId AND roster.Id = a.SchoolTeacherId
            JOIN dbo.Teachers teacher ON teacher.Id = roster.TeacherId
            WHERE a.SchoolId = {schoolId} AND a.AcademicYearId = {yearId} AND a.SectionId = {sectionId}
              AND a.Status = 'Active' AND subject.Status = 'Active' AND roster.Status = 'Active'
            ORDER BY subject.Name, teacher.FullName, a.Id
            """).ToListAsync(ct);

    public static readonly string[] TimetableDays = ["الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس"];
    public static readonly string[] TimetableDaysEnglish = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday"];
}

