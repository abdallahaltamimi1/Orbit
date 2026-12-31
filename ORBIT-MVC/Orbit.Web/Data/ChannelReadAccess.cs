using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// Which channels, and through them which videos, a person may read. The rules are those of the channel page itself, written once so that the
/// video library, the player and the recommendations cannot become wider than the channel.
/// </summary>
public sealed class ChannelReadAccess(OrbitIdentityContext db, SchoolChannelAccess schoolChannels, SchoolAccess schools)
{
    public async Task<IReadOnlyList<Guid>> ChannelsAsync(Guid userId, ClaimsPrincipal user, CancellationToken ct)
    {
        // Everyone who is signed in can open a public channel, so its videos open for them as well.
        var ids = (await db.Set<EducationalChannel>().Where(x => x.Kind == "Independent" && x.Status == "Active" && !x.IsPrivate).Select(x => x.Id).ToListAsync(ct)).ToHashSet();
        if (user.IsInRole("Student")) ids.UnionWith(await StudentChannelsAsync(userId, ct));
        if (user.IsInRole("Teacher"))
        {
            // Reading includes the channels of archived years, where the teacher can no longer publish.
            ids.UnionWith(await schoolChannels.TeacherChannels(userId).ToListAsync(ct));
            ids.UnionWith(await TeacherChannelsAsync(userId, ct));
        }
        if (user.IsInRole("School")) ids.UnionWith(await ManagedChannelsAsync(userId, ct));
        return [.. ids];
    }

    private async Task<List<Guid>> ManagedChannelsAsync(Guid managerId, CancellationToken ct)
    {
        var managed = await schools.ManagedSchools(managerId).ToListAsync(ct);
        return await db.Set<EducationalChannel>().Where(x => x.Kind == "School" && x.SchoolId != null && managed.Contains(x.SchoolId.Value)).Select(x => x.Id).ToListAsync(ct);
    }

    /// <summary>The school channels of the student's class, the channels the student joined, and the public ones.</summary>
    public async Task<List<Guid>> StudentChannelsAsync(Guid studentId, CancellationToken ct)
    {
        var placed = await schoolChannels.StudentChannels(studentId, DateTime.UtcNow).ToListAsync(ct);
        return await db.Set<EducationalChannel>().Where(x => x.Status == "Active" &&
            (x.Kind == "School" && placed.Contains(x.Id) &&
                 db.Set<AcademicYear>().Any(year => year.Id == x.AcademicYearId && year.Status == "Active") &&
                 db.Set<School>().Any(school => school.Id == x.SchoolId && school.Status == "Approved") ||
             x.Kind == "Independent" && (!x.IsPrivate || db.Set<ChannelMembership>().Any(member =>
                 member.ChannelId == x.Id && member.UserId == studentId && member.Status == "Active" && member.LeftAt == null))))
            .Select(x => x.Id).ToListAsync(ct);
    }

    /// <summary>The channels a teacher owns and may publish in now: active ones of an active year.</summary>
    public async Task<List<Guid>> TeacherChannelsAsync(Guid teacherId, CancellationToken ct)
    {
        var ofSchool = await schoolChannels.TeacherChannels(teacherId).ToListAsync(ct);
        return await db.Set<EducationalChannel>().Where(x => x.Status == "Active" && x.OwnerUserId == teacherId &&
            (x.Kind == "Independent" || x.Kind == "School" && ofSchool.Contains(x.Id) &&
                db.Set<AcademicYear>().Any(year => year.Id == x.AcademicYearId && year.Status == "Active")))
            .Select(x => x.Id).ToListAsync(ct);
    }

    /// <summary>
    /// The published videos these channels show, and the ones shared with the whole platform. The video of a post has the Id of the post, and is closed
    /// while that post waits for its time, is hidden by moderation or is deleted.
    /// </summary>
    public IQueryable<EducationalVideo> PublishedVideos(IReadOnlyList<Guid> channelIds) => db.Set<EducationalVideo>().Where(video =>
        video.Status == "Published" && !db.Set<ChannelPost>().Any(post => post.Id == video.Id && (post.IsHidden || post.DeletedAt != null)) && (video.Visibility == "Platform" ||
            db.Set<EducationalVideoChannel>().Any(link => link.VideoId == video.Id && channelIds.Contains(link.ChannelId))));

    /// <summary>
    /// Everything the person may open: published videos, and the own ones in every state but removed. A manager also opens the video of a post that
    /// still waits in a channel of the school, because the channel page shows that post to the manager.
    /// </summary>
    public async Task<IQueryable<EducationalVideo>> VideosAsync(Guid userId, ClaimsPrincipal user, CancellationToken ct)
    {
        var channelIds = await ChannelsAsync(userId, user, ct);
        var published = PublishedVideos(channelIds);
        List<Guid> managed = user.IsInRole("School") ? await ManagedChannelsAsync(userId, ct) : [];
        return db.Set<EducationalVideo>().Where(video => video.Status != "Removed" &&
            (video.OwnerUserId == userId || published.Any(row => row.Id == video.Id) ||
             db.Set<EducationalVideoChannel>().Any(link => link.VideoId == video.Id && managed.Contains(link.ChannelId)) &&
                 db.Set<ChannelPostSetting>().Any(setting => setting.PostId == video.Id && setting.PublishAt != null &&
                     db.Set<ChannelPost>().Any(post => post.Id == video.Id && post.DeletedAt == null))));
    }
}
