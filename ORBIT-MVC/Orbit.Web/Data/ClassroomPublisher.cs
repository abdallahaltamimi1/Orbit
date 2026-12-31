using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// Publishes posts, assignments and videos, at once or at the time the teacher chose, and reminds students of a deadline. The pages and the
/// background timer use the same methods, so a scheduled item passes the same checks as one that is published by hand.
/// </summary>
public sealed class ClassroomPublisher(OrbitIdentityContext db, SchoolChannelAccess schoolChannels,
    SubscriptionEntitlements entitlements, PublicationClock clock, NotificationWriter notifications)
{
    /// <summary>Why an assignment could not be published. The names are text keys of the teacher pages.</summary>
    public const string NoPermission = "Assignment.Error.PublishPermission", DeadlinePassed = "Assignment.Error.Deadline", NoSection = "Assignment.Error.SectionRequired";

    /// <summary>
    /// Publishes a draft inside the caller's serializable transaction, which already holds the lock of the school. Returns null, or the reason
    /// it was refused. The caller saves, and then calls <see cref="NotificationWriter.Assignment"/>.
    /// </summary>
    public async Task<string?> PublishAssignmentAsync(EducationalAssignment assignment, Guid teacher, DateTimeOffset now, CancellationToken ct)
    {
        if (!await entitlements.CanPublishAssignment(teacher, assignment.SchoolId, now, ct)) return NoPermission;
        if (assignment.DueAt <= now) return DeadlinePassed;
        if (!await db.Set<AssignmentSection>().AnyAsync(row => row.AssignmentId == assignment.Id, ct)) return NoSection;
        assignment.Status = "Published";
        assignment.PublishedAt = now;
        assignment.UpdatedAt = now;
        await entitlements.RecordPublication("School", assignment.SchoolId, teacher, SubscriptionResourceKind.Assignment, assignment.Id, now, ct);
        return null;
    }

    /// <summary>Shows a waiting post. False when it may not be published now; it then keeps waiting and its teacher sees why on the channel page.</summary>
    public async Task<bool> PublishPostAsync(Guid postId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var channelId = await db.Set<ChannelPostSetting>().Where(row => row.PostId == postId).Select(row => (Guid?)row.ChannelId).SingleOrDefaultAsync(ct);
        // The same lock as every other change of a post in this channel.
        if (channelId is null || !await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.Channels WITH (UPDLOCK,HOLDLOCK) WHERE Id={channelId}").AnyAsync(ct))
            return false;
        var setting = await db.Set<ChannelPostSetting>().SingleAsync(row => row.PostId == postId, ct);
        var post = await db.Set<ChannelPost>().SingleOrDefaultAsync(row => row.Id == postId && row.IsHidden && row.DeletedAt == null, ct);
        if (post is null || setting.PublishAt is null) return false;
        var channel = await db.Set<EducationalChannel>().AsNoTracking().SingleAsync(row => row.Id == channelId, ct);
        if (!await MayPublishAsync(channel, post.AuthorId, ct)) return false;

        var now = clock.UtcNow;
        if (post.Kind == "Lesson")
        {
            if (await entitlements.CanPublishLesson(post.AuthorId, channel, now, ct) is not { } allowedAt) return false;
            now = allowedAt;
            await entitlements.RecordPublication(channel.Kind == "School" ? "School" : "Teacher", channel.SchoolId ?? post.AuthorId, post.AuthorId,
                SubscriptionResourceKind.Lesson, post.Id, now, ct);
        }
        post.IsHidden = false;
        post.CreatedAt = post.UpdatedAt = now;   // The feed is ordered by the time students first see a post.
        setting.PublishAt = null;
        await db.SaveChangesAsync(ct);
        // The video of the post opens together with it (ChannelReadAccess), so lists show it as new from now on.
        await db.Set<EducationalVideo>().Where(row => row.Id == post.Id && row.Status == "Published").ExecuteUpdateAsync(row => row.SetProperty(x => x.PublishedAt, now), ct);
        await notifications.NewPost(channel, post, ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>Scheduled work must still belong to the channel's authorized teacher at publication time.</summary>
    private async Task<bool> MayPublishAsync(EducationalChannel channel, Guid author, CancellationToken ct)
    {
        if (channel.Status != "Active" || !await db.Users.AnyAsync(user => user.Id == author && user.AccountStatus == "Active", ct)) return false;
        if (channel.Kind == "Independent") return channel.OwnerUserId == author;
        if (channel.Kind != "School" || channel.OwnerUserId != author || channel.SchoolId is not { } school) return false;
        return await db.Set<AcademicYear>().AnyAsync(year => year.Id == channel.AcademicYearId && year.SchoolId == school && year.Status == "Active", ct)
            && await schoolChannels.TeacherChannels(author).ContainsAsync(channel.Id, ct)
            && await db.UserRoles.AnyAsync(link => link.UserId == author &&
                db.Roles.Any(role => role.Id == link.RoleId && role.NormalizedName == "TEACHER"), ct);
    }

    /// <summary>Publishes a waiting assignment. False when it may not be published now.</summary>
    public async Task<bool> PublishWaitingAssignmentAsync(Guid assignmentId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var school = await db.Set<EducationalAssignment>().Where(row => row.Id == assignmentId).Select(row => (Guid?)row.SchoolId).SingleOrDefaultAsync(ct);
        if (school is null || !await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK,HOLDLOCK) WHERE Id={school}").AnyAsync(ct))
            return false;
        var setting = await db.Set<AssignmentSetting>().SingleOrDefaultAsync(row => row.AssignmentId == assignmentId && row.PublishAt != null, ct);
        var assignment = await db.Set<EducationalAssignment>().SingleOrDefaultAsync(row => row.Id == assignmentId && row.Status == "Draft", ct);
        if (setting is null || assignment is null) return false;
        var channel = await db.Set<EducationalChannel>().AsNoTracking().SingleAsync(row => row.Id == assignment.ChannelId, ct);
        if (!await MayPublishAsync(channel, channel.OwnerUserId, ct) ||
            await PublishAssignmentAsync(assignment, channel.OwnerUserId, clock.UtcNow, ct) is not null) return false;
        setting.PublishAt = null;
        await db.SaveChangesAsync(ct);
        await notifications.Assignment(assignment, ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>Publishes a video, or shows one whose time has come, and tells the students of its channels.</summary>
    public async Task<bool> PublishVideoAsync(Guid videoId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var video = await db.Set<EducationalVideo>().SingleOrDefaultAsync(row => row.Id == videoId && row.Status == "Draft", ct);
        if (video is null || await entitlements.PersonalTeacher(video.OwnerUserId, clock.UtcNow, ct) is not { } plan ||
            video.Visibility == "Platform" && !plan.Allows(SubscriptionFeature.Publishing)) return false;
        var linked = db.Set<EducationalVideoChannel>().Where(link => link.VideoId == videoId).Select(link => link.ChannelId);
        var channels = await db.Set<EducationalChannel>().AsNoTracking().Where(channel => linked.Contains(channel.Id)).ToListAsync(ct);
        foreach (var channel in channels)
            if (!await MayPublishAsync(channel, video.OwnerUserId, ct)) return false;
        if (channels.Count == 0 && video.Visibility != "Platform") return false;
        video.Status = "Published";
        video.PublishAt = null;
        video.PublishedAt = video.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        foreach (var channel in channels) await notifications.NewVideo(channel, video, ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>Tells the students of channels that were added to a video after it was published. Nobody is told twice about the same video.</summary>
    public async Task AnnounceVideoAsync(EducationalVideo video, IReadOnlyList<Guid> channelIds, CancellationToken ct)
    {
        foreach (var channel in await db.Set<EducationalChannel>().AsNoTracking().Where(row => channelIds.Contains(row.Id)).ToListAsync(ct))
            await notifications.NewVideo(channel, video, ct);
    }

    /// <summary>One round of the timer: everything whose time has come. An item that is refused stays, and is tried again in the next round.</summary>
    public async Task PublishDueAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var posts = await db.Set<ChannelPostSetting>().Where(row => row.PublishAt <= now).OrderBy(row => row.PublishAt).Select(row => row.PostId).Take(100).ToListAsync(ct);
        foreach (var id in posts) { await PublishPostAsync(id, ct); db.ChangeTracker.Clear(); }
        var assignments = await db.Set<AssignmentSetting>().Where(row => row.PublishAt <= now).OrderBy(row => row.PublishAt).Select(row => row.AssignmentId).Take(100).ToListAsync(ct);
        foreach (var id in assignments) { await PublishWaitingAssignmentAsync(id, ct); db.ChangeTracker.Clear(); }
        var videos = await db.Set<EducationalVideo>().Where(row => row.PublishAt <= now && row.Status == "Draft").OrderBy(row => row.PublishAt).Select(row => row.Id).Take(100).ToListAsync(ct);
        foreach (var id in videos) { await PublishVideoAsync(id, ct); db.ChangeTracker.Clear(); }
    }

    /// <summary>
    /// Reminds the students who have not submitted. The reminder comes a day before the deadline, or halfway when the assignment is shorter than two
    /// days. Every student gets one reminder for each deadline, however often this runs: the notification key holds the assignment and its deadline.
    /// </summary>
    public async Task RemindAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var day = now.AddDays(1);
        var soon = await db.Set<EducationalAssignment>().AsNoTracking()
            .Where(row => row.Status == "Published" && row.DueAt > now && row.DueAt <= day).OrderBy(row => row.DueAt).Take(500).ToListAsync(ct);
        foreach (var assignment in soon.Where(row => RemindFrom(row.PublishedAt ?? row.CreatedAt, row.DueAt) <= now))
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await notifications.AssignmentDue(assignment, ct);
            await transaction.CommitAsync(ct);
        }
    }

    public static DateTimeOffset RemindFrom(DateTimeOffset published, DateTimeOffset due)
    {
        var half = (due - published) / 2;
        return due - (half < TimeSpan.FromDays(1) ? half : TimeSpan.FromDays(1));
    }
}

/// <summary>Runs <see cref="ClassroomPublisher"/> every minute, and the reminders every tenth minute.</summary>
public sealed class ClassroomTimer(IServiceScopeFactory scopes, ILogger<ClassroomTimer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        for (var round = 0; !stoppingToken.IsCancellationRequested; round++)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var publisher = scope.ServiceProvider.GetRequiredService<ClassroomPublisher>();
                // Reminders use tables that already exist, so they also work before the classroom tables do.
                if (await ClassroomAvailability.IsReadyAsync(scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>(), stoppingToken))
                    await publisher.PublishDueAsync(stoppingToken);
                if (round % 10 == 0) await publisher.RemindAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogError(error, "Unable to publish scheduled classroom content"); }
            try { if (!await timer.WaitForNextTickAsync(stoppingToken)) break; }
            catch (OperationCanceledException) { break; }
        }
    }
}
