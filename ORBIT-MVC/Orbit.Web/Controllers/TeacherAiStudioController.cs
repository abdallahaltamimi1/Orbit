using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Text.Json;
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
            TempData["TeacherStudioStatus"] as string, ReadFormState()));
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
        // A wrong or missing field is explained inside the form (with what the teacher typed kept), never as a bare HTTP 400 page.
        // The anti-forgery check, sign-in and role checks above still run first and are unchanged.
        var errors = FieldErrors(input);
        if (errors.Count > 0) return BackToForm(input, errors, "Invalid");
        var result = await studio.GenerateAsync(who, input, ct);
        if (result.Id is { } id)
        {
            TempData["TeacherStudioStatus"] = result.Status;
            return RedirectToAction(nameof(Draft), new { id });
        }
        // The request reached the service but no draft was created (no approved sources, provider down, ...): show why, keep the values.
        return BackToForm(input, [], result.Status);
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

    /// <summary>
    /// One resource key per field that is missing or wrong. The text comes from the page's own resource file (Arabic or English);
    /// the English messages of the validation attributes are never shown. Model binding puts a field in ModelState when its text
    /// cannot become the right type (for example an empty lesson id), so ModelState is checked as well as the values.
    /// </summary>
    private Dictionary<string, string> FieldErrors(TeacherStudioInput input)
    {
        var errors = new Dictionary<string, string>();
        bool Bad(string field) => ModelState.TryGetValue(field, out var entry) && entry.Errors.Count > 0;
        if (input.NodeId == Guid.Empty || Bad(nameof(input.NodeId))) errors["NodeId"] = "Field.NodeId";
        if (Bad(nameof(input.Topic)) || input.Topic.Trim().Length is < 2 or > 200) errors["Topic"] = "Field.Topic";
        if (Bad(nameof(input.DurationMinutes)) || input.DurationMinutes is < 10 or > 240) errors["DurationMinutes"] = "Field.Duration";
        if (Bad(nameof(input.Language)) || Bad(nameof(input.Workflow)) || Bad(nameof(input.Strategy)) || Bad(nameof(input.Format)))
            errors["Choice"] = "Field.Choice";
        return errors;
    }

    /// <summary>Keeps what the teacher typed and the reason, then redirects to the form (a refresh cannot send the request again).</summary>
    private IActionResult BackToForm(TeacherStudioInput input, Dictionary<string, string> errors, string status)
    {
        // For a field that could not be bound (say "abc" as a duration) the text that was sent is kept, not the default.
        string Typed(string field, string fallback) => ModelState.TryGetValue(field, out var entry) && entry.AttemptedValue is { } text ? text : fallback;
        var form = new TeacherStudioFormState
        {
            Workflow = Typed(nameof(input.Workflow), input.Workflow), NodeId = input.NodeId == Guid.Empty ? "" : input.NodeId.ToString(),
            Topic = Typed(nameof(input.Topic), input.Topic), DurationMinutes = Typed(nameof(input.DurationMinutes), input.DurationMinutes.ToString()),
            Language = Typed(nameof(input.Language), input.Language), Strategy = Typed(nameof(input.Strategy), input.Strategy),
            Format = Typed(nameof(input.Format), input.Format), Errors = errors
        };
        TempData["TeacherStudioForm"] = JsonSerializer.Serialize(form);
        TempData["TeacherStudioStatus"] = status;
        return RedirectToAction(nameof(Index));
    }

    private TeacherStudioFormState? ReadFormState()
    {
        if (TempData["TeacherStudioForm"] is not string json) return null;
        try { return JsonSerializer.Deserialize<TeacherStudioFormState>(json); }
        catch (JsonException) { return null; }   // a damaged value just means an empty form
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
