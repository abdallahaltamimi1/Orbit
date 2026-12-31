using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Controllers;
using Orbit.Web.Models;
using Orbit.Web.Reports;
using Orbit.Web.Areas.School.Models.SchoolEvaluations;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Areas.School.Controllers;

/// <summary>The Evaluations tab of Academic Monitoring: every submission of the school with its evaluation, for the school managers only.</summary>
[Area("School")]
[Authorize(Roles = "School")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("schools/{schoolId:guid}/evaluations")]
public sealed class SchoolEvaluationsController(OrbitIdentityContext db, SchoolAccess access, UserManager<OrbitUser> users) : Controller
{
    private const int PageSize = 40;

    [HttpGet("")]
    public async Task<IActionResult> Index([FromRoute] Guid schoolId, [FromQuery] EvaluationFilters filters, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!await access.IsManagerAsync(schoolId, actor, ct)) return Forbid();
        if (!ModelState.IsValid || filters.Page is < 1 or > int.MaxValue / PageSize || filters.State is not (null or "Draft" or "Published" or "Corrected" or "Waiting")) return BadRequest();

        // The active year first, so that it is the one without a choice. A choice that does not fit the ones above it is dropped, never applied unseen.
        var years = await db.Set<AcademicYear>().Where(y => y.SchoolId == schoolId).OrderByDescending(y => y.Status == "Active").ThenByDescending(y => y.StartDate)
            .Select(y => new FilterOption(y.Id, y.Name)).ToListAsync(ct);
        filters.YearId = Kept(filters.YearId, years) ?? years.FirstOrDefault()?.Id;
        var classes = await (from section in db.Set<Section>()
                             join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                             where section.SchoolId == schoolId && section.AcademicYearId == filters.YearId
                             orderby grade.NumericLevel, grade.Name, section.Name
                             select new { section.Id, Section = grade.Name + " · " + section.Name, GradeId = grade.Id, Grade = grade.Name }).ToListAsync(ct);
        var grades = classes.Select(c => new FilterOption(c.GradeId, c.Grade)).Distinct().ToList();
        filters.GradeId = Kept(filters.GradeId, grades);
        var sections = classes.Where(c => filters.GradeId is null || c.GradeId == filters.GradeId).Select(c => new FilterOption(c.Id, c.Section)).ToList();
        filters.SectionId = Kept(filters.SectionId, sections);

