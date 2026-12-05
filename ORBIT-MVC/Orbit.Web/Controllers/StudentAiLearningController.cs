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
        return View(new StudentAiHomePage(tree, await learning.HistoryAsync(who, ct),
            grade, TempData["StudentAiStatus"] as string, SelectableNodes(tree, grade), requestedTopic));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Session(Guid id, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var page = await learning.GetAsync(who, id, ct);
        return page is null ? NotFound() : View(StudentAiSessionPage.From(page, TempData["StudentAiStatus"] as string));
    }

    [HttpPost("start")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Start(Guid nodeId, string? topic, string? mode, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "ar";
        var result = await learning.CreateAsync(who, nodeId, topic, mode, language, ct);
        if (result.Status == "Ok") return RedirectToAction(nameof(Session), new { id = result.SessionId });
        TempData["StudentAiStatus"] = result.Status;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id:guid}/explain")]
    [EnableRateLimiting("ai-chat")]
    public Task<IActionResult> Explain(Guid id, CancellationToken ct) => ActAsync(id, (who) => learning.ExplainAsync(who, id, ct), ct);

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

    private async Task<IActionResult> ActAsync(Guid id, Func<AiPrincipal, Task<LearningResult>> action, CancellationToken ct)
    {
        var who = await EnterAsync(ct);
        if (who is null) return NotFound();
        var result = await action(who);
        if (result.Status == "NotFound") return NotFound();
        if (result.Status == "Busy") return StatusCode(StatusCodes.Status409Conflict);
        TempData["StudentAiStatus"] = result.Status;
        return RedirectToAction(nameof(Session), new { id });
    }

    private async Task<AiPrincipal?> EnterAsync(CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.StudentLearning, ct)) return null;
        var who = await principals.ResolveAsync(User, ct);
        return who.Role == AiRole.Student ? who : null;
    }

    private static HashSet<Guid> SelectableNodes(IReadOnlyList<CurriculumRow> tree, string? verifiedGrade)
    {
        var nodes = tree.ToDictionary(row => row.Node.Id, row => row.Node);
        var selectable = new HashSet<Guid>();
        foreach (var row in tree.Where(row => row.Node.Kind is "Subject" or "Unit" or "Lesson"))
        {
            var node = row.Node;
            var valid = true;
            var hasEdition = false;
            var gradeMatches = false;
            while (true)
            {
                if (!node.IsActive) { valid = false; break; }
                if (node.Kind == "Edition") hasEdition = true;
                if (node.Kind == "Grade" && (verifiedGrade is null || node.Code == verifiedGrade)) gradeMatches = true;
                if (node.ParentId is null) break;
                if (!nodes.TryGetValue(node.ParentId.Value, out var parent)) { valid = false; break; }
                node = parent;
            }
            if (valid && hasEdition && gradeMatches) selectable.Add(row.Node.Id);
        }
        return selectable;
    }
}
