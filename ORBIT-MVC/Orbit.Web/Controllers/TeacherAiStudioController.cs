using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

public sealed record PreparationOverflowView(Guid DraftId, string Language);

/// <summary>Thin teacher-only routes; the service rechecks owner, school and citations on every operation.</summary>
[Authorize(Roles = "Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("teacher/ai-studio")]
public sealed partial class TeacherAiStudioController(TeacherStudioAccess access,
    TeacherStudioService studio, TeacherLessonSharing sharing, AiCurriculumService curriculum, TeacherStudioExport exports,
    LocalizedPreparationTemplates templates, LessonPreparationPagination pagination, IConfiguration configuration,
    IStringLocalizer<TeacherAiResource> text) : Controller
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
    public async Task<IActionResult> Draft(Guid id, string? stage = null, CancellationToken ct = default)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var page = await studio.GetAsync(who, id, ct);
        if (page is null) return NotFound();
        var (subject, grade) = await WhereAsync(page, ct);
        var unitTitle = await curriculum.ResolveUnitTitleAsync(page.Draft.CurriculumNodeId, page.Draft.Language == "ar", ct) ?? page.Draft.UnitTitle;
        var (sectionName, period, attendance) = await DeliveryContextAsync(page.Draft, ct);
        // The teacher's own class channels: share targets (Create lessons) and where a worksheet can become an assignment (both kinds).
        var targets = page.Draft.ArchivedAt is null ? await sharing.TargetsAsync(who, ct) : [];
        // TempData returns a GUID-shaped string as a Guid, so it is read through ToString().
        Guid? shared = Guid.TryParse(TempData["TeacherStudioShared"]?.ToString(), out var channel) ? channel : null;
        var view = new TeacherDraftView(page with { Status = TempData["TeacherStudioStatus"] as string }, subject, grade, templates.Status(page.Draft.Language),
            unitTitle, sectionName, period, attendance, targets, shared);
        if (page.Draft.Workflow != "Create") return View(view);
        // A created lesson has its own page: the content is reviewed first, and the documents come after it was approved.
        var approved = TeacherStudioService.IsApproved(page);
        return View("Lesson", view with
        {
            Approved = approved, ShowDocuments = stage == DocumentsStage || (approved && stage != ContentStage), Preparation = await studio.PreparationStateAsync(who, page, ct),
            Documents = page.SourcesReadable ? studio.ForDocuments(page) : page
        });
    }

    [HttpPost("{id:guid}/deliver")]
    public async Task<IActionResult> MarkDelivered(Guid id, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return Finish(await studio.MarkDeliveredAsync(who, id, ct), id);
    }

    /// <summary>
    /// The real teaching-assignment context behind a Prepare draft's chosen section, if any - and from it, the real published
    /// timetable slot and (once the lesson is marked delivered) the real recorded attendance for that day. Every piece is null
    /// until the underlying real fact exists; nothing here is ever guessed.
    /// </summary>
    private async Task<(string? SectionName, (byte Day, byte Period)? Period, (int Present, int Absent, int Late)? Attendance)> DeliveryContextAsync(TeacherAiDraft draft, CancellationToken ct)
    {
        if (draft.SectionId is not { } sectionId) return (null, null, null);
        var context = await studio.ResolveSectionContextAsync(draft.TeacherUserId, sectionId, ct);
        if (context is null) return (null, null, null);
        var period = await studio.ResolvePeriodAsync(context.Id, ct);
        var attendance = draft.DeliveredAt is { } delivered ? await studio.ResolveAttendanceAsync(sectionId, context.SubjectId, delivered, ct) : null;
        return (context.Section, period, attendance);
    }

    /// <summary>Readable subject and grade names (in the language of the saved lesson) for the page header and the official template.</summary>
    private async Task<(string Subject, string Grade)> WhereAsync(TeacherStudioPage page, CancellationToken ct)
    {
        var arabic = page.Draft.Language == "ar";
        var tree = await curriculum.ListAsync(ct);
        var where = Orbit.Web.Ai.StudentLearning.StudentCurriculumChoices.Build(tree, null).FirstOrDefault(choice => choice.NodeId == page.Draft.CurriculumNodeId);
        return where is null ? (page.Draft.SubjectCode, page.Draft.GradeCode) : (where.Subject(arabic), where.Grade(arabic));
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

    // Arabic letters take six bytes each in a posted form, and a planned lesson has more text; the service still limits the lesson itself.
    [HttpPost("{id:guid}/save")]
    [RequestSizeLimit(256 * 1024)]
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
        // Preparation is only generated while the official Word template of the lesson's SAVED language is ready (same rule as the Prepare
        // Lesson page). The continued preparation keeps the source draft's language, so that is the template that must exist.
        var source = await studio.GetAsync(who, id, ct);
        // A missing or foreign draft is left to ContinueAsPreparationAsync, which reports it exactly as before.
        if (source is not null && !templates.Status(source.Draft.Language).IsReady) return Finish(new("TemplateMissing"), id);
        var result = await studio.ContinueAsPreparationAsync(who, id, ct);
        return Finish(result, result.Id ?? id);
    }

    /// <summary>Archive / restore keep the teacher where they were (the draft page or the saved-lessons list); the toast says what happened.</summary>
    [HttpPost("{id:guid}/archive")]
    public async Task<IActionResult> Archive(Guid id, string version, string? back, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishManaged(await studio.ArchiveAsync(who, id, version ?? "", ct), id, back);
    }

    [HttpPost("{id:guid}/restore")]
    public async Task<IActionResult> Restore(Guid id, string version, string? back, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishManaged(await studio.RestoreAsync(who, id, version ?? "", ct), id, back);
    }

    /// <summary>Permanent: the page asks for confirmation first (shared confirmation dialog), and the form must say it was confirmed.</summary>
    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, string version, bool confirmed, string? back, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (!confirmed) return Refuse(id, "NotConfirmed");
        var result = await studio.DeleteAsync(who, id, version ?? "", ct);
        // The draft page no longer exists after a delete, so the teacher goes back to the list it came from.
        return FinishManaged(result, id, back);
    }

    /// <summary>Only the two saved-lesson lists are accepted as a return place, never a free URL.</summary>
    private IActionResult FinishManaged(TeacherStudioResult result, Guid id, string? back)
    {
        if (result.Status == "NotFound") return NotFound();
        TempData["TeacherStudioStatus"] = result.Status;
        return back switch
        {
            "studio" => Redirect("/teacher/lesson-workspace/studio"),
            "studio-archived" => Redirect("/teacher/lesson-workspace/studio?view=archived"),
            "preparations" => Redirect("/teacher/lesson-workspace/preparations"),
            "preparations-archived" => Redirect("/teacher/lesson-workspace/preparations?view=archived"),
            _ => result.Status == "DeletedOk" ? Redirect("/teacher/lesson-workspace") : RedirectToAction(nameof(Draft), new { id })
        };
    }

    /// <summary>
    /// Shares the saved Create lesson with one of the teacher's own class channels. The dialog requires the teacher to confirm they reviewed
    /// it; the service checks that again, plus the channel, the publication entitlement and the saved version the teacher was looking at.
    /// </summary>
    [HttpPost("{id:guid}/share")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Share(Guid id, Guid channelId, string version, List<string>? sections, bool includeSlides,
        bool includeQuestions, bool approved, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var page = await studio.GetAsync(who, id, ct);
        if (page is null) return NotFound();
        if (!TeacherStudioService.IsApproved(page)) return Refuse(id, "ApproveFirst");
        var (subject, grade) = await WhereAsync(page, ct);
        var result = await sharing.ShareAsync(who, id,
            new LessonShareRequest(channelId, version ?? "", sections ?? [], includeSlides, includeQuestions, approved), subject, grade, ct);
        if (result.Status == "SharedOk") TempData["TeacherStudioShared"] = result.Id?.ToString();
        return Finish(result, id, DocumentsStage);
    }

    /// <summary>Generates questions (keys confirmed from the sources) and, when there are none yet, adds the lesson's own activities.</summary>
    [HttpPost("{id:guid}/assessment/generate")]
    [EnableRateLimiting("ai-chat")]
    public async Task<IActionResult> GenerateAssessment(Guid id, string version, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishAt(await studio.GenerateAssessmentAsync(who, id, version ?? "", ct), id, AssessmentAnchor);
    }

    [HttpPost("{id:guid}/assessment/activities")]
    public async Task<IActionResult> ImportActivities(Guid id, string version, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishAt(await studio.ImportActivitiesAsync(who, id, version ?? "", ct), id, AssessmentAnchor);
    }

    /// <summary>
    /// Adds or edits one question. A multiple-choice question sends up to four option fields and the number of the correct one; empty
    /// options are dropped and the correct number is moved with them (an empty correct option is refused).
    /// </summary>
    [HttpPost("{id:guid}/assessment/question")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> SaveQuestion(Guid id, string version, string? itemId, string type, string prompt,
        string? opt1, string? opt2, string? opt3, string? opt4, int? correct, string? tf, string? shortAnswer, string? explanation, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var question = BuildQuestion(itemId ?? "", type ?? "", prompt ?? "", [opt1, opt2, opt3, opt4], correct, tf, shortAnswer, explanation);
        if (question is null) return FinishAt(new("QuestionInvalid"), id, AssessmentAnchor);
        return FinishAt(await studio.SaveQuestionAsync(who, id, version ?? "", question, ct), id, AssessmentAnchor);
    }

    /// <summary>The posted question fields as a question, or null when the correct option is missing.</summary>
    [NonAction]
    public static TeacherQuestion? BuildQuestion(string itemId, string type, string prompt, string?[] options, int? correct, string? tf,
        string? shortAnswer, string? explanation)
    {
        if (type == "mcq")
        {
            var kept = options.Select((text, i) => (Text: text?.Trim() ?? "", Number: i + 1)).Where(x => x.Text.Length > 0).ToList();
            var position = kept.FindIndex(x => x.Number == correct);
            if (position < 0) return null;
            return new TeacherQuestion(itemId, type, prompt, kept.Select(x => x.Text).ToList(), (position + 1).ToString(), explanation);
        }
        if (type == "tf") return new TeacherQuestion(itemId, type, prompt, [], tf ?? "", explanation);
        return new TeacherQuestion(itemId, type, prompt, [], shortAnswer ?? "", explanation);
    }

    [HttpPost("{id:guid}/assessment/activity")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> SaveActivity(Guid id, string version, string? itemId, string title, int minutes, string steps, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishAt(await studio.SaveActivityAsync(who, id, version ?? "", new TeacherActivity(itemId ?? "", title ?? "", minutes, steps ?? ""), ct),
            id, AssessmentAnchor);
    }

    [HttpPost("{id:guid}/assessment/{itemId}/delete")]
    public async Task<IActionResult> DeleteAssessmentItem(Guid id, string itemId, string version, bool confirmed, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (!confirmed) return Refuse(id, "NotConfirmed");
        return FinishAt(await studio.DeleteAssessmentItemAsync(who, id, version ?? "", itemId, ct), id, AssessmentAnchor);
    }

    /// <summary>The teacher takes one line or question of the review list as it is.</summary>
    [HttpPost("{id:guid}/review/{itemId}")]
    public async Task<IActionResult> AcceptReviewItem(Guid id, string itemId, string version, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishAt(await studio.AcceptReviewItemAsync(who, id, version ?? "", itemId, ct), id, "tl-review");
    }

    private const string AssessmentAnchor = "tl-assessment";

    private IActionResult FinishAt(TeacherStudioResult result, Guid id, string anchor)
    {
        if (result.Status == "NotFound") return NotFound();
        if (!Succeeded(result.Status)) return Refuse(id, result.Status, ContentStage);
        TempData["TeacherStudioStatus"] = result.Status;
        return RedirectToAction(nameof(Draft), null, new { id, stage = ContentStage }, anchor);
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
    [EnableRateLimiting(Orbit.Web.Infrastructure.WorkRateLimits.LessonFiles)]
    public async Task<IActionResult> Export(Guid id, string format, bool allowMultipage = false, CancellationToken ct = default)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var page = await studio.GetAsync(who, id, ct);
        if (page is null) return NotFound();
        if (!page.SourcesReadable) return Refuse(id, "SourcesChanged");
        // The documents of a created lesson show the content the teacher approved, as it is saved now, without the parts they left out.
        if (page.Draft.Workflow == "Create")
        {
            if (!TeacherStudioService.IsApproved(page)) return Refuse(id, "ApproveFirst");
            page = studio.ForDocuments(page);
        }
        if (format == "pdf")
        {
            // A real PDF file of the lesson (its Word export converted by the document renderer); the printable page stays the fallback
            // on a machine without the renderer.
            var lessonPdf = await pagination.ConvertToPdfAsync(exports.Word(page, await WhereAsync(page, ct)), ct);
            return lessonPdf is null ? View("Print", page) : File(lessonPdf, "application/pdf", FileName(page, "", "pdf"));
        }
        if (format == "template-pdf")
        {
            // The official Ministry preparation form as PDF: exactly the Word file of the template export, converted (whole, every page).
            var form = await ExportTemplateAsync(who, page, true, ct);
            if (form is not FileContentResult word) return form;
            var formPdf = await pagination.ConvertToPdfAsync(word.FileContents, ct);
            return formPdf is null ? Refuse(id, "PdfUnavailable") : File(formPdf, "application/pdf", FileName(page, PreparationName(page), "pdf"));
        }
        if (format == "template") return await ExportTemplateAsync(who, page, allowMultipage, ct);
        if (format == "pptx") return await ExportPowerPointAsync(page, ct);
        if (format != "docx") return NotFound();
        return File(exports.Word(page, await WhereAsync(page, ct)), WordType, FileName(page, "", "docx"));
    }

    /// <summary>
    /// The real saved draft rendered through the presentation engine (see
    /// docs/CREATE-LESSON-PRESENTATION-ENGINE-ARCHITECTURE.md): its own Aqua &amp; Teal theme, RTL/LTR, and a
    /// honest, non-fabricating mapping of today's flat sections (<see cref="Adapters.TeacherStudioDeckAdapter"/>).
    /// </summary>
    private async Task<IActionResult> ExportPowerPointAsync(TeacherStudioPage page, CancellationToken ct)
    {
        var (subject, grade) = await WhereAsync(page, ct);
        // A planned lesson gets the students' classroom slides; an older lesson keeps its slides.
        var deck = StudentDeckBuilder.Build(page, subject, grade);
        var bytes = PptxDeckRenderer.Render(deck);
        return File(bytes, "application/vnd.openxmlformats-officedocument.presentationml.presentation", FileName(page, "", "pptx"));
    }

    /// <summary>The saved preparation placed into the official Word template as a NEW file. Only Prepare drafts, and only while the template is ready.</summary>
    private async Task<IActionResult> ExportTemplateAsync(AiPrincipal who, TeacherStudioPage page, bool allowMultipage, CancellationToken ct)
    {
        if (page.Draft.Workflow != "Prepare") return NotFound();
        var (subject, grade) = await WhereAsync(page, ct);
        var unitTitle = await curriculum.ResolveUnitTitleAsync(page.Draft.CurriculumNodeId, page.Draft.Language == "ar", ct) ?? page.Draft.UnitTitle;
        var (sectionName, period, attendance) = await DeliveryContextAsync(page.Draft, ct);
        // The template is chosen by the draft's SAVED language (never the current interface language), with no fallback to the other language
        // or to the old bilingual template; see LocalizedPreparationTemplates. One shared engine and one values dictionary serve both languages.
        // The signed-in teacher's own registered name for the template's teacher line (blank when unknown; never another account's name).
        var teacherName = await studio.ResolveTeacherNameAsync(who, page.Draft, ct);
        var values = LessonPreparationTemplate.Values(page, subject, grade, unitTitle, sectionName, period, attendance, teacherName);
        if (configuration.GetValue<bool>("Orbit:TeacherStudio:PreparationTemplate:LocalizedExportEnabled"))
        {
            if (!PreparationLanguage.IsSupported(page.Draft.Language)) return Refuse(page.Draft.Id, "FileFailed");
            var bytes = templates.Fill(values, page.Draft.Language);
            if (bytes is null) return Refuse(page.Draft.Id, "TemplateMissing");
            var result = await pagination.VerifyAsync(bytes, ct);
            if (result.State == PreparationPaginationState.InvalidContent) return Refuse(page.Draft.Id, "FileFailed");
            if (result.State == PreparationPaginationState.VerificationUnavailable) return Refuse(page.Draft.Id, "PaginationUnavailable");
            if (result.State == PreparationPaginationState.ExportFailure) return Refuse(page.Draft.Id, "FileFailed");
            if (result.State == PreparationPaginationState.Overflow && !allowMultipage)
                return View("PreparationOverflow", new PreparationOverflowView(page.Draft.Id, page.Draft.Language));
            return File(bytes, WordType, FileName(page, PreparationName(page), "docx"));
        }
        var bytesLegacy = templates.For(page.Draft.Language).Fill(values, PreparationLanguage.IsRightToLeft(page.Draft.Language));
        return bytesLegacy is null ? Refuse(page.Draft.Id, "TemplateMissing") : File(bytesLegacy, WordType, FileName(page, PreparationName(page), "docx"));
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

    private IActionResult Finish(TeacherStudioResult result, Guid id, string? stage = null)
    {
        if (result.Status == "NotFound") return NotFound();
        if (!Succeeded(result.Status)) return Refuse(id, result.Status, stage);
        TempData["TeacherStudioStatus"] = result.Status;
        return RedirectToAction(nameof(Draft), new { id, stage });
    }

    // Feature gate, active teacher and unambiguous school: the same check the Create Lesson pages use.
    private Task<AiPrincipal?> EnterAsync(CancellationToken ct) => access.EnterAsync(User, ct);
}

