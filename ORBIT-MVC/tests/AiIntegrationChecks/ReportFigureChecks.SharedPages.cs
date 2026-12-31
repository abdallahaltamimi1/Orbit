using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Models;
using static TeacherStudioChecks;

/// <summary>The pages that all roles share: notifications, settings and checkout. No payment provider is ever contacted.</summary>
internal static partial class ReportFigureChecks
{
    /// <summary>PayPal chosen with made-up credentials, so its option can be checked without the real ones.</summary>
    private static readonly Dictionary<string, string?> FakePayPal = new()
    {
        ["Orbit:Commercial:PaymentProvider"] = "PayPalSandbox", ["Orbit:Commercial:PayPal:ClientId"] = "made-up", ["Orbit:Commercial:PayPal:Secret"] = "made-up",
        ["Orbit:Commercial:PayPal:PublicBaseUrl"] = "https://localhost:5153"
    };

    /// <summary>Stands in for the address builder of the running site.</summary>
    internal sealed class LocalUrls : IUrlHelper
    {
        public ActionContext ActionContext { get; } = new();
        public string? Action(UrlActionContext context) => "/";
        public string? Content(string? path) => path;
        public bool IsLocalUrl(string? url) => url is { Length: > 0 } && url[0] == '/' && !url.StartsWith("//", StringComparison.Ordinal);
        public string? Link(string? name, object? values) => "/";
        public string? RouteUrl(UrlRouteContext context) => "/";
    }

