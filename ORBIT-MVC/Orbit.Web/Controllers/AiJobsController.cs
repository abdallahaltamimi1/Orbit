using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Jobs;

namespace Orbit.Web.Controllers;

/// <summary>What the browser sends to start a job: the kind and the workflow's own form values. Never a role, a school or a user id.</summary>
public sealed record AiJobRequest(string? Kind, JsonElement Input);

/// <summary>
/// JSON endpoints for background AI jobs, ready for the pages to use (UI integration is a later step).
///   POST ai/jobs                 start a job; header "Idempotency-Key" (8-64 letters, digits, '-' or '_') is required
///   GET  ai/jobs                 the caller's recent jobs
///   GET  ai/jobs/{id}            status and progress of one of the caller's jobs
///   POST ai/jobs/{id}/cancel     cancel (queued: at once; running: at the next heartbeat)
///   POST ai/jobs/{id}/retry      queue a failed or cancelled job again (temporary failures only)
/// The role and school come only from the server. Another person's job answers 404. Anti-forgery protected (header token), size and
/// rate limited, and closed (404) while the AI master switch is off.
/// </summary>
[Authorize(Roles = "Teacher,Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("ai/jobs")]
public sealed class AiJobsController(AiJobService jobs, AiFeatureGate gate) : Controller
{
    [HttpPost("")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(32 * 1024)]
    public async Task<IActionResult> Submit([FromBody] AiJobRequest? request, CancellationToken ct)
    {
        if (!gate.IsEnabled) return NotFound();
        if (request?.Kind is null) return BadRequest();
        var key = Request.Headers["Idempotency-Key"].FirstOrDefault();
        var result = await jobs.SubmitAsync(User, request.Kind, key, request.Input, ct);
        return result.Status switch
        {
            "Queued" => AcceptedAtAction(nameof(Get), new { id = result.Job!.Id }, result.Job),
            "Existing" or "AlreadyRunning" => Ok(result.Job),      // the same request again: the same job, no second run
            "KeyReused" => Conflict(new { status = result.Status }),
            "Limit" => StatusCode(StatusCodes.Status429TooManyRequests, new { status = result.Status }),
            "NotFound" or "UnknownKind" => NotFound(),
            _ => BadRequest(new { status = result.Status })
        };
    }

    [HttpGet("")]
    public async Task<IActionResult> List(CancellationToken ct) => gate.IsEnabled ? Ok(await jobs.ListAsync(User, ct)) : NotFound();

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        gate.IsEnabled && await jobs.GetAsync(User, id, ct) is { } job ? Ok(job) : NotFound();

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        if (!gate.IsEnabled) return NotFound();
        var result = await jobs.CancelAsync(User, id, ct);
        return result.Status == "NotFound" ? NotFound() : Ok(result.Job);
    }

    [HttpPost("{id:guid}/retry")]
    [EnableRateLimiting("ai-chat")]
    public async Task<IActionResult> Retry(Guid id, CancellationToken ct)
    {
        if (!gate.IsEnabled) return NotFound();
        var result = await jobs.RetryAsync(User, id, ct);
        return result.Status switch
        {
            "Queued" => Accepted(result.Job),
            "NotFound" => NotFound(),
            _ => Conflict(new { status = result.Status, job = result.Job })
        };
    }
}
