using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class SchoolAnnouncementService(OrbitIdentityContext db, SchoolAccess access, NotificationWriter notifications)
{
    public async Task<bool> CanRead(Guid announcementId, Guid actor, CancellationToken ct)
    {
        var schoolId = await db.Set<SchoolAnnouncement>().Where(row => row.Id == announcementId)
            .Select(row => (Guid?)row.SchoolId).SingleOrDefaultAsync(ct);
        if (schoolId is null) return false;
        if (await access.IsManagerAsync(schoolId.Value, actor, ct)) return true;
        if (!await CurrentTeachers(schoolId.Value).ContainsAsync(actor, ct) &&
            !await CurrentStudents(schoolId.Value).ContainsAsync(actor, ct)) return false;
        return await (from announcement in db.Set<SchoolAnnouncement>()
            join recipient in db.Set<SchoolAnnouncementRecipient>() on announcement.Id equals recipient.AnnouncementId
            where announcement.Id == announcementId && announcement.Status == "Published" && recipient.UserId == actor
            select announcement.Id).AnyAsync(ct);
    }

    public IQueryable<Guid> CurrentTeachers(Guid schoolId) =>
        from link in db.Set<SchoolTeacher>()
        join teacher in db.Set<TeacherRecord>() on link.TeacherId equals teacher.Id
        join account in db.Users on teacher.UserId equals (Guid?)account.Id
        where link.SchoolId == schoolId && link.Status == "Active" && account.AccountStatus == "Active"
        select account.Id;

    public IQueryable<Guid> CurrentStudents(Guid schoolId) =>
        from enrollment in db.Set<StudentEnrollment>()
        join student in db.Set<StudentRecord>() on enrollment.StudentId equals student.Id
        join account in db.Users on student.UserId equals (Guid?)account.Id
        where enrollment.SchoolId == schoolId && enrollment.Status == "Enrolled" && enrollment.EndedAt == null &&
            account.AccountStatus == "Active"
        select account.Id;

    public async Task<bool> ValidTargets(Guid schoolId, IReadOnlyCollection<SchoolAnnouncementTarget> targets, CancellationToken ct)
    {
        if (targets.Count is < 1 or > 100 || targets.Select(row => (row.Kind, row.TargetId)).Distinct().Count() != targets.Count)
            return false;
        var teachers = CurrentTeachers(schoolId);
        var students = CurrentStudents(schoolId);
        foreach (var target in targets)
        {
            var valid = target.Kind switch
            {
                "Teacher" or "Student" => target.TargetId is null,
                "Grade" when target.TargetId.HasValue => await db.Set<Grade>().AnyAsync(row =>
                    row.Id == target.TargetId && row.SchoolId == schoolId, ct),
                "Section" when target.TargetId.HasValue => await db.Set<Section>().AnyAsync(row =>
                    row.Id == target.TargetId && row.SchoolId == schoolId, ct),
                "Person" when target.TargetId.HasValue => await teachers.ContainsAsync(target.TargetId.Value, ct) ||
                    await students.ContainsAsync(target.TargetId.Value, ct),
                _ => false
            };
            if (!valid) return false;
        }
        return true;
    }

    public async Task<bool> Publish(Guid announcementId, bool onlyIfDue, string? expectedVersion, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var schoolId = await db.Set<SchoolAnnouncement>().Where(row => row.Id == announcementId)
            .Select(row => (Guid?)row.SchoolId).SingleOrDefaultAsync(ct);
        if (schoolId is null) return false;
        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK) WHERE Id = {schoolId}
            """).AnyAsync(ct)) return false;

        var announcement = await db.Set<SchoolAnnouncement>().SingleAsync(row => row.Id == announcementId, ct);
        var now = DateTimeOffset.UtcNow;
        if (expectedVersion is not null && Convert.ToHexString(announcement.Version) != expectedVersion) return false;
        if (announcement.Status is not ("Draft" or "Scheduled") ||
            onlyIfDue && (announcement.Status != "Scheduled" || announcement.ScheduledAt > now)) return false;
        var targets = await db.Set<SchoolAnnouncementTarget>().Where(row => row.AnnouncementId == announcementId)
            .AsNoTracking().ToListAsync(ct);
        if (targets.Count == 0) return false;

        var teacherIds = CurrentTeachers(schoolId.Value);
        var studentIds = CurrentStudents(schoolId.Value);
        var recipients = new HashSet<Guid>();
        foreach (var target in targets)
        {
            IQueryable<Guid> selected = target.Kind switch
            {
                "Teacher" => teacherIds,
                "Student" => studentIds,
                "Grade" when target.TargetId.HasValue => StudentsInPlacement(schoolId.Value, target.TargetId, null),
                "Section" when target.TargetId.HasValue => StudentsInPlacement(schoolId.Value, null, target.TargetId),
                "Person" when target.TargetId.HasValue => db.Users.Where(row => row.Id == target.TargetId.Value &&
                    (teacherIds.Contains(row.Id) || studentIds.Contains(row.Id))).Select(row => row.Id),
                _ => db.Users.Where(_ => false).Select(row => row.Id)
            };
            foreach (var id in await selected.ToListAsync(ct)) recipients.Add(id);
        }
        db.AddRange(recipients.Select(id => new SchoolAnnouncementRecipient { AnnouncementId = announcementId, UserId = id }));
        announcement.Status = "Published";
        announcement.ScheduledAt = null;
        announcement.PublishedAt = now;
        announcement.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        var recipientQuery = db.Set<SchoolAnnouncementRecipient>().Where(row => row.AnnouncementId == announcementId)
            .Select(row => row.UserId);
        await notifications.SchoolAnnouncement(schoolId.Value, announcementId, recipientQuery, "TEACHER", ct);
        await notifications.SchoolAnnouncement(schoolId.Value, announcementId, recipientQuery, "STUDENT", ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    private IQueryable<Guid> StudentsInPlacement(Guid schoolId, Guid? gradeId, Guid? sectionId) =>
        from placement in db.Set<EnrollmentPlacement>()
        join enrollment in db.Set<StudentEnrollment>() on placement.EnrollmentId equals enrollment.Id
        join section in db.Set<Section>() on placement.SectionId equals section.Id
        join student in db.Set<StudentRecord>() on enrollment.StudentId equals student.Id
        join account in db.Users on student.UserId equals (Guid?)account.Id
        where placement.SchoolId == schoolId && placement.EffectiveTo == null &&
            enrollment.Status == "Enrolled" && enrollment.EndedAt == null && account.AccountStatus == "Active" &&
            (gradeId == null || section.GradeId == gradeId) && (sectionId == null || section.Id == sectionId)
        select account.Id;
}
