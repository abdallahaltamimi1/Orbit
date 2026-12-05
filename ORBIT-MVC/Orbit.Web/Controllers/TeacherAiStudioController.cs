using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

/// <summary>Thin teacher-only routes; the service rechecks owner, school and citations on every operation.</summary>
[Authorize(Roles = "Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("teacher/ai-studio")]
public sealed class TeacherAiStudioController(AiFeatureService features, IAiPrincipalResolver principals,
    TeacherStudioService studio, AiCurriculumService curriculum, TeacherStudioExport exports,
    OrbitIdentityContext db) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return View(new TeacherStudioHome(await curriculum.ListAsync(ct), await studio.ListAsync(who, ct),
            TempData["TeacherStudioStatus"] as string));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Draft(Guid id, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var page = await studio.GetAsync(who, id, ct);
        return page is null ? NotFound() : View(page with { Status = TempData["TeacherStudioStatus"] as string });
    }

    [HttpPost("generate")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Generate(TeacherStudioInput input, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (!ModelState.IsValid) return BadRequest();
        var result = await studio.GenerateAsync(who, input, ct);
        TempData["TeacherStudioStatus"] = result.Status;
        return result.Id is { } id ? RedirectToAction(nameof(Draft), new { id }) : RedirectToAction(nameof(Index));
    }

    [HttpPost("{id:guid}/save")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Save(Guid id, List<TeacherStudioSectionInput> sections, string version, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var content = sections.Select(x => new TeacherStudioSection(x.Key ?? "", x.Heading?.Trim() ?? "", x.Body?.Trim() ?? "")).ToList();
        var result = await studio.SaveAsync(who, id, content, version, ct);
        return Finish(result, id);
    }

    [HttpPost("{id:guid}/regenerate")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Regenerate(Guid id, string key, string version, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return Finish(await studio.RegenerateAsync(who, id, key, version, ct), id);
    }

    [HttpPost("{id:guid}/duplicate")]
    public async Task<IActionResult> Duplicate(Guid id, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var result = await studio.DuplicateAsync(who, id, ct);
        return Finish(result, result.Id ?? id);
    }

    [HttpPost("{id:guid}/prepare")]
    [EnableRateLimiting("ai-chat")]
    public async Task<IActionResult> Prepare(Guid id, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var result = await studio.ContinueAsPreparationAsync(who, id, ct);
        return Finish(result, result.Id ?? id);
    }

    [HttpPost("{id:guid}/planner")]
    public async Task<IActionResult> SaveToPlanner(Guid id, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var result = await studio.SaveToPlannerAsync(who, id, ct);
        if (result.Status == "Ok" && result.Id is { } planId)
            return Redirect($"/lesson-planner/{planId}/edit");
        return Finish(result, id);
    }

    [HttpGet("{id:guid}/export/{format}")]
    public async Task<IActionResult> Export(Guid id, string format, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var page = await studio.GetAsync(who, id, ct);
        if (page is null) return NotFound();
        if (!page.SourcesReadable) return Conflict();
        if (format == "pdf") return View("Print", page);
        if (format is not ("docx" or "pptx")) return NotFound();
        var bytes = format == "docx" ? exports.Word(page) : exports.PowerPoint(page);
        var contentType = format == "docx"
            ? "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
            : "application/vnd.openxmlformats-officedocument.presentationml.presentation";
        return File(bytes, contentType, $"orbit-lesson-{id:N}.{format}");
    }

    private IActionResult Finish(TeacherStudioResult result, Guid id)
    {
        if (result.Status == "NotFound") return NotFound();
        if (result.Status is "Busy" or "InvalidOrBusy") return Conflict();
        TempData["TeacherStudioStatus"] = result.Status;
        return RedirectToAction(nameof(Draft), new { id });
    }

    private async Task<AiPrincipal?> EnterAsync(CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.TeacherLessonStudio, ct)) return null;
        var who = await principals.ResolveAsync(User, ct);
        if (who.Role != AiRole.Teacher || !Guid.TryParse(who.UserId, out var owner)) return null;
        if (!await db.Users.AsNoTracking().AnyAsync(x => x.Id == owner && x.AccountStatus == "Active", ct)) return null;
        // One active approved school is allowed; multiple memberships are ambiguous and fail closed.
        var schools = await (from member in db.Set<SchoolTeacher>()
            join teacher in db.Set<TeacherRecord>() on member.TeacherId equals teacher.Id
            join school in db.Set<School>() on member.SchoolId equals school.Id
            where teacher.UserId == owner && member.Status == "Active" && school.Status == "Approved"
            select member.SchoolId).Distinct().Take(2).ToListAsync(ct);
        if (schools.Count > 1 || schools.Count == 1 && who.SchoolId != schools[0].ToString()) return null;
        return who;
    }
}
