using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Orbit.Web.Data;

public sealed class NotificationWriter(OrbitIdentityContext db, SchoolChannelAccess channels, SchoolAccess schools)
{
    public async Task Security(Guid recipient, string message, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        db.Add(new OrbitNotification { Id = id, RecipientId = recipient, EventKey = $"security:{id:N}",
            Category = "Security", Message = message, Destination = "/account", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
    }

    public Task Assignment(EducationalAssignment assignment, CancellationToken ct) =>
        Write(EligibleStudents(assignment), "STUDENT", "Academic", assignment.SchoolId, $"assignment:{assignment.Id:N}:published",
            "نُشر واجب دراسي متاح لك.", AssignmentPath(assignment), ct);

    public Task SchoolAnnouncement(Guid schoolId, Guid announcementId, IQueryable<Guid> recipients, string role, CancellationToken ct) =>
        Write(recipients, role, "Academic", schoolId, $"school-announcement:{announcementId:N}",
            "نُشر إعلان جديد من مدرستك.", $"/school-announcements/{announcementId:D}", ct);

    public Task LearningMeeting(LearningMeeting meeting, IQueryable<Guid> recipients, string role, CancellationToken ct) =>
        Write(recipients, role, "Academic", meeting.SchoolId,
            $"meeting:{meeting.Id:N}:{Convert.ToHexString(meeting.Version)}",
            meeting.Status == "Cancelled" ? "أُلغي اجتماع تعليمي يخصّك." : "يوجد تحديث لاجتماع تعليمي يخصّك.",
            $"/meetings/learning/{meeting.Id:D}", ct);

    public async Task Submission(EducationalAssignment assignment, AssignmentSubmission submission, CancellationToken ct)
    {
        var owner = await db.Set<EducationalChannel>().Where(channel => channel.Id == assignment.ChannelId)
            .Select(channel => channel.OwnerUserId).SingleAsync(ct);
        if (!await channels.TeacherChannels(owner).ContainsAsync(assignment.ChannelId, ct)) return;
        var recipients = db.Users.Where(account => account.Id == owner).Select(account => account.Id);
        await Write(recipients, "TEACHER", "Academic", assignment.SchoolId, $"submission:{submission.Id:N}:{Convert.ToHexString(submission.Version)}",
            "يوجد تسليم جديد أو محدّث في قناتك.", $"{AssignmentPath(assignment)}/submissions/{submission.Id:D}", ct);
    }

    public Task Evaluation(EducationalAssignment assignment, AssignmentSubmission submission, AssignmentEvaluationAudit audit, CancellationToken ct)
    {
        var eligible = EligibleStudents(assignment);
        var recipients = db.Set<StudentRecord>().Where(student => student.Id == submission.StudentId && student.UserId != null &&
            eligible.Contains(student.UserId.Value)).Select(student => student.UserId!.Value);
        return Write(recipients, "STUDENT", "Academic", assignment.SchoolId, $"evaluation:{audit.Id:N}",
            "نُشر تقييم أو تصحيح لتسليمك.", $"{AssignmentPath(assignment)}/submission", ct);
    }

    public Task Opportunity(RecruitmentOpportunity job, CancellationToken ct) =>
        Write(db.Set<TeacherRecord>().Where(teacher => teacher.UserId != null && teacher.Available &&
            teacher.NotifyInterest && teacher.PrimarySubjectId == job.SubjectId &&
            teacher.FullName != "" && teacher.Qualification != null && teacher.Qualification != "")
            .Select(teacher => teacher.UserId!.Value), "TEACHER", "Recruitment", job.SchoolId, $"job:{job.Id:N}:published",
            "نُشرت فرصة تدريس في تخصصك.", $"/jobs/jobs.html?id={job.Id:D}", ct);

    public Task ApplicationReceived(RecruitmentApplication application, CancellationToken ct) =>
        Write(schools.Managers(application.SchoolId), "SCHOOL", "Recruitment", application.SchoolId, $"application:{application.Id:N}:created",
            "وصل طلب توظيف جديد لمدرستك.", $"/applications/{application.Id:D}", ct);

    public Task ApplicationStatus(RecruitmentApplication application, CancellationToken ct) =>
        Teacher(application, "Recruitment", $"application:{application.Id:N}:{Convert.ToHexString(application.Version)}",
            "تغيّرت حالة أحد طلبات التوظيف الخاصة بك.", $"/applications/{application.Id:D}", ct);

    public Task Interview(RecruitmentApplication application, RecruitmentInterview interview, CancellationToken ct) =>
        Teacher(application, "Interviews", $"interview:{interview.Id:N}:{Convert.ToHexString(interview.Version)}",
            "يوجد تحديث لمقابلة توظيف تخصّك.", $"/meetings/interviews/{interview.Id:D}", ct);

    public Task TerminalInterviews(RecruitmentApplication application, CancellationToken ct) =>
        Teacher(application, "Interviews", $"interviews:{application.Id:N}:terminal",
            "أُلغيت المقابلات المجدولة بعد تحديث طلبك.", $"/applications/{application.Id:D}", ct);

    private Task Teacher(RecruitmentApplication application, string category, string key, string message, string path, CancellationToken ct) =>
        Write(db.Set<TeacherRecord>().Where(teacher => teacher.Id == application.TeacherId && teacher.UserId != null)
            .Select(teacher => teacher.UserId!.Value), "TEACHER", category, application.SchoolId, key, message, path, ct);

    private IQueryable<Guid> EligibleStudents(EducationalAssignment assignment)
    {
        var targets = db.Set<AssignmentSection>().Where(row => row.AssignmentId == assignment.Id);
        return channels.StudentChannelSections(null, DateTime.UtcNow, assignment.ChannelId)
            .Where(row => targets.Any(target => target.ChannelId == row.ChannelId && target.SectionId == row.SectionId))
            .Select(row => row.UserId);
    }

    private static string AssignmentPath(EducationalAssignment assignment) =>
        $"/school-channels/{assignment.ChannelId:D}/assignments/{assignment.Id:D}";

    private async Task Write(IQueryable<Guid> recipients, string role, string category, Guid? school, string key,
        string message, string destination, CancellationToken ct)
    {
        var transaction = db.Database.CurrentTransaction ?? throw new InvalidOperationException("Notifications require the domain transaction.");
        var eligible = from account in db.Users
                       join membership in db.UserRoles on account.Id equals membership.UserId
                       join identityRole in db.Roles on membership.RoleId equals identityRole.Id
                       where recipients.Contains(account.Id) && account.AccountStatus == "Active" &&
                           !account.MustChangePassword && identityRole.NormalizedName == role &&
                           !db.Set<NotificationPreference>().Any(p => p.UserId == account.Id &&
                               ((category == "Academic" && !p.Academic) || (category == "Recruitment" && !p.Recruitment) ||
                                (category == "Interviews" && !p.Interviews)))
                       select account.Id;
        await using var command = eligible.Distinct().CreateDbCommand();
        command.Transaction = transaction.GetDbTransaction();
        // Only EF-generated SQL is composed here. Recipient IDs stay in SQL and all values are parameters.
        command.CommandText = $"""
            ;WITH Recipients([Id]) AS (
                {command.CommandText}
            )
            INSERT dbo.Notifications (Id,RecipientId,SchoolId,Category,EventKey,Message,Destination,CreatedAt)
            SELECT NEWID(),r.Id,@orbitSchool,@orbitCategory,@orbitKey,@orbitMessage,@orbitDestination,SYSUTCDATETIME()
            FROM Recipients r
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Notifications n WHERE n.RecipientId=r.Id AND n.EventKey=@orbitKey)
            """;
        Add(command, "@orbitSchool", school is Guid id ? id : DBNull.Value);
        Add(command, "@orbitCategory", category);
        Add(command, "@orbitKey", key);
        Add(command, "@orbitMessage", message);
        Add(command, "@orbitDestination", destination);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static void Add(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}

