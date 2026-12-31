using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Data;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    // SaveAssignment holds the school lock and the transaction until every channel and history row is written.
    private async Task<IActionResult?> AddTeachingBatch(Guid schoolId, Guid yearId, Guid teacherId, Guid actor,
        AssignmentInput input, CancellationToken ct)
    {
        var invalid = Say("راجع المادة والشعب المحددة لهذه السنة.", "Check the subject and sections for this year.");
        if (input.AssignmentId.HasValue || input.Retire || input.SectionId != Guid.Empty ||
            input.SubjectId != Guid.Empty || input.GradeId != Guid.Empty ||
            input.TargetCount < 1 || input.TargetCount != input.Targets.Length)
            return BadRequest(invalid);

        // Keep each pair together. A dropped form field must never shift a subject onto another section.
        var targets = new HashSet<(Guid Subject, Guid Section)>();
        foreach (var value in input.Targets)
        {
            var parts = value?.Split(':');
            if (parts is not { Length: 2 } || !Guid.TryParse(parts[0], out var subjectId) ||
                !Guid.TryParse(parts[1], out var sectionId))
                return BadRequest(invalid);
            if (!targets.Add((subjectId, sectionId)))
                return Conflict(Say("تكرر اختيار المادة والشعبة.", "A subject and section were selected twice."));
        }

        var linked = await (from roster in db.Set<SchoolTeacher>()
                            join person in db.Set<TeacherRecord>() on roster.TeacherId equals person.Id
                            where roster.SchoolId == schoolId && roster.Id == teacherId && person.UserId != null
                            select roster.Id).AnyAsync(ct);
        if (!linked) return Conflict(Say("اربط المعلم بحساب أولاً.", "Link the teacher to an account first."));

        var subjects = await db.Set<SchoolSubject>()
            .Where(s => s.SchoolId == schoolId && s.Status == "Active")
            .Select(s => s.Id).ToHashSetAsync(ct);
        var sections = await (from section in db.Set<Section>()
                              join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                              where section.SchoolId == schoolId && grade.SchoolId == schoolId &&
                                    section.AcademicYearId == yearId && section.Status == "Active" && grade.Status == "Active"
                              select section.Id).ToHashSetAsync(ct);
        if (targets.Any(t => !subjects.Contains(t.Subject) || !sections.Contains(t.Section)))
            return BadRequest(invalid);

        var current = await db.Set<TeachingAssignment>().AsNoTracking()
            .Where(a => a.SchoolId == schoolId && a.AcademicYearId == yearId && a.Status == "Active")
            .Select(a => new { a.SubjectId, a.SectionId }).ToListAsync(ct);
        if (current.Any(a => targets.Contains((a.SubjectId, a.SectionId))))
            return Conflict(Say("إحدى الشعب مكلّف بها معلم لهذه المادة. لم تُحفظ أي تغييرات. حدّث الصفحة.",
                "A selected section already has a teacher for this subject. Nothing was saved. Refresh the page."));

        var writer = new TeachingAssignmentWriter(db);
        foreach (var target in targets)
            await writer.CreateAsync(schoolId, yearId, target.Section, target.Subject, teacherId, null, null, actor, ct);
        return null;
    }
}