    private static async Task SharedPagesAsync(IServiceProvider pages, Renderer html, TestWorld world)
    {
        async Task<IActionResult> Call<T>(string user, string role, Func<T, IServiceProvider, Task<IActionResult>> work, bool script = false) where T : Controller => await Run(pages, async s =>
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en");
            var http = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], role), RequestServices = s };
            if (script) http.Request.Headers.XRequestedWith = "XMLHttpRequest";
            var controller = ActivatorUtilities.CreateInstance<T>(s);
            controller.ControllerContext = new ControllerContext { HttpContext = http };
            controller.TempData = new TempDataDictionary(http, s.GetRequiredService<ITempDataProvider>());
            controller.Url = new LocalUrls();
            return await work(controller, s);
        });
        Users["student"] = world.StudentA;
        await NotificationsAsync(pages, html, world, Call<ActivityController>);
        await SettingsAsync(html, Call<PublicController>, Call<ActivityController>);
        await CheckoutAsync(html, Call<CommercialCheckoutController>);
    }

    private delegate Task<IActionResult> SharedCaller<T>(string user, string role, Func<T, IServiceProvider, Task<IActionResult>> work, bool script = false);

    private static async Task NotificationsAsync(IServiceProvider pages, Renderer html, TestWorld world, SharedCaller<ActivityController> call)
    {
        Verify.Section("Notifications: one bell and one page for every role, own rows only");
        var now = DateTimeOffset.UtcNow;
        OrbitNotification Row(Guid user, string key, string message, int minutes, bool read = false, Guid? school = null, string category = "Recruitment") => new()
        {
            Id = Guid.NewGuid(), RecipientId = user, SchoolId = school, Category = category, EventKey = key, Message = message, Destination = "/applications/1",
            CreatedAt = now.AddMinutes(-minutes), ReadAt = read ? now : null
        };
        var manager = Users["manager"];
        var otherSchool = world.SchoolB;
        // Ten newer read rows in front of one older unread row.
        List<OrbitNotification> rows = [.. Enumerable.Range(1, 10).Select(i => Row(manager, $"interview:{i}", "يوجد تحديث لمقابلة توظيف تخصّك.", i, read: true, category: "Interviews"))];
        var fresh = Row(manager, "application:1:created", "وصل طلب توظيف جديد لمدرستك.", 0, school: Id["school"]);
        var old = Row(manager, "school-announcement:1", "نُشر إعلان جديد من مدرستك.", 60 * 24 * 3, category: "Academic");
        var foreign = Row(Users["T1"], "job:1:published", "نُشرت فرصة تدريس في تخصصك.", 2);
        var outside = Row(manager, "application:2:created", "وصل طلب توظيف جديد لمدرستك.", 1, school: otherSchool);
        rows.AddRange([fresh, old, foreign, outside]);
        await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            await db.Set<OrbitNotification>().ExecuteDeleteAsync();
            db.AddRange(rows);
            return await db.SaveChangesAsync();
        });
        Task<NotificationMenu> Menu(string user, bool school) => Run(pages, s => s.GetRequiredService<NotificationReader>().MenuAsync(Users[user], school, default));
        async Task<ActivityController.NotificationPage> Page(string? filter) => (ActivityController.NotificationPage)((ViewResult)await call("manager", "School", (c, _) => c.Notifications(1, filter, default))).Model!;

        var menu = await Menu("manager", true);
        Verify.That(menu.Unread == 2 && menu.Recent.Count == 8 && menu.Recent[0].Id == fresh.Id, "the bell counts two unread and shows the newest eight");
        Verify.That(menu.RecentUnread.Select(r => r.Id).SequenceEqual([fresh.Id, old.Id]), "an old unread notification behind newer read ones is under Unread");
        Verify.That(!menu.Recent.Concat(menu.RecentUnread).Any(r => r.Id == foreign.Id || r.Id == outside.Id), "no notification of another person or of a school the manager does not run");
        var (all, unread) = (await Page(null), await Page("unread"));
        Verify.That(all.Items.Count == 12 && all.Unread == 2 && unread.Items.Count == 2 && unread.UnreadOnly, "the page has the same counts and the same filter");

        const string bell = "/Views/Shared/_NotificationMenu.cshtml", page = "/Views/Activity/Notifications.cshtml";
        foreach (var language in new[] { "ar", "en" })
        {
            var arabic = language == "ar";
            var text = await html(new ViewResult { ViewData = Model(menu) }, bell, language: language);
            Verify.That(text.Contains("class=\"ntf-count\">2<") && Regex.Matches(text, "role=\"tab\"").Count == 2 && text.Contains("data-ntf-all") && text.Contains("href=\"/notifications\""), $"bell {language}: count, two tabs, read all, view all");
            Verify.That(text.Contains(arabic ? "طلب توظيف جديد" : "New job application") && text.Contains(arabic ? "وصل طلب توظيف جديد لمدرستك." : "Your school received a new job application."), $"bell {language}: title and message in the language of the page");
            Verify.That(text.Contains(arabic ? "منذ 3 أيام" : "3 days ago") && text.Contains(arabic ? "الآن" : "Just now"), $"bell {language}: relative times");
            foreach (var role in new[] { "Admin", "School", "Teacher", "Student" })
            {
                var full = await html(new ViewResult { ViewData = Model(all) }, page, role: role, language: language);
                Verify.That(Regex.Matches(full, "class=\"ntf-row").Count == 12 && Regex.Matches(full, "class=\"ntf-row unread\"").Count == 2 && Regex.Matches(full, "class=\"ntf-read\"").Count == 2 && !Regex.IsMatch(full, "\"(Notifications|Settings)\\."), $"page {language} {role}: the same rows, two of them unread");
            }
        }
        var empty = await html(new ViewResult { ViewData = Model(new ActivityController.NotificationPage([], 1, false, 0, true)) }, page);
        Verify.That(empty.Contains("No unread notifications") && !empty.Contains("/notifications/read-all"), "with nothing unread the page says so and offers no 'mark all'");
        // Every sentence that the writer stores has an English text.
        var source = File.ReadAllText(Path.Combine(WebFolder(), "Data", "NotificationWriter.cs"));
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        var missing = Regex.Matches(source, "\"([^\"{]*[\u0600-\u06FF][^\"{]*)\"").Select(m => m.Groups[1].Value).Where(m => NotificationText.Message(new() { Message = m }) == m).ToList();
        Same("sentences without an English text", string.Join(" | ", missing), "");
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        Same("Arabic ages", string.Join(" | ", new[] { 1, 2, 5, 11, 60, 125, 300 }.Select(m => NotificationText.Age(now.AddMinutes(-m), now))), "منذ دقيقة | منذ دقيقتين | منذ 5 دقائق | منذ 11 دقيقة | منذ ساعة | منذ ساعتين | منذ 5 ساعات");

        Verify.That(await call("manager", "School", (c, _) => c.Read(foreign.Id, true, null, default)) is NotFoundResult && await call("manager", "School", (c, _) => c.Read(outside.Id, true, null, default)) is NotFoundResult, "a notification that is not one's own cannot be opened");
        Verify.That(await call("manager", "School", (c, _) => c.Read(fresh.Id, true, null, default)) is LocalRedirectResult { Url: "/applications/1" } && (await Menu("manager", true)).Unread == 1, "opening goes to the page and lowers the count");
        var answer = await call("manager", "School", (c, _) => c.ReadAll(default), script: true) as JsonResult;
        Same("answer to the bell", System.Text.Json.JsonSerializer.Serialize(answer?.Value), "{\"unread\":0}");
        Verify.That((await Menu("manager", true)).Unread == 0 && (await Page("unread")).Items.Count == 0 && (await Menu("T1", false)).Unread == 1, "bell and page agree, and nobody else's notifications changed");
        await Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<OrbitNotification>().ExecuteDeleteAsync());
    }

    private static async Task SettingsAsync(Renderer html, SharedCaller<PublicController> call, SharedCaller<ActivityController> activity)
    {
        Verify.Section("Settings: one page for the four roles");
        const string view = "/Views/Public/Settings.cshtml";
        foreach (var (user, role) in new[] { ("manager", "Admin"), ("manager", "School"), ("T1", "Teacher"), ("student", "Student") })
        {
            var result = await call(user, role, (c, s) => c.Settings(s.GetRequiredService<OrbitIdentityContext>(), default));
            var email = ((PublicController.SettingsPage)((ViewResult)result).Model!).Email!;
            foreach (var language in new[] { "ar", "en" })
            {
                var text = await html(result, view, user, role, "/account/settings", language: language);
                Verify.That(new[] { "appearance", "profile", "security", "notifications" }.All(id => text.Contains($"id=\"{id}\"") && text.Contains($"href=\"#{id}\"")), $"{role} {language}: the four sections");
                Verify.That(Regex.Matches(text, "name=\"appearance\"").Count == 3 && Regex.Matches(text, "class=\"st-half\"").Count == 4 && text.Contains($"value=\"{language}\" checked"), $"{role} {language}: three theme pictures and the language in use");
                Verify.That(text.Contains("/account/change-password") && text.Contains("/account/change-email") && text.Contains("action=\"/account/notification-preferences\"") && !text.Contains("orbit-robot") && !Regex.IsMatch(text, ">(Notifications|Settings|Personal|Profile)\\."), $"{role} {language}: the existing account pages, no robot, no missing text");
                Verify.That(text.Contains(email) == (role != "Student") && Regex.Matches(text, "name=\"Version\"").Count == 1, $"{role} {language}: own e-mail address, not printed for a student");
                Verify.That(text.Contains("href=\"/admin/settings\"") == (role == "Admin") && text.Contains("href=\"/account/edit\"") == (role != "Admin"), $"{role} {language}: administrators keep their own editor");
            }
        }
        var roles = typeof(PublicController).GetMethod(nameof(PublicController.Settings))!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false).Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Roles;
        Same("roles", roles, "Admin,Student,Teacher,School");
        var saved = await activity("T1", "Teacher", (c, _) => c.Preferences(new ActivityController.PreferenceInput { Academic = true, Interviews = true, Version = "" }, "settings", default));
        Verify.That(saved is LocalRedirectResult { Url: "/account/settings?saved=notifications#notifications" }, "saving the notification types comes back to the settings");
        var after = (PublicController.SettingsPage)((ViewResult)await call("T1", "Teacher", (c, s) => c.Settings(s.GetRequiredService<OrbitIdentityContext>(), default))).Model!;
        Verify.That(after.Notifications is { Academic: true, Recruitment: false, Interviews: true }, "and the page shows what was saved");
        await Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<NotificationPreference>().ExecuteDeleteAsync());
    }

    private static async Task CheckoutAsync(Renderer html, SharedCaller<CommercialCheckoutController> call)
    {
        Verify.Section("Checkout: Teacher Pro and School Premium get the same page and the same PayPal Sandbox");
        const string view = "/Views/CommercialCheckout/Checkout.cshtml";
        CommercialOrder Order(string kind, Guid owner, string user) => new()
        {
            Id = Guid.NewGuid(), OwnerKind = kind, OwnerId = owner, CreatedByUserId = Users[user], TotalCents = 2000, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        };
        var (teacher, school) = (Order("Teacher", Users["T1"], "T1"), Order("School", Id["school"], "manager"));
        await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            db.AddRange(teacher, school);
            await db.SaveChangesAsync();
            db.AddRange(new[] { (teacher, "teacher-pro", "Teacher Pro"), (school, "school-pro", "School Pro") }.Select(x => new CommercialOrderLine
            {
                Id = Guid.NewGuid(), OrderId = x.Item1.Id, Kind = "PlanUpgrade", ReferenceId = x.Item2, Description = x.Item3, UnitPriceCents = 2000, LineTotalCents = 2000, BillingInterval = "Monthly"
            }));
            return await db.SaveChangesAsync();
        });
        var orders = new[] { teacher.Id, school.Id };
        foreach (var (order, user, role) in new[] { (teacher, "T1", "Teacher"), (school, "manager", "School") })
        {
            var result = await call(user, role, (c, _) => c.Checkout(order.Id, default));
            var shown = (CommercialCheckoutController.CheckoutPage)((ViewResult)result).Model!;
            Verify.That(shown.Options.SequenceEqual(["PayPalSandbox"]) && shown is { ShowTestControls: false, Message: null }, $"{role}: PayPal is offered and there are no simulated results");
            foreach (var language in new[] { "ar", "en" })
            {
                var text = await html(result, view, user, role, language: language);
                Verify.That(text.Contains("value=\"PayPalSandbox\" checked") && text.Contains("JoPACC") && !text.Contains("value=\"JopaccSandbox\"") && !text.Contains("testScenario") && text.Contains("USD 20.00"), $"{role} {language}: PayPal, JoPACC as coming soon, price and currency");
                // The visible notice itself: the word "Sandbox" alone also stands in the hidden value of the form.
                Verify.That(text.Contains(language == "ar" ? "دفع تجريبي · لن يُخصم مال حقيقي." : "Test payment · No real money is charged.") && text.Contains(language == "ar" ? "شهريًا" : "Monthly") && !text.Contains("School.Plan."), $"{role} {language}: the notice that no real money is charged, billing period, no missing text");
            }
            foreach (var refused in new[] { "JopaccSandbox", "Simulated" })
                Verify.That(await call(user, role, (c, _) => c.Pay(order.Id, "succeed", refused, default)) is ViewResult { Model: CommercialCheckoutController.CheckoutPage { Options.Count: 0 } }, $"{role}: a request for {refused} is refused by the server");
        }
        Verify.That(await call("T1", "Teacher", (c, _) => c.Checkout(school.Id, default)) is ForbidResult && await call("manager", "School", (c, _) => c.Pay(teacher.Id, null, null, default)) is ForbidResult, "nobody sees or pays the order of someone else");
        Verify.That(await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            return !await db.Set<CommercialPayment>().AnyAsync(p => orders.Contains(p.OrderId)) && await db.Set<CommercialOrder>().CountAsync(o => orders.Contains(o.Id) && o.Status == "Draft") == 2;
        }), "no payment was written and both orders are still open");
        await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            await db.Set<CommercialOrderLine>().Where(l => orders.Contains(l.OrderId)).ExecuteDeleteAsync();
            return await db.Set<CommercialOrder>().Where(o => orders.Contains(o.Id)).ExecuteDeleteAsync();
        });
    }

    private static string WebFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Orbit.Web", "appsettings.json"))) folder = folder.Parent!;
        return Path.Combine(folder.FullName, "Orbit.Web");
    }
}
