using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class LearningMeetingAccess(OrbitIdentityContext db, SchoolAccess schools,
    SchoolChannelAccess channels)
{
    public async Task<MeetingScope?> Organizable(Guid actor, string kind, Guid? schoolId, Guid? channelId,
        CancellationToken ct)
    {
        if (kind == "Staff" && schoolId is Guid staffSchool && channelId is null &&
            await schools.IsManagerAsync(staffSchool, actor, ct))
            return new MeetingScope(staffSchool, null, kind);
        if (channelId is not Guid channelKey) return null;
        var channel = await db.Set<EducationalChannel>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == channelKey && row.Status == "Active", ct);
        if (channel is null) return null;
        if (kind == "Classroom" && channel.Kind == "School" && channel.SchoolId == schoolId &&
            schoolId is Guid classroomSchool && await schools.IsManagerAsync(classroomSchool, actor, ct) &&
            await ActiveYear(channel, ct))
            return new MeetingScope(classroomSchool, channelKey, kind);
        if (kind != "TeacherStudent" || schoolId != channel.SchoolId) return null;
        if (channel.Kind == "Independent" && channel.OwnerUserId == actor)
            return new MeetingScope(null, channelKey, kind);
        if (channel.Kind == "School" && await channels.TeacherChannels(actor).ContainsAsync(channelKey, ct) &&
            await ActiveYear(channel, ct))
            return new MeetingScope(channel.SchoolId, channelKey, kind);
        return null;
    }

    private Task<bool> ActiveYear(EducationalChannel channel, CancellationToken ct) =>
        db.Set<AcademicYear>().AnyAsync(row => row.Id == channel.AcademicYearId &&
            row.SchoolId == channel.SchoolId && row.Status == "Active", ct);

    public async Task<List<Guid>> Eligible(MeetingScope scope, CancellationToken ct)
    {
        if (scope.Kind == "Staff")
        {
            var teachers = await (from link in db.Set<SchoolTeacher>()
                join teacher in db.Set<TeacherRecord>() on link.TeacherId equals teacher.Id
                join account in db.Users on teacher.UserId equals (Guid?)account.Id
                where link.SchoolId == scope.SchoolId && link.Status == "Active" && account.AccountStatus == "Active" &&
                    !account.MustChangePassword
                select account.Id).Distinct().ToListAsync(ct);
            teachers.AddRange(await schools.Managers(scope.SchoolId!.Value).ToListAsync(ct));
            return teachers.Distinct().ToList();
        }
        var channel = await db.Set<EducationalChannel>().AsNoTracking().SingleAsync(row => row.Id == scope.ChannelId, ct);
        if (channel.Kind == "School")
            return await channels.StudentChannelSections(null, DateTime.UtcNow, channel.Id)
                .Select(row => row.UserId).Distinct().ToListAsync(ct);
        return await (from membership in db.Set<ChannelMembership>()
            join account in db.Users on membership.UserId equals account.Id
            join userRole in db.UserRoles on account.Id equals userRole.UserId
            join role in db.Roles on userRole.RoleId equals role.Id
            where membership.ChannelId == channel.Id && membership.Status == "Active" && membership.LeftAt == null &&
                account.AccountStatus == "Active" && !account.MustChangePassword && role.NormalizedName == "STUDENT"
            select account.Id).Distinct().ToListAsync(ct);
    }

    public async Task<bool> CanRead(LearningMeeting meeting, Guid actor, CancellationToken ct)
    {
        var scope = new MeetingScope(meeting.SchoolId, meeting.ChannelId, meeting.Kind);
        if (meeting.OrganizerId == actor)
            return await Organizable(actor, meeting.Kind, meeting.SchoolId, meeting.ChannelId, ct) is not null;
        // A meeting for the whole channel is also open to a student who joined the channel after it was planned.
        if (!await db.Set<MeetingRecipient>().AnyAsync(row => row.MeetingId == meeting.Id && row.UserId == actor, ct) &&
            !(await ChannelWide([meeting.Id], ct)).Contains(meeting.Id))
            return false;
        return (await Eligible(scope, ct)).Contains(actor);
    }

    /// <summary>
    /// The meetings that were planned for a whole channel. Such a meeting has an announcement in its channel with the same Id, also when the announcement
    /// was deleted later. A meeting with chosen students never has one.
    /// </summary>
    public async Task<HashSet<Guid>> ChannelWide(IEnumerable<Guid> meetings, CancellationToken ct)
    {
        var ids = meetings.ToList();
        return (await (from meeting in db.Set<LearningMeeting>()
            join post in db.Set<ChannelPost>() on meeting.Id equals post.Id
            where ids.Contains(meeting.Id) && meeting.ChannelId == post.ChannelId && meeting.Kind == "TeacherStudent"
            select meeting.Id).ToListAsync(ct)).ToHashSet();
    }

    /// <summary>The meetings a person may be shown. CanRead decides again for each one.</summary>
    public IQueryable<LearningMeeting> Visible(Guid actor, bool student)
    {
        var meetings = db.Set<LearningMeeting>();
        var now = DateTime.UtcNow;
        var direct = meetings.Where(row => row.OrganizerId == actor ||
            db.Set<MeetingRecipient>().Any(recipient => recipient.MeetingId == row.Id && recipient.UserId == actor));
        if (!student) return direct;
        var school = channels.StudentChannels(actor, now);
        return meetings.Where(row => direct.Any(own => own.Id == row.Id) ||
            db.Set<ChannelPost>().Any(post => post.Id == row.Id && post.ChannelId == row.ChannelId) &&
            (school.Contains(row.ChannelId!.Value) || db.Set<ChannelMembership>().Any(member => member.ChannelId == row.ChannelId &&
                member.UserId == actor && member.Status == "Active" && member.LeftAt == null)));
    }

    public Task<List<Person>> People(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        db.Users.Where(user => ids.Contains(user.Id)).OrderBy(user => user.DisplayName).Select(user => new Person(user.Id, user.DisplayName)).ToListAsync(ct);

    public sealed record Person(Guid Id, string Name);
    public sealed record MeetingScope(Guid? SchoolId, Guid? ChannelId, string Kind);
}