        var query = from submission in db.Set<AssignmentSubmission>()
                    join assignment in db.Set<EducationalAssignment>() on submission.AssignmentId equals assignment.Id
                    join student in db.Set<StudentRecord>() on submission.StudentId equals student.Id
                    join author in db.Users on assignment.CreatedById equals author.Id
                    join year in db.Set<AcademicYear>() on assignment.AcademicYearId equals year.Id
                    join evaluated in db.Set<AssignmentEvaluation>() on submission.Id equals evaluated.SubmissionId into found
                    from evaluation in found.DefaultIfEmpty()
                    where submission.SchoolId == schoolId && assignment.SchoolId == schoolId && submission.AcademicYearId == assignment.AcademicYearId && assignment.AcademicYearId == filters.YearId
                    select new { Evaluation = evaluation, Submission = submission, Assignment = assignment, Student = student.FullName, Year = year.Name,
                        TeacherUserId = evaluation != null ? evaluation.EvaluatorId : assignment.CreatedById,
                        Teacher = evaluation != null ? db.Users.Where(u => u.Id == evaluation.EvaluatorId).Select(u => u.DisplayName).First() : author.DisplayName,
                        Corrected = evaluation != null && db.Set<AssignmentEvaluationAudit>().Any(a => a.EvaluationId == evaluation.Id && a.Action == "Corrected") };
        if (filters.GradeId.HasValue || filters.SectionId.HasValue)
        {
            // The section the student was in on the day of the submission.
            var placed = db.Database.SqlQuery<Guid>($"""
                SELECT s.Id AS [Value]
                FROM dbo.AssignmentSubmissions s
                JOIN dbo.StudentEnrollments e ON e.SchoolId=s.SchoolId AND e.AcademicYearId=s.AcademicYearId
                    AND e.StudentId=s.StudentId
                JOIN dbo.EnrollmentPlacements p ON p.SchoolId=e.SchoolId AND p.AcademicYearId=e.AcademicYearId
                    AND p.EnrollmentId=e.Id
                JOIN dbo.Sections section ON section.Id=p.SectionId AND section.SchoolId=p.SchoolId
                WHERE s.SchoolId={schoolId} AND ({filters.SectionId} IS NULL OR section.Id={filters.SectionId}) AND ({filters.GradeId} IS NULL OR section.GradeId={filters.GradeId})
                    AND p.EffectiveFrom <= CONVERT(datetime2, SWITCHOFFSET(s.SubmittedAt, '+00:00'))
                    AND (p.EffectiveTo IS NULL OR p.EffectiveTo > CONVERT(datetime2, SWITCHOFFSET(s.SubmittedAt, '+00:00')))
                """);
            query = query.Where(row => placed.Contains(row.Submission.Id));
        }
        // Each list offers what is left after the choices before it.
        var subjects = (await db.Set<SchoolSubject>().Where(s => s.SchoolId == schoolId && query.Any(row => row.Assignment.SubjectId == s.Id)).OrderBy(s => s.Name).ToListAsync(ct))
            .Select(s => new FilterOption(s.Id, Say(s.NameAr ?? s.Name, s.NameEn ?? s.Name))).ToList();
        filters.SubjectId = Kept(filters.SubjectId, subjects);
        if (filters.SubjectId.HasValue) query = query.Where(row => row.Assignment.SubjectId == filters.SubjectId);
        var register = from member in db.Set<SchoolTeacher>()
                       join teacher in db.Set<TeacherRecord>() on member.TeacherId equals teacher.Id
                       where member.SchoolId == schoolId && teacher.UserId != null
                       select new { member.Id, teacher.UserId, teacher.FullName };
        var teachers = await register.Where(t => query.Any(row => row.TeacherUserId == t.UserId)).OrderBy(t => t.FullName).Select(t => new FilterOption(t.Id, t.FullName)).ToListAsync(ct);
        filters.TeacherId = Kept(filters.TeacherId, teachers);
        if (filters.TeacherId.HasValue) query = query.Where(row => register.Any(t => t.Id == filters.TeacherId && t.UserId == row.TeacherUserId));
        if (filters.From is { } from) { var start = ReportContext.StartOf(from); query = query.Where(row => row.Assignment.PublishedAt >= start); }
        if (filters.To is { } to && to < DateOnly.MaxValue) { var end = ReportContext.StartOf(to.AddDays(1)); query = query.Where(row => row.Assignment.PublishedAt < end); }
        var assignments = await query.Select(row => new { row.Assignment.Id, Label = row.Assignment.Title })
            .Distinct().OrderBy(row => row.Label).Select(row => new FilterOption(row.Id, row.Label)).ToListAsync(ct);
        var directSubmission = filters.Focus && filters.AssignmentId.HasValue && filters.StudentId.HasValue && filters.SectionId is null;
        filters.AssignmentId = Kept(filters.AssignmentId, assignments);
        if (directSubmission && filters.AssignmentId is null) return NotFound();
        if (filters.AssignmentId.HasValue) query = query.Where(row => row.Assignment.Id == filters.AssignmentId);
        // A direct roster link already narrows the authorized query to one assignment.
        var students = filters.SectionId is null && !directSubmission ? [] : await query.Select(row => new { row.Submission.StudentId, row.Student }).Distinct().OrderBy(row => row.Student)
            .Select(row => new FilterOption(row.StudentId, row.Student)).ToListAsync(ct);
        filters.StudentId = Kept(filters.StudentId, students);
        if (directSubmission && filters.StudentId is null) return NotFound();
        if (filters.StudentId.HasValue) query = query.Where(row => row.Submission.StudentId == filters.StudentId);

