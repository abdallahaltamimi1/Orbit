using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.School.Controllers;

[Area("School")]
[Authorize(Roles = "School")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("schools/{schoolId:guid}/exam-grades")]
public sealed partial class ExamGradesController(OrbitIdentityContext db, SchoolAccess schools,
    UserManager<OrbitUser> users, ExamGradeQueries grades) : Controller
{
    private async Task<bool> Allowed(Guid schoolId, CancellationToken ct) =>
        (await users.GetUserAsync(User)) is { AccountStatus: "Active", MustChangePassword: false } actor &&
        await schools.IsManagerAsync(schoolId, actor.Id, ct);

    private async Task<bool> Lock(Guid schoolId, CancellationToken ct) =>
        await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK,HOLDLOCK) WHERE Id={schoolId}
            """).AnyAsync(ct) && await Allowed(schoolId, ct);

    private async Task<bool> Ready(CancellationToken ct) => await grades.Ready(ct);
    private IActionResult Unavailable() => StatusCode(503, Orbit.Web.ServerText.Say("الامتحانات والدرجات غير متاحة حاليًا.", "Exams and grades are not available right now."));

    [HttpGet("")]
    public async Task<IActionResult> Index(Guid schoolId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        if (!await Ready(ct)) return Unavailable();
        var years = await db.Set<AcademicYear>().AsNoTracking().Where(row => row.SchoolId == schoolId)
            .OrderByDescending(row => row.StartDate).ToListAsync(ct);
        var policies = await db.Set<GradingPolicy>().AsNoTracking().Where(row => row.SchoolId == schoolId)
            .OrderByDescending(row => row.AcademicYearId).ThenBy(row => row.SemesterNumber)
            .ThenByDescending(row => row.VersionNumber).ToListAsync(ct);
        var policyIds = policies.Select(row => row.Id).ToArray();
        var categories = await db.Set<GradingCategory>().AsNoTracking()
            .Where(row => policyIds.Contains(row.PolicyId)).OrderBy(row => row.Name).ToListAsync(ct);
        var assessments = await db.Set<ExamAssessment>().AsNoTracking().Where(row => row.SchoolId == schoolId)
            .OrderByDescending(row => row.ScheduledAt).ToListAsync(ct);
        var enrollments = await (from enrollment in db.Set<StudentEnrollment>().AsNoTracking()
                                 join student in db.Set<StudentRecord>().AsNoTracking() on enrollment.StudentId equals student.Id
                                 where enrollment.SchoolId == schoolId && enrollment.Status == "Enrolled"
                                 orderby student.FullName
                                 select new EnrollmentOption(enrollment.Id, enrollment.AcademicYearId, student.FullName))
            .ToListAsync(ct);
        var assignments = await (from assignment in db.Set<TeachingAssignment>().AsNoTracking()
                                 join section in db.Set<Section>().AsNoTracking() on assignment.SectionId equals section.Id
                                 join subject in db.Set<SchoolSubject>().AsNoTracking() on assignment.SubjectId equals subject.Id
                                 where assignment.SchoolId == schoolId && assignment.Status == "Active" && subject.Status == "Active"
                                 orderby section.Name, subject.Name
                                 select new AssignmentOption(assignment.Id, assignment.AcademicYearId,
                                     section.Name + " · " + subject.Name)).ToListAsync(ct);
        return View(new Overview(years, policies, categories, assessments, enrollments, assignments));
    }

    [HttpPost("policies")]
    public async Task<IActionResult> NewPolicy(Guid schoolId, Guid yearId, byte semester, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        if (semester is not (1 or 2)) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(schoolId, ct)) return Forbid();
        if (!await db.Set<AcademicYear>().AnyAsync(row => row.Id == yearId && row.SchoolId == schoolId &&
            row.Status != "Archived", ct)) return NotFound();
        if (await db.Set<GradingPolicy>().AnyAsync(row => row.SchoolId == schoolId &&
            row.AcademicYearId == yearId && row.SemesterNumber == semester && row.State == "Draft", ct))
            return Conflict(Orbit.Web.ServerText.Say("توجد مسودة سياسة لهذه الفترة.", "A draft policy already exists for this period."));
        var current = await db.Set<GradingPolicy>().Where(row => row.SchoolId == schoolId &&
            row.AcademicYearId == yearId && row.SemesterNumber == semester)
            .OrderByDescending(row => row.VersionNumber).FirstOrDefaultAsync(ct);
        var policy = new GradingPolicy { Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId,
            SemesterNumber = semester, VersionNumber = (current?.VersionNumber ?? 0) + 1,
            CreatedById = Guid.Parse(users.GetUserId(User)!), CreatedAt = DateTimeOffset.UtcNow };
        db.Add(policy);
        if (current is not null)
        {
            var categories = await db.Set<GradingCategory>().AsNoTracking()
                .Where(row => row.PolicyId == current.Id).ToListAsync(ct);
            db.AddRange(categories.Select(row => new GradingCategory { Id = Guid.NewGuid(), PolicyId = policy.Id,
                Name = row.Name, NormalizedName = row.NormalizedName, WeightPercent = row.WeightPercent }));
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Policy), new { schoolId, id = policy.Id });
    }

    [HttpGet("policies/{id:guid}")]
    public async Task<IActionResult> Policy(Guid schoolId, Guid id, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        if (!await Ready(ct)) return Unavailable();
        var policy = await db.Set<GradingPolicy>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == id && row.SchoolId == schoolId, ct);
        if (policy is null) return NotFound();
        var categories = await db.Set<GradingCategory>().AsNoTracking().Where(row => row.PolicyId == id)
            .OrderBy(row => row.Name).ToListAsync(ct);
        return View(new PolicyPage(policy, categories));
    }

    [HttpPost("policies/{id:guid}/categories")]
    public async Task<IActionResult> SaveCategory(Guid schoolId, Guid id, Guid? categoryId,
        string name, decimal weight, string version, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100 || weight < 0 || weight > 100 ||
            decimal.Round(weight, 2) != weight) return BadRequest(Orbit.Web.ServerText.Say("بيانات الفئة غير صالحة.", "The category details are not valid."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(schoolId, ct)) return Forbid();
        var policy = await DraftPolicy(schoolId, id, ct);
        if (policy is null) return NotFound();
        if (Convert.ToHexString(policy.Version) != version) return Conflict(Orbit.Web.ServerText.Say("تغيّرت السياسة. أعد تحميل الصفحة.", "The policy changed. Reload the page."));
        var normalized = name.Trim().ToUpperInvariant();
        if (await db.Set<GradingCategory>().AnyAsync(row => row.PolicyId == id &&
            row.NormalizedName == normalized && row.Id != categoryId, ct)) return Conflict(Orbit.Web.ServerText.Say("الفئة مكررة.", "The category is duplicated."));
        var category = categoryId.HasValue ? await db.Set<GradingCategory>()
            .SingleOrDefaultAsync(row => row.Id == categoryId && row.PolicyId == id, ct) : null;
        if (categoryId.HasValue && category is null) return NotFound();
        if (category is null) { category = new GradingCategory { Id = Guid.NewGuid(), PolicyId = id }; db.Add(category); }
        category.Name = name.Trim(); category.NormalizedName = normalized; category.WeightPercent = weight;
        db.Entry(policy).Property(row => row.State).IsModified = true;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Policy), new { schoolId, id });
    }

    [HttpPost("policies/{id:guid}/categories/{categoryId:guid}/delete")]
    public async Task<IActionResult> DeleteCategory(Guid schoolId, Guid id, Guid categoryId,
        string version, bool confirmed, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        if (!confirmed) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(schoolId, ct)) return Forbid();
        var policy = await DraftPolicy(schoolId, id, ct);
        if (policy is null) return NotFound();
        if (Convert.ToHexString(policy.Version) != version) return Conflict();
        var category = await db.Set<GradingCategory>().SingleOrDefaultAsync(row => row.Id == categoryId && row.PolicyId == id, ct);
        if (category is null) return NotFound();
        db.Remove(category);
        db.Entry(policy).Property(row => row.State).IsModified = true;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Policy), new { schoolId, id });
    }

    [HttpPost("policies/{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid schoolId, Guid id, string version, bool confirmed, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        if (!confirmed) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(schoolId, ct)) return Forbid();
        var policy = await DraftPolicy(schoolId, id, ct);
        if (policy is null) return NotFound();
        if (Convert.ToHexString(policy.Version) != version) return Conflict();
        var categories = await db.Set<GradingCategory>().Where(row => row.PolicyId == id).ToListAsync(ct);
        if (categories.Count == 0 || categories.Any(row => row.WeightPercent < 0) ||
            categories.Sum(row => row.WeightPercent) != 100m) return Conflict(Orbit.Web.ServerText.Say("يجب أن يساوي مجموع الأوزان 100%.", "The weights must add up to 100%."));
        if (!await db.Set<AcademicYear>().AnyAsync(row => row.Id == policy.AcademicYearId &&
            row.SchoolId == schoolId && row.Status != "Archived", ct)) return Conflict(Orbit.Web.ServerText.Say("السنة مؤرشفة.", "The year is archived."));
        policy.State = "Active"; policy.ActivatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Policy), new { schoolId, id });
    }

    private Task<GradingPolicy?> DraftPolicy(Guid schoolId, Guid id, CancellationToken ct) =>
        db.Set<GradingPolicy>().SingleOrDefaultAsync(row => row.Id == id && row.SchoolId == schoolId && row.State == "Draft", ct);

    public sealed record Overview(IReadOnlyList<AcademicYear> Years, IReadOnlyList<GradingPolicy> Policies,
        IReadOnlyList<GradingCategory> Categories,
        IReadOnlyList<ExamAssessment> Assessments, IReadOnlyList<EnrollmentOption> Enrollments,
        IReadOnlyList<AssignmentOption> Assignments);
    public sealed record EnrollmentOption(Guid Id, Guid YearId, string Name);
    public sealed record AssignmentOption(Guid Id, Guid YearId, string Name);
    public sealed record PolicyPage(GradingPolicy Policy, IReadOnlyList<GradingCategory> Categories);
}
