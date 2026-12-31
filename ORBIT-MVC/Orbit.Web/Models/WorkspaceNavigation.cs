using System.Security.Claims;
using System.Text.RegularExpressions;
using Orbit.Web.Data;
using Orbit.Web.Routing;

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
        "student" => AppRoutes.StudentDashboard,
        "teacher" => AppRoutes.TeacherDashboard,
        "school" => AppRoutes.SchoolManagement,
        "admin" => AppRoutes.AdminDashboard,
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
    private static readonly HashSet<string> DeferredInMvp = new(["Nav.ExamResults", "Nav.Exams", "Nav.ExamsGrades"]);

    /// <summary>System Health is temporarily hidden from the sidebar, the admin dashboard link and the assistant (owner, 2026-12-28).
    /// The page, its services and /admin/insights/health keep working. To bring every link back, change this to true.</summary>
    public static readonly bool ShowSystemHealth = false;

    /// <summary>Admin Settings is temporarily hidden from the sidebar, the profile and account settings shortcuts and the assistant (owner, 2026-12-28).
    /// The page, the saved preferences and /admin/settings keep working. To bring every link back, change this to true.</summary>
    public static readonly bool ShowAdminSettings = false;

    /// <summary>The two tabs of School Management. The sidebar shows only the workspace itself; the assistant still links to each tab by its own name.</summary>
    private static readonly HashSet<string> TabsOfSchoolManagement = new(["Nav.AdminSchoolReviews", "Nav.AdminSchools"]);

    /// <summary>What the sidebar shows: every page of <see cref="For"/> except those that are a tab of another entry.</summary>
    public static IReadOnlyList<NavGroup> Sidebar(IReadOnlyList<NavGroup> groups) => Without(groups, TabsOfSchoolManagement);

    /// <param name="schoolAiEnabled">True only when the school AI workspace is switched on AND the manager has one clear school (Phase 5.2.4).
    /// While it is false the sidebar has no AI link at all, as if the feature did not exist.</param>
    /// <param name="learningMaterials">True only when the student's or teacher's school has learning material this person may open.</param>
    /// <param name="teacherReports">False when the teacher may not open any report, for example without a school. The link is then left out.</param>
    public static (string Home, IReadOnlyList<NavGroup> Groups) For(string role, Guid? schoolId,
        bool schoolAiEnabled = false, bool teacherAiEnabled = false, bool learningMaterials = false, bool teacherReports = true)
    {
        var groups = role switch
        {
            "teacher" => Teacher(teacherAiEnabled, learningMaterials, teacherReports),
            "school" => School(schoolId, schoolAiEnabled),
            "admin" => Admin(),
            _ => Student(learningMaterials)
        };
        // The logo opens the same school the links are about. Without an approved school there is only the registration page.
        var home = role != "school" ? HomeForRole(role) : schoolId is { } school ? $"{HomeForRole(role)}?schoolId={school}" : AppRoutes.SchoolDashboard;
        return (home, HideDeferred(groups));
    }

    private static IReadOnlyList<NavGroup> HideDeferred(IEnumerable<NavGroup> groups) => Without(groups, DeferredInMvp);

    private static IReadOnlyList<NavGroup> Without(IEnumerable<NavGroup> groups, HashSet<string> hiddenKeys) =>
        groups.Select(group => group with { Items = group.Items.Where(item => !hiddenKeys.Contains(item.Key)).ToList() })
              .Where(group => group.Items.Count > 0).ToList();

    public static NavItem? Current(IEnumerable<NavGroup> groups, string path) =>
        groups.SelectMany(group => group.Items).FirstOrDefault(item =>
            item.Match.Any(pattern => Regex.IsMatch(path, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));

    /// <summary>Pages of an enrolled student that open from Home and not from the sidebar. The assistant may still suggest them.</summary>
    public static readonly IReadOnlyList<NavItem> EnrolledStudentPages =
    [
        new("/school-announcements", "Nav.SchoolAnnouncements", "megaphone")
    ];

    private static NavItem[] Materials(bool available) => available ? [new("/learning-materials", "Nav.LearningMaterials", "list", "^/learning-materials")] : [];

    /// <summary>School announcements are reached from Home, and school channels from My Channels.</summary>
    private static IReadOnlyList<NavGroup> Student(bool learningMaterials) =>
    [
        new("NavGroup.Learning",
        [
            new(AppRoutes.StudentDashboard, "Nav.Home", "home", "^/student/dashboard", "^/school-announcements"),
            new(AppRoutes.StudentTimetable, "Nav.Timetable", "calendar", "^/student/timetable"),
            new(AppRoutes.Lessons, "Nav.Learn", "learn", "^/lessons?($|/)", "^/student/(practice|quiz|ai-learning)"),
            .. Materials(learningMaterials),
            new(AppRoutes.Lab, "Nav.Lab", "lab", "^/(lab|car-lab)($|/)"),
            new("/channel-workspace", "Nav.MyChannels", "channel", "^/channel-workspace", "^/channels?/", "^/school-channels", "^/videos"),
            new("/meetings/learning", "Nav.Meetings", "video", "^/meetings/learning")
        ]),
        new("NavGroup.Activities",
        [
            // Achievements (/student/achievements, Data/StudentProgress.cs) has no menu entry of its own; ORBIT Quest shows the record and links to it.
            new(AppRoutes.StudentQuest, "Nav.Quest", "orbit", "^/student/quest"),
            new("/exchange", "Nav.Exchange", "exchange", "^/exchange")
        ]),
        new("NavGroup.General",
        [
            new(AppRoutes.Profile, "Nav.Profile", "profile", "^/account(?!/settings)"),
            new(AppRoutes.Settings, "Nav.Settings", "settings", "^/account/settings")
        ])
    ];

    private static IReadOnlyList<NavGroup> Teacher(bool teacherAiEnabled, bool learningMaterials, bool reports) =>
    [
        new("NavGroup.Workspace",
        [
            new(AppRoutes.TeacherDashboard, "Nav.Overview", "home", "^/teacher/dashboard"),
            // My Resources has no entry of its own: /teacher/resources still works and is reached from Lessons, so it highlights Lessons.
            new("/teacher/lesson-workspace", "Nav.Lessons", "learn", "^/teacher/lesson-workspace", "^/lesson-planner", "^/teacher/lessons", "^/teacher/ai-studio", "^/teacher/resources"),
            .. Materials(learningMaterials),
            // One entry for school and independent channels: /teacher/channels; the older list routes still work and redirect there.
            new("/teacher/channels", "Nav.EducationalChannels", "channel", "^/teacher/channels", "^/channel-workspace", "^/channels?/", "^/school-channels", "^/videos"),
            new("/school-announcements", "Nav.SchoolAnnouncements", "bell", "^/school-announcements"),
            new(AppRoutes.Lab, "Nav.Lab", "lab", "^/(lab|car-lab)($|/)"),
            new("/teacher/exams", "Nav.Exams", "award", "^/teacher/exams"),
            new(AppRoutes.TeacherTimetable, "Nav.Timetable", "planner", "^/teacher/timetable"),
            .. reports ? new[] { new NavItem("/teacher/reports", "Nav.Reports", "chart", "^/teacher/reports") } : Array.Empty<NavItem>()
        ]),
        new("NavGroup.Career",
        [
            new(AppRoutes.Profile, "Nav.Profile", "profile", "^/account(?!/teacher-invitations|/teaching-profile|/settings)"),
            new("/account/teaching-profile", "Nav.Portfolio", "profile", "^/teachers/", "^/account/teaching-profile"),
            new(AppRoutes.Jobs, "Nav.TeachingOpportunities", "jobs", "^/jobs"),
            new(AppRoutes.Applications, "Nav.MyApplications", "jobs", "^/applications($|/)"),
            new("/meetings/learning", "Nav.Meetings", "video", "^/meetings"),
            new("/account/teacher-invitations", "Nav.Invitations", "users", "^/account/teacher-invitations")
        ]),
        new("NavGroup.General",
        [
            new(AppRoutes.Notifications, "Nav.Notifications", "bell", "^/notifications"),
            new(AppRoutes.Settings, "Nav.Settings", "settings", "^/account/settings"),
            new("/subscriptions/teacher", "Nav.Plans", "orbit", "^/subscriptions/teacher$", "^/schools/[^/]+/teacher-subscription$", "^/pricing")
        ])
    ];

    /// <summary>Platform Admin console. Every href is an existing /admin route.</summary>
    private static IReadOnlyList<NavGroup> Admin() =>
    [
        new("NavGroup.Operations",
        [
            new(AppRoutes.AdminDashboard, "Nav.AdminOverview", "home", "^/admin/dashboard"),
            // One workspace with two tabs. Only the third entry is in the sidebar, see TabsOfSchoolManagement.
            new("/admin/school-reviews", "Nav.AdminSchoolReviews", "school", "^/admin/school-reviews"),
            new("/admin/schools", "Nav.AdminSchools", "school", "^/admin/schools"),
            new("/admin/schools", "Nav.AdminSchoolManagement", "school", "^/admin/schools", "^/admin/school-reviews"),
            new("/admin/users", "Nav.AdminUsers", "users", "^/admin/users"),
            new("/admin/subscriptions", "Nav.AdminSubscriptions", "card", "^/admin/subscriptions", "^/admin/subscription-actions"),
            new("/admin/ai", "Nav.AdminAi", "ai", "^/admin/ai")
        ]),
        new("NavGroup.TrustSafety",
        [
            new("/admin/moderation", "Nav.AdminModeration", "shield", "^/admin/moderation"),
            new("/admin/recruitment", "Nav.AdminRecruitment", "jobs", "^/admin/recruitment"),
            new("/admin/insights/audit", "Nav.AdminAuditHistory", "list", "^/admin/insights/audit")
        ]),
        new("NavGroup.Insights",
        [
            new("/admin/reports", "Nav.AdminReports", "chart", "^/admin/reports", "^/admin/insights/reports"),
            .. (ShowSystemHealth ? new[] { new NavItem("/admin/insights/health", "Nav.AdminHealth", "chart", "^/admin/insights/health") } : [])
        ]),
        new("NavGroup.General",
        [
            .. (ShowAdminSettings ? new[] { new NavItem("/admin/settings", "Nav.AdminSettings", "settings", "^/admin/settings") } : []),
            new(AppRoutes.Profile, "Nav.AdminProfile", "profile", "^/account(?!/settings)")
        ])
    ];

    private static IReadOnlyList<NavGroup> School(Guid? schoolId, bool schoolAiEnabled)
    {
        var general = new NavGroup("NavGroup.General",
        [
            new(AppRoutes.Profile, "Nav.SchoolProfile", "profile", "^/account(?!/settings)"),
            new(AppRoutes.Notifications, "Nav.Notifications", "bell", "^/notifications"),
            new(AppRoutes.Settings, "Nav.Settings", "settings", "^/account/settings")
        ]);
        if (schoolId is not { } id)
            return [new("NavGroup.AcademicManagement",
                [new(AppRoutes.SchoolDashboard, "Nav.SchoolDashboard", "home", "^/school/(dashboard|management)")]), general];
        var s = $"/schools/{id}";
        return
        [
            new("NavGroup.AcademicManagement",
            [
                new($"{AppRoutes.SchoolManagement}?schoolId={id}", "Nav.AcademicDashboard", "home", "^/school/(dashboard|management)"),
                new($"{s}/academic-years", "Nav.AcademicYears", "planner", "^/schools/[^/]+/academic-years", "^/schools/[^/]+/teachers/[^/]+/subscription-permissions$"),
                new($"{s}/subjects", "Nav.Subjects", "learn", "^/schools/[^/]+/subjects"),
                .. (schoolAiEnabled ? new[] { new NavItem($"{s}/ai/knowledge", "Nav.SchoolAiKnowledge", "shield", "^/schools/[^/]+/ai/(knowledge|materials)") } : Array.Empty<NavItem>()),
                new($"{s}/exam-grades", "Nav.ExamsGrades", "award", "^/schools/[^/]+/exam-grades"),
                new($"{s}/promotions", "Nav.Promotions", "profile", "^/schools/[^/]+/promotions"),
                new($"{s}/academic-monitoring", "Nav.Monitoring", "award", "^/schools/[^/]+/(academic-monitoring|evaluations)"),
                new($"/reports?school={id}", "Nav.Reports", "chart", "^/reports"),
                new($"/school-channels?schoolId={id}", "Nav.SchoolChannels", "channel", "^/school-channels", "^/channel-workspace", "^/videos"),
                new("/school-announcements", "Nav.SchoolAnnouncements", "bell", "^/school-announcements")
            ]),
            new("NavGroup.Recruitment",
            [
                new($"{s}/opportunities", "Nav.JobOpportunities", "jobs", "^/schools/[^/]+/opportunities", "^/jobs", "^/applications($|/)"),
                new($"{AppRoutes.SchoolTeachers}?schoolId={id}", "Nav.TeacherDiscovery", "profile", "^/school/teachers", "^/teachers/"),
                new($"/meetings?schoolId={id}", "Nav.Meetings", "video", "^/meetings")
            ]),
            new("NavGroup.General",
            [
                .. general.Items,
                new($"{s}/subscription", "Nav.Plans", "orbit", "^/schools/[^/]+/subscription", "^/pricing")
            ])
        ];
    }
}
