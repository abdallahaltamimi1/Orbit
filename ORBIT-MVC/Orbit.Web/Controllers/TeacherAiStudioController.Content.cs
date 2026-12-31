using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Content;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Infrastructure;

namespace Orbit.Web.Controllers;

/// <summary>
/// The content review of a created lesson and the files made from it. Each action hands one change to the service, which checks the owner and the version again.
/// Nothing here calls a model.
/// </summary>
public sealed partial class TeacherAiStudioController
{
    private const string ContentStage = "content", DocumentsStage = "documents";
    private const string WordType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    [HttpPost("{id:guid}/content/item")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> SaveItem(Guid id, LessonItemInput item, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishAt(await studio.SaveContentItemAsync(who, id, item, ct), id, "lw-" + item.Part);
    }

    [HttpPost("{id:guid}/content/item/{itemId}/delete")]
    public async Task<IActionResult> DeleteItem(Guid id, string itemId, string? version, string? part, bool confirmed, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (!confirmed) return Refuse(id, "NotConfirmed", ContentStage);
        return FinishAt(await studio.DeleteContentItemAsync(who, id, version, part, itemId, ct), id, "lw-" + part);
    }

    /// <summary>Moves an item of the text, a question or a worksheet activity one place.</summary>
    [HttpPost("{id:guid}/content/item/{itemId}/move")]
    public async Task<IActionResult> MoveItem(Guid id, string itemId, string? version, string? part, bool up, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var result = part is "Question" or LessonParts.ClassActivities ? await studio.MoveAssessmentItemAsync(who, id, version ?? "", itemId, up, ct)
            : await studio.MoveContentItemAsync(who, id, version, part, itemId, up, ct);
        return FinishAt(result, id, "lw-" + (part == "Question" ? LessonParts.Questions : part));
    }

    /// <summary>Edits a phase, or adds one to a stage (number 0).</summary>
    [HttpPost("{id:guid}/content/phase")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> SavePhase(Guid id, string? version, int number, string? stage, string? name, int minutes, string? teacher, string? students, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishAt(await studio.SavePhaseAsync(who, id, version, number, new LessonPhase(stage ?? "", "", name ?? "", minutes, teacher ?? "", students ?? ""), ct), id, "lw-" + LessonParts.Phases);
    }

    [HttpPost("{id:guid}/content/phase/{number:int}/delete")]
    public async Task<IActionResult> DeletePhase(Guid id, int number, string? version, bool confirmed, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (!confirmed) return Refuse(id, "NotConfirmed", ContentStage);
        return FinishAt(await studio.DeletePhaseAsync(who, id, version, number, ct), id, "lw-" + LessonParts.Phases);
    }

    [HttpPost("{id:guid}/content/phase/{number:int}/move")]
    public async Task<IActionResult> MovePhase(Guid id, int number, string? version, bool up, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishAt(await studio.MovePhaseAsync(who, id, version, number, up, ct), id, "lw-" + LessonParts.Phases);
    }

    [HttpPost("{id:guid}/content/check")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> SaveClosingCheck(Guid id, string? version, string? check, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishAt(await studio.SaveClosingCheckAsync(who, id, version, check, ct), id, "lw-" + LessonParts.Phases);
    }

    /// <summary>Replaces the teaching strategy and its phases. The phases start with the strategy's general wording.</summary>
    [HttpPost("{id:guid}/content/strategy")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> ChangeStrategy(Guid id, string? version, List<string>? strategies, string? customStrategy, bool confirmed, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (!confirmed) return Refuse(id, "NotConfirmed", ContentStage);
        return FinishAt(await studio.ChangeStrategyAsync(who, id, new(version, strategies, customStrategy, null), ct), id, "lw-" + LessonParts.Phases);
    }

    /// <summary>Whether the documents show a part of the lesson.</summary>
    [HttpPost("{id:guid}/content/include")]
    public async Task<IActionResult> Include(Guid id, string? version, string? part, bool shown, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        return FinishAt(await studio.ShowPartAsync(who, id, version, part, shown, ct), id, "lw-" + part);
    }

    [HttpPost("{id:guid}/content/approve")]
    public async Task<IActionResult> Approve(Guid id, string? version, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var result = await studio.ApproveContentAsync(who, id, version, ct);
        if (result.Status != "ContentApproved") return Finish(result, id, DocumentsStage);

        // Build a requested plan once, from the approved text. Later edits and replacements
        // stay under the teacher's control in Documents.
        var lesson = await studio.GetAsync(who, id, ct);
        if (lesson is not null && TeacherStudioService.PlanOf(lesson.Draft) is { PreparationId: null } plan
            && plan.Outputs.Contains(LessonOutputService.Preparation))
        {
            if (!templates.Status(lesson.Draft.Language).IsReady) return Refuse(id, "TemplateMissing", DocumentsStage);
            var preparation = await studio.CurrentPreparationAsync(who, id, replace: false, ct);
            if (preparation.Status != "Ok") return Finish(preparation, id, DocumentsStage);
        }
        return Finish(result, id, DocumentsStage);
    }

    /// <summary>
    /// The official preparation as a file. It is filled from the approved content first when the lesson changed since the last time; no model is called.
    /// </summary>
    [HttpPost("{id:guid}/documents/preparation")]
    [EnableRateLimiting(WorkRateLimits.LessonFiles)]
    public async Task<IActionResult> Preparation(Guid id, bool pdf, bool replace, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var made = await studio.CurrentPreparationAsync(who, id, replace, ct);
        if (made.Status == "NotFound") return NotFound();
        // Making the form links it to the lesson, which gives the lesson a new version. The open page takes it, so its next action is not refused as outdated.
        if (await studio.GetAsync(who, id, ct) is { } lesson) Response.Headers["X-Lesson-Version"] = Convert.ToHexString(lesson.Draft.Version);
        if (made.Status != "Ok" || made.Id is not { } preparation || await studio.GetAsync(who, preparation, ct) is not { } page) return Refuse(id, made.Status, DocumentsStage);
        var form = await ExportTemplateAsync(who, page, allowMultipage: true, ct);
        if (form is not FileContentResult word) return Refuse(id, "FileFailed", DocumentsStage);
        if (!pdf) return word;
        return await pagination.ConvertToPdfAsync(word.FileContents, ct) is { } bytes ? File(bytes, "application/pdf", FileName(page, PreparationName(page), "pdf")) : Refuse(id, "PdfUnavailable", DocumentsStage);
    }

    /// <summary>
    /// Opens the assignment form of the chosen class channel with the parts the teacher picked. Nothing is published here: the teacher sets the deadline and the
    /// maximum score there, saves the draft, and publishes it with a second confirmation. The channel page checks the teacher's right to that channel.
    /// </summary>
    [HttpPost("{id:guid}/documents/assignment")]
    public async Task<IActionResult> CreateAssignment(Guid id, Guid channelId, List<string>? parts, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (await studio.GetAsync(who, id, ct) is not { } page) return NotFound();
        if (!TeacherStudioService.IsApproved(page)) return Refuse(id, "ApproveFirst", ContentStage);
        if (channelId == Guid.Empty || parts is not { Count: > 0 }) return Refuse(id, "AssignmentChoose", DocumentsStage);
        return Redirect($"/school-channels/{channelId}/assignments?worksheetDraftId={id}&parts={Uri.EscapeDataString(string.Join(',', parts))}");
    }

    // ---- Preparation drafts: one field at a time -------------------------------------------------------------------------------------------------

    [HttpPost("{id:guid}/section")]
    [RequestSizeLimit(64 * 1024)]
    public Task<IActionResult> SaveSection(Guid id, string? version, string? key, string? heading, string? body, CancellationToken ct) =>
        SaveSectionsAsync(id, version, x => x.Key != key ? x : x with { Heading = string.IsNullOrWhiteSpace(heading) ? x.Heading : heading.Trim(), Body = (body ?? "").Trim() }, ct);

    /// <summary>The minutes of the four stages of the official form, saved together because they must add up to the lesson's duration.</summary>
    [HttpPost("{id:guid}/durations")]
    [RequestSizeLimit(16 * 1024)]
    public Task<IActionResult> SaveDurations(Guid id, string? version, Dictionary<string, int> minutes, CancellationToken ct) =>
        SaveSectionsAsync(id, version, x => TeacherStudioParser.PrepareDurationKeys.Contains(x.Key) && minutes.TryGetValue(x.Key, out var value)
            ? x with { Body = value.ToString(System.Globalization.CultureInfo.InvariantCulture) } : x, ct);

    private async Task<IActionResult> SaveSectionsAsync(Guid id, string? version, Func<TeacherStudioSection, TeacherStudioSection> change, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (await studio.GetAsync(who, id, ct) is not { } page) return NotFound();
        return Finish(await studio.SaveAsync(who, id, page.Sections.Select(change).ToList(), version ?? "", ct), id);
    }

    // ---- Answers ---------------------------------------------------------------------------------------------------------------------------------

    /// <summary>What a service says when the change was made.</summary>
    private static bool Succeeded(string status) => status is "Ok" or "ContentApproved" or "ReviewAccepted" or "SharedOk" or "AssessmentOk" or "AssessmentPartial" or "AssessmentSaved" or
        "AssessmentReview" or "AssessmentMissing" or "AssessmentIncomplete" or "LessonNeedsReview" or "ArchivedOk" or "RestoredOk";

    /// <summary>
    /// Says in plain words why nothing was done. A request sent by the page's script gets the message alone, so an open dialog keeps what the teacher typed.
    /// Any other request goes back to the lesson, which shows it.
    /// </summary>
    private IActionResult Refuse(Guid id, string status, string? stage = null)
    {
        if (Request.Headers.ContainsKey("X-Orbit-Async"))
        {
            var message = text["Status." + status];
            return Conflict(new { status, message = message.ResourceNotFound ? text["Status.Error"].Value : message.Value });
        }
        TempData["TeacherStudioStatus"] = status;
        return RedirectToAction(nameof(Draft), new { id, stage });
    }

    /// <summary>The lesson's own title as the file name, so a downloaded file says what it is.</summary>
    private static string FileName(TeacherStudioPage page, string kind, string extension)
    {
        var title = new string(page.Draft.Topic.Where(x => char.IsLetterOrDigit(x) || x is ' ' or '-' or '_').Take(80).ToArray()).Trim();
        return (title.Length == 0 ? "ORBIT" : title) + (kind.Length > 0 ? " - " + kind : "") + "." + extension;
    }

    private static string PreparationName(TeacherStudioPage page) => page.Draft.Language == "ar" ? "تحضير الدرس" : "Lesson preparation";
}
