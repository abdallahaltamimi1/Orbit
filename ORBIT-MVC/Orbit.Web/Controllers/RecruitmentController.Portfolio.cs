using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

public sealed partial class RecruitmentController
{
    private const int PortfolioPageSize = 6;

    // No teacher, school, preview flag or return URL comes from the browser.
    // Recheck the manager and the teacher's current sharing settings on every page.
    [Authorize(Roles = "School")]
    [HttpGet("/applications/{id:guid}/portfolio")]
    public async Task<IActionResult> ApplicantPortfolio([FromRoute] Guid id, [FromQuery] int page, CancellationToken ct)
    {
        if (await ManagedApplicationSchool(id, ct) is not Guid schoolId) return NotFound();

        var profile = await ApplicantProfiles(id, schoolId).SingleOrDefaultAsync(ct);
        if (profile is null) return NotFound();

        var work = await PublicWork(id, profile.UserId, page, ct);
        var channels = await TeacherWorkspaceController.PublicChannelsOf(db, profile.UserId).ToListAsync(ct);
        var model = profile.ToProfile(schoolId, false, channels, []) with { Applicant = work };
        return View("~/Views/TeacherWorkspace/Profile.cshtml", model);
    }

    private IQueryable<TeacherWorkspaceController.ProfileRow> ApplicantProfiles(Guid applicationId, Guid schoolId)
    {
        var teachers = from application in Applications.AsNoTracking()
                       join teacher in db.Set<TeacherRecord>().AsNoTracking() on application.TeacherId equals teacher.Id
                       where application.Id == applicationId && application.SchoolId == schoolId &&
                             teacher.Available && teacher.ShareWithSchools
                       select teacher;
        return TeacherWorkspaceController.Profiles(db, teachers);
    }

    // Only teacher-authored public text. Do not load comments, reactions by person, files,
    // meeting invitations, student work or the interactive channel workspace.
    private async Task<ApplicantWork> PublicWork(Guid applicationId, Guid owner, int page, CancellationToken ct)
    {
        var posts = TeacherWorkspaceController.PublicTeachingPosts(db, owner)
            .Where(post => !db.Set<ChannelPostSetting>().Any(setting => setting.PostId == post.Id && setting.PublishAt != null)
                && !db.Set<LearningMeeting>().Any(meeting => meeting.Id == post.Id));

        var count = await posts.CountAsync(ct);
        var pages = count == 0 ? 1 : (count - 1) / PortfolioPageSize + 1;
        page = Math.Clamp(page, 1, pages);
        if (count == 0) return new(applicationId, [], page, pages, 0, 0, 0, 0);

        // Aggregate before pagination, using exactly the same visibility filter as the feed.
        var ids = posts.Select(post => post.Id);
        var lessons = await posts.CountAsync(post => post.Kind == "Lesson", ct);
        var likes = await db.Set<ChannelPostLike>().CountAsync(like => ids.Contains(like.PostId), ct);
        var comments = await db.Set<ChannelComment>().CountAsync(comment =>
            comment.DeletedAt == null && ids.Contains(comment.PostId), ct);
        var items = await posts.OrderByDescending(post => post.CreatedAt).ThenByDescending(post => post.Id)
            .Skip((page - 1) * PortfolioPageSize).Take(PortfolioPageSize)
            .Select(post => new PublishedWork(post.Title, post.Body, post.Kind, post.CreatedAt)).ToListAsync(ct);

        return new(applicationId, items, page, pages, count, lessons, likes, comments);
    }

    public sealed record PublishedWork(string Title, string Body, string Kind, DateTimeOffset CreatedAt);
    public sealed record ApplicantWork(Guid ApplicationId, IReadOnlyList<PublishedWork> Posts, int Page, int Pages,
        int PostCount, int LessonCount, int Likes, int Comments);
}
