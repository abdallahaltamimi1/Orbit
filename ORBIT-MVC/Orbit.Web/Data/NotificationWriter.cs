using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Orbit.Web.Routing;

namespace Orbit.Web.Data;

public sealed class NotificationWriter(OrbitIdentityContext db, SchoolChannelAccess channels, SchoolAccess schools)
{
    public async Task Security(Guid recipient, string message, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        db.Add(new OrbitNotification { Id = id, RecipientId = recipient, EventKey = $"security:{id:N}",
            Category = "Security", Message = message, Destination = AppRoutes.Profile, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A decision on a school application. It has no SchoolId: the applicant does not manage an approved school yet.</summary>
    public async Task SchoolApplication(Guid applicant, string message, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        db.Add(new OrbitNotification { Id = id, RecipientId = applicant, EventKey = $"school-application:{id:N}",
            Category = "Security", Message = message, Destination = "/school-application", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
    }

    public Task Assignment(EducationalAssignment assignment, CancellationToken ct) =>
        Write(EligibleStudents(assignment), "STUDENT", "Academic", assignment.SchoolId, $"assignment:{assignment.Id:N}:published",
            "نُشر واجب دراسي متاح لك.", AssignmentPath(assignment), ct);

    public Task SchoolAnnouncement(Guid schoolId, Guid announcementId, IQueryable<Guid> recipients, string role, CancellationToken ct) =>
        Write(recipients, role, "Academic", schoolId, $"school-announcement:{announcementId:N}",
            "نُشر إعلان جديد من مدرستك.", $"/school-announcements/{announcementId:D}", ct);

    public Task LearningMeeting(LearningMeeting meeting, IQueryable<Guid> recipients, string role, CancellationToken ct, string change = "changed") =>
        Write(recipients, role, "Academic", meeting.SchoolId,
            $"meeting:{meeting.Id:N}:{Convert.ToHexString(meeting.Version)}",
            meeting.Status == "Cancelled" ? "أُلغي اجتماع تعليمي يخصّك." : change switch
            {
                "new" => "دُعيت إلى اجتماع تعليمي جديد.",
                "moved" => "تغيّر موعد اجتماع تعليمي يخصّك.",
                _ => "يوجد تحديث لاجتماع تعليمي يخصّك."
            },
            $"/meetings/learning/{meeting.Id:D}", ct);

    /// <summary>A lesson or an announcement for the students of a channel. An ordinary post is part of the conversation and notifies nobody.</summary>
    public Task NewPost(EducationalChannel channel, ChannelPost post, CancellationToken ct) => post.Kind == "Post" ? Task.CompletedTask :
        Write(ChannelStudents(channel), "STUDENT", "Academic", channel.SchoolId, $"channel-{post.Kind.ToLowerInvariant()}:{post.Id:N}",
            post.Kind == "Lesson" ? "نُشر درس جديد في إحدى قنواتك." : "نُشر إعلان جديد في إحدى قنواتك.",
            $"/channel-workspace/{channel.Id:D}{(post.Kind == "Lesson" ? "?show=Lesson" : "")}#post-{post.Id:D}", ct);

    /// <summary>One notification for each student and video, also when the student is in several of its channels.</summary>
    public Task NewVideo(EducationalChannel channel, EducationalVideo video, CancellationToken ct) =>
        Write(ChannelStudents(channel), "STUDENT", "Academic", channel.SchoolId, $"channel-video:{video.Id:N}",
            "نُشر فيديو تعليمي جديد في إحدى قنواتك.", $"/videos/{video.Id:D}", ct);

    /// <summary>The deadline is near and the student has not submitted. A moved deadline has a new key, so it is reminded of again.</summary>
    public Task AssignmentDue(EducationalAssignment assignment, CancellationToken ct)
    {
        var submitted = from submission in db.Set<AssignmentSubmission>()
                        join student in db.Set<StudentRecord>() on submission.StudentId equals student.Id
                        where submission.AssignmentId == assignment.Id && student.UserId != null
                        select student.UserId!.Value;
        return Write(EligibleStudents(assignment).Where(student => !submitted.Contains(student)), "STUDENT", "Academic", assignment.SchoolId,
            $"assignment-due:{assignment.Id:N}:{assignment.DueAt.UtcTicks}", "اقترب موعد تسليم واجب لم تسلّمه بعد.", $"{AssignmentPath(assignment)}/submission", ct);
    }

    /// <summary>A student asked for a book. The message holds no name and no contact: those are on the exchange page, for the owner only.</summary>
    public Task ExchangeRequested(ExchangeListing listing, ExchangeRequest request, CancellationToken ct) =>
        Write(db.Users.Where(account => account.Id == listing.OwnerId).Select(account => account.Id), "STUDENT", "Academic", listing.SchoolId,
            $"exchange:{request.Id:N}:requested", "وصل طلب جديد على كتاب عرضته للتبادل.", "/exchange#ex-incoming", ct);

    public Task ExchangeDecided(ExchangeListing listing, ExchangeRequest request, CancellationToken ct) =>
        Write(db.Users.Where(account => account.Id == request.RequesterId).Select(account => account.Id), "STUDENT", "Academic", listing.SchoolId,
            $"exchange:{request.Id:N}:decided", request.Status == "Accepted" ? "قُبل طلبك على أحد الكتب." : "لم يُقبل طلبك على أحد الكتب.",
            $"/exchange/{listing.Id:D}", ct);

    /// <summary>Tells the author of a post about a new comment. Nobody is told about their own comment.</summary>
    public Task PostComment(EducationalChannel channel, Guid postId, Guid author, ChannelComment comment, CancellationToken ct) =>
        PostAuthor(channel, postId, author, comment.AuthorId, $"post-comment:{comment.Id:N}", "أضاف أحدهم تعليقًا على منشورك.", ct);

    /// <summary>One notification for each person and post: taking a like back and liking again does not write a second one.</summary>
    public Task PostLike(EducationalChannel channel, Guid postId, Guid author, Guid actor, CancellationToken ct) =>
        PostAuthor(channel, postId, author, actor, $"post-like:{postId:N}:{actor:N}", "أُعجب أحدهم بمنشورك.", ct);

    private async Task PostAuthor(EducationalChannel channel, Guid postId, Guid author, Guid actor, string key, string message, CancellationToken ct)
    {
        if (author == actor) return;
        // A post is written by a teacher or by a manager of the school. The same key for both roles keeps it to one row.
        foreach (var role in new[] { "TEACHER", "SCHOOL" })
            await Write(db.Users.Where(account => account.Id == author).Select(account => account.Id), role, "Academic", channel.SchoolId,
                key, message, $"/channel-workspace/{channel.Id:D}#post-{postId:D}", ct);
    }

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
            "نُشرت فرصة تدريس في تخصصك.", $"{AppRoutes.Jobs}?id={job.Id:D}", ct);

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

    private IQueryable<Guid> ChannelStudents(EducationalChannel channel) => channel.Kind == "School"
        ? channels.StudentChannelSections(null, DateTime.UtcNow, channel.Id).Select(row => row.UserId)
        : db.Set<ChannelMembership>().Where(row => row.ChannelId == channel.Id && row.Status == "Active" && row.LeftAt == null).Select(row => row.UserId);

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

