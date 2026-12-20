using System.Security.Claims;
using System.Text.RegularExpressions;
using Orbit.Web.Data;

namespace Orbit.Web.Models;

/// <summary>One sidebar entry. <paramref name="Key"/> is a SharedResource key; <paramref name="Match"/> holds regular expressions tested against the request path (no query string).</summary>
public sealed record NavItem(string Href, string Key, string Icon, params string[] Match);

public sealed record NavGroup(string? HeadingKey, IReadOnlyList<NavItem> Items);

public sealed record WorkspaceRailModel(string Role, string DisplayName, string Initials, string SubtitleKey,
    string HomeHref, IReadOnlyList<NavGroup> Groups, NavItem? Current);

/// <summary>Decides whether the workspace shell applies to the caller. Never reads anything from the browser.</summary>
public static class WorkspaceShell
{
    /// <summary>"admin", "school", "teacher" or "student" for an authenticated, ready-to-use account; otherwise null.</summary>
    public static string? RoleOf(ClaimsPrincipal user, HttpContext http)
    {
        if (user.Identity?.IsAuthenticated != true || http.Items.ContainsKey(typeof(OrbitUser))) return null;
        return user.IsInRole("Admin") ? "admin" : user.IsInRole("School") ? "school" : user.IsInRole("Teacher") ? "teacher" : user.IsInRole("Student") ? "student" : null;
    }

    public static bool Active(ClaimsPrincipal user, HttpContext http) => RoleOf(user, http) is not null;

    /// <summary>Adds the shell class to a body attribute string such as <c> class="a" data-x="y"</c>.</summary>
    public static string BodyAttributes(string? existing)
    {
        existing ??= "";
        const string marker = "class=\"";
        var at = existing.IndexOf(marker, StringComparison.Ordinal);
        return at >= 0
            ? existing.Insert(at + marker.Length, "orbit-shell-mounted ")
            : existing + " class=\"orbit-shell-mounted\"";
    }
}

/// <summary>Role navigation. Every href is an existing MVC route; school links always carry the school the user manages.</summary>
public static class WorkspaceNavigation
{
    public static string HomeForRole(string role) => role switch
    {
        "student" => "/student-dashboard/student-dashboard.html",
        "teacher" => "/teacher-dashboard/teacher-dashboard.html",
        "school" => "/school-dashboard/school-dashboard.html",
        "admin" => "/admin",
        _ => "/"
    };

    // Match the workspace shell's priority when an account has more than one role.
    public static string HomeForRoles(IEnumerable<string> roles)
    {
        var roleSet = roles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (roleSet.Contains("Admin")) return HomeForRole("admin");
        if (roleSet.Contains("School")) return HomeForRole("school");
        if (roleSet.Contains("Teacher")) return HomeForRole("teacher");
        if (roleSet.Contains("Student")) return HomeForRole("student");
        return "/";
    }

    /// <summary>Navigation items hidden from the MVP (approved decision): official exams, grades, grade-based reports and attendance.
    /// Only the sidebar entries are hidden; their routes, controllers, views and data stay and keep working.</summary>
    private static readonly HashSet<string> DeferredInMvp = new(["Nav.ExamResults", "Nav.Exams", "Nav.ExamsGrades", "Nav.Monitoring"]);

    /// <param name="schoolAiEnabled">True only when the school AI workspace is switched on AND the manager has one clear school (Phase 5.2.4).
    /// While it is false the sidebar has no AI link at all, as if the feature did not exist.</param>
    public static (string Home, IReadOnlyList<NavGroup> Groups) For(string role, Guid? schoolId, bool enrolled,
        bool schoolAiEnabled = false, bool teacherAiEnabled = false)
    {
        var groups = role switch
        {
            "teacher" => Teacher(teacherAiEnabled),
            "school" => School(schoolId, schoolAiEnabled),
            "admin" => Admin(),
            _ => Student(enrolled)
        };
        return (HomeForRole(role), HideDeferred(groups));
    }

    private static IReadOnlyList<NavGroup> HideDeferred(IEnumerable<NavGroup> groups) =>
        groups.Select(group => group with { Items = group.Items.Where(item => !DeferredInMvp.Contains(item.Key)).ToList() })
              .Where(group => group.Items.Count > 0).ToList();

