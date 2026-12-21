using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;

namespace Orbit.Web.Controllers;

public sealed record QuizSubmission(Dictionary<string, string?>? Answers);

/// <summary>
/// JSON API of AI quizzes for the student's own personal lessons (the quiz UI is the frontend's). A new quiz is made by the AI job
/// "StudentQuiz" (POST ai/jobs, input { sessionId }). Same gate as the lesson pages: the StudentLearning feature switch, the Student role,
/// the StudentQuizzes switch (off unless configured: the feature is unfinished), and the learning service's owner checks on every call (another student's lesson is 404). Keys never leave the server before submission.
///   GET  student/ai-learning/{id}/quiz                     the current quiz, without keys (404 when there is none)
///   POST student/ai-learning/{id}/quiz/{quizId}/start      start an attempt (its start time is recorded)
///   POST student/ai-learning/{id}/quiz/{quizId}/submit     { answers: { questionId: answer } } -> score, correct answers, explanations, evidence
///   GET  student/ai-learning/{id}/quiz/attempts            the student's attempts at this lesson's quizzes
/// Answers: multiple choice = the option number ("1".."4"); true/false = "true" or "false"; numerical = a number with or without its unit.
/// </summary>
[Authorize(Roles = "Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("student/ai-learning/{id:guid}/quiz")]
public sealed class StudentAiQuizController(AiFeatureService features, IAiPrincipalResolver principals, StudentAiLearningService learning,
    IConfiguration configuration) : Controller
{
    private const int MaxRequestBytes = 8 * 1024;

    [HttpGet("")]
    public async Task<IActionResult> Current(Guid id, CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who) return NotFound();
        return await learning.GetQuizAsync(who, id, ct) is { } quiz ? Ok(quiz) : NotFound();
    }

    [HttpPost("{quizId:regex(^[[0-9a-f]]{{32}}$)}/start")]
    public async Task<IActionResult> Start(Guid id, string quizId, CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who) return NotFound();
        var result = await learning.StartQuizAttemptAsync(who, id, quizId, ct);
        return Status(result.Status) ?? NoContent();
    }

    [HttpPost("{quizId:regex(^[[0-9a-f]]{{32}}$)}/submit")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> Submit(Guid id, string quizId, [FromBody] QuizSubmission? submission, CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who) return NotFound();
        if (submission?.Answers is null) return BadRequest(new { status = "Invalid" });
        var (status, result) = await learning.SubmitQuizAsync(who, id, quizId, submission.Answers, ct);
        return Status(status) ?? Ok(result);
    }

    [HttpGet("attempts")]
    public async Task<IActionResult> Attempts(Guid id, CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who) return NotFound();
        return await learning.QuizHistoryAsync(who, id, ct) is { } attempts ? Ok(attempts) : NotFound();
    }

    private IActionResult? Status(string status) => status switch
    {
        "Ok" => null,
        "NotFound" => NotFound(),
        "Busy" => Conflict(new { status }),
        "Limit" => StatusCode(StatusCodes.Status429TooManyRequests, new { status }),
        _ => BadRequest(new { status })   // Invalid, SourcesChanged
    };

    private async Task<AiPrincipal?> EnterAsync(CancellationToken ct)
    {
        if (!StudentQuizSwitch.Enabled(configuration) || !await features.IsEnabledAsync(AiFeature.StudentLearning, ct)) return null;
        var who = await principals.ResolveAsync(User, ct);
        return who.Role == AiRole.Student ? who : null;
    }
}
