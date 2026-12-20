using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Video;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

/// <summary>
/// Serves a finished lesson video and its captions, only to the person whose job made it:
///   GET ai/videos/{id}               the MP4 (range requests, so the player can seek)
///   GET ai/videos/{id}/captions.vtt  WebVTT captions of the narration
/// A video id that is not the caller's completed video answers 404, exactly like one that does not exist. Videos are stored outside
/// wwwroot, so this is the only way to reach them.
/// </summary>
[Authorize(Roles = "Teacher,Student")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("ai/videos/{id:guid}")]
public sealed class LessonVideosController(OrbitIdentityContext db, VideoStorage storage, AiFeatureGate gate, IOptions<VideoOptions> options) : Controller
{
    private static readonly string[] VideoKinds = [TeacherLessonVideoJobHandler.KindName, StudentLessonVideoJobHandler.KindName];

    [HttpGet("")]
    public async Task<IActionResult> Video(Guid id, CancellationToken ct) =>
        await OwnsAsync(id, ct) ? PhysicalFile(storage.VideoPath(id), "video/mp4", enableRangeProcessing: true) : NotFound();

    [HttpGet("captions.vtt")]
    public async Task<IActionResult> Captions(Guid id, CancellationToken ct) =>
        await OwnsAsync(id, ct) ? PhysicalFile(storage.CaptionsPath(id), "text/vtt; charset=utf-8") : NotFound();

    /// <summary>The caller completed a video job with this result id, still holds the role that owns it, and the files exist.</summary>
    private async Task<bool> OwnsAsync(Guid id, CancellationToken ct)
    {
        if (!gate.IsEnabled || !options.Value.Enabled) return false;
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var owner)) return false;
        var role = await db.Set<AiJob>().AsNoTracking()
            .Where(x => x.ResultId == id && x.OwnerUserId == owner && x.Status == AiJobStatus.Completed && VideoKinds.Contains(x.Kind))
            .Select(x => x.OwnerRole).FirstOrDefaultAsync(ct);
        return role is not null && User.IsInRole(role) && storage.Exists(id);
    }
}
