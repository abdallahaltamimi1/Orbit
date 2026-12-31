using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Models;
using Orbit.Web.Resources;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

/// <summary>Student-owned learning sessions. Every route applies the feature gate and server-resolved identity.</summary>
[Authorize(Roles = "Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("student/ai-learning")]
public sealed class StudentAiLearningController(AiFeatureService features, IAiPrincipalResolver principals,
    StudentAiLearningService learning, AiCurriculumService curriculum, IStringLocalizer<StudentAiResource> text) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? topic, string? subject, string? prior, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var tree = await curriculum.ListAsync(ct);
        var grade = await learning.SchoolGradeAsync(who, ct);
        var requestedTopic = (topic ?? TempData[TypedKey] as string)?.Trim();
        if (requestedTopic?.Length > 150) requestedTopic = requestedTopic[..150];
        // Every grade is offered; the student's own grade only decides what is selected first. Approved sources decide what can start.
        var choices = await learning.WithSourceAvailabilityAsync(who, StudentCurriculumChoices.Build(tree, null), ct);
        return View(new StudentAiHomePage(await learning.HistoryAsync(who, ct), grade, TempData["StudentAiStatus"] as string, choices,
            new LessonRequest(requestedTopic, subject, PriorKnowledge.All.Contains(prior) ? prior : null))
        { Feedback = TempData[FeedbackKey] is string kept ? JsonSerializer.Deserialize<TopicFeedback>(kept) : null });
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
    public async Task<IActionResult> CreateSession(LessonSetup setup, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        if (await PlaceAsync(who, setup, ct) is not { } nodeId)
            return BadRequest(new { status = "Invalid", choosePlace = setup.Subject is not null && setup.Place is null, feedback = await FeedbackAsync("Invalid", setup, null, ct) });
        // Both start buttons display the interactive learning privacy notice before submission.
        var result = await learning.CreateAsync(who, nodeId, setup.Topic, setup.LessonMode, LessonLanguage(setup.LessonLanguage), ct, setup.Prior, setup.Together);
        return result.Status == "Ok" && result.SessionId is { } id
            ? Ok(new { sessionId = id })
            : BadRequest(new { status = result.Status, topics = learning.Guidance?.Topics, feedback = await FeedbackAsync(result.Status, setup, nodeId, ct) });
    }

    private const string FeedbackKey = "StudentAiFeedback", TypedKey = "StudentAiTyped";

    /// <summary>The message under the title field. It names the subject and the grade the student chose, so the reason is about this request.</summary>
    private async Task<TopicFeedback> FeedbackAsync(string status, LessonSetup setup, Guid? nodeId, CancellationToken ct)
    {
        var place = nodeId is null ? null : StudentCurriculumChoices.Build(await curriculum.ListAsync(ct), null).FirstOrDefault(choice => choice.NodeId == nodeId);
        return TopicFeedback.For(status, setup.Topic, place, learning.Guidance, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar", text);
    }

    /// <summary>The place in the curriculum. Students choose only a grade and a subject; the unit or lesson is found from the title.</summary>
    private async Task<Guid?> PlaceAsync(AiPrincipal who, LessonSetup setup, CancellationToken ct)
    {
        if (setup.NodeId is { } chosen) return chosen;
        var choices = await learning.WithSourceAvailabilityAsync(who, StudentCurriculumChoices.Build(await curriculum.ListAsync(ct), null), ct);
        if (setup.Together && setup.Place is null && setup.Subject is { Length: > 0 } requested)
        {
            var ownGrade = await learning.SchoolGradeAsync(who, ct);
            var ready = choices.Where(c => c.HasApprovedSources && CurriculumSubjectCodes.Same(c.SubjectCode, requested)).ToList();
            var selected = StudentCurriculumChoices.Default(ready.DistinctBy(c => (c.GradeCode, c.SubjectCode)).ToList(), ownGrade);
            return selected is null ? null : StudentCurriculumChoices.Resolve(ready, selected.GradeCode, selected.SubjectCode, setup.Topic)?.NodeId;
        }
        if ((setup.Place ?? "").Split('|') is not [var grade, var subject]) return null;
        return StudentCurriculumChoices.Resolve(choices, grade, subject, setup.Topic)?.NodeId;
    }

    private static string LessonLanguage(string? choice) => choice is "ar" or "en"
        ? choice : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "ar";

    [HttpPost("start")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Start(LessonSetup setup, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        // The lesson language is the student's choice in the setup dialog, independent of the interface language (default: the interface's).
        var language = LessonLanguage(setup.LessonLanguage);
        var place = await PlaceAsync(who, setup, ct);
        var result = place is not { } nodeId ? new LearningResult("Invalid")
            : setup.Together ? await learning.CreateAsync(who, nodeId, setup.Topic, setup.LessonMode, language, ct, setup.Prior, tutorAgreed: true)
            : await learning.StartLessonAsync(who, nodeId, setup.Topic, setup.LessonMode, language, setup.Length, ct, setup.Prior);
        if (setup.Together && result is { Status: "Ok", SessionId: { } together }) return Redirect($"/student/ai-learning/tutor?session={together}");
        if (result.Status == "Busy") return StatusCode(StatusCodes.Status409Conflict);
        if (result.SessionId is { } id)
        {
            if (result.Status != "Ok") TempData["StudentAiStatus"] = result.Status;
            return RedirectToAction(nameof(Session), new { id });
        }
        // The start page shows the same message as the script does. It is kept on the server side of the redirect, never in the address.
        TempData[FeedbackKey] = JsonSerializer.Serialize(await FeedbackAsync(result.Status, setup, place, ct));
        TempData[TypedKey] = setup.Topic;   // the student corrects these words instead of typing them again
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Writes the structured lesson for a session that has none yet, or replaces the fallback explanation with a full lesson.</summary>
    [HttpPost("{id:guid}/lesson")]
    [EnableRateLimiting("ai-chat")]
    public Task<IActionResult> Lesson(Guid id, string? length, CancellationToken ct) =>
        ActAsync(id, (who) => learning.GenerateLessonAsync(who, id, length, ct), ct);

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

    [HttpPost("{id:guid}/scene/{sceneId:regex(^[[a-z0-9-]]{{1,40}}$)}/example")]
    [EnableRateLimiting("ai-chat")]
    public Task<IActionResult> SceneExample(Guid id, string sceneId, CancellationToken ct) =>
        ActAsync(id, (who) => learning.SceneExampleAsync(who, id, sceneId, ct), ct, sceneId);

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
