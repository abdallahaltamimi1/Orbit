using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

using Orbit.Web.Areas.School.Models.StudentPromotions;

namespace Orbit.Web.Areas.School.Controllers;

[Area("School")]
[Authorize(Roles = "School")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("schools/{schoolId:guid}/promotions")]
public sealed class StudentPromotionsController(OrbitIdentityContext db, SchoolAccess schools, UserManager<OrbitUser> users,
    StudentPromotionPlan planning, IDataProtectionProvider protection) : Controller
{
    private ITimeLimitedDataProtector PreviewProtector => protection.CreateProtector("Orbit.Promotion.Preview.v1").ToTimeLimitedDataProtector();

    [HttpGet("")]
    public async Task<IActionResult> Index([FromRoute] Guid schoolId, [FromQuery] Guid? sourceYearId, [FromQuery] Guid? targetYearId,
        [FromQuery] int page, [FromQuery] int historyPage, CancellationToken ct)
    {
        if (await Manager(schoolId, ct) is null) return Forbid();
        if (!ModelState.IsValid || page is < 0 or > 100000 || historyPage is < 0 or > 100000) return BadRequest();
        page = Math.Max(page, 1);
        historyPage = Math.Max(historyPage, 1);
        var years = await planning.Years(schoolId).OrderBy(y => y.StartDate).ToListAsync(ct);
        var source = years.SingleOrDefault(y => y.Id == sourceYearId) ?? (sourceYearId is null ? years.SingleOrDefault(y => y.Status == "Active") : null);
        var target = years.SingleOrDefault(y => y.Id == targetYearId);
        var history = await (from batch in db.Set<PromotionBatch>()
                             join fromYear in planning.Years(schoolId) on batch.SourceYearId equals fromYear.Id
                             join toYear in planning.Years(schoolId) on batch.TargetYearId equals toYear.Id
                             where batch.SchoolId == schoolId
                             orderby batch.ExecutedAt descending, batch.Id descending
                             select new BatchSummary(batch.Id, fromYear.Name, toYear.Name, batch.ExecutedAt))
            .Skip((historyPage - 1) * 20).Take(21).ToListAsync(ct);
        var candidates = new List<StudentPromotionPlan.SourceStudent>();
        var destinations = new List<StudentPromotionPlan.Destination>();
        if (source is not null && target is not null && StudentPromotionPlan.ValidYears(source, target))
        {
            candidates = await planning.Students(schoolId, source.Id, DateTime.UtcNow)
                .Where(row => !db.Set<PromotionDecision>().Any(d => d.SchoolId == schoolId && d.SourceEnrollmentId == row.Id))
                .OrderBy(row => row.Name).ThenBy(row => row.Id).Skip((page - 1) * StudentPromotionPlan.PageSize)
                .Take(StudentPromotionPlan.PageSize + 1).ToListAsync(ct);
            destinations = await planning.Destinations(schoolId, target.Id).ToListAsync(ct);
        }
        else if (targetYearId.HasValue) return Error(400, Orbit.Web.ServerText.Say("اختر سنة مصدر نشطة وسنة قادمة تبدأ بعد انتهائها.", "Choose an active source year and an upcoming year that starts after it ends."));
        return View(new Overview(schoolId, source, target, years.Where(y => StudentPromotionPlan.ValidYears(source, y)).ToList(),
            candidates.Take(StudentPromotionPlan.PageSize).ToList(), destinations, page, candidates.Count > StudentPromotionPlan.PageSize,
            history.Take(20).ToList(), historyPage, history.Count > 20));
    }

    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromRoute] Guid schoolId, [FromForm] Selection selection, CancellationToken ct)
    {
        var actor = await Manager(schoolId, ct);
        if (actor is null) return Forbid();
        if (!ModelState.IsValid || selection.Choices.Count > StudentPromotionPlan.PageSize)
            return Error(400, Orbit.Web.ServerText.Say("الاختيارات غير صالحة.", "The selections are not valid."));
        var choices = selection.Choices.Where(choice => choice.Selected)
            .Select(choice => new StudentPromotionPlan.Choice(choice.EnrollmentId, choice.Outcome ?? "", choice.SectionId)).ToArray();
        if (choices.Length == 0 || choices.Select(c => c.EnrollmentId).Distinct().Count() != choices.Length ||
            choices.Any(c => c.EnrollmentId == Guid.Empty || c.Outcome.Length > 8))
            return Error(400, Orbit.Web.ServerText.Say("اختر طلبة مختلفين وراجع القرارات.", "Choose different students and review the decisions."));
        var plan = await planning.Prepare(schoolId, selection.SourceYearId, selection.TargetYearId, choices, ct);
        if (plan is null) return Error(400, Orbit.Web.ServerText.Say("اختر سنة مصدر نشطة وسنة قادمة تبدأ بعد انتهائها.", "Choose an active source year and an upcoming year that starts after it ends."));
        var token = plan.Ready ? PreviewProtector.Protect(JsonSerializer.Serialize(new PreviewTicket(Guid.NewGuid(),
            schoolId, actor.Value, selection.SourceYearId, selection.TargetYearId, choices, plan.Fingerprint())), TimeSpan.FromMinutes(20)) : null;
        return View(new PreviewPage(schoolId, plan, token));
    }

    [HttpPost("execute")]
    public async Task<IActionResult> Execute([FromRoute] Guid schoolId, [FromForm] string? token, [FromForm] bool confirmed, CancellationToken ct)
    {
        var actor = await Manager(schoolId, ct);
        if (actor is null) return Forbid();
        if (!ModelState.IsValid || !confirmed || token is null || token.Length > 40000)
            return Error(400, Orbit.Web.ServerText.Say("أكّد تنفيذ المعاينة.", "Confirm executing the preview."));
        PreviewTicket? ticket;
        try { ticket = JsonSerializer.Deserialize<PreviewTicket>(PreviewProtector.Unprotect(token)); }
        catch (Exception error) when (error is CryptographicException or JsonException)
        {
            return Error(409, Orbit.Web.ServerText.Say("انتهت المعاينة أو تغيّرت. أنشئ معاينة جديدة.", "The preview expired or changed. Create a new preview."));
        }
        if (ticket is null || ticket.SchoolId != schoolId || ticket.ActorId != actor.Value)
            return Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId, ct) || await Manager(schoolId, ct) != actor) return Forbid();
        if (await db.Set<PromotionBatch>().AnyAsync(batch => batch.Id == ticket.BatchId && batch.SchoolId == schoolId, ct))
            return RedirectToAction(nameof(Batch), new { schoolId, id = ticket.BatchId });

        var plan = await planning.Prepare(schoolId, ticket.SourceYearId, ticket.TargetYearId, ticket.Choices, ct);
        if (plan is not { Ready: true } || plan.Fingerprint() != ticket.Fingerprint)
            return Error(409, Orbit.Web.ServerText.Say("تغيّرت بيانات المعاينة. أنشئ معاينة جديدة.", "The preview data changed. Create a new preview."));
        var now = await UtcNow(ct);
        db.Add(new PromotionBatch { Id = ticket.BatchId, SchoolId = schoolId, SourceYearId = plan.Source.Id,
            TargetYearId = plan.Target.Id, ExecutedById = actor.Value, ExecutedAt = new DateTimeOffset(now, TimeSpan.Zero) });
        foreach (var entry in plan.Entries)
        {
            var student = entry.Student!;
            var row = new PromotionDecision
            {
                Id = Guid.NewGuid(), BatchId = ticket.BatchId, SchoolId = schoolId, SourceYearId = plan.Source.Id,
                TargetYearId = plan.Target.Id, SourceEnrollmentId = student.Id, SourcePlacementId = student.PlacementId!.Value,
                Outcome = entry.Choice.Outcome
            };
            if (row.Outcome is "Promote" or "Repeat")
            {
                var target = entry.Destination!;
                var enrollment = new StudentEnrollment
                {
                    Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = plan.Target.Id, SchoolStudentId = student.SchoolStudentId,
                    StudentId = student.StudentId, EnrolledAt = now
                };
                var placement = new EnrollmentPlacement
                {
                    Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = plan.Target.Id, EnrollmentId = enrollment.Id,
                    SectionId = target.Id, EffectiveFrom = now, GradeNameSnapshot = target.Grade,
                    SectionNameSnapshot = target.Section, ActorId = actor.Value, Reason = "دفعة الترفيع"
                };
                row.TargetEnrollmentId = enrollment.Id;
                row.TargetPlacementId = placement.Id;
                db.AddRange(enrollment, placement);
            }
            db.Add(row);
        }
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 1205 or 2601 or 2627 })
        {
            return Error(409, Orbit.Web.ServerText.Say("تعارضت الدفعة مع تغيير آخر. راجع السجل وأعد المعاينة.", "The batch conflicted with another change. Review the history and preview again."));
        }
        return RedirectToAction(nameof(Batch), new { schoolId, id = ticket.BatchId });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Batch([FromRoute] Guid schoolId, [FromRoute] Guid id, CancellationToken ct)
    {
        if (await Manager(schoolId, ct) is null) return Forbid();
        var batch = await (from row in db.Set<PromotionBatch>()
                           join source in planning.Years(schoolId) on row.SourceYearId equals source.Id
                           join target in planning.Years(schoolId) on row.TargetYearId equals target.Id
                           join account in db.Users on row.ExecutedById equals account.Id
                           where row.SchoolId == schoolId && row.Id == id
                           select new { row.ExecutedAt, Source = source.Name, Target = target.Name, target.Status, Executor = account.DisplayName })
            .SingleOrDefaultAsync(ct);
        if (batch is null) return NotFound();
        var rows = await (from row in db.Set<PromotionDecision>()
                          join enrollment in db.Set<StudentEnrollment>() on row.SourceEnrollmentId equals enrollment.Id
                          join student in db.Set<StudentRecord>() on enrollment.StudentId equals student.Id
                          join fromPlacement in db.Set<EnrollmentPlacement>() on row.SourcePlacementId equals fromPlacement.Id
                          join toPlacement in db.Set<EnrollmentPlacement>() on row.TargetPlacementId equals toPlacement.Id into targets
                          from target in targets.DefaultIfEmpty()
                          join correctionRow in db.Set<PromotionCorrection>() on row.Id equals correctionRow.DecisionId into corrections
                          from correction in corrections.DefaultIfEmpty()
                          join accountRow in db.Users on correction.ActorId equals accountRow.Id into actors
                          from account in actors.DefaultIfEmpty()
                          where row.SchoolId == schoolId && row.BatchId == id
                          orderby student.FullName, row.Id
                          select new DecisionSummary(row.Id, student.FullName, fromPlacement.GradeNameSnapshot, fromPlacement.SectionNameSnapshot,
                              target == null ? null : target.GradeNameSnapshot, target == null ? null : target.SectionNameSnapshot, row.Outcome,
                              correction == null ? null : correction.Reason, correction == null ? null : correction.CorrectedAt,
                              account == null ? null : account.DisplayName)).ToListAsync(ct);
        return View(new BatchPage(schoolId, id, batch.Source, batch.Target, batch.ExecutedAt, batch.Executor, batch.Status == "Upcoming", rows));
    }

    [HttpPost("{id:guid}/decisions/{decisionId:guid}/correct")]
    public async Task<IActionResult> Correct([FromRoute] Guid schoolId, [FromRoute] Guid id, [FromRoute] Guid decisionId,
        [FromForm] string? reason, [FromForm] bool confirmed, CancellationToken ct)
    {
        var actor = await Manager(schoolId, ct);
        if (actor is null) return Forbid();
        reason = reason?.Trim();
        if (!ModelState.IsValid || !confirmed || string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
            return Error(400, Orbit.Web.ServerText.Say("أدخل سبب التصحيح وأكّد العملية.", "Enter the correction reason and confirm."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId, ct) || await Manager(schoolId, ct) != actor) return Forbid();
        var context = await (from candidate in db.Set<PromotionDecision>()
                             join year in planning.Years(schoolId) on candidate.TargetYearId equals year.Id
                             join sourceYear in planning.Years(schoolId) on candidate.SourceYearId equals sourceYear.Id
                             join source in db.Set<StudentEnrollment>() on candidate.SourceEnrollmentId equals source.Id
                             where candidate.Id == decisionId && candidate.BatchId == id && candidate.SchoolId == schoolId
                             select new { Decision = candidate, Target = year, SourceEnd = sourceYear.EndDate, source.StudentId })
            .SingleOrDefaultAsync(ct);
        if (context is null) return NotFound();
        if (context.Target.Status != "Upcoming" ||
            await db.Set<PromotionCorrection>().AnyAsync(c => c.DecisionId == decisionId, ct))
            return Error(409, Orbit.Web.ServerText.Say("التصحيح غير متاح بعد تفعيل السنة المستهدفة أو بعد تسجيل تصحيح سابق.", "Correction is not available after the target year is activated or after an earlier correction."));

        var decision = context.Decision;
        var laterThan = decision.TargetEnrollmentId.HasValue ? context.Target.StartDate : context.SourceEnd;
        if (await (from enrollment in db.Set<StudentEnrollment>()
                   join year in db.Set<AcademicYear>() on enrollment.AcademicYearId equals year.Id
                   where enrollment.StudentId == context.StudentId && year.StartDate > laterThan
                   select enrollment.Id).AnyAsync(ct))
            return Error(409, Orbit.Web.ServerText.Say("يوجد تسجيل لاحق يمنع التصحيح الآلي.", "A later enrollment prevents an automatic correction."));
        var now = await UtcNow(ct);
        if (decision.TargetEnrollmentId is Guid enrollmentId)
        {
            var enrollment = await db.Set<StudentEnrollment>().SingleAsync(e => e.Id == enrollmentId &&
                e.SchoolId == schoolId && e.AcademicYearId == decision.TargetYearId, ct);
            var placements = await db.Set<EnrollmentPlacement>().Where(p => p.EnrollmentId == enrollmentId &&
                p.SchoolId == schoolId && p.AcademicYearId == decision.TargetYearId).Take(2).ToListAsync(ct);
            if (enrollment.Status != "Enrolled" || enrollment.EndedAt is not null || placements.Count != 1 ||
                placements[0].Id != decision.TargetPlacementId || placements[0].EffectiveTo is not null || placements[0].EffectiveFrom >= now ||
                await db.Set<AssignmentSubmission>().AnyAsync(s => s.SchoolId == schoolId && s.AcademicYearId == decision.TargetYearId &&
                    s.StudentId == context.StudentId, ct) ||
                await db.Set<MonitoringRecord>().AnyAsync(r => r.SchoolId == schoolId && r.EnrollmentId == enrollmentId, ct) ||
                await (from section in db.Set<AssignmentSection>()
                       join assignment in db.Set<EducationalAssignment>() on section.AssignmentId equals assignment.Id
                       where section.SectionId == placements[0].SectionId && assignment.SchoolId == schoolId &&
                           assignment.AcademicYearId == decision.TargetYearId select section.AssignmentId).AnyAsync(ct))
                return Error(409, Orbit.Web.ServerText.Say("تغيّر التسجيل أو توجد بيانات تابعة تمنع التصحيح الآلي.", "The enrollment changed or dependent data prevents an automatic correction."));
            enrollment.Status = "Withdrawn";
            enrollment.EndedAt = now;
            enrollment.UpdatedAt = now;
            placements[0].EffectiveTo = now;
        }
        db.Add(new PromotionCorrection { Id = Guid.NewGuid(), DecisionId = decisionId, ActorId = actor.Value,
            Reason = reason, CorrectedAt = new DateTimeOffset(now, TimeSpan.Zero) });
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return Error(409, Orbit.Web.ServerText.Say("تغيّر التسجيل. راجع الدفعة.", "The enrollment changed. Review the batch.")); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 1205 or 2601 or 2627 })
        {
            return Error(409, Orbit.Web.ServerText.Say("تغيّر القرار. راجع الدفعة.", "The decision changed. Review the batch."));
        }
        return RedirectToAction(nameof(Batch), new { schoolId, id });
    }

    private async Task<Guid?> Manager(Guid schoolId, CancellationToken ct) =>
        Guid.TryParse(users.GetUserId(User), out var actor) && await schools.IsManagerAsync(schoolId, actor, ct) ? actor : null;

    private Task<bool> LockSchool(Guid schoolId, CancellationToken ct) => db.Database.SqlQuery<int>($"""
        SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK) WHERE Id={schoolId}
        """).AnyAsync(ct);

    private Task<DateTime> UtcNow(CancellationToken ct) =>
        db.Database.SqlQuery<DateTime>($"SELECT CAST(SYSUTCDATETIME() AS datetime2(3)) AS [Value]").SingleAsync(ct);

    private IActionResult Error(int status, string message)
    {
        Response.StatusCode = status;
        return View("Error", message);
    }

    public static IReadOnlyDictionary<string, string> Outcomes { get; } = new Dictionary<string, string>
    {
        ["Promote"] = "ترفيع", ["Repeat"] = "إعادة الصف", ["Exclude"] = "استبعاد", ["Graduate"] = "تخرّج"
    };




    private sealed record PreviewTicket(Guid BatchId, Guid SchoolId, Guid ActorId, Guid SourceYearId, Guid TargetYearId,
        StudentPromotionPlan.Choice[] Choices, string Fingerprint);





}

