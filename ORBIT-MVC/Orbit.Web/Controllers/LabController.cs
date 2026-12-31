using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Orbit.Web.Lab;
using Orbit.Web.Routing;

namespace Orbit.Web.Controllers;

/// <param name="Saved">Whether this person's work is saved: a student, in a database that has the tables.</param>
public sealed record LabLibrary(IReadOnlyList<LabExperiment> Experiments, bool Saved, IReadOnlyList<LabHistoryItem> History, IReadOnlyList<LabSuggestion> Suggestions);
public sealed record LabPage(LabExperiment Experiment, bool Saved, Guid? Session);
public sealed record LabReport(LabState State, Guid Id, DateTimeOffset? CompletedAt, string? Feedback);

/// <summary>
/// The physics laboratory. Everybody may open it, as before; only students have saved sessions, a history and reports. A student only ever reaches their own.
///   GET    /lab                                  the library of experiments
///   GET    /lab/{experiment}                      one experiment; ?session= opens one attempt again
///   GET    /lab/report/{id}                       the report of a finished attempt
///   POST   /lab/api/try                           readings and analysis without saving
///   POST   /lab/api/sessions                      { experiment, again }: go on with the open attempt, or start one
///   GET    /lab/api/sessions/{id}
///   PUT    /lab/api/sessions/{id}                 { settings?, prediction?, observation?, conclusion? }
///   POST   /lab/api/sessions/{id}/readings        { settings, handTime? }
///   DELETE /lab/api/sessions/{id}/readings/{number}
///   POST   /lab/api/sessions/{id}/finish
/// The AI tutor is not here: it belongs to the student AI service and its controller (StudentAiTutorController).
/// </summary>
[Authorize(Roles = "Student")]   // closed by default; each action that everybody may use says so itself
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LabController(LabSessionService lab) : Controller
{
    private const int MaxRequestBytes = 24 * 1024;

    [AllowAnonymous]
    [HttpGet(AppRoutes.Lab)]
    public async Task<IActionResult> Library(string? experiment, CancellationToken ct)
    {
        // Old links to a simulation (?experiment=projectile) still open it.
        if (experiment is "spring" or "projectile" or "pendulum") return LocalRedirect(AppRoutes.Simulations + "?experiment=" + experiment);
        if (await StudentAsync(ct) is not { } student) return View(new LabLibrary(LabCatalog.All, false, [], []));
        var history = await lab.HistoryAsync(student, ct);
        return View(new LabLibrary(LabCatalog.All, true, history, await lab.SuggestionsAsync(student, history, ct)));
    }

    [AllowAnonymous]
    [HttpGet("/lab/{id:regex(^[[a-z]]{{2,20}}$)}")]
    public async Task<IActionResult> Experiment(string id, Guid? session, CancellationToken ct) =>
        LabCatalog.Find(id) is { } experiment ? View(new LabPage(experiment, await StudentAsync(ct) is not null, session)) : NotFound();

    [HttpGet("/lab/report/{id:guid}")]
    public async Task<IActionResult> Report(Guid id, CancellationToken ct) =>
        await StudentAsync(ct) is { } student && await lab.StateAsync(student, id, ct) is { State.Finished: true } found ? View(new LabReport(found.State, id, found.Session.CompletedAt, found.Session.Feedback)) : NotFound();

    [AllowAnonymous]
    [HttpPost("/lab/api/try")]
    [RequestSizeLimit(MaxRequestBytes)]
    public IActionResult Try([FromBody] LabTryRequest? request) => request is not null && LabSessionService.Try(request) is { } view ? Ok(view) : Answer("Invalid", null);

    public sealed record OpenRequest(string? Experiment, bool Again = false);

    [HttpPost("/lab/api/sessions")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> Open([FromBody] OpenRequest? request, CancellationToken ct) =>
        await StudentAsync(ct) is not { } student ? Answer("NotFound", null) : await lab.OpenAsync(student, request?.Experiment, request?.Again == true, ct) is { } view ? Ok(view) : Answer("Invalid", null);

    [HttpGet("/lab/api/sessions/{id:guid}")]
    public async Task<IActionResult> Session(Guid id, CancellationToken ct) =>
        await StudentAsync(ct) is { } student && await lab.ReadAsync(student, id, ct) is { } view ? Ok(view) : Answer("NotFound", null);

    [HttpPut("/lab/api/sessions/{id:guid}")]
    [RequestSizeLimit(MaxRequestBytes)]
    public Task<IActionResult> Notes(Guid id, [FromBody] LabNotes? notes, CancellationToken ct) => ChangeAsync(student => lab.SaveNotesAsync(student, id, notes!, ct), notes is not null, ct);

    [HttpPost("/lab/api/sessions/{id:guid}/readings")]
    [RequestSizeLimit(MaxRequestBytes)]
    public Task<IActionResult> Reading(Guid id, [FromBody] LabReadingRequest? reading, CancellationToken ct) => ChangeAsync(student => lab.MeasureAsync(student, id, reading!, ct), reading is not null, ct);

    [HttpDelete("/lab/api/sessions/{id:guid}/readings/{number:int}")]
    public Task<IActionResult> Remove(Guid id, int number, CancellationToken ct) => ChangeAsync(student => lab.RemoveAsync(student, id, number, ct), true, ct);

    [HttpPost("/lab/api/sessions/{id:guid}/finish")]
    public Task<IActionResult> Finish(Guid id, CancellationToken ct) => ChangeAsync(student => lab.FinishAsync(student, id, ct), true, ct);

    private async Task<IActionResult> ChangeAsync(Func<Guid, Task<(string Status, LabView? View)>> change, bool valid, CancellationToken ct)
    {
        if (!valid) return Answer("Invalid", null);
        if (await StudentAsync(ct) is not { } student) return Answer("NotFound", null);
        var (status, view) = await change(student);
        return status == "Ok" ? Ok(view) : Answer(status, view);
    }

    private IActionResult Answer(string status, LabView? view)
    {
        var (code, message) = status switch
        {
            "NotFound" => (404, ServerText.Say("التجربة غير موجودة.", "The experiment was not found.")),
            "Finished" => (409, ServerText.Say("هذه التجربة منتهية. أعدها لتأخذ قراءات جديدة.", "This experiment is finished. Repeat it to take new readings.")),
            "Busy" => (409, ServerText.Say("تغيّرت التجربة في نافذة أخرى. ظهرت الآن أحدث نسخة.", "The experiment changed in another window. The latest version is shown now.")),
            "PredictionClosed" => (409, ServerText.Say("يبقى توقعك كما هو بعد أول قراءة.", "Your prediction stays as it is after the first reading.")),
            "Full" => (409, ServerText.Say("امتلأ جدول القراءات. احذف قراءة لتأخذ أخرى.", "The table is full. Remove a reading to take another one.")),
            "Incomplete" => (409, ServerText.Say("أكمل التوقع والقراءات والاستنتاج أولًا.", "Complete the prediction, the readings and the conclusion first.")),
            _ => (400, ServerText.Say("تعذر تنفيذ ذلك. حدّث الصفحة ثم أعد المحاولة.", "That did not work. Refresh the page and try again."))
        };
        return StatusCode(code, new { status, message, view });
    }

    /// <summary>The signed-in student, when their work can be saved here.</summary>
    private async Task<Guid?> StudentAsync(CancellationToken ct) =>
        User.IsInRole("Student") && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && await lab.ReadyAsync(ct) ? id : null;
}
