using System.Text.Json;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Models;
using Orbit.Web.Reports;
using Orbit.Web.TagHelpers;
using Evaluations = Orbit.Web.Areas.School.Models.SchoolEvaluations;
using Promotions = Orbit.Web.Areas.School.Models.StudentPromotions;
using static TeacherStudioChecks;

/// <summary>Student promotion, the shared back button, Academic Monitoring with its tabs, and the direct way into a channel. The pages are also written out as HTML.</summary>
internal static partial class ReportFigureChecks
{
    private static async Task MonitoringPagesAsync(TestWorld world, bool classroomOnly = false, bool studentOnly = false)
    {
        await using var pages = TestWorld.BuildServices(true, VisualStudioSettings().Concat(FakePayPal).ToDictionary(x => x.Key, x => x.Value), s =>
        {
            var source = new DiagnosticListener("checks");
            s.AddSingleton(source).AddSingleton<DiagnosticSource>(source);
            s.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(p => p.GetRequiredService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>());
            s.AddOrbitReports();
            s.AddIdentityCore<OrbitUser>().AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<OrbitIdentityContext>();
            s.AddMemoryCache().AddScoped<AccountMail>().AddSingleton<ISecurityMail, SilentMail>();
            s.AddScoped<StudentPromotionPlan>().AddScoped<SchoolChannelAccess>().AddScoped<ExamGradeQueries>().AddScoped<LearningMeetingAccess>().AddScoped<NotificationWriter>().AddScoped<NotificationReader>();
            s.AddScoped<ChannelReadAccess>().AddScoped<ClassroomPublisher>().AddScoped<LearningRecommendations>().AddSingleton<VideoFiles>().AddScoped<ChannelVideos>().AddScoped<IContentMeaning, WordMeaning>();
            s.AddControllersWithViews().AddViewLocalization().AddApplicationPart(typeof(AcademicMonitoringController).Assembly);
            s.AddSingleton(ApplicationRoutes());
        });
        async Task<IActionResult> Call<T>(string user, string role, Func<T, Task<IActionResult>> work, string query = "") where T : Controller => await Run(pages, async s =>
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en");
            var controller = ActivatorUtilities.CreateInstance<T>(s);
            var http = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], role) };
            http.Request.QueryString = new QueryString(query);
            controller.ControllerContext = new ControllerContext { HttpContext = http };
            return await work(controller);
        });
        // The page itself, without the frame around it.
        async Task<string> Html(IActionResult result, string path, string user = "manager", string role = "School", string address = "/", string referer = "", string language = "en") => await Run(pages, async s =>
        {
            CultureInfo.CurrentUICulture = new CultureInfo(language);
            var http = new DefaultHttpContext { RequestServices = s, User = TestWorld.SignedIn(Users[user], role) };
            http.Request.Scheme = "https"; http.Request.Host = new HostString("orbit.test"); http.Request.Headers.Referer = referer;
            http.Request.Path = address.Split('?')[0]; http.Request.QueryString = new QueryString(address.Contains('?') ? address[address.IndexOf('?')..] : "");
            // Links in the views are built from the routes, so the request has to look routed.
            http.SetEndpoint(new Endpoint(null, EndpointMetadataCollection.Empty, "checks"));
            var data = new ViewDataDictionary(s.GetRequiredService<IModelMetadataProvider>(), new ModelStateDictionary()) { Model = ((ViewResult)result).Model };
            if (((ViewResult)result).ViewData is { } bag) foreach (var pair in bag) data[pair.Key] = pair.Value;
            await using var writer = new StringWriter();
            // An area page finds its own partial views by the area and controller of the address.
            var place = path.Split('/');
            var route = new RouteData(path.StartsWith("/Areas/", StringComparison.Ordinal) ? new RouteValueDictionary { ["area"] = place[2], ["controller"] = place[4], ["schoolId"] = Id["school"].ToString() } : new RouteValueDictionary { ["controller"] = place[2] });
            var view = new ViewContext(new ActionContext(http, route, new ActionDescriptor { RouteValues = route.Values.ToDictionary(x => x.Key, x => (string?)x.Value?.ToString()) }), new NoView(), data, s.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(http), writer, new HtmlHelperOptions());
            var page = s.GetRequiredService<IRazorPageFactoryProvider>().CreateFactory(path).RazorPageFactory!();
            page.ViewContext = view;
            s.GetRequiredService<IRazorPageActivator>().Activate(page, view);
            await page.ExecuteAsync();
            // What the page tells the ORBIT assistant is not markup, so it is added at the end.
            var assistant = Orbit.Web.Models.AssistantContext.Of(http);
            return WebUtility.HtmlDecode(writer.ToString()) + (assistant is null ? "" : JsonSerializer.Serialize(assistant, JsonSerializerOptions.Web));
        });

        if (studentOnly) { await StudentWorkspaceAsync(pages, Html); return; }
        if (classroomOnly) { await ClassroomAsync(pages, Html); return; }
        await PromotionAsync(Call<StudentPromotionsController>, Html, world);
        BackButton();
        await MonitoringTabsAsync(Call<AcademicMonitoringController>, Call<SchoolEvaluationsController>, Html, world);
        await YearWorkspaceAsync(pages, Html);
        await SharedPagesAsync(pages, Html, world);
        await ChannelsAsync(Call<SchoolChannelsController>, Call<ChannelWorkspaceController>, Html);
        await TimetableAsync(pages, Html);
        await CreateLessonPageAsync(Html);
        await MeetingsAsync(pages, Html);
        await PortfolioAsync(pages, Html);
        HostedTrial();
        await HostedTextbookPagesAsync(Html);
        await StudentWorkspaceAsync(pages, Html);
    }

    /// <summary>The routes of the application itself, so a page rendered here links to the same addresses as on the site.</summary>
    private static Microsoft.AspNetCore.Routing.EndpointDataSource ApplicationRoutes()
    {
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        builder.Services.AddControllersWithViews().AddApplicationPart(typeof(Orbit.Web.Controllers.AccountController).Assembly);
        var app = builder.Build();
        Microsoft.AspNetCore.Builder.ControllerEndpointRouteBuilderExtensions.MapControllers(app);
        return new Microsoft.AspNetCore.Routing.CompositeEndpointDataSource(((Microsoft.AspNetCore.Routing.IEndpointRouteBuilder)app).DataSources);
    }

    /// <summary>Sends nothing: the checks must not reach a mail server.</summary>
    internal sealed class SilentMail : ISecurityMail
    {
        public bool Available => false;
        public string Page(string path) => path;
        public string Link(string path, Guid id, string token) => path;
        public Task SendAsync(string recipient, string subject, string body, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class NoView : IView
    {
        public string Path => "";
        public Task RenderAsync(ViewContext context) => Task.CompletedTask;
    }

    private delegate Task<IActionResult> Caller<T>(string user, string role, Func<T, Task<IActionResult>> work, string query = "");
    private delegate Task<string> Renderer(IActionResult result, string path, string user = "manager", string role = "School", string address = "/", string referer = "", string language = "en");

    private static async Task PromotionAsync(Caller<StudentPromotionsController> call, Renderer html, TestWorld world)
    {
        Verify.Section("Student promotion: suggestions, missing destinations, choices kept, nothing done silently");
        const string view = "/Areas/School/Views/StudentPromotions/Index.cshtml";
        async Task<string> Stored() => await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            return $"{await db.Set<PromotionDecision>().CountAsync()} {await db.Set<PromotionBatch>().CountAsync()} {await db.Set<StudentEnrollment>().CountAsync()} {await db.Set<EnrollmentPlacement>().CountAsync()} {await db.Set<Grade>().CountAsync()} {await db.Set<Section>().CountAsync()} " +
                string.Join(",", await db.Set<AcademicYear>().OrderBy(y => y.Id).Select(y => y.Status).ToListAsync());
        });
        async Task<Promotions.Overview> Open(Guid? section = null) => (Promotions.Overview)((ViewResult)await call("manager", "School", c => c.Index(Id["school"], null, null, section, 1, 1, default))).Model!;
        var before = await Stored();
        var empty = await Open();
        Verify.That(empty.Target?.Id == Id["Y3"] && empty.Source?.Id == Id["Y2"], "the active year and the only coming year are already chosen");
        Same("missing destinations are named", string.Join("; ", empty.Gaps.Select(g => $"{g.Kind} {g.Grade} {g.NextGrade}")), "Section Grade 9 Grade 10; Grade Grade 10 ");
        Verify.That(empty.Suggestions[Id["a1-Y2"]] is { Outcome: "Promote", PromoteTo: null } hint && hint.NextGradeId == Id["G10"], "the next grade is known also before it has a section");
        var text = await html(new ViewResult { ViewData = Model(empty) }, view);
        Verify.That(text.Contains("/academic-years/" + Id["Y3"]), "the missing section comes with a link to the sections of the coming year");
        Verify.That(await Stored() == before, "opening the page writes nothing");

        Guid ten = Guid.NewGuid(), nine = Guid.NewGuid();
        await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            Section Class(Guid id, string grade) => new() { Id = id, SchoolId = Id["school"], AcademicYearId = Id["Y3"], GradeId = Id[grade], Name = "A", NormalizedName = "A", Status = "Active", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            db.AddRange(Class(ten, "G10"), Class(nine, "G9"));
            return await db.SaveChangesAsync();
        });
        try
        {
            before = await Stored();
            var page = await Open(Id["9A"]);
            Verify.That(page.Students.Count == 6 && page.Suggestions.Values.All(x => x is { Outcome: "Promote" } && x.PromoteTo == ten && x.RepeatIn == nine), "one class: six students, each with the section of the same name for promotion and for repetition");
            var choices = new Promotions.Selection { SourceYearId = Id["Y2"], TargetYearId = Id["Y3"], SectionId = Id["9A"], Choices =
                [new() { EnrollmentId = Id["a1-Y2"], Selected = true, Outcome = "Promote", SectionId = ten }, new() { EnrollmentId = Id["a2-Y2"], Selected = true, Outcome = "Repeat", SectionId = nine }] };
            var preview = await call("manager", "School", c => c.Preview(Id["school"], choices, default)) as ViewResult;
            Verify.That(preview?.Model is Promotions.PreviewPage { Plan.Ready: true, Token: not null } shown && shown.Selection.Choices.Count == 2, "a promotion and a repetition are ready to be confirmed");
            var previewText = await html(preview!, "/Areas/School/Views/StudentPromotions/Preview.cshtml");
            Verify.That(previewText.Contains("name=\"confirmed\"", StringComparison.OrdinalIgnoreCase) && previewText.Contains("/promotions/selection"), "the preview asks for a confirmation and offers the way back with the choices");
            var back = (Promotions.Overview)((ViewResult)await call("manager", "School", c => c.Selection(Id["school"], choices, default))).Model!;
            Verify.That(back.SectionId == Id["9A"] && back.Previous[Id["a2-Y2"]] is { Outcome: "Repeat" } kept && kept.SectionId == nine, "going back keeps the class and every choice");
            Verify.That((await html(new ViewResult { ViewData = Model(back) }, view, language: "ar")).Contains($"value=\"{nine}\" selected"), "and the form shows them");
            choices.Choices = [new() { EnrollmentId = Id["a1-Y2"], Selected = true, Outcome = "Promote", SectionId = nine }];
            Verify.That(await call("manager", "School", c => c.Preview(Id["school"], choices, default)) is ViewResult { Model: Promotions.PreviewPage { Plan.Ready: false, Token: null } }, "a promotion into the same grade cannot be confirmed");
            choices.Choices = [];
            Verify.That(await call("manager", "School", c => c.Preview(Id["school"], choices, default)) is ViewResult { Model: Promotions.Overview { Problem: not null } }, "without a chosen student the form returns with a message");
            Verify.That(await call("manager", "School", c => c.Execute(Id["school"], null, true, default)) is ObjectResult or ViewResult, "without a preview nothing is executed");
            Verify.That(await Stored() == before, "no decision, enrollment, grade, section or year was changed by any of this");
            Verify.That(await call("manager", "School", c => c.Index(world.SchoolB, null, null, null, 1, 1, default)) is ForbidResult && await call("manager", "School", c => c.Selection(world.SchoolB, choices, default)) is ForbidResult, "another school is refused");
        }
        finally { await Run(services, async s => await s.GetRequiredService<OrbitIdentityContext>().Set<Section>().Where(x => x.Id == ten || x.Id == nine).ExecuteDeleteAsync()); }
    }

    private static ViewDataDictionary Model(object model) => new(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };

    private static void BackButton()
    {
        Verify.Section("Back button: the filters of the page the reader came from");
        string Back(string href, string referer)
        {
            var http = new DefaultHttpContext();
            http.Request.Host = new HostString("orbit.test"); http.Request.Headers.Referer = referer;
            return OrbitBackTagHelper.WithFilters(href, http.Request);
        }
        Same("the same page keeps its filters", Back("/list", "https://orbit.test/list?a=1&page=2"), "/list?a=1&page=2");
        Same("also when the link asks for a part of them", Back("/list?a=1", "https://orbit.test/list?a=1&page=2"), "/list?a=1&page=2");
        Same("a link that asks for something else wins", Back("/list?a=2", "https://orbit.test/list?a=1"), "/list?a=2");
        Same("another page changes nothing", Back("/list", "https://orbit.test/other?a=1"), "/list");
        Same("another site changes nothing", Back("/list", "https://example.org/list?a=1"), "/list");
    }

    private static async Task MonitoringTabsAsync(Caller<AcademicMonitoringController> monitoring, Caller<SchoolEvaluationsController> evaluations, Renderer html, TestWorld world)
    {
        Verify.Section("Academic Monitoring: tabs, shared filters, figures and permissions");
        const string view = "/Views/AcademicMonitoring/Index.cshtml";
        async Task<ViewResult> Tab(AcademicMonitoringController.Filters filter, string user = "manager", string role = "School") => (ViewResult)await monitoring(user, role, c => c.Index(Id["school"], filter, default));
        AcademicMonitoringController.Overview Page(ViewResult result) => (AcademicMonitoringController.Overview)result.Model!;
        var page = Page(await Tab(new()));
        Verify.That(page.Events.Any(e => e.Kind == "Assignment") && page.Events.Any(e => e.Kind == "Submission") &&
            page.Events.Select(e => e.At).SequenceEqual(page.Events.Select(e => e.At).OrderDescending()),
            "overview: publication and submission records in reverse chronological order");
        var assignmentPage = Page(await Tab(new() { Tab = "assignments", SectionId = Id["9A"] }));
        Verify.That(assignmentPage.WorkItems.Count > 0 && assignmentPage.WorkItems.All(w => w.SectionId == Id["9A"]),
            "assignment rows stay within the selected section");
        var first = assignmentPage.WorkItems.First();
        var detail = Page(await Tab(new() { Tab = "assignments", SectionId = first.SectionId, AssignmentId = first.Id }));
        Verify.That(detail.Submissions.Count == first.Expected && detail.Submissions.Count(s => s.SubmittedAt != null) == first.Received,
            "the assigned roster reconciles with the submission list");
        Verify.That(await monitoring("T1", "Teacher", c => c.Index(Id["school"], new() { Tab = "assignments",
            SectionId = first.SectionId, AssignmentId = first.Id }, default)) is NotFoundResult,
            "teacher cannot open the manager submission roster");
        Verify.That(Page(await Tab(new() { YearId = Id["Y3"], Tab = "assignments" })).Filter.YearId == Id["Y2"], "a coming year has nothing to monitor, so the active year is shown");

        foreach (var language in new[] { "en", "ar" })
            foreach (var tab in new[] { "overview", "assignments", "assessments", "records" })
            {
                var text = await html(await Tab(new() { Tab = tab, GradeId = Id["G9"], SectionId = Id["9A"] }), view, address: $"/schools/{Id["school"]}/academic-monitoring?tab={tab}", language: language);
                Verify.That(tab == "records" ? text.Contains("o-back") : text.Contains($"/schools/{Id["school"]}/academic-monitoring?tab=assessments") && text.Contains($"SectionId={Id["9A"]}") && text.Contains("aria-current=\"page\""), $"{tab} ({language}): drawn, and the tabs carry the filters");
            }
        Verify.That(await monitoring("manager", "School", c => c.Index(Id["school"], new() { Tab = "engagement", View = "class-engagement" }, default))
            is LocalRedirectResult moved && moved.Url.StartsWith("/reports/class-engagement?", StringComparison.Ordinal), "existing engagement bookmarks open Reports");
        Verify.That(Page(await Tab(new() { Kind = "Attendance" })).Tab == "records", "links to follow-up records from before the tabs still open them");
        Verify.That(Page(await Tab(new() { Tab = "ai" })).Tab == "overview" && (await html(await Tab(new() { Tab = "ai" }), view, address: "/x?tab=ai")).Contains("\"open\":true") && (await html(await Tab(new()), view)).Contains("\"open\":false"),
            "a link to the former AI Reports tab opens the overview with the assistant open");
        Verify.That((await html(await Tab(new() { SectionId = Id["9A"] }), view)).Contains($"\"section\":\"{Id["9A"]}\""), "the assistant receives the filters of the page");
        var own = await html(await Tab(new(), "T1", "Teacher"), view, "T1", "Teacher");
        Verify.That(own.Contains("teacher-reports") && own.Contains("/teacher/reports") && !own.Contains("/evaluations"),
            "a teacher has the own reports and no school evaluations");
        Verify.That(await monitoring("manager", "School", c => c.Index(world.SchoolB, new(), default)) is ForbidResult && await monitoring("a1", "School", c => c.Index(Id["school"], new() { Tab = "ai" }, default)) is ForbidResult, "another school, and a person without the school, are refused");

        const string list = "/Areas/School/Views/SchoolEvaluations/Index.cshtml";
        async Task<Evaluations.Overview> Marked(Evaluations.EvaluationFilters filter) => (Evaluations.Overview)((ViewResult)await evaluations("manager", "School", c => c.Index(Id["school"], filter, default))).Model!;
        var all = await Marked(new());
        Verify.That(all.Filters.YearId == Id["Y2"] && all.Items.Count == 9 && all.Items.Count(i => i.ReleasedAt != null) == 1,
            "evaluations: the active year, all nine submissions and one release");
        var waiting = await Marked(new() { State = "Waiting" });
        var released = await Marked(new() { State = "Published" });
        Verify.That(waiting.Items.Count > 0 && waiting.Items.All(i => i is { State: null, Score: null, Feedback: null }) && released.Items.Count == 1 && released.Items[0].Score is not null, "evaluations: waiting ones have no score, and released ones have it");
        Same("evaluations: one class", (await Marked(new() { SectionId = Id["9B"] })).Items.Count.ToString(CultureInfo.InvariantCulture), "2");
        Same("evaluations: a teacher from the register", string.Join(",", (await Marked(new() { TeacherId = Id["T1"] })).Items.Select(i => i.Assignment).Distinct().Order()), "Energy,Forces,Open task");
        Same("evaluations: a period", string.Join(",", (await Marked(new() { From = new(2026, 12, 1) })).Items.Select(i => i.Assignment).Order()), "Energy,Open task");
        var other = await Marked(new() { YearId = Id["Y1"], SectionId = Id["9A"], TeacherId = Guid.NewGuid() });
        Verify.That(other.Filters is { SectionId: null, TeacherId: null } && other.Items.Count == 1, "evaluations: a choice that does not fit the year is dropped");
        Verify.That(all.Selects.Single(x => x.Name == "StudentId").Options.Count == 0 && (await Marked(new() { SectionId = Id["9B"] })).Selects.Single(x => x.Name == "StudentId").Options.Count > 0, "evaluations: students are offered after a section");
        foreach (var language in new[] { "en", "ar" })
        {
            var text = await html(new ViewResult { ViewData = Model(all) }, list, language: language);
            Verify.That(text.Contains("/channel-workspace/" + Id["Physics channel"]) && text.Contains($"/academic-years/{Id["Y2"]}/roster/{Id["a1-Y2"]}"), $"evaluations ({language}): links to the channel and the student record");
        }
        Verify.That(await evaluations("manager", "School", c => c.Index(world.SchoolB, new(), default)) is ForbidResult && await evaluations("T1", "School", c => c.Index(Id["school"], new(), default)) is ForbidResult, "evaluations: school managers only, and only of their school");

        var menu = WorkspaceNavigation.For("school", Id["school"]).Groups.SelectMany(g => g.Items).Select(i => i.Key).ToList();
        Verify.That(menu.Contains("Nav.Monitoring") && !menu.Contains("Nav.Evaluations"), "the sidebar has Academic Monitoring in place of School Evaluations");
        var assignments = await ReportAsync("assignments");
        Verify.That(assignments.AllRows.All(r => r.Url!.StartsWith("/channel-workspace/", StringComparison.Ordinal)) && (await TeacherAsync("T1", "assignments")).AllRows.All(r => r.Url!.Contains("/assignments/")), "assignments: a manager opens the channel, the teacher the own assignment");
    }

    private static async Task ChannelsAsync(Caller<SchoolChannelsController> school, Caller<ChannelWorkspaceController> workspace, Renderer html)
    {
        Verify.Section("Channels: one step to the posts, with the old address and the same permissions");
        var (physics, math) = (Id["Physics channel"], Id["Math channel"]);
        async Task<string> Old(string user, string role, Guid id) => await school(user, role, c => c.Details(id, default), "?list_tab=school") switch { LocalRedirectResult to => to.Url, NotFoundResult => "not found", var x => x.GetType().Name };
        foreach (var (user, role, id) in new[] { ("manager", "School", physics), ("T2", "Teacher", math), ("b1", "Student", physics) })
            Same($"{role}: the old address leads to the posts, with the filters of the list", await Old(user, role, id), $"/channel-workspace/{id}?list_tab=school");
        Same("a teacher who does not teach every class of the channel is still refused", await Old("T1", "Teacher", physics), "not found");
        Same("a channel of another teacher is not found", await Old("T1", "Teacher", math), "not found");
        Same("a channel of another class is not found", await Old("b1", "Student", math), "not found");
        Same("a stranger is not told that the channel exists", await Old("a1", "School", physics), "not found");
        // The settings are a dialog over the posts. Their old address opens it for who may change something.
        async Task<string> Settings(string user, string role, Guid id) => await school(user, role, c => c.Settings(id, default), "?list_tab=school") switch { LocalRedirectResult to => to.Url, NotFoundResult => "not found", var x => x.GetType().Name };
        Same("settings: the old address opens the dialog for the teacher of the channel", await Settings("T2", "Teacher", math), $"/channel-workspace/{math}?list_tab=school&settings=1");
        Same("settings: a student gets the posts", await Settings("b1", "Student", physics), $"/channel-workspace/{physics}?list_tab=school");
        Same("settings: another teacher gets nothing", await Settings("T1", "Teacher", math), "not found");
        Verify.That(!(await Settings("T1", "Teacher", Id["Old channel"])).Contains("settings=1"), "settings: a channel of an archived year cannot be changed");

        const string view = "/Views/ChannelWorkspace/Details.cshtml";
        async Task<string> Posts(string user, string role, Guid id, string query, string language = "en") => await html(await workspace(user, role, c => c.Details(id, default)), view, user, role, $"/channel-workspace/{id}{query}", language: language);
        var forManager = await Posts("manager", "School", physics, $"?list_schoolId={Id["school"]}&list_search=phy");
        Verify.That(new[] { "cf-create", "cf-edit", "cf-files", "cf-video", "cr-topics" }
            .All(id => !forManager.Contains($"id=\"{id}\"")), "a supervising manager has no educational authoring dialogs");
        Verify.That(await workspace("manager", "School", c => c.CreatePost(physics, "Lesson", "Lesson", "Content", null, default)) is ForbidResult
            && await workspace("manager", "School", c => c.AddTopic(physics, "Topic", null, default)) is ForbidResult,
            "direct lesson and unit authoring require a teacher");
        Verify.That(new[] { "Physics", "Grade 9 · A", "Grade 9 · B", "2026/2027", "Ahmad Nasser" }.All(forManager.Contains), "the header has the subject, the classes, the year and the teacher");
        Verify.That(forManager.Contains($"/school-channels?schoolId={Id["school"]}&search=phy"), "the way back keeps the filters of the manager's list");
        var forStudent = await Posts("b1", "Student", physics, "", "ar");
        Verify.That(forStudent.Contains("Grade 9 · B") && !forStudent.Contains("Grade 9 · A") && forStudent.Contains($"/school-channels/{physics}/lesson-plans") && !forStudent.Contains("ch-settings"), "a student sees the own class, the lesson plans and no settings");
        var forTeacher = await Posts("T2", "Teacher", math, "?list_tab=school&list_page=2");
        Verify.That(forTeacher.Contains("/teacher/channels?tab=school&page=2") && forTeacher.Contains("id=\"ch-settings\"") && forTeacher.Contains($"/school-channels/{math}/manage?list_tab=school&list_page=2") && forTeacher.Contains($"/school-channels/{math}/assignments"), "a teacher has the settings and the own list");
        var cards = await html(await school("manager", "School", c => c.Index(Id["school"], null, null, default)), "/Views/SchoolChannels/Index.cshtml", address: $"/school-channels?schoolId={Id["school"]}");
        Verify.That(cards.Contains($"href=\"/channel-workspace/{physics}?list_schoolId=") && !cards.Contains($"href=\"/school-channels/{physics}\""), "the list opens the posts directly");
    }
}
