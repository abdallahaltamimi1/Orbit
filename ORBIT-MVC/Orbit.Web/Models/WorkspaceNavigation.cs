using System.Security.Claims;
using System.Text.RegularExpressions;
using Orbit.Web.Data;

namespace Orbit.Web.Models;

/// <summary>One sidebar entry. <paramref name="Match"/> holds regular expressions tested against the request path (no query string).</summary>
public sealed record NavItem(string Href, string Ar, string En, string Icon, params string[] Match);

public sealed record NavGroup(string? HeadingAr, string? HeadingEn, IReadOnlyList<NavItem> Items);

public sealed record WorkspaceRailModel(string Role, string DisplayName, string Initials, string SubtitleAr, string SubtitleEn,
    string HomeHref, IReadOnlyList<NavGroup> Groups, NavItem? Current);

/// <summary>Decides whether the workspace shell applies to the caller. Never reads anything from the browser.</summary>
public static class WorkspaceShell
{
    /// <summary>"student", "teacher" or "school" for an authenticated, ready-to-use account; otherwise null (including Admin, which has its own console).</summary>
    public static string? RoleOf(ClaimsPrincipal user, HttpContext http)
    {
        if (user.Identity?.IsAuthenticated != true || http.Items.ContainsKey(typeof(OrbitUser))) return null;
        return user.IsInRole("School") ? "school" : user.IsInRole("Teacher") ? "teacher" : user.IsInRole("Student") ? "student" : null;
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
    public static (string Home, IReadOnlyList<NavGroup> Groups) For(string role, Guid? schoolId, bool enrolled) => role switch
    {
        "teacher" => ("/teacher-dashboard/teacher-dashboard.html", Teacher()),
        "school" => ("/school-dashboard/school-dashboard.html", School(schoolId)),
        _ => ("/student-dashboard/student-dashboard.html", Student(enrolled))
    };

    public static NavItem? Current(IEnumerable<NavGroup> groups, string path) =>
        groups.SelectMany(group => group.Items).FirstOrDefault(item =>
            item.Match.Any(pattern => Regex.IsMatch(path, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));

    private static IReadOnlyList<NavGroup> Student(bool enrolled)
    {
        var groups = new List<NavGroup>
        {
            new("تعلّم", "Learning",
            [
                new("/student-dashboard/student-dashboard.html", "الرئيسية", "Home", "home", @"^/student-dashboard/student-dashboard\.html$"),
                new("/lessons/lessons.html", "تعلّم", "Learn", "learn", "^/lessons?/", "^/practice/", "^/quiz/", "^/result/"),
                new("/lab/lab.html", "المختبر", "Lab", "lab", "^/(lab|car-lab)/"),
                new("/channels/channels.html", "قنواتي", "My channels", "channel", "^/channel-workspace", "^/channels?/")
            ]),
            new("قنوات", "Channels", enrolled
                ? [new("/exchange/exchange.html", "التبادل", "Exchange", "exchange", "^/exchange"),
                   new("/achievements/achievements.html", "الإنجازات", "Achievements", "award", "^/achievements/")]
                : [new("/achievements/achievements.html", "الإنجازات", "Achievements", "award", "^/achievements/")])
        };
        if (enrolled)
            groups.Add(new("مدرستي", "My school",
            [
                new("/student-dashboard/timetable", "جدولي الدراسي", "My timetable", "planner", "^/student-dashboard/timetable"),
                new("/student/exam-results", "نتائج الامتحانات", "Exam results", "learn", "^/student/exam-results"),
                new("/school-channels", "قنوات المدرسة", "School channels", "channel", "^/school-channels")
            ]));
        groups.Add(new("عام", "General",
        [
            new("/account-profile/account-profile.html", "ملفي", "My profile", "profile", "^/account", "^/student-profile/"),
            new("/settings/settings.html", "الإعدادات", "Settings", "settings", "^/settings/")
        ]));
        return groups;
    }

    private static IReadOnlyList<NavGroup> Teacher() =>
    [
        new("مساحة عملك", "Your workspace",
        [
            new("/teacher-dashboard/teacher-dashboard.html", "نظرة عامة", "Overview", "home", @"^/teacher-dashboard/teacher-dashboard\.html$", "^/teacher-index"),
            new("/lesson-planner/lesson-planner.html", "إنشاء درس", "Create lesson", "planner", "^/lesson-planner", "^/teacher/lesson"),
            new("/channels/channels.html", "قنواتي", "My channels", "channel", "^/channel-workspace", "^/channels?/"),
            new("/school-channels", "قنوات المدارس", "School channels", "channel", "^/school-channels"),
            new("/teacher-studio/teacher-studio.html", "استوديو المعلم", "Teacher studio", "video", "^/teacher-studio/"),
            new("/lab/lab.html", "المختبر", "Lab", "lab", "^/(lab|car-lab)/"),
            new("/teacher/exams", "الامتحانات", "Exams", "award", "^/teacher/exams"),
            new("/teacher-dashboard/timetable", "جدولي", "My timetable", "planner", "^/teacher-dashboard/timetable")
        ]),
        new("المسار المهني", "Career",
        [
            new("/account-profile/account-profile.html", "ملفي", "My profile", "profile", "^/account"),
            new("/teacher-profile/teacher-profile.html", "ملفي المهني", "Professional portfolio", "profile", "^/teacher-profile/"),
            new("/jobs/jobs.html", "فرص التدريس", "Teaching opportunities", "jobs", "^/jobs"),
            new("/applications/applications.html", "طلباتي", "My applications", "jobs", "^/applications/"),
            new("/meetings", "الاجتماعات", "Meetings", "video", "^/meetings"),
            new("/account/teacher-invitations", "دعوات المدارس", "School invitations", "users", "^/account/teacher-invitations")
        ]),
        new("عام", "General",
        [
            new("/notifications/notifications.html", "الإشعارات", "Notifications", "bell", "^/notifications"),
            new("/settings/settings.html", "الإعدادات", "Settings", "settings", "^/settings/"),
            new("/pricing/pricing.html", "الخطط والاستخدام", "Plans & usage", "orbit", "^/pricing")
        ])
    ];

    private static IReadOnlyList<NavGroup> School(Guid? schoolId)
    {
        var general = new NavGroup("عام", "General",
        [
            new("/account-profile/account-profile.html", "ملف المدرسة", "School profile", "profile", "^/account"),
            new("/notifications/notifications.html", "الإشعارات", "Notifications", "bell", "^/notifications"),
            new("/settings/settings.html", "الإعدادات", "Settings", "settings", "^/settings/")
        ]);
        if (schoolId is not { } id)
            return [new("الإدارة الأكاديمية", "Academic management",
                [new("/school-dashboard/school-dashboard.html", "لوحة المدرسة", "School dashboard", "home", "^/school-(dashboard|management)/")]), general];
        var s = $"/schools/{id}";
        return
        [
            new("الإدارة الأكاديمية", "Academic management",
            [
                new($"/school-management/school-management.html?schoolId={id}", "لوحة الإدارة الأكاديمية", "Academic dashboard", "home", "^/school-(dashboard|management)/"),
                new($"{s}/academic-years", "السنوات الدراسية", "Academic years", "planner", "^/schools/[^/]+/academic-years"),
                new($"{s}/subjects", "المواد", "Subjects", "learn", "^/schools/[^/]+/subjects"),
                new($"{s}/exam-grades", "الامتحانات والدرجات", "Exams & grades", "award", "^/schools/[^/]+/exam-grades"),
                new($"{s}/promotions", "ترقية الطلاب", "Student promotions", "profile", "^/schools/[^/]+/promotions"),
                new($"{s}/academic-monitoring", "المتابعة الأكاديمية", "Academic monitoring", "learn", "^/schools/[^/]+/academic-monitoring"),
                new($"{s}/evaluations", "التقييمات", "Evaluations", "award", "^/schools/[^/]+/evaluations"),
                new($"/school-channels?schoolId={id}", "قنوات المدرسة", "School channels", "channel", "^/school-channels", "^/channel-workspace")
            ]),
            new("التوظيف", "Recruitment",
            [
                new($"{s}/opportunities", "الفرص الوظيفية", "Job opportunities", "jobs", "^/schools/[^/]+/opportunities", "^/jobs"),
                new($"/teacher-directory/teacher-directory.html?schoolId={id}", "اكتشاف المعلمين", "Teacher discovery", "profile", "^/teacher-directory/"),
                new($"/meetings?schoolId={id}", "المقابلات", "Interviews", "video", "^/meetings")
            ]),
            new("عام", "General",
            [
                .. general.Items,
                new($"{s}/subscription", "الخطط والاستخدام", "Plans & usage", "orbit", "^/schools/[^/]+/subscription", "^/pricing")
            ])
        ];
    }
}
