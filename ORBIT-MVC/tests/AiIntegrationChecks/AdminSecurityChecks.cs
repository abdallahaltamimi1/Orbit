using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Areas.Admin.Controllers;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Controllers;
using Orbit.Web.Models;
using Orbit.Web.Resources;

/// <summary>
/// Structural security and localization checks that need no database: who can reach the admin AI pages, that no other
/// controller can reach the AI engine, that only the Admin sidebar links to them, and that every text key exists.
/// </summary>
internal static class AdminSecurityChecks
{
    public static Task RunAsync()
    {
        CheckControllers();
        SchoolWorkspaceSecurity.CheckController();
        ChatSecurity.CheckController();
        CheckNavigation();
        CheckTexts();
        return Task.CompletedTask;
    }

    private static void CheckControllers()
    {
        Verify.Section("Admin AI: controllers are admin-only and nobody else can reach the AI engine");
        var assembly = typeof(AdminAiControllerBase).Assembly;
        var allControllers = assembly.GetTypes().Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t)).ToList();
        var aiControllers = allControllers.Where(t => typeof(AdminAiControllerBase).IsAssignableFrom(t)).ToList();
        Verify.That(aiControllers.Count == 3, $"there are three Admin AI controllers ({aiControllers.Count} found)");

        foreach (var controller in aiControllers)
        {
            var authorize = controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToList();
            Verify.That(authorize.Any(a => a.Roles == "Admin"), $"{controller.Name}: [Authorize(Roles = \"Admin\")]");
            Verify.That(controller.GetCustomAttributes<AutoValidateAntiforgeryTokenAttribute>(inherit: true).Any(), $"{controller.Name}: anti-forgery validation on every unsafe request");
            Verify.That(controller.GetCustomAttributes<AreaAttribute>(inherit: true).Any(a => a.RouteValue == "Admin"), $"{controller.Name}: lives in the Admin area");
            Verify.That(controller.GetCustomAttributes<RouteAttribute>().Any(r => r.Template.StartsWith("admin/ai")), $"{controller.Name}: routes sit under /admin/ai");
            Verify.That(!controller.GetCustomAttributes<AllowAnonymousAttribute>(inherit: true).Any() &&
                        !controller.GetMethods().Any(m => m.GetCustomAttributes<AllowAnonymousAttribute>().Any()), $"{controller.Name}: nothing is anonymous");

            var actions = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => typeof(Task<IActionResult>).IsAssignableFrom(m.ReturnType)).ToList();
            Verify.That(actions.Count > 0 && actions.All(a => a.GetCustomAttributes<HttpMethodAttribute>().Any()), $"{controller.Name}: every action names its HTTP verb ({actions.Count} actions)");
            // Anything that changes data must be a POST (never a GET that a link or image could trigger).
            var changing = new[] { "Set", "Save", "Delete", "Add", "Create", "Edit", "Approve", "Reject", "Revoke", "Restore", "Retire" };
            Verify.That(actions.Where(a => changing.Any(prefix => a.Name.StartsWith(prefix)))
                .All(a => a.GetCustomAttributes<HttpPostAttribute>().Any() && !a.GetCustomAttributes<HttpGetAttribute>().Any()), $"{controller.Name}: every changing action is POST only");
        }

        // Student learning is an explicitly gated, student-only route. Other controllers must not acquire AI services.
        var studentLearning = typeof(StudentAiLearningController);
        Verify.That(studentLearning.GetCustomAttributes<AuthorizeAttribute>(true).Any(a => a.Roles == "Student") &&
            studentLearning.GetCustomAttributes<AutoValidateAntiforgeryTokenAttribute>(true).Any() &&
            studentLearning.GetCustomAttributes<RouteAttribute>().Any(r => r.Template == "student/ai-learning"),
            "student learning is student-only, antiforgery protected and isolated under its own route");
        var generatedActions = new[] { "Explain", "FollowUp", "Practice", "Simpler", "Complete", "Lesson", "SceneSimpler", "SceneAsk" };
        Verify.That(generatedActions.All(name => studentLearning.GetMethod(name)!
            .GetCustomAttributes<EnableRateLimitingAttribute>().Any(a => a.PolicyName == "ai-chat")) &&
            !studentLearning.GetCustomAttributes<EnableRateLimitingAttribute>().Any(),
            "model-generating actions keep the per-user rate limit without counting page reads and practice answers");
        var studentQuiz = typeof(Orbit.Web.Controllers.StudentAiQuizController);
        var quizActions = studentQuiz.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Verify.That(studentQuiz.GetCustomAttributes<AuthorizeAttribute>(true).Any(a => a.Roles == "Student") &&
            studentQuiz.GetCustomAttributes<AutoValidateAntiforgeryTokenAttribute>(true).Any() &&
            studentQuiz.GetCustomAttributes<RouteAttribute>().Any(r => r.Template == "student/ai-learning/{id:guid}/quiz") &&
            quizActions.Where(m => m.Name is "Start" or "Submit").All(m => m.GetCustomAttributes<HttpPostAttribute>().Any()) &&
            studentQuiz.GetConstructors().Single().GetParameters().Select(p => p.ParameterType)
                .SequenceEqual([typeof(AiFeatureService), typeof(Orbit.Web.Ai.IAiPrincipalResolver), typeof(Orbit.Web.Ai.StudentLearning.StudentAiLearningService),
                    typeof(Microsoft.Extensions.Configuration.IConfiguration)]),
            "student quizzes are off unless configured (IConfiguration reads only the switch), and are student-only, antiforgery protected, POST for changes, and use only the gated learning service (no model calls)");
        var teacherStudio = typeof(TeacherAiStudioController);
        Verify.That(teacherStudio.GetCustomAttributes<AuthorizeAttribute>(true).Any(a => a.Roles == "Teacher") &&
            teacherStudio.GetCustomAttributes<AutoValidateAntiforgeryTokenAttribute>(true).Any() &&
            teacherStudio.GetCustomAttributes<RouteAttribute>().Any(r => r.Template == "teacher/ai-studio") &&
            new[] { "Generate", "Regenerate", "Prepare", "GenerateAssessment" }.All(name => teacherStudio.GetMethod(name)!
                .GetCustomAttributes<EnableRateLimitingAttribute>().Any(a => a.PolicyName == "ai-chat")),
            "teacher AI is teacher-only, antiforgery protected and rate limited on model operations");
        var lessonWorkspace = typeof(Orbit.Web.Controllers.TeacherLessonWorkspaceController);
        var workspaceActions = lessonWorkspace.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Verify.That(lessonWorkspace.GetCustomAttributes<AuthorizeAttribute>(true).Any(a => a.Roles == "Teacher") &&
            lessonWorkspace.GetCustomAttributes<RouteAttribute>().Any(r => r.Template == "teacher/lesson-workspace") &&
            workspaceActions.Length == 3 && workspaceActions.All(m => m.GetCustomAttributes<HttpGetAttribute>().Any()) &&
            lessonWorkspace.GetConstructors().Single().GetParameters().Select(p => p.ParameterType)
                .SequenceEqual([typeof(TeacherStudioAccess), typeof(TeacherStudioService)]),
            "teacher lesson workspace is teacher-only, read-only and uses the gated studio services");
        var resourceDependencies = typeof(Orbit.Web.Areas.Teacher.Controllers.TeacherDashboardController)
            .GetConstructors().SelectMany(c => c.GetParameters())
            .Where(p => p.ParameterType.Namespace?.StartsWith("Orbit.Web.Ai") == true).Select(p => p.ParameterType).ToList();
        Verify.That(resourceDependencies.SequenceEqual([typeof(AiFeatureService), typeof(Orbit.Web.Ai.IAiPrincipalResolver)]),
            "My Resources reads the feature switch and server identity but cannot call the AI engine");
        var leaking = allControllers.Where(t => !aiControllers.Contains(t) && t != typeof(SchoolAiKnowledgeController) &&
            t != typeof(AiChatController) && t != studentLearning && t != studentQuiz && t != teacherStudio &&
            t != typeof(Orbit.Web.Controllers.TeacherLessonsController) && // Create Lesson pages: same TeacherStudioService, feature gate and server identity as the studio.
            t != lessonWorkspace && // Read-only lists: TeacherStudioAccess gate and TeacherStudioService owner/school filter.
            t != typeof(Orbit.Web.Areas.Teacher.Controllers.TeacherDashboardController) && // My Resources reads the AI feature switch only.
            t != typeof(Orbit.Web.Areas.Student.Controllers.StudentController) &&
            t != typeof(Orbit.Web.Controllers.AiJobsController) && // AI Job service: AI gate, teacher/student roles, owner-only jobs (AiJobChecks).
            t != typeof(Orbit.Web.Controllers.LessonVideosController)) // Lesson videos: AI and video gates, owner-only streaming (VideoChecks).
            .Where(t => t.GetConstructors().SelectMany(c => c.GetParameters()).Any(p =>
                p.ParameterType.Namespace is { } ns && (ns.StartsWith("Orbit.Web.Ai") || ns.StartsWith("Orbit.Ai"))))
            .Select(t => t.Name).ToList();
        Verify.That(leaking.Count == 0, "no other controller depends on the AI engine or its services" + (leaking.Count > 0 ? ": " + string.Join(", ", leaking) : ""));
    }

    private static void CheckNavigation()
    {
        Verify.Section("Admin AI: only the Admin sidebar links to the AI pages");
        foreach (var role in new[] { "student", "teacher", "school" })
        {
            var (_, groups) = WorkspaceNavigation.For(role, Guid.NewGuid(), enrolled: true);
            Verify.That(!groups.SelectMany(g => g.Items).Any(i => i.Href.Contains("/admin/ai") || i.Key.Contains("AdminAi")), $"the {role} sidebar has no AI management link");
            Verify.That(!groups.SelectMany(g => g.Items).Any(i => i.Href.Contains("/ai/")), $"the {role} sidebar has no school AI link while the school workspace is off");
        }
        var (_, schoolOn) = WorkspaceNavigation.For("school", Guid.NewGuid(), enrolled: false, schoolAiEnabled: true);
        Verify.That(schoolOn.SelectMany(g => g.Items).Count(i => i.Href.EndsWith("/ai/knowledge")) == 1, "the school sidebar links to the knowledge base once the workspace is on");
        var (_, teacherOn) = WorkspaceNavigation.For("teacher", null, enrolled: false, teacherAiEnabled: true);
        var teacherItems = teacherOn.SelectMany(g => g.Items).ToList();
        var teacherLinks = teacherItems.Select(i => i.Href).ToHashSet();
        Verify.That(teacherLinks.Contains("/teacher/lesson-workspace") &&
            !teacherLinks.Contains("/teacher/lessons") && !teacherLinks.Contains("/lesson-planner/lesson-planner.html"),
            "the teacher sidebar has one Lessons entry for both workflows");
        Verify.That(teacherLinks.Contains("/teacher/channels") && teacherLinks.Contains("/school-announcements") &&
            !teacherLinks.Contains("/channels/channels.html") && !teacherLinks.Contains("/school-channels"),
            "the teacher sidebar has one Educational Channels entry (school and independent) and school announcements; resources are reached from Lessons");
        Verify.That(!teacherLinks.Contains("/teacher/ai-studio") &&
            !teacherLinks.Contains("/teacher-studio/teacher-studio.html"),
            "the teacher sidebar omits redundant studio links");
        Verify.That(teacherItems.Count(i => i.Href == "/meetings") == 1 &&
            teacherItems.Any(i => i.Href == "/meetings" && i.Key == "Nav.Interviews") &&
            teacherItems.Count(i => i.Href == "/meetings/learning") == 1 &&
            teacherItems.Any(i => i.Href == "/meetings/learning" && i.Key == "Nav.Meetings"),
            "the teacher sidebar links once each to recruitment interviews and educational meetings");
        foreach (var role in new[] { "student", "teacher", "admin" })
        {
            var (_, groups) = WorkspaceNavigation.For(role, Guid.NewGuid(), enrolled: true, schoolAiEnabled: true);
            Verify.That(!groups.SelectMany(g => g.Items).Any(i => i.Href.EndsWith("/ai/knowledge")), $"the {role} sidebar never gets the school knowledge link");
        }
        var (_, adminGroups) = WorkspaceNavigation.For("admin", null, enrolled: false);
        Verify.That(adminGroups.SelectMany(g => g.Items).Any(i => i.Href == "/admin/ai"), "the admin sidebar links to /admin/ai");

        // An icon name the sidebar does not know silently falls back to the "home" icon, so check the AI links use real ones.
        var railView = File.ReadAllText(Path.Combine(FindFolder("Orbit.Web", "Views", "Shared", "Components", "WorkspaceRail"), "Default.cshtml"));
        var supportedIcons = Regex.Matches(railView, "\\[\"([a-z]+)\"\\] = \"<").Select(m => m.Groups[1].Value).ToHashSet();
        var (_, schoolOnGroups) = WorkspaceNavigation.For("school", Guid.NewGuid(), enrolled: false, schoolAiEnabled: true);
        var aiLinks = adminGroups.Concat(schoolOnGroups).SelectMany(g => g.Items).Where(i => i.Href.Contains("/ai")).ToList();
        Verify.That(aiLinks.Count == 2 && aiLinks.All(i => supportedIcons.Contains(i.Icon)),
            "the Admin AI and School knowledge sidebar links use icons the sidebar supports");
    }

    /// <summary>Views use a few keys built at run time (for example Feature.{name}); the contract test only sees literal keys, so check these here.</summary>
    private static void CheckTexts()
    {
        Verify.Section("Admin AI: every text key exists in Arabic and English");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        using var provider = services.BuildServiceProvider();
        var localizer = provider.GetRequiredService<IStringLocalizer<AiAdminResource>>();

        var keys = new List<string>();
        keys.AddRange(Enum.GetNames<AiFeature>().SelectMany(f => new[] { $"Feature.{f}", $"Feature.{f}.Hint" }));
        keys.AddRange(new[] { "Student", "Teacher", "SchoolAdmin", "PlatformAdmin" }.Select(r => $"Role.{r}"));
        keys.AddRange(new[] { "Any", "Free", "Pro" }.Select(p => $"Plan.{p}"));
        keys.AddRange(new[] { "Day", "Month" }.Select(p => $"Period.{p}"));
        keys.AddRange(new[] { "Country", "Curriculum", "Edition", "Grade", "Subject", "Unit", "Lesson" }.SelectMany(k => new[] { $"Kind.{k}", $"Curriculum.Add{k}" }));
        keys.Add("Details.Original");
        keys.AddRange(new[] { "Curriculum", "TeacherOnly" }.Select(s => $"Scope.{s}"));
        keys.AddRange(new[] { "Pending", "Approved", "Rejected" }.Select(s => $"Version.{s}"));
        keys.AddRange(new[] { "Jobs.Retry", "Jobs.Retried" });
        keys.AddRange(new[] { "Queued", "Running", "Succeeded", "Failed" }.Select(s => $"Jobs.Status.{s}"));
        keys.AddRange(new[] { "ar", "en" }.Select(l => $"Lang.{l}"));
        keys.Add("Error.Generic");

        // Every "Error.…" key a service can return, found by reading the service source files.
        var adminFolder = FindFolder("Orbit.Web", "Ai", "Admin");
        foreach (var file in Directory.GetFiles(adminFolder, "*.cs"))
            keys.AddRange(Regex.Matches(File.ReadAllText(file), "\"(Error\\.[A-Za-z.]+)\"").Select(m => m.Groups[1].Value));
        keys = keys.Distinct().ToList();

        foreach (var culture in new[] { "ar", "en" })
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            var missing = keys.Where(key => localizer[key].ResourceNotFound).ToList();
            Verify.That(missing.Count == 0, $"{keys.Count} run-time keys all exist for '{culture}'" + (missing.Count > 0 ? ": missing " + string.Join(", ", missing) : ""));
        }
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        SchoolWorkspaceSecurity.CheckTexts(provider);
        ChatSecurity.CheckTexts(provider);
        CheckTeacherStudioTexts(provider);
    }

    private static void CheckTeacherStudioTexts(IServiceProvider provider)
    {
        Verify.Section("Teacher AI Studio: Arabic and English localization");
        var localizer = provider.GetRequiredService<IStringLocalizer<TeacherAiResource>>();
        var viewFolder = FindFolder("Orbit.Web", "Views", "TeacherAiStudio");
        var keys = Directory.GetFiles(viewFolder, "*.cshtml")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), "L\\[\\\"([A-Za-z.]+)\\\"\\]")
                .Select(match => match.Groups[1].Value)).ToHashSet();
        keys.UnionWith(new[] { "Create", "Prepare", "Status.Invalid", "Status.InvalidCurriculum",
            "Status.Limit", "Status.NoRelevantSources", "Status.ProviderUnavailable", "Status.Timeout",
            "Status.Cancelled", "Status.ModelMissing", "Status.Rejected", "Status.Error",
            "Status.SubscriptionClosed", "Status.Busy", "Status.InvalidOrBusy", "Status.SourcesChanged",
            "Status.NoSources", "Status.QuotaClosed", "Status.InvalidModelOutput" });
        foreach (var culture in new[] { "ar", "en" })
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            var missing = keys.Where(key => localizer[key].ResourceNotFound).ToList();
            Verify.That(missing.Count == 0, $"{keys.Count} teacher studio keys exist for '{culture}'" +
                (missing.Count > 0 ? ": " + string.Join(", ", missing) : ""));
        }
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }

    /// <summary>Walks up from the test's output folder until it finds the repository folder that holds the given path.</summary>
    private static string FindFolder(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException(string.Join("/", parts));
    }
}