    public static NavItem? Current(IEnumerable<NavGroup> groups, string path) =>
        groups.SelectMany(group => group.Items).FirstOrDefault(item =>
            item.Match.Any(pattern => Regex.IsMatch(path, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));

    private static IReadOnlyList<NavGroup> Student(bool enrolled)
    {
        var groups = new List<NavGroup>
        {
            new("NavGroup.Learning",
            [
                new("/student-dashboard/student-dashboard.html", "Nav.Home", "home", @"^/student-dashboard/student-dashboard\.html$"),
                new("/lessons/lessons.html", "Nav.Learn", "learn", "^/lessons?/", "^/practice/", "^/quiz/", "^/result/"),
                new("/lab/lab.html", "Nav.Lab", "lab", "^/(lab|car-lab)/"),
                new("/channels/channels.html", "Nav.MyChannels", "channel", "^/channel-workspace", "^/channels?/"),
                new("/meetings/learning", "Nav.Meetings", "video", "^/meetings/learning")
            ]),
            new("NavGroup.Channels", enrolled
                ? [new("/exchange/exchange.html", "Nav.Exchange", "exchange", "^/exchange"),
                   new("/achievements/achievements.html", "Nav.Achievements", "award", "^/achievements/")]
                : [new("/achievements/achievements.html", "Nav.Achievements", "award", "^/achievements/")])
        };
        if (enrolled)
            groups.Add(new("NavGroup.MySchool",
            [
                new("/student-dashboard/timetable", "Nav.MyTimetable", "planner", "^/student-dashboard/timetable"),
                new("/school-announcements", "Nav.SchoolAnnouncements", "bell", "^/school-announcements"),
                new("/student/exam-results", "Nav.ExamResults", "learn", "^/student/exam-results"),
                new("/school-channels", "Nav.SchoolChannels", "channel", "^/school-channels")
            ]));
        groups.Add(new("NavGroup.General",
        [
            new("/account/student-invitations", "Nav.Invitations", "users", "^/account/student-invitations"),
            new("/account-profile/account-profile.html", "Nav.Profile", "profile", "^/account", "^/student-profile/"),
            new("/settings/settings.html", "Nav.Settings", "settings", "^/settings/")
        ]));
        return groups;
    }

    private static IReadOnlyList<NavGroup> Teacher(bool teacherAiEnabled) =>
    [
        new("NavGroup.Workspace",
        [
            new("/teacher-dashboard/teacher-dashboard.html", "Nav.Overview", "home", @"^/teacher-dashboard/teacher-dashboard\.html$", "^/teacher-index"),
            // My Resources has no entry of its own: /teacher/resources still works and is reached from Lessons, so it highlights Lessons.
            new("/teacher/lesson-workspace", "Nav.Lessons", "learn", "^/teacher/lesson-workspace", "^/lesson-planner", "^/teacher/lessons", "^/teacher/ai-studio", "^/teacher/resources"),
            // One entry for school and independent channels: /teacher/channels; the older list routes still work and redirect there.
            new("/teacher/channels", "Nav.EducationalChannels", "channel", "^/teacher/channels", "^/channel-workspace", "^/channels?/", "^/school-channels"),
            new("/school-announcements", "Nav.SchoolAnnouncements", "bell", "^/school-announcements"),
            new("/lab/lab.html", "Nav.Lab", "lab", "^/(lab|car-lab)/"),
            new("/teacher/exams", "Nav.Exams", "award", "^/teacher/exams"),
            new("/teacher-dashboard/timetable", "Nav.Timetable", "planner", "^/teacher-dashboard/timetable")
        ]),
        new("NavGroup.Career",
        [
            new("/account-profile/account-profile.html", "Nav.Profile", "profile", "^/account(?!/teacher-invitations|/teaching-profile)"),
            new("/teacher-profile/teacher-profile.html", "Nav.Portfolio", "profile", "^/teacher-profile/", "^/account/teaching-profile"),
            new("/jobs/jobs.html", "Nav.TeachingOpportunities", "jobs", "^/jobs"),
            new("/applications/applications.html", "Nav.MyApplications", "jobs", "^/applications/"),
            new("/meetings/learning", "Nav.Meetings", "video", "^/meetings/learning"),
            new("/meetings", "Nav.Interviews", "video", "^/meetings$", "^/meetings/interviews"),
            new("/account/teacher-invitations", "Nav.Invitations", "users", "^/account/teacher-invitations")
        ]),
        new("NavGroup.General",
        [
            new("/notifications/notifications.html", "Nav.Notifications", "bell", "^/notifications"),
            new("/settings/settings.html", "Nav.Settings", "settings", "^/settings/"),
            new("/subscriptions/teacher", "Nav.Plans", "orbit", "^/subscriptions/teacher$", "^/schools/[^/]+/teacher-subscription$", "^/pricing")
        ])
    ];

    /// <summary>Platform Admin console. Every href is an existing /admin route.</summary>
    private static IReadOnlyList<NavGroup> Admin() =>
    [
        new("NavGroup.Operations",
        [
            new("/admin", "Nav.AdminOverview", "home", "^/admin/?$"),
            new("/admin/school-reviews", "Nav.AdminSchoolReviews", "school", "^/admin/school-reviews"),
            new("/admin/schools", "Nav.AdminSchools", "school", "^/admin/schools"),
            new("/admin/users", "Nav.AdminUsers", "users", "^/admin/users"),
            new("/admin/subscriptions", "Nav.AdminSubscriptions", "card", "^/admin/subscriptions", "^/admin/subscription-actions"),
            new("/admin/ai", "Nav.AdminAi", "learn", "^/admin/ai")
        ]),
        new("NavGroup.TrustSafety",
        [
            new("/admin/moderation", "Nav.AdminModeration", "shield", "^/admin/moderation"),
            new("/admin/recruitment", "Nav.AdminRecruitment", "jobs", "^/admin/recruitment"),
            new("/admin/audit-logs", "Nav.AdminAccountAudit", "list", "^/admin/audit-logs"),
            new("/admin/insights/audit", "Nav.AdminAuditHistory", "list", "^/admin/insights/audit")
        ]),
        new("NavGroup.Insights",
        [
            new("/admin/insights/reports", "Nav.AdminReports", "chart", "^/admin/insights/reports"),
            new("/admin/insights/health", "Nav.AdminHealth", "chart", "^/admin/insights/health")
        ]),
        new("NavGroup.General",
        [
            new("/admin/settings", "Nav.AdminSettings", "settings", "^/admin/settings"),
            new("/account-profile/account-profile.html", "Nav.AdminProfile", "profile", "^/account")
        ])
    ];

    private static IReadOnlyList<NavGroup> School(Guid? schoolId, bool schoolAiEnabled)
    {
        var general = new NavGroup("NavGroup.General",
        [
            new("/account-profile/account-profile.html", "Nav.SchoolProfile", "profile", "^/account"),
            new("/notifications/notifications.html", "Nav.Notifications", "bell", "^/notifications"),
            new("/settings/settings.html", "Nav.Settings", "settings", "^/settings/")
        ]);
        if (schoolId is not { } id)
            return [new("NavGroup.AcademicManagement",
                [new("/school-dashboard/school-dashboard.html", "Nav.SchoolDashboard", "home", "^/school-(dashboard|management)/")]), general];
        var s = $"/schools/{id}";
        return
        [
            new("NavGroup.AcademicManagement",
            [
                new($"/school-management/school-management.html?schoolId={id}", "Nav.AcademicDashboard", "home", "^/school-(dashboard|management)/"),
                new($"{s}/academic-years", "Nav.AcademicYears", "planner", "^/schools/[^/]+/academic-years", "^/schools/[^/]+/teachers/[^/]+/subscription-permissions$"),
                new($"{s}/subjects", "Nav.Subjects", "learn", "^/schools/[^/]+/subjects"),
                .. (schoolAiEnabled ? new[] { new NavItem($"{s}/ai/knowledge", "Nav.SchoolAiKnowledge", "shield", "^/schools/[^/]+/ai/knowledge") } : Array.Empty<NavItem>()),
                new($"{s}/exam-grades", "Nav.ExamsGrades", "award", "^/schools/[^/]+/exam-grades"),
                new($"{s}/promotions", "Nav.Promotions", "profile", "^/schools/[^/]+/promotions"),
                new($"{s}/academic-monitoring", "Nav.Monitoring", "learn", "^/schools/[^/]+/academic-monitoring"),
                new($"{s}/evaluations", "Nav.Evaluations", "award", "^/schools/[^/]+/evaluations"),
                new($"/school-channels?schoolId={id}", "Nav.SchoolChannels", "channel", "^/school-channels", "^/channel-workspace"),
                new("/school-announcements", "Nav.SchoolAnnouncements", "bell", "^/school-announcements"),
                new("/meetings/learning", "Nav.Meetings", "video", "^/meetings/learning")
            ]),
            new("NavGroup.Recruitment",
            [
                new($"{s}/opportunities", "Nav.JobOpportunities", "jobs", "^/schools/[^/]+/opportunities", "^/jobs", "^/applications/"),
                new($"/teacher-directory/teacher-directory.html?schoolId={id}", "Nav.TeacherDiscovery", "profile", "^/teacher-directory/", "^/teacher-profile/"),
                new($"/meetings?schoolId={id}", "Nav.Interviews", "video", "^/meetings(?:$|\\?)", "^/meetings/interviews")
            ]),
            new("NavGroup.General",
            [
                .. general.Items,
                new($"{s}/subscription", "Nav.Plans", "orbit", "^/schools/[^/]+/subscription", "^/pricing")
            ])
        ];
    }
}
