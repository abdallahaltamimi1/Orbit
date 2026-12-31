using System.ComponentModel.DataAnnotations;
using Orbit.Web.Data;
using Orbit.Web.Controllers;

namespace 
Orbit.Web.Areas.Student.Models.StudentDashboard
;

    public sealed record Enrollment(Guid SchoolId, string School, string AcademicYear, string? Grade, string? Section);

    public sealed record DashboardAssignment(Guid Id, Guid ChannelId, string Title, DateTimeOffset DueAt);
    public sealed record DashboardChannel(Guid Id, string Name, bool School);
    public sealed record DashboardNotification(string Message, string? Destination);
    public sealed record DashboardMeeting(Guid Id, string Title, DateTime StartAt);
    public sealed record DashboardModel(string DisplayName, IReadOnlyList<Enrollment> Enrollments,
        IReadOnlyList<DashboardAssignment> Assignments, IReadOnlyList<DashboardChannel> Channels,
        IReadOnlyList<DashboardNotification> Notifications, IReadOnlyList<DashboardMeeting> Meetings,
        int CompletedTopics, int QuizAttempts, int Xp, IReadOnlyList<string> Achievements, ContinueTopic? Continue,
        IReadOnlyList<LessonProgress>? Lessons = null);

    /// <summary>One catalog lesson with the student's stored progress (0 and no activity when never opened).</summary>
    public sealed record LessonProgress(LearningTopic Topic, int Percent, DateTimeOffset? LastActivity);

    /// <summary>The lesson the student should continue with, computed from the stored learning progress (StudentLearningProgress).</summary>
    public sealed record ContinueTopic(string Key, string Url, string TitleKey, string SubjectKey, string LevelKey, string Image, int Percent);