        query = filters.State switch
        {
            "Corrected" => query.Where(row => row.Evaluation.State == "Published" && row.Corrected),
            "Published" => query.Where(row => row.Evaluation.State == "Published" && !row.Corrected),
            "Draft" => query.Where(row => row.Evaluation.State == "Draft"),
            "Waiting" => query.Where(row => row.Evaluation == null),
            _ => query
        };
        var items = await query.OrderByDescending(row => row.Evaluation != null ? row.Evaluation.UpdatedAt : row.Submission.SubmittedAt).ThenBy(row => row.Submission.Id)
            .Skip((filters.Page - 1) * PageSize).Take(PageSize + 1)
            .Select(row => new EvaluationRow(row.Student, row.Teacher, row.Year, row.Assignment.Title,
                row.Evaluation != null ? row.Evaluation.Score : null, row.Assignment.MaximumScore, row.Evaluation != null ? row.Evaluation.Feedback : null, row.Evaluation != null ? row.Evaluation.State : null,
                row.Evaluation != null ? row.Evaluation.ReleasedAt : null, row.Evaluation != null ? row.Evaluation.UpdatedAt : null, row.Corrected,
                db.Set<AssignmentEvaluationAudit>()
                    .Where(a => row.Evaluation != null && row.Evaluation.State == "Draft" && a.EvaluationId == row.Evaluation.Id &&
                        (a.Action == "Published" || a.Action == "Corrected"))
                    .OrderByDescending(a => a.Revision)
                    .Select(a => new EducationalAssignmentsController.ReleasedResult(a.NewScore, a.NewFeedback, a.OccurredAt))
                    .FirstOrDefault(),
                row.Submission.SubmittedAt, row.Assignment.ChannelId,
                db.Set<StudentEnrollment>().Where(e => e.SchoolId == schoolId && e.AcademicYearId == row.Assignment.AcademicYearId && e.StudentId == row.Submission.StudentId)
                    .OrderByDescending(e => e.EnrolledAt).Select(e => (Guid?)e.Id).FirstOrDefault())).ToListAsync(ct);

        FilterSelect Select(string name, string label, Guid? selected, List<FilterOption> options, bool required = false) =>
            new(name, label, selected?.ToString(), options.Select(o => (o.Id.ToString(), o.Label)).ToList(), required);
        List<FilterSelect> selects =
        [
            Select("YearId", Say("السنة الدراسية", "Academic year"), filters.YearId, years, required: true), Select("GradeId", Say("الصف", "Grade"), filters.GradeId, grades),
            Select("SectionId", Say("الشعبة عند التسليم", "Section at submission"), filters.SectionId, sections), Select("SubjectId", Say("المادة", "Subject"), filters.SubjectId, subjects),
            Select("TeacherId", Say("المعلم", "Teacher"), filters.TeacherId, teachers), Select("StudentId", Say("الطالب", "Student"), filters.StudentId, students),
            Select("AssignmentId", Say("الواجب", "Assignment"), filters.AssignmentId, assignments),
            new("State", Say("حالة التقييم", "Evaluation status"), filters.State, [("Waiting", Say("تنتظر التقييم", "Waiting for evaluation")), ("Draft", Say("مسودة", "Draft")),
                ("Published", Say("منشور", "Published")), ("Corrected", Say("تصحيح منشور", "Published correction"))])
        ];
        return View(new Overview(schoolId, filters, selects, items.Take(PageSize).ToList(), items.Count > PageSize));
    }

    private static Guid? Kept(Guid? chosen, List<FilterOption> options) => options.Any(o => o.Id == chosen) ? chosen : null;
}
