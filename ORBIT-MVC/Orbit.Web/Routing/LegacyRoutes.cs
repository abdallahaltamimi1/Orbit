namespace Orbit.Web.Routing;

/// <summary>
/// Keeps old addresses working (bookmarks, links in stored notifications, emails already sent).
/// A page visit (GET or HEAD) is redirected to the new address with the same query string.
/// A form that an old open tab still submits is not redirected, because a redirect can turn a POST into a GET:
/// only the path is renamed inside this request, so the body, the anti-forgery token and the method stay the same.
/// Sign-in and role checks are not affected: they run afterwards, on the new address.
/// </summary>
public static class LegacyRoutes
{
    /// <summary>Old page address to new page address.</summary>
    public static readonly IReadOnlyDictionary<string, string> Pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["/index.html"] = AppRoutes.Home,
        ["/home"] = AppRoutes.Home,
        ["/hompage/hompage.html"] = AppRoutes.Home,
        ["/about/about.html"] = AppRoutes.About,
        ["/contact/contact.html"] = AppRoutes.Contact,
        ["/pricing/pricing.html"] = AppRoutes.Pricing,
        ["/lessons/lessons.html"] = AppRoutes.Lessons,
        ["/class-details/class-details.html"] = AppRoutes.Lessons,
        ["/lesson/lesson.html"] = AppRoutes.Lesson,
        ["/lab/lab.html"] = AppRoutes.Lab,
        ["/lab/forces.html"] = AppRoutes.ForcesLab,
        ["/lab/simulations.html"] = AppRoutes.Simulations,
        ["/car-lab/car-lab.html"] = AppRoutes.CarLab,
        ["/shared/presentation-guide.html"] = AppRoutes.PresentationGuide,
        ["/palette-preview/index.html"] = "/design-system",
        ["/exchange/exchange.html"] = "/exchange",
        ["/channels"] = "/channel-workspace",
        ["/channels/channels.html"] = "/channel-workspace",
        ["/channel"] = "/channel-workspace",
        ["/channel/channel.html"] = "/channel-workspace",
        ["/jobs/jobs.html"] = AppRoutes.Jobs,

        ["/login"] = AppRoutes.Login,
        ["/login/login.html"] = AppRoutes.Login,
        ["/school-login/school-login.html"] = AppRoutes.SchoolLogin,
        ["/register"] = AppRoutes.Register,
        ["/registration/registration.html"] = AppRoutes.Register,
        ["/school-registration/school-registration.html"] = AppRoutes.SchoolRegister,
        ["/registration/complete"] = AppRoutes.RegistrationComplete,
        ["/access-denied"] = AppRoutes.AccessDenied,
        ["/account"] = AppRoutes.Profile,
        ["/account-profile/account-profile.html"] = AppRoutes.Profile,
        ["/student-profile/student-profile.html"] = AppRoutes.Profile,
        ["/settings/settings.html"] = AppRoutes.Settings,

        ["/notifications/notifications.html"] = AppRoutes.Notifications,
        ["/meetings/meeting.html"] = AppRoutes.MeetingDetails,
        ["/lesson-planner/lesson-planner.html"] = AppRoutes.LessonPlanner,
        ["/applications/applications.html"] = AppRoutes.Applications,

        ["/student-dashboard/student-dashboard.html"] = AppRoutes.StudentDashboard,
        ["/student-dashboard/timetable"] = AppRoutes.StudentTimetable,
        ["/achievements/achievements.html"] = AppRoutes.Achievements,
        ["/practice/practice.html"] = AppRoutes.Practice,
        ["/quiz/quiz.html"] = AppRoutes.Quiz,
        ["/result/result.html"] = AppRoutes.QuizResult,
        ["/school-tour/school-tour.html"] = AppRoutes.SchoolTour,

        ["/teacher-index.html"] = AppRoutes.TeacherDashboard,
        ["/teacher-dashboard/teacher-dashboard.html"] = AppRoutes.TeacherDashboard,
        ["/teacher-dashboard/timetable"] = AppRoutes.TeacherTimetable,
        ["/teacher-studio/teacher-studio.html"] = AppRoutes.TeacherStudio,
        ["/teacher-profile/teacher-profile.html"] = AppRoutes.TeacherProfile,
        ["/teacher-profile/cv"] = AppRoutes.TeacherCvFile,
        ["/teacher-profile/teaching-profile.html"] = AppRoutes.TeachingProfile,

        ["/school-dashboard/school-dashboard.html"] = AppRoutes.SchoolDashboard,
        ["/school-management/school-management.html"] = AppRoutes.SchoolManagement,
        ["/teacher-directory/teacher-directory.html"] = AppRoutes.SchoolTeachers,

        ["/admin"] = AppRoutes.AdminDashboard,
        ["/admin/admin.html"] = "/admin/school-reviews",
    };

    /// <summary>The only old addresses that accepted a form. Nothing else is rewritten for a POST.</summary>
    public static readonly IReadOnlyDictionary<string, string> Forms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["/login"] = AppRoutes.Login,
        ["/school-login/school-login.html"] = AppRoutes.SchoolLogin,
        ["/register"] = AppRoutes.Register,
        ["/registration/registration.html"] = AppRoutes.Register,
        ["/school-registration/school-registration.html"] = AppRoutes.SchoolRegister,
        ["/logout"] = AppRoutes.Logout,
    };

    /// <summary>Must run before routing, so that routing sees the new address.</summary>
    public static IApplicationBuilder UseLegacyRoutes(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        var request = context.Request;
        var path = request.Path.Value is { Length: > 1 } value ? value.TrimEnd('/') : "/";

        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
        {
            if (!Pages.TryGetValue(path, out var page)) return next(context);
            // Temporary (302) on purpose: a permanent redirect stays in the browser's memory even if the address changes again.
            context.Response.Redirect(request.PathBase + Target(path, page, request));
            return Task.CompletedTask;
        }

        if (HttpMethods.IsPost(request.Method) && Forms.TryGetValue(path, out var form)) request.Path = form;
        return next(context);
    });

    /// <summary>Old channel links named the channel in the query (?id=); the new address has it in the path.</summary>
    private static string Target(string oldPath, string newPath, HttpRequest request) =>
        SingleChannelPages.Contains(oldPath) && Guid.TryParse(request.Query["id"], out var channel)
            ? $"{newPath}/{channel}"
            : newPath + request.QueryString;

    private static readonly HashSet<string> SingleChannelPages = new(StringComparer.OrdinalIgnoreCase) { "/channel", "/channel/channel.html" };
}
