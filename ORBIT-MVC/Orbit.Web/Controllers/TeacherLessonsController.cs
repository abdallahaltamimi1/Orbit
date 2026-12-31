using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Planning;

namespace Orbit.Web.Controllers;

/// <summary>
/// Lesson Studio and the compatible standalone preparation form. Both use <see cref="TeacherStudioService.GenerateAsync"/>, the same service,
/// storage, source authorization, quota and export code as the Teacher AI Studio, and the result opens on the studio's draft page.
/// </summary>
[Authorize(Roles = "Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("teacher/lessons")]
// "outputs" is not read any more, but the administrator's list of services per controller still names it, and that list only changes with the owner's approval.
#pragma warning disable CS9113
public sealed class TeacherLessonsController(TeacherStudioAccess access, TeacherStudioService studio, TeacherLessonCatalog catalog,
    LocalizedPreparationTemplates templates, LessonOutputService outputs, IConfiguration configuration) : Controller
#pragma warning restore CS9113
{
    private const string Create = "Create", Prepare = "Prepare";

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        await access.EnterAsync(User, ct) is null ? NotFound() : Redirect("/teacher/lessons/create");

    [HttpGet("create")]
    public Task<IActionResult> CreateForm(CancellationToken ct) => FormAsync(Create, "Create", ct);

    [HttpGet("prepare")]
    public Task<IActionResult> PrepareForm(CancellationToken ct) =>
        // Switched on together with the unified page: the old address then opens it with the official preparation ticked.
        configuration.GetValue<bool>("Orbit:TeacherStudio:UnifiedLessonPage")
            ? Task.FromResult<IActionResult>(Redirect("/teacher/lessons/create?outputs=" + LessonOutputService.Preparation))
            : FormAsync(Prepare, "Prepare", ct);

    [HttpPost("create")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public Task<IActionResult> CreateSubmit(LessonFormPost post, CancellationToken ct) => SubmitAsync(Create, nameof(CreateForm), post, ct);

    [HttpPost("prepare")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public Task<IActionResult> PrepareSubmit(LessonFormPost post, CancellationToken ct) => SubmitAsync(Prepare, nameof(PrepareForm), post, ct);

    // Validate and normalize the planner exactly as for the standard form, without starting generation.
    [HttpPost("{workflow}/job-input")]
    [RequestSizeLimit(16 * 1024)]
    public Task<IActionResult> JobInput(string workflow, LessonFormPost post, CancellationToken ct) => workflow switch
    {
        "prepare" => SubmitAsync(Prepare, nameof(PrepareForm), post, ct, inputOnly: true),
        "create" => SubmitAsync(Create, nameof(CreateForm), post, ct, inputOnly: true),
        _ => Task.FromResult<IActionResult>(NotFound())
    };

    private async Task<IActionResult> FormAsync(string workflow, string viewName, CancellationToken ct)
    {
        var who = await access.EnterAsync(User, ct);
        if (who is null) return NotFound();
        // Both forms start in the interface language; the teacher can choose the other language on the page before generating.
        var language = UserLanguage();
        // After a failed submission the form is shown again with what the teacher chose (one redirect, so a refresh cannot resend the request).
        var form = ReadFormState() ?? DefaultForm(workflow, language);
        if (workflow == Create && LessonOutputService.Kinds.Contains(Request.Query["outputs"].ToString()) && form.Outputs.Count == 0)
            form.Outputs = [Request.Query["outputs"].ToString()];
        if (!PreparationLanguage.IsSupported(form.Language)) form.Language = language;
        var choices = workflow == Prepare ? await catalog.BuildPreparationAsync(who, ct) : await catalog.BuildAsync(who, ct);
        if (workflow == Prepare && string.IsNullOrEmpty(form.AssignmentId) && choices.Assignments.Count == 1)
            form.AssignmentId = choices.Assignments[0].Id.ToString();
        var model = new TeacherLessonFormPage(workflow, choices, form,
            TempData["TeacherLessonStatus"] as string, workflow == Prepare ? templates.Status(form.Language) : null, form.Language,
            workflow == Prepare ? templates.StatusByLanguage() : null);
        return View(viewName, model);
    }

    private async Task<IActionResult> SubmitAsync(string workflow, string formAction, LessonFormPost post, CancellationToken ct, bool inputOnly = false)
    {
        var who = await access.EnterAsync(User, ct);
        if (who is null) return NotFound();

        var strategy = post.StrategyMode == "manual" ? TeacherLessonOptions.NormalizeStrategy(post.Strategies) : "recommend";
        var custom = post.StrategyMode == "manual" ? TeacherLessonOptions.CleanText(post.CustomStrategy, TeacherLessonOptions.MaxCustomStrategyLength) : "";
        // Language priority: the teacher's explicit choice on the form, otherwise the interface language. It is saved on the draft and never
        // re-derived later, so a later interface-language switch does not change this preparation (see PreparationLanguage).
        var language = PreparationLanguage.Choose(post.Language, UserLanguage());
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
            LearningObjectives = TeacherLessonOptions.CleanText(post.LearningObjectives, TeacherLessonOptions.MaxObjectivesLength),
            Components = post.Components, Outputs = post.Outputs,
            AvailableResources = TeacherLessonOptions.CleanText(post.AvailableResources, LessonTeachingPlan.MaxResources)
        };
        // Both ways of making the official preparation need its Word template. Only the preparation page works for a class:
        // a lesson, with or without a preparation made from it, needs no school, no class and no teaching assignment.
        var preparing = workflow == Prepare || post.Outputs.Contains(LessonOutputService.Preparation);
        var forClass = workflow == Prepare;

        var errors = new Dictionary<string, string>();
        var available = forClass ? await catalog.BuildPreparationAsync(who, ct) : await catalog.BuildAsync(who, ct);
        // An official lesson is the default. A custom lesson is only used when the teacher chose no official one and typed a title.
        var official = post.NodeId is { } lessonId && lessonId != Guid.Empty;
        var isCustomLesson = !official && customLessonTitle.Length > 0;
        var title = official ? await catalog.LessonTitleAsync(post.NodeId!.Value, language, ct) : isCustomLesson ? customLessonTitle : null;
        string? unitTitle = null;
        var curriculumNodeId = official ? post.NodeId!.Value : Guid.Empty;
        if (isCustomLesson)
        {
            // The grade (a Subject node of the curriculum) must be one this teacher may use, and an official unit must belong to it.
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
        var selectedGrade = official
            ? available.Units.FirstOrDefault(row => row.Id == available.Lessons.FirstOrDefault(lesson => lesson.Id == post.NodeId)?.Parent)?.Parent
            : post.GradeId;
        // A chosen class must study the chosen grade and subject, for every lesson. The service checks this again when it generates.
        if (post.AssignmentId is { } chosenClass && selectedGrade is not null && !available.Assignments.Any(row => row.Id == chosenClass && row.GradeId == selectedGrade))
            errors["AssignmentId"] = "Status.AssignmentMismatch";
        if (forClass)
        {
            if (official && !available.Lessons.Any(row => row.Id == post.NodeId)) errors["NodeId"] = "Field.NodeId";
            if (!errors.ContainsKey("AssignmentId") && !string.IsNullOrWhiteSpace(who.SchoolId) && available.Assignments.Count > 0 &&
                !available.Assignments.Any(row => row.GradeId == selectedGrade && row.Id == post.AssignmentId))
                errors["AssignmentId"] = "Field.Class";
        }
        if (post.DurationMinutes is < 10 or > 240) errors["DurationMinutes"] = "Field.Duration";
        if (post.StrategyMode == "manual" && strategy == "recommend" && custom.Length == 0) errors["Strategy"] = "Lesson.Error.Strategy";
        if (workflow == Create && post.StrategyMode == "manual" && !errors.ContainsKey("Strategy") && post.DurationMinutes is >= 10 and <= 240)
        {
            var codes = TeacherLessonOptions.StrategyCodes(strategy);
            if (codes.Count > TeachingStrategies.MaxStrategies) errors["Strategy"] = "Lesson.Error.StrategyLimit";
            else if (TeachingStrategies.Phases(codes, custom, post.DurationMinutes, language == "ar") is null) errors["Strategy"] = "Status.StrategyTime";
        }
        if (post.Outputs.Count > 2 || post.Outputs.Any(kind => !LessonOutputService.Kinds.Contains(kind))) errors["Outputs"] = "Field.Choice";
        if (post.Format is not ("docx" or "pptx" or "pdf") || !TeacherLessonOptions.ComponentsAreValid(post.Components) ||
            post.StrategyMode is not ("recommend" or "manual") || post.Strategies.Any(code => TeacherLessonOptions.Strategies.All(x => x.Code != code)))
            errors["Choice"] = "Field.Choice";
        if (inputOnly && errors.Count > 0) return BadRequest(new { status = "Invalid", errors });
        if (errors.Count > 0) { form.Errors = errors; return BackToForm(formAction, form, "Invalid"); }

        // The preparation fills the official Word template of the chosen language, so it is blocked until THAT template is ready.
        if (preparing && !templates.Status(language).IsReady)
            return inputOnly ? BadRequest(new { status = "TemplateMissing" }) : BackToForm(formAction, form, "TemplateMissing");

        var input = new TeacherStudioInput
        {
            NodeId = curriculumNodeId, LessonSource = isCustomLesson ? "Custom" : "Official", UnitTitle = unitTitle,
            Topic = title!, DurationMinutes = post.DurationMinutes, Language = language, Workflow = workflow,
            Strategy = strategy, Format = form.Format, CustomStrategy = custom, Instructions = form.Instructions, LearningObjectives = form.LearningObjectives,
            AssignmentId = post.AssignmentId, Planned = workflow == Create,
            Outputs = workflow == Create ? post.Outputs.Distinct().ToList() : [], AvailableResources = form.AvailableResources,
            // The base marker tells the service the teacher chose the parts (even none), so unticked parts are left out.
            Components = workflow == Create ? [TeacherLessonOptions.ComponentsBase, .. post.Components.Where(code => code != TeacherLessonOptions.ComponentsBase)] : []
        };
        if (inputOnly) return Ok(input);
        var result = await studio.GenerateAsync(who, input, ct);
        if (result.Id is { } id)
        {
            // No document yet: the lesson page makes them after the teacher has approved the content.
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
    public string? LearningObjectives { get; set; }
    /// <summary>Optional documents of the unified form: "preparation", "pptx".</summary>
    public List<string> Outputs { get; set; } = [];
    public string? AvailableResources { get; set; }
}
