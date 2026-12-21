using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Areas.Teacher.Models.TeacherLearning;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Teacher.Controllers;

[Area("Teacher")]
[Authorize(Roles = "Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("lesson-planner/templates")]
public sealed class LessonTemplatesController(OrbitIdentityContext db, DbContextOptions<OrbitIdentityContext> options,
    UserManager<OrbitUser> users) : Controller
{
    private async Task<bool> Ready(CancellationToken ct) =>
        await LessonPlannerAvailability.IsReady(db, options, ct) &&
        await LessonPlannerPhaseTwoAvailability.IsReady(db, ct);

    private IActionResult Unavailable() => StatusCode(503, Orbit.Web.ServerText.Say("قوالب تحضير الدروس غير متاحة حاليًا.", "Lesson preparation templates are not available right now."));
    private async Task<OrbitUser?> Teacher() =>
        (await users.GetUserAsync(User)) is { AccountStatus: "Active" } teacher ? teacher : null;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        var teacher = await Teacher();
        if (teacher is null) return Forbid();
        var templates = await db.Set<LessonPlanTemplate>().AsNoTracking()
            .Where(row => row.TeacherId == teacher.Id)
            .OrderByDescending(row => row.UpdatedAt).ToListAsync(ct);
        return View(templates);
    }

    [HttpPost("from-plan/{planId:guid}")]
    public async Task<IActionResult> FromPlan(Guid planId, [Required, StringLength(160)] string name, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        var teacher = await Teacher();
        if (teacher is null) return Forbid();
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(name)) return BadRequest();
        var plan = await db.Set<LessonPlan>().AsNoTracking().SingleOrDefaultAsync(
            row => row.Id == planId && row.TeacherId == teacher.Id && row.DeletedAt == null, ct);
        if (plan is null) return NotFound();
        var template = new LessonPlanTemplate
        {
            Id = Guid.NewGuid(), TeacherId = teacher.Id, Name = name.Trim(),
            Title = plan.Title, Subject = plan.Subject, Topic = plan.Topic,
            GradeLevel = plan.GradeLevel, DurationMinutes = plan.DurationMinutes,
            Objectives = plan.Objectives, Strategies = plan.Strategies, Activities = plan.Activities,
            Materials = plan.Materials, Assessment = plan.Assessment,
            Worksheet = plan.Worksheet, AnswerKey = plan.AnswerKey, VideoLinks = plan.VideoLinks,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var manual = LessonPlannerManualMapping.Read(plan, new LessonPlanInput
        {
            DurationMinutes = plan.DurationMinutes, Materials = plan.Materials
        });
        manual.StageRows = manual.StageRows.Take(manual.SessionCount * 5).ToList();
        LessonPlannerManualMapping.Write(manual, template);
        db.Add(template);
        await db.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("{id:guid}/use")]
    public async Task<IActionResult> Use(Guid id, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        var teacher = await Teacher();
        if (teacher is null) return Forbid();
        var row = await Mine(id, teacher.Id).AsNoTracking().SingleOrDefaultAsync(ct);
        if (row is null) return NotFound();
        // A new editor copies values; it has no template ID, resources, or shares.
        return View("~/Areas/Teacher/Views/LessonPlans/Editor.cshtml",
            new LessonPlanEditor(null, LessonPlannerManualMapping.Read(row, new LessonPlanInput
            {
                Title = row.Title, Subject = row.Subject, Topic = row.Topic,
                GradeLevel = row.GradeLevel, DurationMinutes = row.DurationMinutes,
                Objectives = row.Objectives, Strategies = row.Strategies, Activities = row.Activities,
                Materials = row.Materials, Assessment = row.Assessment,
                Worksheet = row.Worksheet, AnswerKey = row.AnswerKey, VideoLinks = row.VideoLinks,
                Status = "Draft"
            }), []));
    }

    [HttpGet("{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        var teacher = await Teacher();
        if (teacher is null) return Forbid();
        var row = await Mine(id, teacher.Id).AsNoTracking().SingleOrDefaultAsync(ct);
        return row is null ? NotFound() : View("Editor", new TemplateEditor(row.Id, row.Name,
            LessonPlannerManualMapping.Read(row, new LessonPlanInput { Title = row.Title, Subject = row.Subject, Topic = row.Topic,
                GradeLevel = row.GradeLevel, DurationMinutes = row.DurationMinutes,
                Objectives = row.Objectives, Strategies = row.Strategies, Activities = row.Activities,
                Materials = row.Materials, Assessment = row.Assessment,
                Worksheet = row.Worksheet, AnswerKey = row.AnswerKey, VideoLinks = row.VideoLinks }),
                Convert.ToHexString(row.Version)));
    }

    [HttpPost("{id:guid}/save")]
    public async Task<IActionResult> Save(Guid id, [Required, StringLength(160)] string name,
        [Bind(Prefix = "Input")] LessonPlanInput input, string version, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        var teacher = await Teacher();
        if (teacher is null) return Forbid();
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(name)) return BadRequest();
        var row = await Mine(id, teacher.Id).SingleOrDefaultAsync(ct);
        if (row is null) return NotFound();
        if (!SameVersion(version, row.Version)) return Conflict(Orbit.Web.ServerText.Say("تغيّر القالب. أعد تحميل الصفحة.", "The template changed. Reload the page."));
        row.Name = name.Trim(); row.Title = input.Title.Trim(); row.Subject = input.Subject.Trim();
        row.Topic = input.Topic.Trim(); row.GradeLevel = input.GradeLevel.Trim();
        row.DurationMinutes = input.DurationMinutes; row.Objectives = input.Objectives.Trim();
        row.Strategies = input.Strategies.Trim(); row.Activities = input.Activities.Trim();
        row.Materials = Clean(input.Materials); row.Assessment = Clean(input.Assessment);
        row.Worksheet = Clean(input.Worksheet); row.AnswerKey = Clean(input.AnswerKey);
        row.VideoLinks = Clean(input.VideoLinks);
        LessonPlannerManualMapping.Write(input, row);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Orbit.Web.ServerText.Say("تغيّر القالب. أعد تحميل الصفحة.", "The template changed. Reload the page.")); }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, string version, bool confirmed, CancellationToken ct)
    {
        if (!await Ready(ct)) return Unavailable();
        var teacher = await Teacher();
        if (teacher is null) return Forbid();
        if (!confirmed) return BadRequest(Orbit.Web.ServerText.Say("أكّد حذف القالب.", "Confirm deleting the template."));
        var row = await Mine(id, teacher.Id).SingleOrDefaultAsync(ct);
        if (row is null) return NotFound();
        if (!SameVersion(version, row.Version)) return Conflict(Orbit.Web.ServerText.Say("تغيّر القالب. أعد تحميل الصفحة.", "The template changed. Reload the page."));
        db.Remove(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Orbit.Web.ServerText.Say("تغيّر القالب. أعد تحميل الصفحة.", "The template changed. Reload the page.")); }
        return RedirectToAction(nameof(Index));
    }

    private IQueryable<LessonPlanTemplate> Mine(Guid id, Guid teacherId) =>
        db.Set<LessonPlanTemplate>().Where(row => row.Id == id && row.TeacherId == teacherId);
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static bool SameVersion(string? value, byte[] actual) =>
        value is { Length: 16 } && value.All(Uri.IsHexDigit) &&
        string.Equals(value, Convert.ToHexString(actual), StringComparison.OrdinalIgnoreCase);

    public sealed record TemplateEditor(Guid Id, string Name, LessonPlanInput Input, string Version);
}
