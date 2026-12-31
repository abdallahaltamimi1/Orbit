using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Orbit.Ai.Knowledge;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.Materials;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Ai.Video;
using Orbit.Web.Areas.Admin.Controllers;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Areas.Student.Controllers;
using Orbit.Web.Areas.Teacher.Controllers;
using Orbit.Web.Controllers;
using Orbit.Web.Models;
using Orbit.Web.Reports.Analysis;
using Orbit.Web.Reports.Analysis.Smart;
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
        CheckStageSix();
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
        CheckAiDependencies(allControllers);
        // The undesigned test pages answer 404 outside the environments they are for (ControllerBoundaryChecks calls them).
        var testPages = allControllers.Where(t => t.Name.EndsWith("TestController", StringComparison.Ordinal)).Select(t => t.Name).Order().ToList();
        Verify.That(testPages.SequenceEqual(["ReportsTestController", "StudentAiTutorTestController", "TeacherLessonTestController", "TeacherReportsTestController"]), $"the development test pages are the four known ones ({string.Join(", ", testPages)})");
    }

    /// <summary>
    /// Every controller that receives an AI service, with exactly the services it needs. A controller that is not listed must receive none, and a listed one no other:
    /// a new service here is a decision about access, so it needs its own review (docs/AI-CONTROLLER-SECURITY-REVIEW-2026-12-23.md).
    /// </summary>
    private static readonly Dictionary<Type, Type[]> AllowedAiServices = new()
    {
        // One instruction of the school's own manager as rules of a closed list; every name is hidden and nothing is stored before the manager accepts. Requested by the owner and reviewed 2026-12-30 (section 10).
        [typeof(Orbit.Web.Areas.School.Controllers.AcademicYearsController)] = [typeof(Orbit.Web.Ai.Scheduling.SchedulingAi)],
        [typeof(AdminAiController)] = [typeof(AiAdminAccess), typeof(AiFeatureService), typeof(AiHealthService), typeof(AiUsageReportService), typeof(AiQuotaService)],
        [typeof(AdminAiCurriculumController)] = [typeof(AiAdminAccess), typeof(AiCurriculumService), typeof(AiCurriculumExtractionService)],
        [typeof(AdminAiSourcesController)] = [typeof(AiAdminAccess), typeof(AiSourceAdminService), typeof(AiCurriculumService), typeof(AiIngestionOptions), typeof(AiUploadStorage), typeof(AiCurriculumExtractionService)],
        [typeof(AiChatController)] = [typeof(IAiPrincipalResolver), typeof(AiFeatureService), typeof(AiChatService), typeof(ChatConversationStore), typeof(IKnowledgeStore)],
        [typeof(AiJobsController)] = [typeof(AiJobService), typeof(AiFeatureGate)],   // owner-only jobs
        [typeof(LearningMaterialsController)] = [typeof(AiFeatureService), typeof(IAiPrincipalResolver), typeof(MaterialLibrary), typeof(MaterialQuestions)],   // materials of the reader's own school; approved by the owner on 2026-12-26
        [typeof(LessonPlansController)] = [typeof(LocalizedPreparationTemplates)],   // fills the official form of a manual plan, no AI
        [typeof(LessonVideosController)] = [typeof(VideoStorage), typeof(AiFeatureGate), typeof(VideoOptions)],   // owner-only streaming
        [typeof(PublicController)] = [typeof(AiFeatureService)],   // the feature switch only: whether the public lesson page names the assistant
        [typeof(RecruitmentController)] = [typeof(Orbit.Web.Ai.Recruitment.ApplicantAi)],   // cleaned records of the open applicants of the manager's own job; real applicants are read only by the local model; requested by the owner on 2026-12-29
        [typeof(ReportAssistantController)] = [typeof(ReportAssistant), typeof(IAiPrincipalResolver)],   // read-only questions about figures; approved by the owner on 2026-12-24
        [typeof(ReportsController)] = [typeof(ReportAnalysisService)],   // calculated figures; no model is connected
        [typeof(ReportsTestController)] = [typeof(ReportAnalysisService)],   // development only
        [typeof(SchoolAiKnowledgeController)] = [typeof(SchoolAiAccess), typeof(AiFeatureService), typeof(AiSourceAdminService), typeof(AiCurriculumService), typeof(AiIngestionOptions)],
        [typeof(SchoolMaterialsController)] = [typeof(SchoolAiAccess), typeof(AiFeatureService), typeof(AiSourceAdminService)],   // the manager's own school; approved by the owner on 2026-12-26
        [typeof(SmartReportsController)] = [typeof(SmartReports), typeof(IAiPrincipalResolver)],   // reports from calculated figures of the manager's own school; approved by the owner on 2026-12-28
        [typeof(TeacherSmartReportsController)] = [typeof(SmartReports), typeof(IAiPrincipalResolver)],   // the same about the teacher's own classes; requested by the owner on 2026-12-28 (section 8 of the review)
        [typeof(AdminSmartReportsController)] = [typeof(SmartReports), typeof(IAiPrincipalResolver)],   // the same about the platform, from the existing admin reports; requested by the owner on 2026-12-28
        // "From your teachers" beside a student's own lesson. Reads only what the student may open; reviewed 2026-12-28 (section 8 of the security review).
        [typeof(Orbit.Web.Controllers.LearningRecommendationsController)] = [typeof(AiFeatureService), typeof(Orbit.Web.Ai.IAiPrincipalResolver), typeof(Orbit.Web.Ai.StudentLearning.StudentAiLearningService)],
        [typeof(StudentAiLearningController)] = [typeof(AiFeatureService), typeof(IAiPrincipalResolver), typeof(StudentAiLearningService), typeof(AiCurriculumService)],
        [typeof(StudentAiQuizController)] = [typeof(AiFeatureService), typeof(IAiPrincipalResolver), typeof(StudentAiLearningService)],
        [typeof(StudentAiTutorController)] = [typeof(AiFeatureService), typeof(IAiPrincipalResolver), typeof(StudentAiLearningService), typeof(AiCurriculumService)],
        [typeof(StudentController)] = [typeof(AiFeatureService)],   // the feature switch only
        [typeof(TeacherAiStudioController)] = [typeof(TeacherStudioAccess), typeof(TeacherStudioService), typeof(TeacherLessonSharing), typeof(AiCurriculumService), typeof(TeacherStudioExport), typeof(LocalizedPreparationTemplates), typeof(LessonPreparationPagination)],
        [typeof(TeacherCvController)] = [typeof(Orbit.Web.Ai.Classroom.CvAssistant)],   // the teacher's own CV, after consent; approved by the owner on 2026-12-26
        [typeof(TeacherDashboardController)] = [typeof(AiFeatureService), typeof(IAiPrincipalResolver)],   // the feature switch and who is signed in
        [typeof(TeacherLessonPlanController)] = [typeof(TeacherStudioAccess), typeof(TeacherStudioService), typeof(LessonOutputService)],
        [typeof(TeacherLessonTestController)] = [typeof(TeacherStudioAccess), typeof(TeacherLessonCatalog), typeof(TeacherStudioService)],   // development only
        [typeof(TeacherLessonWorkspaceController)] = [typeof(TeacherStudioAccess), typeof(TeacherStudioService)],
        [typeof(TeacherLessonsController)] = [typeof(TeacherStudioAccess), typeof(TeacherStudioService), typeof(TeacherLessonCatalog), typeof(LocalizedPreparationTemplates), typeof(LessonOutputService)],
    };

    private static readonly string[] AiNamespaces = ["Orbit.Ai", "Orbit.Web.Ai", "Orbit.Web.Reports.Analysis"];
    private static bool IsAi(Type type) => type.Namespace is { } ns && AiNamespaces.Any(x => ns == x || ns.StartsWith(x + ".", StringComparison.Ordinal));

    /// <summary>The AI types a controller is given: by its constructor, by an action that asks for a service, and inside a wrapper such as IOptions&lt;T&gt;.</summary>
    internal static IReadOnlyList<Type> AiServicesOf(Type controller)
    {
        static IEnumerable<Type> Parts(Type type) => type.IsGenericType ? type.GetGenericArguments().SelectMany(Parts).Append(type) : [type];
        return controller.GetConstructors().SelectMany(c => c.GetParameters())
            .Concat(controller.GetMethods(BindingFlags.Public | BindingFlags.Instance).SelectMany(m => m.GetParameters()).Where(p => p.GetCustomAttributes<FromServicesAttribute>().Any()))
            .SelectMany(p => Parts(p.ParameterType)).Where(IsAi).Distinct().ToList();
    }

    private static void CheckAiDependencies(List<Type> controllers)
    {
        var wrong = new List<string>();
        foreach (var controller in controllers)
        {
            var (given, allowed) = (AiServicesOf(controller), AllowedAiServices.GetValueOrDefault(controller, []));
            wrong.AddRange(given.Except(allowed).Select(x => $"{controller.Name} receives {x.Name} without a review"));
            wrong.AddRange(allowed.Except(given).Select(x => $"{controller.Name} no longer needs {x.Name}"));
        }
        Verify.That(wrong.Count == 0, $"every controller receives exactly the AI services it was reviewed for ({AllowedAiServices.Count} controllers)" + (wrong.Count > 0 ? ": " + string.Join("; ", wrong) : ""));
        // The check must see each way a service can be given.
        Verify.That(AiServicesOf(typeof(WithConstructor)).Count == 1 && AiServicesOf(typeof(WithAction)).Count == 1 && AiServicesOf(typeof(WithOptions)).Count == 1 && AiServicesOf(typeof(ReportsController)).Count == 1 &&
            !IsAi(typeof(Orbit.Web.Reports.ReportService)), "the check sees AI services in constructors, in actions, inside options and in the report analysis");
    }

    private sealed class WithConstructor(Orbit.Web.Reports.Analysis.IReportExplainer explainer) : Controller { public object Used => explainer; }
    private sealed class WithAction : Controller { public IActionResult Open([FromServices] AiFeatureService features) => Ok(features); }
    private sealed class WithOptions(Microsoft.Extensions.Options.IOptions<Orbit.Web.Reports.Analysis.ReportAnalysisOptions> options) : Controller { public object Used => options; }

    private static void CheckNavigation()
    {
        Verify.Section("Admin AI: only the Admin sidebar links to the AI pages");
        foreach (var role in new[] { "student", "teacher", "school" })
        {
            var (_, groups) = WorkspaceNavigation.For(role, Guid.NewGuid());
            Verify.That(!groups.SelectMany(g => g.Items).Any(i => i.Href.Contains("/admin/ai") || i.Key.Contains("AdminAi")), $"the {role} sidebar has no AI management link");
            Verify.That(!groups.SelectMany(g => g.Items).Any(i => i.Href.Contains("/ai/")), $"the {role} sidebar has no school AI link while the school workspace is off");
        }
        var (_, schoolOn) = WorkspaceNavigation.For("school", Guid.NewGuid(), schoolAiEnabled: true);
        Verify.That(schoolOn.SelectMany(g => g.Items).Count(i => i.Href.EndsWith("/ai/knowledge")) == 1, "the school sidebar links to the knowledge base once the workspace is on");
        var (_, teacherOn) = WorkspaceNavigation.For("teacher", null, teacherAiEnabled: true);
        var teacherItems = teacherOn.SelectMany(g => g.Items).ToList();
        var teacherLinks = teacherItems.Select(i => i.Href).ToHashSet();
        Verify.That(teacherLinks.Contains("/teacher/lesson-workspace") &&
            !teacherLinks.Contains("/teacher/lessons") && !teacherLinks.Contains("/lesson-planner"),
            "the teacher sidebar has one Lessons entry for both workflows");
        Verify.That(teacherLinks.Contains("/teacher/channels") && teacherLinks.Contains("/school-announcements") &&
            !teacherLinks.Contains("/channel-workspace") && !teacherLinks.Contains("/school-channels"),
            "the teacher sidebar has one Educational Channels entry (school and independent) and school announcements; resources are reached from Lessons");
        Verify.That(!teacherLinks.Contains("/teacher/ai-studio") &&
            !teacherLinks.Contains("/teacher/studio"),
            "the teacher sidebar omits redundant studio links");
        Verify.That(teacherItems.Count(i => i.Href.StartsWith("/meetings", StringComparison.Ordinal)) == 1 &&
            teacherItems.Any(i => i.Href == "/meetings/learning" && i.Key == "Nav.Meetings") && !teacherItems.Any(i => i.Key == "Nav.Interviews"),
            "the teacher sidebar has one Meetings entry for educational meetings and recruitment interviews (owner decision 2026-12-25, Batch 6)");
        foreach (var role in new[] { "student", "teacher", "admin" })
        {
            var (_, groups) = WorkspaceNavigation.For(role, Guid.NewGuid(), schoolAiEnabled: true);
            Verify.That(!groups.SelectMany(g => g.Items).Any(i => i.Href.EndsWith("/ai/knowledge")), $"the {role} sidebar never gets the school knowledge link");
        }
        var (_, adminGroups) = WorkspaceNavigation.For("admin", null);
        Verify.That(adminGroups.SelectMany(g => g.Items).Any(i => i.Href == "/admin/ai"), "the admin sidebar links to /admin/ai");

        // An icon name the sidebar does not know silently falls back to the "home" icon, so check the AI links use real ones.
        var railView = File.ReadAllText(Path.Combine(FindFolder("Orbit.Web", "Views", "Shared", "Components", "WorkspaceRail"), "Default.cshtml"));
        var supportedIcons = Regex.Matches(railView, "\\[\"([a-z]+)\"\\] = \"<").Select(m => m.Groups[1].Value).ToHashSet();
        var (_, schoolOnGroups) = WorkspaceNavigation.For("school", Guid.NewGuid(), schoolAiEnabled: true);
        var aiLinks = adminGroups.Concat(schoolOnGroups).SelectMany(g => g.Items).Where(i => i.Href.Contains("/ai")).ToList();
        // The school's knowledge base and learning materials share one page and one link, which stays marked on both addresses.
        Verify.That(aiLinks.Select(i => i.Key).SequenceEqual(["Nav.AdminAi", "Nav.SchoolAiKnowledge"]) && aiLinks.All(i => supportedIcons.Contains(i.Icon)),
            "the sidebar has exactly the Admin AI link and the shared school knowledge and materials link, with icons it supports");
    }

    /// <summary>The report, assistant, tutor and lesson scripts of stage 6: their texts exist in both languages, and every page asks for its own role's assistant.</summary>
    private static void CheckStageSix()
    {
        Verify.Section("Stage 6 pages: texts, navigation and assistant keys");
        using var provider = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        var localizer = provider.GetRequiredService<IStringLocalizer<StageSixResource>>();
        var scripts = string.Join('\n', Directory.GetFiles(FindFolder("Orbit.Web", "wwwroot", "shared", "stage-six"), "*.js").Select(File.ReadAllText));
        var used = Regex.Matches(scripts, "\\bt\\.([A-Z][A-Za-z]+)").Select(m => m.Groups[1].Value).ToHashSet();
        Dictionary<string, string> Texts(string culture)
        {
            var before = System.Globalization.CultureInfo.CurrentUICulture;
            try { System.Globalization.CultureInfo.CurrentUICulture = new(culture); return localizer.GetAllStrings(true).ToDictionary(x => x.Name, x => x.Value); }
            finally { System.Globalization.CultureInfo.CurrentUICulture = before; }
        }
        var (ar, en) = (Texts("ar"), Texts("en"));
        Verify.That(used.Count > 60 && used.Except(ar.Keys).Union(used.Except(en.Keys)).ToList() is { Count: 0 }, "every text the scripts use exists in Arabic and English: " + string.Join(", ", used.Except(ar.Keys).Union(used.Except(en.Keys))));
        Verify.That(ar["Library"] == "التقارير" && en["Library"] == "Reports" && ar.Keys.ToHashSet().SetEquals(en.Keys), "both languages have the same keys and their own words");
        foreach (var (role, home, key) in new[] { ("school", "/reports", "Nav.Reports"), ("teacher", "/teacher/reports", "Nav.Reports"), ("admin", "/admin/reports", "Nav.AdminReports") })
        {
            var links = WorkspaceNavigation.For(role, Guid.NewGuid()).Groups.SelectMany(g => g.Items).Where(i => i.Key == key).ToList();
            Verify.That(links.Count == 1 && links[0].Href.Split('?')[0] == home && WorkspaceNavigation.Current(WorkspaceNavigation.For(role, Guid.NewGuid()).Groups, home + "/students")?.Key == key, $"the {role} sidebar has one link to its own reports, marked on a report too");
        }
        var school = Guid.NewGuid();
        var (schoolHome, schoolGroups) = WorkspaceNavigation.For("school", school);
        Verify.That(WorkspaceNavigation.HomeForRole("school") == "/school/management" && schoolHome == $"/school/management?schoolId={school}" &&
            schoolGroups.SelectMany(g => g.Items).Single(i => i.Key == "Nav.AcademicDashboard").Href == schoolHome, "a school manager signs in to the academic dashboard, and the sidebar opens the same page");
        Verify.That(WorkspaceNavigation.For("school", null).Home == "/school/dashboard", "without an approved school there is only the registration page");
        Verify.That(!WorkspaceNavigation.For("student", null).Groups.SelectMany(g => g.Items).Any(i => i.Key == "Nav.Reports"), "a student has no report page in the sidebar");
        var web = FindFolder("Orbit.Web");
        var pages = new[] { "Views", "Areas" }.SelectMany(f => Directory.GetFiles(Path.Combine(web, f), "*.cshtml", SearchOption.AllDirectories))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "new Orbit\\.Web\\.Models\\.AssistantContext\\(\"([a-z-]+)\"").Select(m => m.Groups[1].Value)).ToList();
        Verify.That(pages.Distinct().Count() == 17 && pages.All(p => Enum.GetValues<Orbit.Web.Reports.ReportAudience>().Count(a => Orbit.Web.Reports.Analysis.AssistantPages.Find(p, a) is not null) == 1),
            "each of the 17 kinds of page beside the reports and Academic Monitoring uses an existing assistant key of one role");
        Verify.That(!File.Exists(Path.Combine(web, "wwwroot", "shared", "stage-six", "assistant.js")) && !scripts.Contains("/assistant/ask"), "there is one assistant: the separate one of the report pages is gone");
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
