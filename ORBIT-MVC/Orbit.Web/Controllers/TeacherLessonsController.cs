using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Web.Ai.TeacherStudio;

namespace Orbit.Web.Controllers;

/// <summary>
/// The unified "Create Lesson" experience for teachers: an entry page with two choices, and the two single-page forms (Create Lesson Content,
/// Prepare Lesson). It adds no AI engine of its own: both forms end in <see cref="TeacherStudioService.GenerateAsync"/>, the same service,
/// storage, source authorization, quota and export code as the Teacher AI Studio, and the result opens on the studio's draft page.
/// </summary>
[Authorize(Roles = "Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("teacher/lessons")]
public sealed class TeacherLessonsController(TeacherStudioAccess access, TeacherStudioService studio, TeacherLessonCatalog catalog,
    LessonPreparationTemplate template) : Controller
{
    private const string Create = "Create", Prepare = "Prepare";

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        await access.EnterAsync(User, ct) is null ? NotFound() : View();

    [HttpGet("create")]
    public Task<IActionResult> CreateForm(CancellationToken ct) => FormAsync(Create, "Create", ct);

    [HttpGet("prepare")]
    public Task<IActionResult> PrepareForm(CancellationToken ct) => FormAsync(Prepare, "Prepare", ct);

    [HttpPost("create")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public Task<IActionResult> CreateSubmit(LessonFormPost post, CancellationToken ct) => SubmitAsync(Create, nameof(CreateForm), post, ct);

    [HttpPost("prepare")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public Task<IActionResult> PrepareSubmit(LessonFormPost post, CancellationToken ct) => SubmitAsync(Prepare, nameof(PrepareForm), post, ct);

    private async Task<IActionResult> FormAsync(string workflow, string viewName, CancellationToken ct)
    {
        var who = await access.EnterAsync(User, ct);
        if (who is null) return NotFound();
        var language = workflow == Prepare ? template.Language ?? UserLanguage() : UserLanguage();
        // After a failed submission the form is shown again with what the teacher chose (one redirect, so a refresh cannot resend the request).
        var form = ReadFormState() ?? DefaultForm(workflow, language);
        var model = new TeacherLessonFormPage(workflow, await catalog.BuildAsync(who, ct), form,
            TempData["TeacherLessonStatus"] as string, workflow == Prepare ? template.Status() : null, language);
        return View(viewName, model);
    }

    private async Task<IActionResult> SubmitAsync(string workflow, string formAction, LessonFormPost post, CancellationToken ct)
    {
        var who = await access.EnterAsync(User, ct);
        if (who is null) return NotFound();

        var strategy = post.StrategyMode == "manual" ? TeacherLessonOptions.NormalizeStrategy(post.Strategies) : "recommend";
        var custom = post.StrategyMode == "manual" ? TeacherLessonOptions.CleanText(post.CustomStrategy, TeacherLessonOptions.MaxCustomStrategyLength) : "";
        var language = workflow == Prepare ? template.Language ?? UserLanguage() : post.Language is "ar" or "en" ? post.Language : UserLanguage();
        var customLessonTitle = TeacherLessonOptions.CleanTitle(post.CustomLessonTitle, TeacherLessonOptions.MaxLessonTitleLength);
        var customUnitTitle = TeacherLessonOptions.CleanTitle(post.CustomUnitTitle, TeacherLessonOptions.MaxUnitTitleLength);
        var form = new TeacherStudioFormState
        {
            Workflow = workflow, NodeId = post.NodeId is { } chosen && chosen != Guid.Empty ? chosen.ToString() : "",
            GradeId = post.GradeId?.ToString() ?? "", UnitId = post.UnitId?.ToString() ?? "", AssignmentId = post.AssignmentId?.ToString() ?? "",
            CustomUnitTitle = customUnitTitle, CustomLessonTitle = customLessonTitle,
            DurationMinutes = post.DurationMinutes.ToString(CultureInfo.InvariantCulture), Language = language,
            Strategy = post.StrategyMode == "manual" && strategy == "recommend" ? "manual" : strategy, CustomStrategy = custom,
            Format = workflow == Prepare ? "docx" : post.Format, Instructions = TeacherLessonOptions.CleanText(post.Instructions, TeacherLessonOptions.MaxInstructionsLength),
            Components = post.Components
        };

        var errors = new Dictionary<string, string>();
        // An official lesson is the default. A custom lesson is only used when the teacher chose no official one and typed a title.
        var official = post.NodeId is { } lessonId && lessonId != Guid.Empty;
        var isCustomLesson = !official && customLessonTitle.Length > 0;
        var title = official ? await catalog.LessonTitleAsync(post.NodeId!.Value, language, ct) : isCustomLesson ? customLessonTitle : null;
        string? unitTitle = null;
        var curriculumNodeId = official ? post.NodeId!.Value : Guid.Empty;
        if (isCustomLesson)
        {
            // The grade (a Subject node of the curriculum) must be one this teacher may use, and an official unit must belong to it.
            var available = await catalog.BuildAsync(who, ct);
            var grade = available.Grades.FirstOrDefault(row => row.Id == post.GradeId);
            if (grade is null) errors["GradeId"] = "Field.Grade";
            else curriculumNodeId = grade.Id;
            if (customLessonTitle.Length < 2) errors["CustomLessonTitle"] = "Field.CustomLesson";
            var unit = post.UnitId is { } unitId && unitId != Guid.Empty ? available.Units.FirstOrDefault(row => row.Id == unitId && row.Parent == post.GradeId) : null;
            if (post.UnitId is { } picked && picked != Guid.Empty && unit is null) errors["UnitId"] = "Field.Unit";
            // An official unit gives its own title; otherwise the unit the teacher typed (optional) is used.
            unitTitle = unit is not null ? (language == "ar" ? unit.Ar : unit.En) : customUnitTitle.Length > 0 ? customUnitTitle : null;
        }
        else if (title is null) errors["NodeId"] = "Field.NodeId";
        if (post.DurationMinutes is < 10 or > 240) errors["DurationMinutes"] = "Field.Duration";
        if (post.StrategyMode == "manual" && strategy == "recommend" && custom.Length == 0) errors["Strategy"] = "Lesson.Error.Strategy";
        if (post.Format is not ("docx" or "pptx" or "pdf") || !TeacherLessonOptions.ComponentsAreValid(post.Components) ||
            post.StrategyMode is not ("recommend" or "manual") || post.Strategies.Any(code => TeacherLessonOptions.Strategies.All(x => x.Code != code)))
            errors["Choice"] = "Field.Choice";
        if (errors.Count > 0) { form.Errors = errors; return BackToForm(formAction, form, "Invalid"); }

        // Prepare Lesson fills the school's official Word template, so it is blocked until that template is ready.
        if (workflow == Prepare && !template.Status().IsReady) return BackToForm(formAction, form, "TemplateMissing");

        var input = new TeacherStudioInput
        {
            NodeId = curriculumNodeId, LessonSource = isCustomLesson ? "Custom" : "Official", UnitTitle = unitTitle,
            Topic = title!, DurationMinutes = post.DurationMinutes, Language = language, Workflow = workflow,
            Strategy = strategy, Format = form.Format, CustomStrategy = custom, Instructions = form.Instructions,
            AssignmentId = post.AssignmentId,
            // The base marker tells the service the teacher chose the parts (even none), so unticked parts are left out.
            Components = workflow == Create ? [TeacherLessonOptions.ComponentsBase, .. post.Components.Where(code => code != TeacherLessonOptions.ComponentsBase)] : []
        };
        var result = await studio.GenerateAsync(who, input, ct);
        if (result.Id is { } id)
        {
            TempData["TeacherStudioStatus"] = result.Status;
            return Redirect($"/teacher/ai-studio/{id}");
        }
        return BackToForm(formAction, form, result.Status);
    }

    private IActionResult BackToForm(string action, TeacherStudioFormState form, string status)
    {
        TempData["TeacherLessonForm"] = JsonSerializer.Serialize(form);
        TempData["TeacherLessonStatus"] = status;
        return RedirectToAction(action);
    }

    private TeacherStudioFormState? ReadFormState()
    {
        if (TempData["TeacherLessonForm"] is not string json) return null;
        try { return JsonSerializer.Deserialize<TeacherStudioFormState>(json); }
        catch (JsonException) { return null; }   // a damaged value just means an empty form
    }

    private static TeacherStudioFormState DefaultForm(string workflow, string language) => new()
    {
        Workflow = workflow, Language = language, DurationMinutes = "45", Strategy = "recommend",
        Format = workflow == Create ? "pptx" : "docx",
        Components = [.. TeacherLessonOptions.DefaultComponents]
    };

    private static string UserLanguage() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en";
}

/// <summary>What the two forms post. Everything is checked again on the server; the page only helps the teacher choose.</summary>
public sealed class LessonFormPost
{
    /// <summary>The official curriculum lesson. Empty when the teacher chose a custom lesson.</summary>
    public Guid? NodeId { get; set; }
    /// <summary>The curriculum grade (a Subject node). Needed for a custom lesson; the official lesson already implies it.</summary>
    public Guid? GradeId { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? AssignmentId { get; set; }
    /// <summary>Only used when no official lesson was chosen. Cleaned and limited on the server.</summary>
    public string? CustomUnitTitle { get; set; }
    public string? CustomLessonTitle { get; set; }
    public int DurationMinutes { get; set; } = 45;
    public string Language { get; set; } = "";
    public string StrategyMode { get; set; } = "recommend";
    public List<string> Strategies { get; set; } = [];
    public string? CustomStrategy { get; set; }
    public string Format { get; set; } = "pptx";
    public List<string> Components { get; set; } = [];
    public string? Instructions { get; set; }
}
