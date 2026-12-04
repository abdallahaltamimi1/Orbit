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
        if (!await db.Set<MeetingRecipient>().AnyAsync(row => row.MeetingId == meeting.Id && row.UserId == actor, ct))
            return false;
        return (await Eligible(scope, ct)).Contains(actor);
    }

    public sealed record MeetingScope(Guid? SchoolId, Guid? ChannelId, string Kind);
}
