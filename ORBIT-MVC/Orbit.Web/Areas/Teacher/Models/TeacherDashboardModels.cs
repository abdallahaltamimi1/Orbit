using System.ComponentModel.DataAnnotations;
using Orbit.Web.Data;
using Orbit.Web.Controllers;

namespace 
Orbit.Web.Areas.Teacher.Models.TeacherDashboard
;

    public sealed record Assignment(string School, string AcademicYear, string Grade, string Section, string Subject);

    public sealed record TeachingChannel(Guid Id, string Name, bool IsPrivate, int Members);
    public sealed record UpcomingMeeting(Guid Id, string Title, DateTime StartAt);
    public sealed record RecentResource(Guid PlanId, Guid Id, string DisplayName, DateTimeOffset UploadedAt);
    public sealed record TeacherResourcesPage(IReadOnlyList<RecentResource> Files,
        IReadOnlyList<TeacherAiDraft> AiDrafts);
    /// <summary>One plan limit with this month's usage. Limit 0 means unlimited or not applicable.</summary>
    public sealed record UsageItem(string LabelKey, int Used, int Limit);
    public sealed record DashboardModel(string DisplayName, IReadOnlyList<Assignment> Assignments,
        IReadOnlyList<TeachingChannel> Channels, IReadOnlyList<UpcomingMeeting> Meetings, int Learners, int ProfilePercent,
        int Unread, string PlanName, IReadOnlyList<UsageItem> Usage, IReadOnlyList<RecentResource> Resources);
