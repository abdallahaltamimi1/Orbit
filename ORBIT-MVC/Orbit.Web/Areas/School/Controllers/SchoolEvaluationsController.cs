using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Controllers;

using Orbit.Web.Areas.School.Models.SchoolEvaluations;

namespace Orbit.Web.Areas.School.Controllers;

[Area("School")]
[Authorize(Roles = "School")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("schools/{schoolId:guid}/evaluations")]
public sealed class SchoolEvaluationsController(OrbitIdentityContext db, SchoolAccess access, UserManager<OrbitUser> users) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index([FromRoute] Guid schoolId, [FromQuery] EvaluationFilters filters, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!await access.IsManagerAsync(schoolId, actor, ct)) return Forbid();
        if (!ModelState.IsValid || filters.State is not (null or "Draft" or "Published" or "Corrected")) return BadRequest();

        var query = from evaluation in db.Set<AssignmentEvaluation>()
                    join submission in db.Set<AssignmentSubmission>() on evaluation.SubmissionId equals submission.Id
                    join assignment in db.Set<EducationalAssignment>() on submission.AssignmentId equals assignment.Id
                    join student in db.Set<StudentRecord>() on submission.StudentId equals student.Id
                    join evaluator in db.Users on evaluation.EvaluatorId equals evaluator.Id
                    join year in db.Set<AcademicYear>() on assignment.AcademicYearId equals year.Id
                    where submission.SchoolId == schoolId
                    select new { Evaluation = evaluation, Submission = submission, Assignment = assignment,
                        Student = student.FullName, Evaluator = evaluator.DisplayName, Year = year.Name,
                        Corrected = db.Set<AssignmentEvaluationAudit>().Any(a => a.EvaluationId == evaluation.Id && a.Action == "Corrected") };

        var years = await db.Set<AcademicYear>().Where(y => y.SchoolId == schoolId).OrderByDescending(y => y.StartDate)
            .Select(y => new FilterOption(y.Id, y.Name)).ToListAsync(ct);
        var sections = await (from section in db.Set<Section>()
                              join year in db.Set<AcademicYear>() on section.AcademicYearId equals year.Id
                              join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                              where section.SchoolId == schoolId
                              orderby year.StartDate descending, grade.Name, section.Name
                              select new FilterOption(section.Id, year.Name + " · " + grade.Name + " · " + section.Name)).ToListAsync(ct);
        var teachers = await query.Select(row => new { Id = row.Evaluation.EvaluatorId, Label = row.Evaluator }).Distinct()
            .OrderBy(row => row.Label).Select(row => new FilterOption(row.Id, row.Label)).ToListAsync(ct);
        var assignments = await query.Select(row => new { row.Assignment.Id, Label = row.Assignment.Title })
            .Distinct().OrderBy(row => row.Label).Select(row => new FilterOption(row.Id, row.Label)).ToListAsync(ct);

        if (filters.YearId.HasValue) query = query.Where(row => row.Assignment.AcademicYearId == filters.YearId);
        if (filters.TeacherId.HasValue) query = query.Where(row => row.Evaluation.EvaluatorId == filters.TeacherId);
        if (filters.AssignmentId.HasValue) query = query.Where(row => row.Assignment.Id == filters.AssignmentId);
        if (filters.SectionId.HasValue)
        {
            var sectionSubmissions = db.Database.SqlQuery<Guid>($"""
                SELECT s.Id AS [Value]
                FROM dbo.AssignmentSubmissions s
                JOIN dbo.StudentEnrollments e ON e.SchoolId=s.SchoolId AND e.AcademicYearId=s.AcademicYearId
                    AND e.StudentId=s.StudentId
                JOIN dbo.EnrollmentPlacements p ON p.SchoolId=e.SchoolId AND p.AcademicYearId=e.AcademicYearId
                    AND p.EnrollmentId=e.Id
                WHERE s.SchoolId={schoolId} AND p.SectionId={filters.SectionId.Value}
                    AND p.EffectiveFrom <= CONVERT(datetime2, SWITCHOFFSET(s.SubmittedAt, '+00:00'))
                    AND (p.EffectiveTo IS NULL OR p.EffectiveTo > CONVERT(datetime2, SWITCHOFFSET(s.SubmittedAt, '+00:00')))
                """);
            query = query.Where(row => sectionSubmissions.Contains(row.Submission.Id));
        }
        if (filters.State == "Corrected") query = query.Where(row => row.Evaluation.State == "Published" && row.Corrected);
        else if (filters.State == "Published") query = query.Where(row => row.Evaluation.State == "Published" && !row.Corrected);
        else if (filters.State == "Draft") query = query.Where(row => row.Evaluation.State == "Draft");

        var items = await query.OrderByDescending(row => row.Evaluation.UpdatedAt).ThenBy(row => row.Evaluation.Id)
            .Select(row => new EvaluationRow(row.Student, row.Evaluator, row.Year, row.Assignment.Title,
                row.Evaluation.Score, row.Assignment.MaximumScore, row.Evaluation.Feedback, row.Evaluation.State,
                row.Evaluation.ReleasedAt, row.Evaluation.UpdatedAt, row.Corrected,
                db.Set<AssignmentEvaluationAudit>()
                    .Where(a => row.Evaluation.State == "Draft" && a.EvaluationId == row.Evaluation.Id &&
                        (a.Action == "Published" || a.Action == "Corrected"))
                    .OrderByDescending(a => a.Revision)
                    .Select(a => new EducationalAssignmentsController.ReleasedResult(a.NewScore, a.NewFeedback, a.OccurredAt))
                    .FirstOrDefault())).ToListAsync(ct);
        return View(new Overview(schoolId, filters, years, sections, teachers, assignments, items));
    }






}

