using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Models;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

/// <summary>Student-owned learning sessions. Every route applies the feature gate and server-resolved identity.</summary>
[Authorize(Roles = "Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("student/ai-learning")]
public sealed class StudentAiLearningController(AiFeatureService features, IAiPrincipalResolver principals,
    StudentAiLearningService learning, AiCurriculumService curriculum) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? topic, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var tree = await curriculum.ListAsync(ct);
        var grade = await learning.SchoolGradeAsync(who, ct);
        var requestedTopic = topic?.Trim();
        if (requestedTopic?.Length > 150) requestedTopic = requestedTopic[..150];
        // Which lessons this student may choose, and which of them have approved sources behind them.
        var choices = await learning.WithSourceAvailabilityAsync(who, StudentCurriculumChoices.Build(tree, grade), ct);
        return View(new StudentAiHomePage(tree, await learning.HistoryAsync(who, ct), grade,
            TempData["StudentAiStatus"] as string, choices, StudentCurriculumChoices.OnlyReadyChoice(choices), requestedTopic));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Session(Guid id, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var page = await learning.GetAsync(who, id, ct);
        if (page is null) return NotFound();
        // Readable names (curriculum path, grade, subject) for the page header instead of raw codes.
        var tree = await curriculum.ListAsync(ct);
        var where = StudentCurriculumChoices.Build(tree, null).FirstOrDefault(choice => choice.NodeId == page.Session.CurriculumNodeId);
        return View(StudentAiSessionPage.From(page, TempData["StudentAiStatus"] as string, where));
    }

    /// <summary>
    /// One click: checks the choice, creates the session and generates the first explanation. It can take a minute on a
    /// CPU-only computer, so it has the same rate limit as the other model calls. If the explanation fails the student lands
    /// on the session page with the reason and a retry button; if the choice itself is not valid they return to the start page.
    /// </summary>
    // The job API needs an owned session ID. Reuse the existing Discover step without generating a lesson.
    [HttpPost("sessions")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> CreateSession(Guid nodeId, string? topic, string? mode, string? lessonLanguage, string? length, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (!PersonalLessonBuilder.Lengths.Contains(length ?? "standard")) return BadRequest(new { status = "Invalid" });
        var result = await learning.CreateAsync(who, nodeId, topic, mode, LessonLanguage(lessonLanguage), ct);
        return result.Status == "Ok" && result.SessionId is { } id
            ? Ok(new { sessionId = id })
            : BadRequest(new { status = result.Status });
    }

    private static string LessonLanguage(string? choice) => choice is "ar" or "en"
        ? choice : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "ar";

    [HttpPost("start")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Start(Guid nodeId, string? topic, string? mode, string? lessonLanguage, string? length, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        // The lesson language is the student's choice in the setup dialog, independent of the interface language (default: the interface's).
        var language = LessonLanguage(lessonLanguage);
        var result = await learning.StartLessonAsync(who, nodeId, topic, mode, language, length ?? "standard", ct);
        if (result.Status == "Busy") return StatusCode(StatusCodes.Status409Conflict);
        if (result.Status != "Ok") TempData["StudentAiStatus"] = result.Status;
        return result.SessionId is { } id
            ? RedirectToAction(nameof(Session), new { id })
            : RedirectToAction(nameof(Index));
    }

    /// <summary>Writes the structured lesson for a session that has none yet, or replaces the fallback explanation with a full lesson.</summary>
    [HttpPost("{id:guid}/lesson")]
    [EnableRateLimiting("ai-chat")]
    public Task<IActionResult> Lesson(Guid id, string? length, CancellationToken ct) =>
        ActAsync(id, (who) => learning.GenerateLessonAsync(who, id, length ?? "standard", ct), ct);

    /// <summary>The scene the student is on (sent by the lesson player in the background; no page change).</summary>
    [HttpPost("{id:guid}/position")]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Position(Guid id, int index, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var result = await learning.SavePositionAsync(who, id, index, ct);
        return result.Status switch { "Ok" => NoContent(), "NotFound" => NotFound(), "Busy" => Conflict(), _ => BadRequest() };
    }

    [HttpPost("{id:guid}/scene/{sceneId:regex(^[[a-z0-9-]]{{1,40}}$)}/simpler")]
    [EnableRateLimiting("ai-chat")]
    public Task<IActionResult> SceneSimpler(Guid id, string sceneId, CancellationToken ct) =>
        ActAsync(id, (who) => learning.SceneSimplerAsync(who, id, sceneId, ct), ct, sceneId);

    [HttpPost("{id:guid}/scene/{sceneId:regex(^[[a-z0-9-]]{{1,40}}$)}/ask")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public Task<IActionResult> SceneAsk(Guid id, string sceneId, string? question, CancellationToken ct) =>
        ActAsync(id, (who) => learning.SceneAskAsync(who, id, sceneId, question, ct), ct, sceneId);

    /// <summary>Permanent; the page asks for confirmation first and the form must say so.</summary>
    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, bool confirmed, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (!confirmed) return BadRequest();
        var result = await learning.DeleteAsync(who, id, ct);
        if (result.Status == "NotFound") return NotFound();
        if (result.Status == "Busy") return Conflict();
        TempData["StudentAiStatus"] = result.Status;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id:guid}/explain")]
    [EnableRateLimiting("ai-chat")]
    public Task<IActionResult> Explain(Guid id, CancellationToken ct) => ActAsync(id, (who) => learning.ExplainAsync(who, id, ct), ct);

    [HttpPost("{id:guid}/example")]
    [EnableRateLimiting("ai-chat")]
    public Task<IActionResult> Example(Guid id, CancellationToken ct) => ActAsync(id, (who) => learning.ExampleAsync(who, id, ct), ct);

    [HttpPost("{id:guid}/follow-up")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public Task<IActionResult> FollowUp(Guid id, string? question, CancellationToken ct) =>
        ActAsync(id, (who) => learning.FollowUpAsync(who, id, question, ct), ct);

    [HttpPost("{id:guid}/practice")]
    [EnableRateLimiting("ai-chat")]
    public Task<IActionResult> Practice(Guid id, CancellationToken ct) => ActAsync(id, (who) => learning.PracticeAsync(who, id, ct), ct);

    [HttpPost("{id:guid}/answer")]
    [RequestSizeLimit(16 * 1024)]
    public Task<IActionResult> Answer(Guid id, int number, string? answer, CancellationToken ct) =>
        ActAsync(id, (who) => learning.AnswerAsync(who, id, number, answer, ct), ct);

    [HttpPost("{id:guid}/simpler")]
    [EnableRateLimiting("ai-chat")]
    public Task<IActionResult> Simpler(Guid id, CancellationToken ct) => ActAsync(id, (who) => learning.SimplerAsync(who, id, ct), ct);

    [HttpPost("{id:guid}/experiment")]
    public Task<IActionResult> Experiment(Guid id, CancellationToken ct) => ActAsync(id, (who) => learning.ExperimentAsync(who, id, ct), ct);

    [HttpPost("{id:guid}/complete")]
    [EnableRateLimiting("ai-chat")]
    public Task<IActionResult> Complete(Guid id, CancellationToken ct) => ActAsync(id, (who) => learning.CompleteAsync(who, id, ct), ct);

    private async Task<IActionResult> ActAsync(Guid id, Func<AiPrincipal, Task<LearningResult>> action, CancellationToken ct, string? sceneId = null)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var result = await action(who);
        if (result.Status == "NotFound") return NotFound();
        if (result.Status == "Busy") return StatusCode(StatusCodes.Status409Conflict);
        TempData["StudentAiStatus"] = result.Status;
        // Help on a scene returns to that scene (the player opens the scene named in the address).
        return sceneId is null ? RedirectToAction(nameof(Session), new { id }) : Redirect($"/student/ai-learning/{id}#scene-{sceneId}");
    }

    private async Task<AiPrincipal?> EnterAsync(CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.StudentLearning, ct)) return null;
        var who = await principals.ResolveAsync(User, ct);
        return who.Role == AiRole.Student ? who : null;
    }
}
