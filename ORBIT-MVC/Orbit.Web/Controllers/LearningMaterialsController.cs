using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Materials;

namespace Orbit.Web.Controllers;

/// <summary>What the page shows. <paramref name="Answer"/> is set only when the form was sent without JavaScript.</summary>
public sealed record LearningMaterialsPage(IReadOnlyList<LibraryItem> Items, bool CanAsk, MaterialAnswer? Answer = null, string? Question = null, string? Group = null);

/// <summary>
/// The learning materials of the student's or teacher's own school: open a file, or ask about a subject. Role, school and classes come from the signed-in account and
/// the database. The browser names only a material or a subject, and each is looked up again among what this person may read, so an id of another school or class
/// answers exactly like one that does not exist.
/// </summary>
[Authorize(Roles = "Student,Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("learning-materials")]
public sealed class LearningMaterialsController(AiFeatureService features, IAiPrincipalResolver principals, MaterialLibrary library, MaterialQuestions questions) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        await EnterAsync(ct) is { } who ? View(new LearningMaterialsPage(await library.ListAsync(who, ct), await CanAskAsync(who, ct))) : NotFound();

    [HttpGet("{id}/file")]
    public async Task<IActionResult> Open(string id, CancellationToken ct) =>
        await EnterAsync(ct) is { } who && await library.OpenAsync(who, id, ct) is { } file ? File(file.Content, file.ContentType, file.FileName) : NotFound();

    /// <param name="group">"subject|grade", one of the choices the page offered.</param>
    [HttpPost("ask")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Ask(string? group, string? question, CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who || !await CanAskAsync(who, ct)) return NotFound();
        var answer = (group ?? "").Split('|') is [var subject, var grade] && Guid.TryParse(subject, out var subjectId) && Guid.TryParse(grade, out var gradeId)
            ? await questions.AskAsync(who, subjectId, gradeId, question, ct) : MaterialAnswer.Refused("Invalid");
        return Request.Headers.XRequestedWith == "XMLHttpRequest" ? PartialView("_Answer", answer)
            : View(nameof(Index), new LearningMaterialsPage(await library.ListAsync(who, ct), true, answer, question, group));
    }

    private async Task<AiPrincipal?> EnterAsync(CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.SchoolWorkspace, ct)) return null;
        var who = await principals.ResolveAsync(User, ct);
        return who is { Role: AiRole.Student or AiRole.Teacher, SchoolId: not null } ? who : null;
    }

    /// <summary>Asking is part of the AI of each role, so it follows that role's own switch.</summary>
    private Task<bool> CanAskAsync(AiPrincipal who, CancellationToken ct) =>
        features.IsEnabledAsync(who.Role == AiRole.Student ? AiFeature.StudentLearning : AiFeature.TeacherLessonStudio, ct);
}
