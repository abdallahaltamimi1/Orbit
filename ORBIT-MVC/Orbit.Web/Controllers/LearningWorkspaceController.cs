using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LearningWorkspaceController(
    OrbitIdentityContext db,
    DbContextOptions<OrbitIdentityContext> databaseOptions,
    UserManager<OrbitUser> users) : Controller
{
    private bool HasDatabaseProvider => databaseOptions.Extensions.Any(extension => extension.Info.IsDatabaseProvider);

    [Authorize(Roles = "Student")]
    [HttpGet("/teacher-profile/teaching-profile.html")]
    public async Task<IActionResult> TeachingProfile(Guid id, CancellationToken ct)
    {
        if (id == Guid.Empty) return NotFound();
        if (!HasDatabaseProvider) return StatusCode(503);
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();

        // School classrooms require placement and section grants beyond channel membership.
        var channels = await db.Database.SqlQuery<TeachingChannel>($"""
            SELECT teacher.FullName, COALESCE(channel.NameAr, channel.NameEn) AS Name,
                   COALESCE(channel.DescriptionAr, channel.DescriptionEn) AS Description, channel.IsPrivate
            FROM dbo.Teachers teacher
            JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId AND account.AccountStatus = 'Active'
            JOIN dbo.Channels channel ON channel.OwnerUserId = teacher.UserId
            WHERE teacher.Id = {id} AND channel.Kind = 'Independent' AND channel.Status = 'Active'
                AND (channel.IsPrivate = 0 OR EXISTS (
                    SELECT 1 FROM dbo.ChannelMemberships membership
                    WHERE membership.ChannelId = channel.Id AND membership.UserId = {userId}
                        AND membership.Status = 'Active' AND membership.LeftAt IS NULL
                        AND membership.JoinedAt <= SYSUTCDATETIME()
                ))
            ORDER BY Name, channel.Id
            """).ToListAsync(ct);
        if (channels.Count == 0) Response.StatusCode = StatusCodes.Status404NotFound;
        return View(channels);
    }

    [Authorize(Roles = "Student,Teacher,School")]
    [HttpGet("/meetings/meeting.html")]
    public async Task<IActionResult> Meeting(Guid id, CancellationToken ct)
    {
        if (id == Guid.Empty && !Request.Query.ContainsKey("id") && (User.IsInRole("Teacher") || User.IsInRole("School")))
            return LocalRedirect("/meetings");
        if (id == Guid.Empty) return NotFound();
        if (!HasDatabaseProvider) return StatusCode(503);
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();

        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] WHERE OBJECT_ID('dbo.LearningMeetings','U') IS NOT NULL
                AND OBJECT_ID('dbo.MeetingRecipients','U') IS NOT NULL
            """).AnyAsync(ct))
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View("Meeting");
        }

        var meeting = await db.Database.SqlQuery<MeetingDetails>($"""
            SELECT meeting.Title, meeting.Subject, meeting.Description,
                   meeting.StartAt, meeting.EndAt, meeting.Status
            FROM dbo.LearningMeetings meeting
            JOIN dbo.Channels channel ON channel.Id = meeting.ChannelId
            WHERE meeting.Id = {id} AND channel.Status = 'Active' AND channel.Kind = 'Independent'
                AND (meeting.OrganizerId = {userId} OR (
                    EXISTS (SELECT 1 FROM dbo.MeetingRecipients recipient
                            WHERE recipient.MeetingId = meeting.Id AND recipient.UserId = {userId})
                    AND EXISTS (SELECT 1 FROM dbo.ChannelMemberships membership
                                WHERE membership.ChannelId = channel.Id AND membership.UserId = {userId}
                                    AND membership.Status = 'Active' AND membership.LeftAt IS NULL
                                    AND membership.JoinedAt <= SYSUTCDATETIME())
                ))
            """).SingleOrDefaultAsync(ct);
        return meeting is null ? NotFound() : View(meeting);
    }

    [Authorize(Roles = "Student")]
    [HttpGet("/exchange/exchange.html")]
    public IActionResult Exchange() => LocalRedirect("/exchange");

    public sealed record TeachingChannel(string FullName, string Name, string? Description, bool IsPrivate);
    public sealed record MeetingDetails(string Title, string Subject, string Description, DateTime StartAt, DateTime EndAt, string Status);
}
